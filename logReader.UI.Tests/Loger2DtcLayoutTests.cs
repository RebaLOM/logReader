using System.Reflection;
using System.Runtime.ExceptionServices;

namespace logReader.UI.Tests;

// ThemeManager and Application.OpenForms are process-wide. Keep the STA cases serial,
// including the existing workflow tests, so a theme switch cannot affect another form.
[CollectionDefinition("DTC UI", DisableParallelization = true)]
public sealed class DtcUiCollection;

[Collection("DTC UI")]
public sealed class Loger2DtcLayoutTests
{
    [Fact]
    public void Curves_have_stable_endpoints_and_never_overshoot()
    {
        foreach (var curve in Enum.GetValues<MotionCurve>())
        {
            Assert.Equal(0f, Motion.Evaluate(curve, 0));
            float previous = 0;
            for (int i = 1; i <= 100; i++)
            {
                float value = Motion.Evaluate(curve, i / 100f);
                Assert.InRange(value, previous, 1f);
                previous = value;
            }
            Assert.Equal(1f, previous);
        }
    }

    [Fact]
    public void Output_probe_detects_lock_and_never_creates_or_overwrites_a_file()
    {
        var dir = Directory.CreateTempSubdirectory("loger-destination-");
        try
        {
            string path = Path.Combine(dir.FullName, "result.csv");
            string? Probe() => MainForm.CheckDestination(path, false, OutputFormat.Csv);
            Assert.Null(Probe());
            Assert.False(File.Exists(path));
            File.WriteAllText(path, "preserve");
            using (var locked = File.OpenRead(path)) Assert.NotNull(Probe());
            Assert.Null(Probe());
            Assert.Equal("preserve", File.ReadAllText(path));
            Assert.NotNull(MainForm.CheckDestination(path, false, OutputFormat.Csv, path));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void Can_hover_includes_the_signal_and_preview_follows_the_mouse() => Run(() =>
    {
        using var form = new Form { ShowInTaskbar = false };
        var grid = new CanPayloadGridControl { Mode = CanPayloadGridMode.Edit,
            Overlays = [new SignalOverlay("Test", 0, 4, true, Color.Blue)] };
        form.Controls.Add(grid);
        form.Show();
        MouseEventArgs At(int col)
        {
            var cell = (Rectangle)Invoke(grid, "CellRect", 0, col)!;
            return new(MouseButtons.Left, 1, cell.X + 4, cell.Y + 4, 0);
        }
        Invoke(grid, "OnMouseMove", At(7));
        Assert.Equal(4, Field<HashSet<int>>(grid, "_hoveredBits").Count);
        Assert.Contains("Test", grid.AccessibleDescription);
        Invoke(grid, "OnMouseDown", At(7));
        Invoke(grid, "OnMouseMove", At(3));
        Assert.Contains("бит: 5", grid.AccessibleDescription);
        Invoke(grid, "OnMouseUp", At(3));
        Assert.Equal(5, grid.SelectionLength);
    });

    [Fact]
    public void Immediate_start_shares_the_pending_read_and_cancel_does_not_export() => Run(() =>
    {
        var dir = Directory.CreateTempSubdirectory("loger-pending-");
        var previous = SynchronizationContext.Current;
        try
        {
            string dbc = Path.Combine(dir.FullName, "signal.dbc");
            string trc = Path.Combine(dir.FullName, "source.trc");
            string csv = Path.Combine(dir.FullName, "output.csv");
            File.WriteAllText(dbc, "BO_ 2365521928 A: 8 X\n SG_ A1 : 0|8@1+ (1,0) [0|255] \"\" X\n");
            File.WriteAllText(trc, "     1)         5.0  Rx     0CFF0008  8  01 00 00 00 00 00 00 00\n");
            using var form = new MainForm { ShowInTaskbar = false };
            form.Show();
            using var dispatcher = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(dispatcher);
            Field<TextBox>(form, "textBoxCanLog").Text = trc;
            Field<TextBox>(form, "textBoxOutput").Text = csv;
            Field<TextBox>(form, "textBoxDevices").Text = dbc;
            var read = Field<Task>(form, "_descriptionRead");
            Field<Button>(form, "buttonProcess").PerformClick();
            Assert.Same(read, Field<Task>(form, "_descriptionRead"));
            Assert.True(Field<Button>(form, "buttonCancel").Visible);
            Field<Button>(form, "buttonCancel").PerformClick();
            Until(() => read.IsCompleted && Field<Button>(form, "buttonProcess").Enabled);
            Assert.False(File.Exists(csv));
            File.AppendAllText(dbc, "\n");
            Invoke(form, "CheckChangedDescription");
            Until(() => Field<bool>(form, "_descriptionChanged"));
            Assert.DoesNotContain("Готов к обработке", Field<Label>(form, "_workspaceState").Text);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); dir.Delete(true); }
    });

    [Fact]
    public void Large_dtc_search_preserves_code_details_and_reset() => Run(() =>
    {
        var summaries = Enumerable.Range(1, 20000)
            .Select(i => new DtcSummary("fixture.trc", new DtcCode(i, 1), "1", "2", 1, "Активен")).ToArray();
        var episodes = summaries.Select(s => new DtcEpisode(s.SourceFile, s.Code, "1", "2", null, "")).ToArray();
        var data = new DtcAnalysisResult([], episodes, summaries, []);
        using var form = new DtcDiagnosticsForm("fixture.trc", analyze: (_, _, _) => data) { ShowInTaskbar = false };
        form.Show();
        Until(() => Field<DtcAnalysisResult?>(form, "_result") != null);
        var search = Field<TextBox>(form, "_search");
        var timer = System.Diagnostics.Stopwatch.StartNew();
        search.Text = "19999";
        Until(() => Field<DataGridView>(form, "_summaryGrid").RowCount == 1);
        Assert.Equal(19999, Assert.Single(Field<DtcEpisode[]>(form, "_episodes")).Code.Spn);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(3), $"DTC search took {timer.Elapsed}");
        search.Clear();
        Assert.Equal(20000, Field<DataGridView>(form, "_summaryGrid").RowCount);
    });

    [Fact]
    public void Large_editor_maps_filtered_virtual_rows_to_the_correct_source() => Run(() =>
    {
        var dir = Directory.CreateTempSubdirectory("loger-virtual-");
        try
        {
            string dbc = Path.Combine(dir.FullName, "large.dbc");
            File.WriteAllLines(dbc, Enumerable.Range(1, 5000).Select(i =>
                $"BO_ {2365521928L+i} MSG{i:D5}: 8 X\n SG_ A{i} : 0|8@1+ (1,0) [0|255] \"\" X"));
            using var form = new DevicesEditorForm(dbc) { ShowInTaskbar = false };
            form.Show();
            var grid = Field<DataGridView>(form, "_grid");
            Assert.Equal(5000, grid.RowCount);
            Assert.True(grid.VirtualMode);
            var timer = System.Diagnostics.Stopwatch.StartNew();
            Field<TextBox>(form, "_txtSearch").Text = "MSG04321";
            Until(() => grid.RowCount == 1);
            Assert.Equal("MSG04321", grid[0, 0].Value);
            Assert.Equal(4320, Invoke(form, "SelectedIndex"));
            Assert.True(timer.Elapsed < TimeSpan.FromSeconds(3), $"Editor search took {timer.Elapsed}");
        }
        finally { dir.Delete(true); }
    });

