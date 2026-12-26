namespace logReader.UI
{
    internal sealed class SaveOptionsForm : Form
    {
        private readonly OutputFormatPicker _formatPicker;
        private readonly ComboBox _comboBatchMode;
        private readonly CheckedListBox _formatsList;
        private readonly Label _formatsHint;
        private readonly Panel _dstPanel;
        private readonly Panel _matrixPeriodPanel;
        private readonly MatrixCsvPeriodPicker _matrixPeriodPicker;
        private readonly NumericUpDown _numBlockPeriod;
        private readonly NumericUpDown _numBlockStart;
        private readonly CheckBox _chkIncludeDeviceIdRow;
        private readonly CheckBox _chkWorktableDate;
        private readonly CheckBox _chkSignalDescriptions;
        internal bool UseWorktableDate => _chkWorktableDate.Checked;
        internal bool IncludeSignalDescriptions => _chkSignalDescriptions.Checked;
        private readonly ComboBox _comboDtcInclusion;
        private readonly NumericUpDown _numDtcTimeout;
        private bool _suppressFormatsEvents;

        internal OutputFormat SelectedOutputFormat { get; private set; }
        internal BatchOutputMode SelectedBatchMode { get; private set; }
        internal LogFormatKind SelectedFolderFormats { get; private set; } = LogFormatKind.All;
        internal DstConnectOptions SelectedDstConnectOptions { get; private set; } = new();
        internal bool IncludeDeviceIdHeaderRow { get; private set; }
        internal DtcInclusionMode DtcInclusion { get; private set; }
        internal double DtcTimeoutMs { get; private set; } = 2000;
        internal int? MatrixCsvPeriodMs { get; private set; }

        internal SaveOptionsForm(
            OutputFormat currentFormat,
            BatchOutputMode currentBatchMode,
            DstConnectOptions currentDstOptions,
            string? logFolderPath,
            LogFormatKind currentFolderFormats,
            bool includeDeviceIdHeaderRow = false,
            DtcInclusionMode dtcInclusion = DtcInclusionMode.Auto,
            double dtcTimeoutMs = 2000,
            int? matrixCsvPeriodMs = null,
            bool useWorktableDate = false,
            bool includeSignalDescriptions = true)
        {
            SelectedDstConnectOptions = CloneDstOptions(currentDstOptions);
            IncludeDeviceIdHeaderRow = includeDeviceIdHeaderRow;
            DtcInclusion = Enum.IsDefined(dtcInclusion) ? dtcInclusion : DtcInclusionMode.Auto;
            DtcTimeoutMs = double.IsFinite(dtcTimeoutMs) && dtcTimeoutMs > 0 ? dtcTimeoutMs : 2000;
            MatrixCsvPeriodMs = matrixCsvPeriodMs;
            Text = "Параметры сохранения";
            FormBorderStyle = FormBorderStyle.Sizable;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = true;
            ShowInTaskbar = false;
            ClientSize = new Size(1000, 940);
            MinimumSize = new Size(780, 560);

            _formatPicker = new OutputFormatPicker();
            _formatPicker.SelectedIndexChanged += (_, _) => UpdateDstPanelVisibility();
            _chkIncludeDeviceIdRow = new CheckBox
            {
                Text = "Строка CAN ID над именами параметров", AutoSize = true,
                Dock = DockStyle.Top, Checked = includeDeviceIdHeaderRow, Padding = new Padding(0, 4, 0, 0)
            };
            _chkWorktableDate = new CheckBox
            {
                Text = "Формат даты Worktable (входные CSV)", AutoSize = true,
                Dock = DockStyle.Top, Checked = useWorktableDate, Padding = new Padding(0, 2, 0, 0)
            };
            _chkSignalDescriptions = new CheckBox
            {
                Text = "Добавлять описания сигналов в заголовки", AutoSize = true,
                Dock = DockStyle.Top, Checked = includeSignalDescriptions, Padding = new Padding(0, 2, 0, 0)
            };
            var formatContent = new Panel { Dock = DockStyle.Fill };
            formatContent.Controls.Add(_chkWorktableDate);
            formatContent.Controls.Add(_chkSignalDescriptions);
            formatContent.Controls.Add(_chkIncludeDeviceIdRow);
            formatContent.Controls.Add(_formatPicker);

            _comboBatchMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top };
            _comboBatchMode.Items.AddRange(new object[]
            {
                "Отдельный файл на каждый входной лог",
                "В единый файл (.trc / CSV)",
                "Разбить .trc на файлы по датам из содержимого"
            });
            var batchHint = new Label
            {
                Text = "Этот режим применяется к выбранным файлам или папке. Для папки можно выбрать форматы входа.",
                Dock = DockStyle.Top, Height = 62, Tag = "muted", Padding = new Padding(0, 14, 0, 0)
            };
            var batchContent = new Panel { Dock = DockStyle.Fill };
            batchContent.Controls.Add(batchHint);
            batchContent.Controls.Add(_comboBatchMode);
            var topCards = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Tag = "background" };
            topCards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            topCards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            topCards.Controls.Add(DialogLayout.Section("Формат результата", formatContent, compact: true), 0, 0);
            topCards.Controls.Add(DialogLayout.Section("Пакетная обработка", batchContent, compact: true), 1, 0);

            _numBlockPeriod = new NumericUpDown
            {
                Minimum = 1, Maximum = 3600000, Value = Math.Clamp(currentDstOptions.BlockPeriodMs, 1, 3600000),
                Width = 100, Margin = new Padding(8, 3, 18, 3)
            };
            _numBlockStart = new NumericUpDown
            {
                Minimum = 0, Maximum = 10000000, Value = Math.Max(0, currentDstOptions.BlockStartIndex),
                Width = 100, Margin = new Padding(8, 3, 18, 3)
            };
            var dstContent = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2 };
            dstContent.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
            dstContent.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
            dstContent.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            dstContent.Controls.Add(MessageEditFormHelpers.MakeLabel("Период блока, мс"), 0, 0);
            dstContent.Controls.Add(_numBlockPeriod, 1, 0);
            dstContent.Controls.Add(new Label { Text = "Цикл шины; одна строка CSV на блок", Dock = DockStyle.Fill, Tag = "muted", TextAlign = ContentAlignment.MiddleLeft }, 2, 0);
            dstContent.Controls.Add(MessageEditFormHelpers.MakeLabel("Якорная посылка"), 0, 1);
            dstContent.Controls.Add(_numBlockStart, 1, 1);
            dstContent.Controls.Add(new Label { Text = "Message Number в TRC; 0 — автоматически", Dock = DockStyle.Fill, Tag = "muted", TextAlign = ContentAlignment.MiddleLeft }, 2, 1);
            _dstPanel = DialogLayout.Section("CSV ДСТ Коннект / границы блоков", dstContent);
            _matrixPeriodPicker = new MatrixCsvPeriodPicker(matrixCsvPeriodMs) { Dock = DockStyle.Top };
            _matrixPeriodPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18, 12, 18, 8), Tag = "surface" };
            _matrixPeriodPanel.Controls.Add(new Label
            {
                Text = "Для CSV с временем, записанным до секунд.",
                Dock = DockStyle.Top, Height = 24, Tag = "muted"
            });
            _matrixPeriodPanel.Controls.Add(_matrixPeriodPicker);
            var inputOptions = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 12, 14), Tag = "background" };
            inputOptions.Controls.Add(_dstPanel);
            inputOptions.Controls.Add(_matrixPeriodPanel);

            _comboDtcInclusion = new ComboBox
            {
                Name = "dtcInclusionMode", AccessibleName = "Добавление DTC",
                DropDownStyle = ComboBoxStyle.DropDownList, Width = 260,
                Margin = new Padding(8, 3, 0, 3)
            };
            _comboDtcInclusion.Items.AddRange(["Авто", "Всегда", "Не добавлять"]);
            _comboDtcInclusion.SelectedIndex = (int)DtcInclusion;
            var dtcInclusionLine = new FlowLayoutPanel
            {
                Dock = DockStyle.Top, AutoSize = true, WrapContents = true
            };
            dtcInclusionLine.Controls.Add(new Label
            {
                Text = "Добавление DTC:", AutoSize = true,
                Margin = new Padding(0, 6, 0, 3)
            });
            dtcInclusionLine.Controls.Add(_comboDtcInclusion);
            _numDtcTimeout = new NumericUpDown
            {
                Name = "dtcTimeoutSeconds", AccessibleName = "Допустимый разрыв данных DTC, секунд",
                Minimum = 0.001M, Maximum = 3600, DecimalPlaces = 3, Increment = 0.1M,
                Value = (decimal)Math.Clamp(DtcTimeoutMs / 1000, 0.001, 3600),
                Width = 100, Enabled = DtcInclusion != DtcInclusionMode.Never, Margin = new Padding(8, 3, 0, 3)
            };
            _comboDtcInclusion.SelectedIndexChanged += (_, _) =>
                _numDtcTimeout.Enabled = _comboDtcInclusion.SelectedIndex != (int)DtcInclusionMode.Never;
            var dtcTimeoutLine = new FlowLayoutPanel
            {
                Dock = DockStyle.Top, AutoSize = true, WrapContents = true,
                Padding = new Padding(0, 10, 0, 0)
            };
            dtcTimeoutLine.Controls.Add(new Label
            {
                Text = "Допустимый разрыв данных, с:", AutoSize = true,
                Margin = new Padding(0, 6, 0, 3)
            });
            dtcTimeoutLine.Controls.Add(_numDtcTimeout);
            var dtcHint = new Label
            {
                Text = "DTC1–DTC6. Авто — только при наличии ошибок; Всегда — даже без ошибок; Не добавлять — без колонок DTC. "
                    + "В одном столбце свободные и неизвестные позиции обозначаются нулём.",
                Dock = DockStyle.Top, Height = 48, Tag = "muted", Padding = new Padding(0, 8, 0, 0)
            };
            var dtcContent = new Panel { Dock = DockStyle.Fill };
            dtcContent.Controls.Add(dtcHint);
            dtcContent.Controls.Add(dtcTimeoutLine);
            dtcContent.Controls.Add(dtcInclusionLine);
            var dtcSection = DialogLayout.Section("Диагностика DTC в результате", dtcContent);
            dtcSection.Height = 220;

            _formatsList = new ThemedCheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
            _formatsList.ItemCheck += formatsList_ItemCheck;
            _formatsHint = new Label { Dock = DockStyle.Bottom, Height = 24, Tag = "muted", TextAlign = ContentAlignment.MiddleLeft };
            var formatsContent = new Panel { Dock = DockStyle.Fill };
            formatsContent.Controls.Add(_formatsList);
            formatsContent.Controls.Add(_formatsHint);
            var body = new TableLayoutPanel
            {
                Name = "saveOptionsBody", Anchor = AnchorStyles.Top | AnchorStyles.Left,
                ColumnCount = 1, RowCount = 4, Margin = Padding.Empty,
                Padding = new Padding(24, 0, 12, 0), Tag = "background"
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 194));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 152));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 220));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 220));
            body.Controls.Add(topCards, 0, 0);
            body.Controls.Add(inputOptions, 0, 1);
            body.Controls.Add(dtcSection, 0, 2);
            body.Controls.Add(DialogLayout.Section("Форматы в папке", formatsContent, compact: true), 0, 3);

            var buttonOk = new Button { Text = "Применить параметры", DialogResult = DialogResult.OK, Tag = "primary", AutoSize = true, MinimumSize = new Size(170, Design.ActionHeight) };
            buttonOk.Click += buttonOk_Click;
            _formatsList.ItemCheck += (_, _) =>
            {
                if (IsHandleCreated) BeginInvoke(() => UpdateOkEnabledState(buttonOk));
            };
            var buttonCancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(100, Design.ActionHeight) };
            var footer = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom, Height = 68, FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(Design.SectionGap, Design.GroupGap, Design.SectionGap, Design.GroupGap), WrapContents = false, Tag = "background"
            };
            footer.Controls.Add(buttonOk);
            footer.Controls.Add(buttonCancel);
            var summary = new Label { Name = "exportPreview", AutoSize = true, Tag = "muted",
                Margin = new Padding(0, 10, 18, 0), MaximumSize = new Size(350, 0) };
            void UpdatePreview()
            {
                string kind = _formatPicker.SelectedIndex switch
                {
                    0 => "Книга Excel", 1 => "Таблица CSV", _ => "CSV для ДСТ Коннект"
                };
                bool dst = _formatPicker.SelectedIndex == 2;
                batchHint.Text = dst
                    ? "Для ДСТ Коннект каждый TRC сохраняется отдельно, в том числе при объединении или разбивке по датам."
                    : _comboBatchMode.SelectedIndex switch
                    {
                        1 => "Логи одного формата объединяются. CSV и TRC сохраняются раздельно.",
                        2 => "Для TRC используется дата внутри лога. При переходе через полночь начинается новый файл.",
                        _ => "Для каждого исходного файла создаётся отдельный результат. Для папки выберите форматы ниже."
                    };
                summary.Text = dst ? kind + "  ·  TRC по отдельности" : kind + (_comboBatchMode.SelectedIndex switch
                {
                    1 => "  ·  объединение", 2 => "  ·  TRC по датам", _ => "  ·  отдельно для каждого лога"
                });
            }
            _formatPicker.SelectedIndexChanged += (_, _) => UpdatePreview();
            _comboBatchMode.SelectedIndexChanged += (_, _) => UpdatePreview();
            footer.Controls.Add(summary);
            var scroll = new Panel { Name = "saveOptionsScroll", Dock = DockStyle.Fill, AutoScroll = true, Tag = "background" };
            scroll.Controls.Add(body);
            bool layingOutBody = false;
            scroll.Layout += (_, _) =>
            {
                if (layingOutBody) return;
                layingOutBody = true;
                try
                {
                    body.RowStyles[1].Height = _formatPicker.SelectedIndex == 2
                        ? LogicalToDeviceUnits(152) : LogicalToDeviceUnits(90);
                    int height = body.Padding.Vertical + (int)Math.Ceiling(body.RowStyles.Cast<RowStyle>().Sum(row => row.Height));
                    // Let the scroll panel move this fixed-size child. AutoSize
                    // constraints and a right anchor can cancel native scrolling
                    // when nested controls receive focus or ScrollControlIntoView.
                    int width = scroll.Width - (height > scroll.Height ? SystemInformation.VerticalScrollBarWidth : 0);
                    body.Size = new Size(Math.Max(1, width), height);
                    scroll.AutoScrollMinSize = new Size(0, height);
                }
                finally { layingOutBody = false; }
            };
            _formatPicker.SelectedIndexChanged += (_, _) => scroll.PerformLayout();
            Controls.Add(scroll);
            Controls.Add(DialogLayout.Header(this, "Экспорт / Настройки", "Параметры результата"));
            Controls.Add(footer);
            AcceptButton = buttonOk;
            CancelButton = buttonCancel;
            _formatPicker.SelectedIndex = currentFormat switch
            {
                OutputFormat.Csv => 1,
                OutputFormat.CsvDstConnect => 2,
                _ => 0
            };
            _comboBatchMode.SelectedIndex = currentBatchMode switch
            {
                BatchOutputMode.MergeToSingleFile => 1,
                BatchOutputMode.SplitTrcByDate => 2,
                _ => 0
            };

            SelectedFolderFormats = currentFolderFormats == LogFormatKind.None ? LogFormatKind.All : currentFolderFormats;
            PrepareFormatsList(logFolderPath, buttonOk);
            UpdateDstPanelVisibility();
            UpdateOkEnabledState(buttonOk);
            UiScaling.Apply(this);
            ThemeManager.Attach(this);
            foreach (Control group in new Control[] { _dstPanel, _matrixPeriodPanel })
            {
                var reveals = Captions(group).Select(label => UiPaint.Reveal(label, 160)).ToArray();
                group.VisibleChanged += (_, _) =>
                {
                    if (group.Visible && _formatPicker.ContainsFocus)
                        foreach (var reveal in reveals) reveal();
                };
            }

            static IEnumerable<Label> Captions(Control group)
            {
                foreach (Control child in group.Controls)
                {
                    if (child is Label label) yield return label;
                    else foreach (var nested in Captions(child)) yield return nested;
                }
            }
        }

        private void UpdateDstPanelVisibility()
        {
            bool dstFormat = _formatPicker.SelectedIndex == 2;
            _dstPanel.Visible = dstFormat;
            _chkWorktableDate.Enabled = !dstFormat;
            _matrixPeriodPanel.Visible = !dstFormat;
        }

        private static DstConnectOptions CloneDstOptions(DstConnectOptions src)
            => new()
            {
                BlockPeriodMs = src.BlockPeriodMs,
                BlockStartIndex = src.BlockStartIndex,
                JitterToleranceMs = src.JitterToleranceMs
            };

        private sealed record FormatItem(LogFormatKind Kind, string Label, bool IsAll = false)
        {
            public override string ToString() => Label;
        }

        private void PrepareFormatsList(string? folder, Button ok)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            {
                _formatsList.Enabled = false;
                _formatsHint.Text = "Доступно при выборе папки с логами.";
                return;
            }

            _formatsHint.Text = "Поиск логов в папке…";
            Shown += async (_, _) =>
            {
                using var cancellation = new CancellationTokenSource();
                EventHandler cancelScan = (_, _) => cancellation.Cancel();
                Disposed += cancelScan;
                try
                {
                    var inventory = await Task.Run(() => LogFolderScanner.Scan(folder, cancellation.Token), cancellation.Token);
                    if (!IsDisposed) PopulateFormatsList(inventory);
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (!IsDisposed)
                    {
                        _formatsList.Enabled = false;
                        _formatsHint.Text = "Не удалось прочитать папку: " + ex.Message;
                    }
                }
                finally
                {
                    Disposed -= cancelScan;
                    if (!IsDisposed) UpdateOkEnabledState(ok);
                }
            };
        }

        private void PopulateFormatsList(LogFolderInventory inv)
        {
            _suppressFormatsEvents = true;
            _formatsList.Items.Clear();
            int total = inv.Counts.Values.Sum();

            _formatsList.Enabled = true;
            _formatsHint.Text = $"Найдено файлов: {total}.";

            var items = new List<FormatItem>();
            items.Add(new FormatItem(LogFormatKind.All, $"Все форматы ({total})", IsAll: true));
            AddIfPresent(inv, items, LogFormatKind.Trc, ".trc");
            AddIfPresent(inv, items, LogFormatKind.Asc, ".asc");
            AddIfPresent(inv, items, LogFormatKind.MatrixCsv, LogFormatUiNames.Csv);
            AddIfPresent(inv, items, LogFormatKind.StepCsv, LogFormatUiNames.LegacyCsv);
            AddIfPresent(inv, items, LogFormatKind.CanfoxTxt, "CANfox .txt");

            foreach (var item in items)
                _formatsList.Items.Add(item, false);

            ApplyInitialChecks(inv, SelectedFolderFormats);

            _suppressFormatsEvents = false;
        }

        private static void AddIfPresent(LogFolderInventory inv, List<FormatItem> items, LogFormatKind kind, string label)
        {
            if (!inv.Counts.TryGetValue(kind, out int n) || n <= 0) return;
            items.Add(new FormatItem(kind, $"{label} ({n})"));
        }

        private void ApplyInitialChecks(LogFolderInventory inv, LogFormatKind selection)
        {
            bool anyChecked = false;
            for (int i = 0; i < _formatsList.Items.Count; i++)
            {
                var item = (FormatItem)_formatsList.Items[i]!;
                if (item.IsAll) continue;

                bool present = inv.Counts.ContainsKey(item.Kind);
                bool should = present && (selection & item.Kind) != 0;
                if (should)
                {
                    _formatsList.SetItemChecked(i, true);
                    anyChecked = true;
                }
            }

            if (!anyChecked || selection == LogFormatKind.All)
            {
                for (int i = 0; i < _formatsList.Items.Count; i++)
                {
                    var item = (FormatItem)_formatsList.Items[i]!;
                    if (item.IsAll) continue;
                    _formatsList.SetItemChecked(i, true);
                }
            }

            SyncAllCheckBoxState();
        }

        private void SyncAllCheckBoxState()
        {
            int allIndex = FindAllIndex();
            if (allIndex < 0) return;

            bool allChecked = true;
            for (int i = 0; i < _formatsList.Items.Count; i++)
            {
                if (i == allIndex) continue;
                if (!_formatsList.GetItemChecked(i))
                {
                    allChecked = false;
                    break;
                }
            }
            _formatsList.SetItemChecked(allIndex, allChecked);
        }

        private int FindAllIndex()
        {
            for (int i = 0; i < _formatsList.Items.Count; i++)
            {
                if (_formatsList.Items[i] is FormatItem { IsAll: true }) return i;
            }
            return -1;
        }

        private LogFormatKind GetFormatsSelectionFromList()
        {
            LogFormatKind kind = LogFormatKind.None;
            for (int i = 0; i < _formatsList.Items.Count; i++)
            {
                if (!_formatsList.GetItemChecked(i)) continue;
                var item = (FormatItem)_formatsList.Items[i]!;
                if (item.IsAll) continue;
                kind |= item.Kind;
            }
            return kind == LogFormatKind.None ? LogFormatKind.None : kind;
        }

        private void formatsList_ItemCheck(object? sender, ItemCheckEventArgs e)
        {
            if (_suppressFormatsEvents) return;

            var clicked = (FormatItem)_formatsList.Items[e.Index]!;
            if (clicked.IsAll)
            {
                _suppressFormatsEvents = true;
                bool newState = e.NewValue == CheckState.Checked;
                for (int i = 0; i < _formatsList.Items.Count; i++)
                {
                    if (_formatsList.Items[i] is not FormatItem item) continue;
                    if (item.IsAll) continue;
                    _formatsList.SetItemChecked(i, newState);
                }
                _suppressFormatsEvents = false;
                return;
            }

            BeginInvoke(() =>
            {
                if (_suppressFormatsEvents) return;
                _suppressFormatsEvents = true;
                SyncAllCheckBoxState();
                _suppressFormatsEvents = false;
            });
        }

        private void UpdateOkEnabledState(Button okButton)
        {
            if (!_formatsList.Enabled)
            {
                okButton.Enabled = true;
                return;
            }

            bool any = false;
            for (int i = 0; i < _formatsList.Items.Count; i++)
            {
                if (_formatsList.Items[i] is FormatItem { IsAll: true }) continue;
                if (_formatsList.GetItemChecked(i))
                {
                    any = true;
                    break;
                }
            }
            okButton.Enabled = any;
        }

        private void buttonOk_Click(object? sender, EventArgs e)
        {
            SelectedOutputFormat = _formatPicker.SelectedIndex switch
            {
                1 => OutputFormat.Csv,
                2 => OutputFormat.CsvDstConnect,
                _ => OutputFormat.Xlsx
            };
            SelectedBatchMode = _comboBatchMode.SelectedIndex switch
            {
                1 => BatchOutputMode.MergeToSingleFile,
                2 => BatchOutputMode.SplitTrcByDate,
                _ => BatchOutputMode.PerInputFile
            };

            SelectedDstConnectOptions = new DstConnectOptions
            {
                BlockPeriodMs = (int)_numBlockPeriod.Value,
                BlockStartIndex = (int)_numBlockStart.Value
            };

            IncludeDeviceIdHeaderRow = _chkIncludeDeviceIdRow.Checked;
            DtcInclusion = (DtcInclusionMode)_comboDtcInclusion.SelectedIndex;
            DtcTimeoutMs = (double)_numDtcTimeout.Value * 1000;
            MatrixCsvPeriodMs = _matrixPeriodPicker.PeriodMs;
            if (_formatsList.Enabled) SelectedFolderFormats = GetFormatsSelectionFromList();
        }
    }
}