    [Fact]
    public void Readiness_excludes_empty_folders_and_unsupported_input() => Run(() =>
    {
        var dir = Directory.CreateTempSubdirectory("loger-preview-");
        try
        {
            using var form = new MainForm { ShowInTaskbar = false };
            form.Show();
            var source = Field<TextBox>(form, "textBoxCanLog");
            source.Text = dir.FullName;
            Until(() => !Field<bool>(form, "_probing"));
            Assert.Contains("нет подходящих", Field<Label>(form, "_readinessSource").Text);
            string csv = Path.Combine(dir.FullName, "output.csv");
            File.WriteAllText(csv, "export,not a log");
            source.Text = csv;
            Until(() => !Field<bool>(form, "_probing"));
            Assert.Contains("не распознан", Field<Label>(form, "_readinessSource").Text);
        }
        finally { dir.Delete(true); }
    });

    [Theory]
    [InlineData(1f)]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    [InlineData(1.75f)]
    [InlineData(2f)]
    public void Scaled_dialog_actions_remain_separate_and_keyboard_reachable(float scale) => Run(() =>
    {
        foreach (var form in new Form[] {
            new DbcSignalEditForm(null, 8), new DeviceFieldRowEditForm(null, 8, 0),
            new FormatConversionDialog([new("trc_to_asc", "TRC → ASC", ".trc", ".asc")], "fixture.trc", _ => { }),
            new FileKindPromptForm() })
        {
            using (form)
            {
                form.ShowInTaskbar = false;
                form.Show();
                form.Scale(new SizeF(scale, scale));
                Layout(form);
                var cancel = Assert.IsType<Button>(form.CancelButton);
                AssertVisibleBounds(cancel);
                Assert.True(cancel.CanSelect);
                if (form.AcceptButton is Button accept)
                {
                    AssertVisibleBounds(accept);
                    Assert.False(accept.RectangleToScreen(accept.ClientRectangle)
                        .IntersectsWith(cancel.RectangleToScreen(cancel.ClientRectangle)));
                }
                Assert.True(form.SelectNextControl(null, true, true, true, true));
                Assert.True(form.SelectNextControl(null, false, true, true, true));
                form.Close();
            }
        }
    });

    [Theory]
    [InlineData(1024, 720)]
    [InlineData(1280, 720)]
    [InlineData(1366, 768)]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1440)]
    public void Workspace_actions_fit_common_client_sizes(int width, int height) => Run(() =>
    {
        using var form = new MainForm { ShowInTaskbar = false };
        form.Show();
        form.ClientSize = new Size(width, height);
        Layout(form);
        foreach (var id in new[] { "buttonCANlog", "buttonViewLog", "buttonDtcDiagnostics", "buttonDecoderSetup",
            "buttonSaveOptions", "buttonDisplaySettings", "buttonProcess", "journalCollapse" })
            AssertVisibleBounds(Find(form, id));
        Assert.False(((Panel)Find(form, "sessionPage")).HorizontalScroll.Visible);
    });

    [Fact]
    public void Conversion_cancel_preserves_existing_output_and_allows_retry() => Run(() =>
    {
        var dir = Directory.CreateTempSubdirectory("loger-conversion-ui-");
        try
        {
            string source = Path.Combine(dir.FullName, "example.trc");
            string output = Path.ChangeExtension(source, "asc");
            File.WriteAllText(output, "previous");
            const string line = "     1)        10.0  Rx     0CFF0008  8  11 00 00 00 00 00 00 00";
            File.WriteAllLines(source, Enumerable.Repeat(line, 100000));
            using var form = new FormatConversionDialog([new("trc_to_asc", "TRC → ASC", ".trc", ".asc")], source, _ => { });
            form.Show();
            using var dispatcher = new WindowsFormsSynchronizationContext();
            // DoEvents restores a default context when its temporary loop exits.
            // Each click must capture the same UI dispatcher as Application.Run.
            void StartConversion()
            {
                var previous = SynchronizationContext.Current;
                try
                {
                    SynchronizationContext.SetSynchronizationContext(dispatcher);
                    ((Button)form.AcceptButton!).PerformClick();
                }
                finally { SynchronizationContext.SetSynchronizationContext(previous); }
            }
            Field<TextBox>(form, "_outputPathTextBox").Text = output;
            StartConversion();
            ((Button)form.CancelButton!).PerformClick();
            Until(() => Field<CancellationTokenSource?>(form, "_conversion") == null);
            Assert.True(form.Visible);
            Assert.Contains("отменено", Find(form, "conversionStatus").Text);
            Assert.Equal("previous", File.ReadAllText(output));
            Assert.Equal(2, dir.GetFiles().Length);
            File.WriteAllText(source, line);
            StartConversion();
            Until(() => Field<CancellationTokenSource?>(form, "_conversion") == null);
            Assert.True(Field<Button>(form, "_openButton").Enabled, Find(form, "conversionStatus").Text);
            Assert.NotEqual("previous", File.ReadAllText(output));
        }
        finally { dir.Delete(true); }
    });

    [Fact]
    public void Rapid_description_edits_ignore_outdated_failures() => Run(() =>
    {
        var dir = Directory.CreateTempSubdirectory("loger-load-ui-");
        try
        {
            string bad = Path.Combine(dir.FullName, "bad.xlsx"), good = Path.Combine(dir.FullName, "good.dbc");
            File.WriteAllText(bad, "bad workbook");
            File.WriteAllText(good, "BO_ 2365521928 A: 8 X\n SG_ A1 : 0|8@1+ (1,0) [0|255] \"\" X\n");
            using var form = new MainForm { ShowInTaskbar = false };
            form.Show();
            var path = Field<TextBox>(form, "textBoxDevices");
            path.Text = bad;
            path.Text = good;
            Until(() => !Field<bool>(form, "_loadingDescription"));
            Assert.Equal("good.dbc", Find(form, "decoderName").Text);
            Assert.DoesNotContain("Ошибка загрузки", Find(form, "textBoxLog").Text);
        }
        finally { dir.Delete(true); }
    });

    [Fact]
    public void Motion_interrupts_and_reaches_the_last_target() => Run(() =>
    {
        using var form = new Form { ShowInTaskbar = false };
        form.Show();
        var motion = new Motion(form, form.Invalidate);
        motion.Move(1f, 160);
        Until(() => motion.Value > 0);
        motion.Move(0f, 110);
        Until(() => motion.Value == 0f);
        motion.Move(1f, 120);
        Until(() => motion.Value == 1f);
    });

    [Fact]
    public void Destination_preview_rejects_conflicts_without_creating_folders()
    {
        var parent = Path.GetTempPath();
        var input = Path.Combine(parent, "input.csv");
        var missing = Path.Combine(parent, Guid.NewGuid().ToString("N"));
        Assert.NotNull(MainForm.CheckDestination(input, false, OutputFormat.Csv, input));
        Assert.NotNull(MainForm.CheckDestination(Path.Combine(missing, "output.xlsx"), false, OutputFormat.Xlsx, input));
        Assert.Null(MainForm.CheckDestination(missing, true, OutputFormat.Csv, input));
        Assert.False(Directory.Exists(missing));
        Assert.NotNull(MainForm.CheckDestination(input, true, OutputFormat.Csv, input));
        Assert.Null(MainForm.CheckDestination(Path.Combine(parent, "output.csv"), false, OutputFormat.Csv, input));
    }

    [Fact]
    public void Short_window_keeps_commands_visible_and_footer_stable() => Run(() =>
    {
        using var form = new MainForm { ShowInTaskbar = false };
        form.Show();
        form.ClientSize = new Size(1024, 720);
        Layout(form);
        foreach (string name in new[] { "buttonDecoderSetup", "buttonDisplaySettings", "buttonProcess" })
            AssertVisibleBounds(Find(form, name));
        var execution = Find(form, "executionActions");
        Rectangle bounds = execution.Bounds;
        Invoke(form, "SetBusy", true, "Чтение");
        Layout(form);
        AssertVisibleBounds(Find(form, "buttonCancel"));
        Assert.Equal(bounds, execution.Bounds);
        Invoke(form, "SetBusy", false, "");
        var toggle = (Button)Find(form, "journalCollapse");
        toggle.PerformClick();
        Layout(form);
        Assert.False(Find(form, "textBoxLog").Visible);
        toggle.PerformClick();
        Layout(form);
        Assert.True(Find(form, "textBoxLog").Visible);
    });

    [Fact]
    public void Display_preview_preserves_six_slots_and_reduced_motion_is_immediate() => Run(() =>
    {
        using var form = new DisplaySettingsForm(new DisplaySettings());
        form.Show();
        Assert.Empty(form.Controls.Find("compactLayout", true));
        var single = (CheckBox)Find(form, "singleDtcColumn");
        single.Checked = true;
        Assert.Contains("12345.0, 0, 523.2, 0, 0, 0", Find(form, "dtcPreview").Text);
        Assert.False(Find(form, "dtcPreview3").Visible);
        single.Checked = false;
        Assert.Equal("DTC3" + Environment.NewLine + "523.2", Find(form, "dtcPreview3").Text);
        AssertVisibleBounds(Find(form, "dtcPreview6"));
        Assert.Empty(form.Controls.Find("followWindows", true));
        Assert.IsType<CheckBox>(Find(form, "reduceMotion")).Checked = true;
        ((Button)form.AcceptButton!).PerformClick();
        Assert.True(form.SelectedSettings.ReduceMotion);
        var previous = Motion.Reduced;
        try
        {
            Motion.Reduced = true;
            var animation = new Motion(form, () => { });
            animation.Move(1);
            Assert.Equal(1f, animation.Value);
        }
        finally { Motion.Reduced = previous; }
    });

    [Fact]
    public void Can_grid_accepts_keyboard_selection() => Run(() =>
    {
        using var grid = new CanPayloadGridControl { Mode = CanPayloadGridMode.Edit };
        Assert.True(grid.TabStop);
        Invoke(grid, "OnKeyDown", new KeyEventArgs(Keys.Left));
        Invoke(grid, "OnKeyDown", new KeyEventArgs(Keys.Space));
        Assert.Equal(1, grid.SelectionStartBit);
        Invoke(grid, "OnKeyDown", new KeyEventArgs(Keys.Shift | Keys.Left));
        Assert.Equal(2, grid.SelectionLength);
    });

    [Fact]
    public void Conversion_shows_missing_file_in_its_own_dialog() => Run(() =>
    {
        var log = new System.Collections.Concurrent.ConcurrentQueue<string>();
            using var form = new FormatConversionDialog([new("trc_to_asc", "TRC → ASC", ".trc", ".asc")],
            Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".trc"), _ => { });
        form.Show();
        ((Button)form.AcceptButton!).PerformClick();
        Assert.Contains("не найден", Find(form, "conversionStatus").Text);
    });

    [Fact]
    public void Operation_journal_wraps_long_messages_and_keeps_only_its_title_above_them() => Run(() =>
    {
        using var form = new MainForm { ShowInTaskbar = false };
        form.Show();
        form.Size = form.MinimumSize;
        Layout(form);

        var journal = Field<TextBox>(form, "textBoxLog");
        var panel = Find(form, "operationJournal");
        var title = Assert.Single(Descendants(panel).OfType<Label>());
        Assert.Equal("ЖУРНАЛ ОПЕРАЦИЙ", title.Text);
        Assert.True(journal.WordWrap);
        Assert.Equal(ScrollBars.Vertical, journal.ScrollBars);

        const string warning = "Возможная ошибка в DBF «e12t_5561_CAN4.dbf» · 0x18FF42F0 · MLD_Actual_Speed · " +
            "int → uint · 2725 → -62765 / 2725 → 2771 rpm · переходов: 19 · 155530_e12t.csv, строка 7418";
        Invoke(form, "Log", warning);
        Layout(form);
        Assert.Equal(warning + Environment.NewLine, journal.Text);
        Assert.Equal("ЖУРНАЛ ОПЕРАЦИЙ", title.Text);
        Assert.True(journal.GetLineFromCharIndex(warning.Length - 1) > journal.GetLineFromCharIndex(0),
            "The warning must occupy multiple visual lines at the minimum window width.");
        Capture(form, "main-wrapped-journal");

        // Removing the duplicate notice must not disable validation in the main status header.
        Invoke(form, "Log", "Ошибка: файл посылок не найден.");
        Assert.Contains("Нужен файл посылок", Field<Label>(form, "_workspaceState").Text);
        Assert.Contains(warning, journal.Text);
    });

    [Fact]
    public void Diagnostics_action_stays_in_source_card_when_workspace_narrows() => Run(() =>
    {
        using var form = new MainForm { ShowInTaskbar = false };
        form.Show();
        var diagnostic = Field<Button>(form, "buttonDtcDiagnostics");
        var select = Field<Button>(form, "buttonCANlog");
        var view = Field<Button>(form, "buttonViewLog");
        var card = Ancestors(diagnostic).OfType<WorkspaceCardPanel>().Single();
        Assert.Equal("Источник данных", card.AccessibleName);
        Assert.Same(select.Parent, diagnostic.Parent);
        Assert.Same(view.Parent, diagnostic.Parent);
        Assert.True(Assert.IsType<FlowLayoutPanel>(diagnostic.Parent).WrapContents);

        foreach (Size size in new[] { form.Size, form.MinimumSize })
        {
            form.Size = size;
            Layout(form);
            AssertVisibleBounds(diagnostic);
            AssertSeparate(select, view, diagnostic);
            Assert.Equal("Диагностика DTC", diagnostic.AccessibleName);
        }

        Invoke(form, "SetBusy", true, "Диагностика");
        Assert.False(diagnostic.Enabled);
        Invoke(form, "SetBusy", false, "");
        Assert.True(diagnostic.Enabled);
    });

    [Fact]
    public void Main_exports_selected_logs_and_keeps_the_selection_when_the_picker_is_cancelled() => Run(() =>
    {
        var temp = Directory.CreateTempSubdirectory("loger-selected-logs-");
        try
        {
            string first = Path.Combine(temp.FullName, "a.trc");
            string second = Path.Combine(temp.FullName, "b.trc");
            string third = Path.Combine(temp.FullName, "unselected.trc");
            string dbf = Path.Combine(temp.FullName, "devices.dbf");
            const string frame = "1) 10.0 Rx 0CFF0008 8 11 00 00 00 00 00 00 00\n";
            foreach (string path in new[] { first, second, third }) File.WriteAllText(path, frame);
            File.WriteAllText(dbf, "[START_MSG] Drive,218038280,8,1,1,X,\n" +
                "[START_SIGNALS] Speed,8,1,0,U,255,0,1,0,1,rpm,,,\n[END_MSG]\n");

            var store = new DisplaySettingsStore(Path.Combine(temp.FullName, "display.json"));
            using var form = new MainForm(store) { ShowInTaskbar = false };
            form.Show();
            var source = Field<TextBox>(form, "textBoxCanLog");
            var output = Field<TextBox>(form, "textBoxOutput");
            Field<TextBox>(form, "textBoxDevices").Text = dbf;
            var options = Field<object>(form, "_saveOptions");
            options.GetType().GetProperty("FolderFormatFilter")!.SetValue(options, LogFormatKind.Asc);
            Invoke(form, "SetLogFiles", (object)new[] { first, second, first });
            Assert.Equal("Выбрано файлов: 2", source.Text);
            Assert.Equal(Path.Combine(temp.FullName, "result"), output.Text);

            using var timer = new System.Windows.Forms.Timer { Interval = 25 };
            bool cancelled = false;
            timer.Tick += (_, _) =>
            {
                var picker = Application.OpenForms.Cast<Form>().FirstOrDefault(window => window.Owner == form && window.Modal);
                if (picker?.CancelButton is not Button cancel) return;
                timer.Stop();
                cancel.PerformClick();
                cancelled = true;
            };
            timer.Start();
            Field<Button>(form, "buttonCANlog").PerformClick();
            timer.Stop();
            Assert.True(cancelled);
            Assert.Equal([first, second], Field<string[]>(form, "_selectedLogFiles"));

            var journal = Field<TextBox>(form, "textBoxLog");
            using var context = new WindowsFormsSynchronizationContext();
            var previous = SynchronizationContext.Current;
            try
            {
                SynchronizationContext.SetSynchronizationContext(context);
                Field<Button>(form, "buttonProcess").PerformClick();
                Until(() => journal.Text.Contains("Готово:", StringComparison.Ordinal));
            }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
            Assert.Contains("Готово: создано файлов: 2 из 2.", journal.Text);
            Assert.Equal(["a_trc_result.csv", "b_trc_result.csv"], Directory.GetFiles(output.Text)
                .Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal));

            Invoke(form, "SetLogFiles", (object)new[] { third });
            Assert.Empty(Field<string[]>(form, "_selectedLogFiles"));
            Assert.Equal(third, source.Text);
            Assert.Equal(Path.Combine(temp.FullName, "unselected_result.csv"), output.Text);
        }
        finally { temp.Delete(recursive: true); }
    });

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void Main_default_fits_full_HD_without_initial_content_scrollbars(string theme) => Run(() =>
    {
        ThemeMode previous = ThemeManager.Mode;
        try
        {
            ThemeManager.SetMode(Enum.Parse<ThemeMode>(theme), persist: false);
            using var form = new MainForm { ShowInTaskbar = false };
            form.Show();
            DialogLayout.FitToWorkingArea(form, new Rectangle(0, 0, 1920, 1040));
            Layout(form);
            foreach (bool decoder in new[] { false, true })
            {
                Invoke(form, "SelectWorkspacePage", decoder);
                Layout(form);
                foreach (string name in new[] { decoder ? "decoderPage" : "sessionPage", "exportSettings" })
                {
                    var viewport = Assert.IsType<Panel>(Find(form, name));
                    Assert.True(viewport.AutoScroll);
                    Assert.False(viewport.VerticalScroll.Visible, $"Unexpected initial scrollbar in {name}: {viewport.ClientSize}, content {viewport.DisplayRectangle}.");
                    Assert.False(viewport.HorizontalScroll.Visible);
                }
                AssertVisibleBounds(Field<Button>(form, "buttonProcess"));
                AssertVisibleBounds(Field<Button>(form, "buttonDisplaySettings"));
                AssertVisibleBounds(Field<Label>(form, "_readinessOutput"));
            }
            Capture(form, $"main-taller-default-{theme.ToLowerInvariant()}");
        }
        finally { ThemeManager.SetMode(previous, persist: false); }
    });

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void Main_keeps_scrolling_and_actions_accessible_on_short_screens(string theme) => Run(() =>
    {
        ThemeMode previous = ThemeManager.Mode;
        try
        {
            ThemeManager.SetMode(Enum.Parse<ThemeMode>(theme), persist: false);
            using var form = new MainForm { ShowInTaskbar = false };
            form.Show();
            var workArea = new Rectangle(0, 0, 1366, 728);
            DialogLayout.FitToWorkingArea(form, workArea);
            Layout(form);
            Assert.True(workArea.Contains(form.Bounds));
            var viewport = Assert.IsType<Panel>(Find(form, "exportSettings"));
            Assert.True(viewport.AutoScroll);
            Assert.True(viewport.VerticalScroll.Visible);
            Assert.False(viewport.HorizontalScroll.Visible);
            var lastSetting = Field<Label>(form, "_readinessOutput");
            viewport.ScrollControlIntoView(lastSetting);
            Layout(form);
            Assert.True(viewport.AutoScrollPosition.Y < 0);
            AssertVisibleBounds(lastSetting);
            AssertVisibleBounds(Field<Button>(form, "buttonProcess"));
            Capture(form, $"main-short-screen-{theme.ToLowerInvariant()}");
        }
        finally { ThemeManager.SetMode(previous, persist: false); }
    });

    [Fact]
    public void Switching_native_theme_preserves_input_selection_and_scroll_position() => Run(() =>
    {
        ThemeMode previous = ThemeManager.Mode;
        try
        {
            using var form = new MainForm { ShowInTaskbar = false };
            form.Show();
            form.Size = form.MinimumSize;
            var input = Field<TextBox>(form, "textBoxCanLog");
            input.Text = @"C:\fixtures\trace.trc";
            input.Select(3, 6);
            var viewport = Assert.IsType<Panel>(Find(form, "exportSettings"));
            viewport.ScrollControlIntoView(Field<Label>(form, "_readinessOutput"));
            Layout(form);
            Point position = viewport.AutoScrollPosition;
            foreach (ThemeMode theme in new[] { ThemeMode.Dark, ThemeMode.Light, ThemeMode.Dark })
            {
                ThemeManager.SetMode(theme, persist: false);
                Layout(form);
                Assert.Equal(theme == ThemeMode.Dark ? SystemColorMode.Dark : SystemColorMode.Classic, Application.ColorMode);
                Assert.Equal(@"C:\fixtures\trace.trc", input.Text);
                Assert.Equal(3, input.SelectionStart);
                Assert.Equal(6, input.SelectionLength);
                Assert.Equal(position, viewport.AutoScrollPosition);
            }
        }
        finally { ThemeManager.SetMode(previous, persist: false); }
    });

    [Fact]
    public void First_switch_from_dark_start_draws_readable_button_text() => Run(() =>
    {
        ThemeMode previous = ThemeManager.Mode;
        try
        {
            ThemeManager.SetMode(ThemeMode.Dark, persist: false);
            using var form = new MainForm { ShowInTaskbar = false };
            form.Show();
            Layout(form);

            ThemeManager.SetMode(ThemeMode.Light, persist: false);
            Layout(form);

            var textColor = ThemeManager.Current.Text;
            foreach (string name in new[] { "navSession", "navDecoder", "buttonHelp", "buttonTheme", "buttonDecoderSetup" })
            {
                var button = Assert.IsType<Button>(Find(form, name));
                Assert.Equal(textColor, button.ForeColor);
                using var bitmap = new Bitmap(button.Width, button.Height);
                button.DrawToBitmap(bitmap, button.ClientRectangle);
                Rectangle caption = Rectangle.Inflate(button.ClientRectangle, -8, -6);
                int textPixels = 0;
                for (int y = caption.Top; y < caption.Bottom; y++)
                    for (int x = caption.Left; x < caption.Right; x++)
                        if (bitmap.GetPixel(x, y).GetBrightness() < 0.5f)
                            textPixels++;

                Assert.True(textPixels >= 10 && textPixels < caption.Width * caption.Height / 2,
                    $"{button.Text}: expected a dark caption on a light background, found {textPixels} dark pixels.");
            }
        }
        finally { ThemeManager.SetMode(previous, persist: false); }
    });

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void Display_settings_action_stays_reachable_in_export_inspector(string theme) => Run(() =>
    {
        ThemeMode previous = ThemeManager.Mode;
        try
        {
            ThemeManager.SetMode(Enum.Parse<ThemeMode>(theme), persist: false);
            using var form = new MainForm { ShowInTaskbar = false };
            form.Show();
            var display = Field<Button>(form, "buttonDisplaySettings");
            var save = Field<Button>(form, "buttonSaveOptions");
            Assert.Contains(Ancestors(display), ancestor => ancestor.Name == "exportInspector");
            Assert.Equal("Настройки отображения", display.AccessibleName);
            Assert.Equal(ThemeManager.Current.Text, display.ForeColor);
            var viewport = Assert.IsType<Panel>(Find(form, "exportSettings"));

            foreach (Size size in new[] { form.Size, form.MinimumSize })
            {
                form.Size = size;
                Layout(form);
                viewport.ScrollControlIntoView(display);
                Layout(form);
                AssertVisibleBounds(display);
                AssertVisibleBounds(save);
                AssertSeparate(display, save);
            }

            Invoke(form, "SetBusy", true, "Проверка настроек");
            Assert.False(display.Enabled);
            Assert.False(save.Enabled);
            Invoke(form, "SetBusy", false, "");
            Assert.True(display.Enabled);
            Assert.True(save.Enabled);
            Capture(form, $"display-settings-action-{theme.ToLowerInvariant()}");
        }
        finally { ThemeManager.SetMode(previous, persist: false); }
    });

    [Theory]
    [InlineData("Dark", OutputFormat.Csv, 0)]
    [InlineData("Light", OutputFormat.Csv, 1)]
    [InlineData("Dark", OutputFormat.CsvDstConnect, 0)]
    [InlineData("Light", OutputFormat.CsvDstConnect, 1)]
    [InlineData("Dark", OutputFormat.Csv, 2)]
    [InlineData("Light", OutputFormat.CsvDstConnect, 2)]
    public void Save_options_Dtc_controls_fit_alongside_existing_export_options(string theme, OutputFormat format, int mode) => Run(() =>
    {
        ThemeMode previous = ThemeManager.Mode;
        try
        {
            ThemeManager.SetMode(Enum.Parse<ThemeMode>(theme), persist: false);
            using var folder = new TestLogFolder();
            using var form = new SaveOptionsForm(format, BatchOutputMode.PerInputFile,
                new DstConnectOptions(), folder.Path, LogFormatKind.All, dtcInclusion: (DtcInclusionMode)mode);
            form.Show();
            Layout(form);
            var controls = new List<Control>
            {
                Field<OutputFormatPicker>(form, "_formatPicker"), Field<ComboBox>(form, "_comboBatchMode"),
                Field<CheckBox>(form, "_chkIncludeDeviceIdRow"), Field<ComboBox>(form, "_comboDtcInclusion"),
                Field<CheckBox>(form, "_chkSignalDescriptions"), Field<CheckBox>(form, "_chkWorktableDate"),
                Field<NumericUpDown>(form, "_numDtcTimeout"), Field<CheckedListBox>(form, "_formatsList"),
                Assert.IsType<Button>(form.AcceptButton), Assert.IsType<Button>(form.CancelButton)
            };
            if (format == OutputFormat.CsvDstConnect)
            {
                Assert.True(Field<Panel>(form, "_dstPanel").Visible);
                controls.Add(Field<NumericUpDown>(form, "_numBlockPeriod"));
                controls.Add(Field<NumericUpDown>(form, "_numBlockStart"));
            }
            Control dtcSection = Ancestors(Field<ComboBox>(form, "_comboDtcInclusion"))
                .OfType<Panel>().First(panel => Equals(panel.Tag, "surface"));
            controls.AddRange(Descendants(dtcSection).OfType<Label>());
            foreach (Control control in controls) AssertVisibleBounds(control);
            AssertSeparate(controls.ToArray());
            var formats = Field<CheckedListBox>(form, "_formatsList");
            Assert.True(formats.Enabled);
            Assert.Equal(2, formats.Items.Count); // All formats plus the fixture's TRC format.
            Assert.True(formats.ClientSize.Height >= 2 * formats.ItemHeight);
            Capture(form, $"save-options-{format}-{theme.ToLowerInvariant()}-{mode}");
            Assert.Equal(ThemeManager.Current.Background, form.BackColor);
            Assert.Equal(ThemeManager.Current.Surface, Field<NumericUpDown>(form, "_numDtcTimeout").BackColor);
            Assert.Equal(ThemeManager.Current.Text, Field<ComboBox>(form, "_comboDtcInclusion").ForeColor);
            Assert.Equal(mode, Field<ComboBox>(form, "_comboDtcInclusion").SelectedIndex);
            Assert.Equal(mode != (int)DtcInclusionMode.Never, Field<NumericUpDown>(form, "_numDtcTimeout").Enabled);

            // Export uses empty cells for unknown slots; its help must not promise Н/Д.
            string help = string.Join(" ", Descendants(form).OfType<Label>().Select(label => label.Text));
            Assert.Contains("DTC1–DTC6", help);
            Assert.DoesNotContain("Н/Д", help);
        }
        finally { ThemeManager.SetMode(previous, persist: false); }
    });

    [Theory]
    [InlineData("Dark", false)]
    [InlineData("Light", false)]
    [InlineData("Dark", true)]
    [InlineData("Light", true)]
    public void Diagnostics_controls_and_raw_data_fit_default_and_minimum_window(string theme, bool minimumSize) => Run(() =>
    {
        ThemeMode previous = ThemeManager.Mode;
        try
        {
            ThemeManager.SetMode(Enum.Parse<ThemeMode>(theme), persist: false);
            using var form = new DtcDiagnosticsForm("fixture.trc", analyze: (_, _, _) => EmptyResult())
                { ShowInTaskbar = false };
            form.Show();
            Until(() => Field<DtcAnalysisResult?>(form, "_result") != null);
            if (minimumSize) form.Size = form.MinimumSize;
            Field<TabControl>(form, "_detailsTabs").SelectedIndex = 1;
            Layout(form);

            Control[] inputs =
            [
                Find(form, "dtcSource"), Field<NumericUpDown>(form, "_timeout"),
                Field<Button>(form, "_analyzeButton"), Field<Button>(form, "_cancelButton"),
                Field<Label>(form, "_status"), Field<Label>(form, "_counts"),
                Field<TextBox>(form, "_search"), Field<ComboBox>(form, "_fileFilter"),
                Field<DataGridView>(form, "_summaryGrid"), Field<DataGridView>(form, "_snapshotGrid"),
                Field<TextBox>(form, "_rawData")
            ];
            foreach (Control input in inputs) AssertVisibleBounds(input);
            AssertSeparate(inputs);
            Capture(form, $"diagnostics-{theme.ToLowerInvariant()}-{(minimumSize ? "minimum" : "default")}");
            Assert.True(Field<DataGridView>(form, "_summaryGrid").Height >= 100, "Summary must show its header and several codes.");
            int snapshotHeight = Field<DataGridView>(form, "_snapshotGrid").Height;
            Assert.True(snapshotHeight >= 40, $"Snapshots table is only {snapshotHeight}px high.");
            Assert.True(Field<TextBox>(form, "_rawData").Height >= 70, "Raw data needs room for the source and CAN frames.");
            Assert.Equal(ThemeManager.Current.Background, form.BackColor);
            AssertGridTheme(Field<DataGridView>(form, "_summaryGrid"));
            AssertGridTheme(Field<DataGridView>(form, "_snapshotGrid"));
            Assert.Equal(ThemeManager.Current.SurfaceAlt, Field<TextBox>(form, "_rawData").BackColor);
            Assert.IsType<ThemedTabControl>(Field<TabControl>(form, "_detailsTabs"));
        }
        finally { ThemeManager.SetMode(previous, persist: false); }
    });

    [Fact]
    public void Open_Dtc_dialogs_follow_live_theme_changes() => Run(() =>
    {
        ThemeMode previous = ThemeManager.Mode;
        using var diagnostics = new DtcDiagnosticsForm("fixture.trc", analyze: (_, _, _) => EmptyResult())
            { ShowInTaskbar = false };
        using var options = new SaveOptionsForm(OutputFormat.Csv, BatchOutputMode.PerInputFile,
            new DstConnectOptions(), null, LogFormatKind.All);
        using var main = new MainForm { ShowInTaskbar = false };
        try
        {
            main.Show();
            diagnostics.Show();
            options.Show();
            Until(() => Field<DtcAnalysisResult?>(diagnostics, "_result") != null);
            foreach (ThemeMode theme in new[] { ThemeMode.Light, ThemeMode.Dark })
            {
                ThemeManager.SetMode(theme, persist: false);
                Layout(diagnostics);
                Layout(options);
                Layout(main);
                Assert.Equal(ThemeManager.Current.Background, diagnostics.BackColor);
                Assert.Equal(ThemeManager.Current.Background, options.BackColor);
                AssertGridTheme(Field<DataGridView>(diagnostics, "_summaryGrid"));
                Assert.Equal(ThemeManager.Current.Text, Field<ComboBox>(options, "_comboDtcInclusion").ForeColor);
                Assert.Equal(ThemeManager.Current.SurfaceAlt, Field<TextBox>(diagnostics, "_rawData").BackColor);
                Capture(main, $"main-{theme.ToString().ToLowerInvariant()}");
            }
        }
        finally { ThemeManager.SetMode(previous, persist: false); }
    });

    [Fact]
    public void Diagnostics_window_retains_unknown_slots_count_and_completeness() => Run(() =>
    {
        var code = new DtcCode(32770, 0);
        DtcSlot[] partial = [DtcSlot.Present(code), DtcSlot.Unknown, DtcSlot.Empty, DtcSlot.Empty, DtcSlot.Empty, DtcSlot.Empty];
        var result = new DtcAnalysisResult(
            [new("fixture.trc", "0", DtcSnapshot.Unknown(0, "unknown frame")),
                new("fixture.trc", "1", new DtcSnapshot(1, partial, 1, false, "partial frame")),
                new("fixture.trc", "2", new DtcSnapshot(2, Enumerable.Repeat(DtcSlot.Empty, 6).ToArray(), 0, true, "complete frame"))],
            [new("fixture.trc", code, "1", "1", "2", "Отсутствие в полном снимке")],
            [new("fixture.trc", code, "1", "1", 1, "Отсутствует в полном снимке")], []);
        using var form = new DtcDiagnosticsForm("fixture.trc", analyze: (_, _, _) => result) { ShowInTaskbar = false };
        form.Show();
        Until(() => Field<DtcAnalysisResult?>(form, "_result") != null);
        var grid = Field<DataGridView>(form, "_snapshotGrid");
        Field<TabControl>(form, "_detailsTabs").SelectedIndex = 1;
        Layout(form);
        Assert.Equal(new[] { "Файл", "Время", "Количество ошибок", "Полнота списка", "DTC1", "DTC2", "DTC3", "DTC4", "DTC5", "DTC6" },
            grid.Columns.Cast<DataGridViewColumn>().Select(column => column.HeaderText));
        Assert.Equal("Н/Д", grid.Rows[0].Cells[2].Value);
        Assert.Equal("Неполный", grid.Rows[0].Cells[3].Value);
        Assert.All(grid.Rows[0].Cells.Cast<DataGridViewCell>().Skip(4), cell => Assert.Equal("Н/Д", cell.Value));
        Assert.Equal("1", grid.Rows[1].Cells[2].Value);
        Assert.Equal("32770.0", grid.Rows[1].Cells[4].Value);
        Assert.Equal("Н/Д", grid.Rows[1].Cells[5].Value);
        Assert.Equal("", grid.Rows[1].Cells[6].Value);
        Assert.Equal("0", grid.Rows[2].Cells[2].Value);
        Assert.Equal("Полный", grid.Rows[2].Cells[3].Value);
        Assert.All(grid.Rows[2].Cells.Cast<DataGridViewCell>().Skip(4), cell => Assert.Equal("", cell.Value));
        grid.CurrentCell = grid.Rows[1].Cells[1];
        Assert.Contains("partial frame", Field<TextBox>(form, "_rawData").Text);
        grid.CurrentCell = grid.Rows[2].Cells[1];
        Assert.Contains("complete frame", Field<TextBox>(form, "_rawData").Text);
    });

    [Theory]
    [InlineData(1680, 880, 1f, DtcDisplayFormat.Compact)]
    [InlineData(1318, 700, 1f, DtcDisplayFormat.Compact)]
    [InlineData(1318, 700, 1.25f, DtcDisplayFormat.Compact)]
    [InlineData(1318, 700, 1.5f, DtcDisplayFormat.Compact)]
    [InlineData(1680, 880, 1f, DtcDisplayFormat.Detailed)]
    [InlineData(1318, 700, 1f, DtcDisplayFormat.Detailed)]
    [InlineData(1318, 700, 1.25f, DtcDisplayFormat.Detailed)]
    [InlineData(1318, 700, 1.5f, DtcDisplayFormat.Detailed)]
    public void Diagnostics_tables_keep_all_columns_and_wrapped_values_visible(int width, int height, float textScale, DtcDisplayFormat format) => Run(() =>
    {
        const string file = "Очень_длинное_имя_файла_для_проверки_всех_шести_диагностических_позиций_2025-10-16.trc";
        const string time = "2025-10-16 06:45:14.274";
        var code = new DtcCode(524287, 31);
        var slots = Enumerable.Repeat(DtcSlot.Present(code), 6).ToArray();
        var result = new DtcAnalysisResult(
            [new(file, time, new DtcSnapshot(1, slots, 6, true, "18FE2503 / 18FE2603 / 18FE2703"))],
            [new(file, code, time, time, time, "Отсутствие в полном снимке")],
            [new(file, code, time, time, 1, "Отсутствует в полном снимке")], []);
        using var form = new DtcDiagnosticsForm(file, analyze: (_, _, _) => result, displayFormat: format) { ShowInTaskbar = false };
        form.Show();
        Until(() => Field<DtcAnalysisResult?>(form, "_result") != null);
        form.Size = new Size(width, height);

        var summary = Field<DataGridView>(form, "_summaryGrid");
        var episodes = Field<DataGridView>(form, "_episodeGrid");
        var snapshots = Field<DataGridView>(form, "_snapshotGrid");
        // Exercise text metrics at 100/125/150% as well as both screen widths.
        // The process's actual monitor DPI is tested separately in the native audit.
        using var scaledFont = new Font(summary.Font.FontFamily, summary.Font.Size * textScale);
        foreach (DataGridView grid in new[] { summary, episodes, snapshots }) grid.Font = scaledFont;
        var tabs = Field<TabControl>(form, "_detailsTabs");
        tabs.SelectedIndex = 0;
        Layout(form);
        AssertAllColumnsFit(summary);
        AssertAllColumnsFit(episodes);
        AssertWrappedRowFits(summary);
        AssertWrappedRowFits(episodes);
        AssertFullFirstRowVisible(summary);
        AssertFullFirstRowVisible(episodes);

        tabs.SelectedIndex = 1;
        Layout(form);
        AssertAllColumnsFit(snapshots);
        AssertWrappedRowFits(snapshots);
        AssertFullFirstRowVisible(summary);
        AssertFullFirstRowVisible(snapshots);
        Assert.Equal(file, snapshots.Rows[0].Cells[0].Value);
        Assert.Equal(file, snapshots.Rows[0].Cells[0].ToolTipText);
        string displayName = Assert.IsType<string>(snapshots.Rows[0].Cells[0].FormattedValue);
        foreach (string line in displayName.Split(Environment.NewLine))
        {
            int textWidth = TextRenderer.MeasureText(line, snapshots.Font, Size.Empty,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
            Assert.True(textWidth <= snapshots.Columns[0].Width - snapshots.DefaultCellStyle.Padding.Horizontal,
                $"A file name line is cut off: {line}.");
        }
        Assert.Equal(code.ToDisplayString(format), snapshots.Rows[0].Cells[9].Value);
        Assert.Contains("18FE2703", Field<TextBox>(form, "_rawData").Text);
        AssertVisibleBounds(Field<TextBox>(form, "_rawData"));
        Capture(form, $"diagnostics-six-slots-{width}-{textScale.ToString(System.Globalization.CultureInfo.InvariantCulture)}-{format}");

        // At the deliberately smaller minimum, horizontal scrolling preserves
        // the minimum readable widths instead of hiding the rightmost fields.
        form.Size = form.MinimumSize;
        Layout(form);
        Assert.Equal(ScrollBars.Both, snapshots.ScrollBars);
        snapshots.FirstDisplayedScrollingColumnIndex = snapshots.ColumnCount - 1;
        Layout(form);
        Rectangle last = snapshots.GetColumnDisplayRectangle(snapshots.ColumnCount - 1, true);
        Assert.True(last.Width > 0, "DTC6 must remain reachable at the minimum window size.");
    });

    [Fact]
    public void Diagnostics_default_window_fits_its_monitor_working_area() => Run(() =>
    {
        using var form = new DtcDiagnosticsForm("fixture.trc", analyze: (_, _, _) => EmptyResult()) { ShowInTaskbar = false };
        form.Show();
        Until(() => Field<DtcAnalysisResult?>(form, "_result") != null);
        Assert.True(Screen.FromControl(form).WorkingArea.Contains(form.Bounds), $"Diagnostics window is outside the usable screen: {form.Bounds}.");
        Assert.True(form.Width > 1120 || Screen.FromControl(form).WorkingArea.Width <= 1152,
            "The default diagnostics window should use the available space on a larger monitor.");
    });

    private static void AssertAllColumnsFit(DataGridView grid)
    {
        int right = 0;
        foreach (DataGridViewColumn column in grid.Columns)
        {
            Rectangle bounds = grid.GetColumnDisplayRectangle(column.Index, false);
            Assert.True(bounds.Width > 0 && bounds.Left >= 0 && bounds.Right <= grid.ClientSize.Width,
                $"{grid.Name}/{column.HeaderText} is clipped: {bounds}, client {grid.ClientSize}.");
            foreach (string word in column.HeaderText.Split(' '))
                Assert.True(TextRenderer.MeasureText(word, grid.ColumnHeadersDefaultCellStyle.Font ?? grid.Font).Width
                    <= column.Width - grid.ColumnHeadersDefaultCellStyle.Padding.Horizontal,
                    $"{grid.Name}/{column.HeaderText} cuts off the word {word}: width {column.Width}, minimum {column.MinimumWidth}, padding {grid.ColumnHeadersDefaultCellStyle.Padding.Horizontal}, text {TextRenderer.MeasureText(word, grid.ColumnHeadersDefaultCellStyle.Font ?? grid.Font).Width}.");
            right = Math.Max(right, bounds.Right);
        }
        Assert.True(grid.ClientSize.Width - right <= SystemInformation.VerticalScrollBarWidth + 2);
        Assert.Equal(DataGridViewColumnHeadersHeightSizeMode.AutoSize, grid.ColumnHeadersHeightSizeMode);
        Assert.Equal(DataGridViewTriState.True, grid.ColumnHeadersDefaultCellStyle.WrapMode);
    }

    private static void AssertWrappedRowFits(DataGridView grid)
    {
        Assert.Equal(1, grid.RowCount);
        Assert.Equal(DataGridViewTriState.True, grid.DefaultCellStyle.WrapMode);
        int preferred = grid.Rows[0].GetPreferredHeight(0, DataGridViewAutoSizeRowMode.AllCells, true);
        Assert.True(grid.Rows[0].Height >= preferred, $"{grid.Name} row is clipped: {grid.Rows[0].Height}px, needs {preferred}px.");
    }

    private static void AssertFullFirstRowVisible(DataGridView grid)
    {
        Rectangle row = grid.GetRowDisplayRectangle(0, false);
        Assert.True(row.Bottom <= grid.ClientSize.Height, $"{grid.Name} first row is clipped by its viewport: {row}, client {grid.ClientSize}.");
    }

    private static DtcAnalysisResult EmptyResult() => new([], [], [], []);

    private sealed class TestLogFolder : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "loger-dtc-ui-" + Guid.NewGuid().ToString("N"));

        public TestLogFolder()
        {
            Directory.CreateDirectory(Path);
            File.WriteAllText(System.IO.Path.Combine(Path, "fixture.trc"), "1 0.000 Rx 18FE2503 8 00 00 00 00 00 00 00 00");
        }

        public void Dispose()
        {
            File.Delete(System.IO.Path.Combine(Path, "fixture.trc"));
            Directory.Delete(Path);
        }
    }

    private static void Capture(Form form, string name)
    {
        string? directory = Environment.GetEnvironmentVariable("LOGER_DTC_UI_ARTIFACT_DIR");
        if (string.IsNullOrWhiteSpace(directory)) return;
        Directory.CreateDirectory(directory);
        using var bitmap = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
        bitmap.Save(Path.Combine(directory, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
    }

    private static void AssertGridTheme(DataGridView grid)
    {
        Assert.Equal(ThemeManager.Current.Surface, grid.BackgroundColor);
        Assert.Equal(ThemeManager.Current.Surface, grid.DefaultCellStyle.BackColor);
        Assert.Equal(ThemeManager.Current.Text, grid.DefaultCellStyle.ForeColor);
        Assert.Equal(ThemeManager.Current.SurfaceAlt, grid.ColumnHeadersDefaultCellStyle.BackColor);
        Assert.False(grid.EnableHeadersVisualStyles);
    }

    private static IEnumerable<Control> Descendants(Control control)
        => control.Controls.Cast<Control>().SelectMany(child => new[] { child }.Concat(Descendants(child)));

    private static IEnumerable<Control> Ancestors(Control control)
    {
        for (Control? parent = control.Parent; parent != null; parent = parent.Parent) yield return parent;
    }

    private static Control Find(Control root, string name) => Descendants(root).Single(control => control.Name == name);

    private static void AssertVisibleBounds(Control control)
    {
        Assert.True(control.Visible, $"{control.Name} ({control.Text}) is hidden.");
        Assert.True(control.Width > 0 && control.Height > 0, $"{control.Name} has no usable bounds: {control.Bounds}.");
        Rectangle bounds = control.RectangleToScreen(control.ClientRectangle);
        foreach (Control parent in Ancestors(control))
        {
            Rectangle available = parent.RectangleToScreen(parent.ClientRectangle);
            available.Inflate(2, 2); // Native borders can round by one device pixel.
            Assert.True(available.Contains(bounds), $"{control.Name} ({bounds}) is clipped by {parent.GetType().Name} {parent.Name} ({available}).");
        }
    }

    private static void AssertSeparate(params Control[] controls)
    {
        for (int i = 0; i < controls.Length; i++)
            for (int j = i + 1; j < controls.Length; j++)
            {
                Rectangle first = controls[i].RectangleToScreen(controls[i].ClientRectangle);
                Rectangle second = controls[j].RectangleToScreen(controls[j].ClientRectangle);
                Assert.False(first.IntersectsWith(second), $"{controls[i].Name} overlaps {controls[j].Name}: {first} / {second}.");
            }
    }

    private static void Layout(Control form)
    {
        form.PerformLayout();
        Application.DoEvents();
        form.PerformLayout();
        Application.DoEvents();
    }

    private static T Field<T>(object instance, string name)
        => (T)instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!;

    private static object? Invoke(object instance, string name, params object?[] arguments)
        => instance.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(instance, arguments);

    private static void Until(Func<bool> condition)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("DTC UI operation did not complete.");
            Application.DoEvents();
            Thread.Sleep(10);
        }
    }

    private static void Run(Action action)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
                action();
            }
            catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(40)), "DTC UI test timed out.");
        failure?.Throw();
    }
}
