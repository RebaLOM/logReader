namespace logReader.UI;

// Composition and presentation only. Processing handlers live in MainForm.cs.
public partial class MainForm
{
    private readonly List<Font> _workspaceFonts = new();
    private readonly List<Control> _deferredWorkspaceLayouts = new();
    private TableLayoutPanel _workspaceColumns = null!;
    private Panel _sessionPage = null!;
    private Panel _decoderPage = null!;
    private Label _workspaceTitle = null!;
    private Label _workspaceSubtitle = null!;
    private Label _batchItem = null!;
    private Label _readyOverview = null!;
    private bool _accentShown;
    private Motion _resultAccent = null!;
    private Label _workspaceState = null!;
    private Label _sourceName = null!;
    private Label _sourceInfo = null!;
    private Label _decoderName = null!;
    private Label _decoderInfo = null!;
    private Label _exportFormat = null!;
    private Label _exportMode = null!;
    private Label _readinessSource = null!;
    private Label _readinessDecoder = null!;
    private Label _readinessOutput = null!;
    private Button _navSession = null!;
    private Button _navDecoder = null!;
    private Button _buttonTheme = null!;
    private bool _workspaceReady;
    private ColumnStyle _railWidth = null!;
    private RowStyle _headerHeight = null!;
    private Label _operationHint = null!;
    private Label _dropHint = null!;
    private Motion _navigation = null!;
    private WorkspaceCardPanel _sourceCard = null!;
    private Label _notice = null!;
    private bool _noticeWarning;
    private Motion _noticeFade = null!;
    private System.Windows.Forms.Timer _noticeTimer = null!;
    private readonly System.Diagnostics.Stopwatch _elapsed = new();
    private string? _resultInfo;
    private bool _shortWindow;
    private int _probeVersion;
    private string? _outputIssue;
    private bool _probing;
    private bool _folder;
    private bool _sourceExists;
    private string _sourceSize = "";
    private string? _workspaceErrorSummary;
    private string _workspaceErrorInputs = "";

    private Font WorkspaceFont(float size, FontStyle style = FontStyle.Regular, string family = "Segoe UI")
    {
        var font = new Font(family, size, style);
        _workspaceFonts.Add(font);
        return font;
    }

    private void DeferWorkspaceLayout(Control control)
    {
        control.SuspendLayout();
        _deferredWorkspaceLayouts.Add(control);
    }

    private static TextBox WorkspacePath(string name, int tabIndex) => new()
    {
        Name = name, Dock = DockStyle.Fill, TabIndex = tabIndex,
        BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 4, 0, 4),
        AccessibleName = name switch
        {
            "textBoxCanLog" => "Источник логов",
            "textBoxDevices" => "Путь к описанию CAN-посылок",
            "textBoxComposites" => "Путь к составным параметрам",
            _ => "Путь результата"
        }
    };

    private static Label WorkspaceLabel(string text, string name = "", string? tag = null) => new()
    {
        Text = text, Name = name, Tag = tag, AutoSize = true,
        Margin = new Padding(0, 0, 0, 8), BackColor = Color.Transparent
    };

    private static Button WorkspaceButton(string text, string name, EventHandler action, string? tag = null)
    {
        var button = new Button
        {
            Text = text, Name = name, Tag = tag, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(100, Design.ActionHeight),
            Padding = new Padding(12, 4, 12, 4), Margin = Design.ActionMargin,
            FlatStyle = FlatStyle.Flat, AccessibleName = text.Replace("…", ""), Cursor = Cursors.Hand
        };
        button.Click += action;
        button.TextChanged += (_, _) => button.AccessibleName = button.Text.Replace("…", "");
        return button;
    }

    private Font? _cardTitleFont;
    private Font? _eyebrowFont;
    private Panel WorkspaceCard(string title, string eyebrow, Control body)
    {
        var panel = new WorkspaceCardPanel(title, eyebrow,
            _cardTitleFont ??= WorkspaceFont(Design.CardTitle, FontStyle.Bold),
            _eyebrowFont ??= WorkspaceFont(Design.CaptionSize, FontStyle.Bold), body);
        DeferWorkspaceLayout(panel);
        return panel;
    }

    private VerticalStackPanel WorkspaceStack()
    {
        var stack = new VerticalStackPanel
        {
            AutoSize = true, Dock = DockStyle.Top,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = Padding.Empty, Padding = Padding.Empty, BackColor = Color.Transparent
        };
        DeferWorkspaceLayout(stack);
        return stack;
    }

    private FlowLayoutPanel WorkspaceActions(params Control[] controls)
    {
        var actions = new FlowLayoutPanel
        {
            AutoSize = true, Dock = DockStyle.Fill, WrapContents = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0, 8, 0, 0), BackColor = Color.Transparent
        };
        DeferWorkspaceLayout(actions);
        actions.Controls.AddRange(controls);
        return actions;
    }

    private void BuildWorkspace()
    {
        var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, Tag = "background" };
        DeferWorkspaceLayout(shell);
        shell.ColumnStyles.Add(_railWidth = new ColumnStyle(SizeType.Absolute, 188));
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(shell);
        shell.Controls.Add(BuildWorkspaceNavigation(), 0, 0);
        var workspace = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
            Padding = new Padding(24, 0, 24, 20), Margin = Padding.Empty, Tag = "background"
        };
        DeferWorkspaceLayout(workspace);
        workspace.RowStyles.Add(_headerHeight = new RowStyle(SizeType.Absolute, 86));
        workspace.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        shell.Controls.Add(workspace, 1, 0);
        workspace.Controls.Add(BuildWorkspaceHeader(), 0, 0);
        workspace.Controls.Add(contentSplit, 0, 1);
        _workspaceColumns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, Tag = "background" };
        DeferWorkspaceLayout(_workspaceColumns);
        _workspaceColumns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _workspaceColumns.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 306));
        _workspaceColumns.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        contentSplit.Controls.Add(_workspaceColumns);
        var pages = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 18, 0), Tag = "background" };
        DeferWorkspaceLayout(pages);
        _sessionPage = BuildSessionPage();
        _decoderPage = BuildDecoderPage();
        pages.Controls.Add(_decoderPage);
        pages.Controls.Add(_sessionPage);
        _workspaceColumns.Controls.Add(pages, 0, 0);
        _workspaceColumns.Controls.Add(BuildExportInspector(), 1, 0);
        BuildWorkspaceJournal();
        foreach (var path in new[] { textBoxCanLog, textBoxDevices, textBoxComposites, textBoxOutput })
            path.TextChanged += (_, _) =>
            {
                // Existing path handlers may have just logged an error for the new value.
                // Clear an earlier error, but retain validation raised by this same edit.
                if (_workspaceErrorSummary != null && _workspaceErrorInputs != WorkspaceInputs())
                    ClearWorkspaceError();
                _resultInfo = null;
                buttonOpenOutput.Visible = false;
                ProbePaths();
                RefreshWorkspaceSummary();
            };
        textBoxLog.TextChanged += (_, _) =>
        {
            // The processing handler clears the journal before validating every new run.
            if (textBoxLog.TextLength == 0)
            {
                ClearWorkspaceError();
                RefreshWorkspaceSummary();
            }
        };
        labelFilterStatus.TextChanged += (_, _) => RefreshWorkspaceSummary();
        buttonOpenOutput.VisibleChanged += (_, _) => { UpdateExecution(); RefreshWorkspaceSummary(); };
        ConfigureSource();
        textBoxCanLog.AllowDrop = true;
        _sessionPage.AllowDrop = true;
        textBoxCanLog.DragEnter += SourceDragEnter;
        _sessionPage.DragEnter += SourceDragEnter;
        textBoxCanLog.DragDrop += SourceDragDrop;
        _sessionPage.DragDrop += SourceDragDrop;
        Resize += (_, _) => ResizeWorkspaceInspector();
        KeyDown += WorkspaceKeyDown;
        _workspaceReady = true;
        ThemeManager.Attach(this);
        var sourceReveal = UiPaint.Reveal(_sourceName, 180);
        var detailsReveal = UiPaint.Reveal(_sourceInfo, 180);
        _sourceName.TextChanged += (_, _) => { if (_sourceExists) { sourceReveal(); detailsReveal(); } };
        var showResult = UiPaint.Reveal(_operationHint, 200);
        _operationHint.TextChanged += (_, _) => { if (_resultInfo != null) showResult(); };
        ThemeManager.ThemeChanged += WorkspaceThemeChanged;
        Shown += (_, _) => { ResizeWorkspaceInspector(); ProbePaths(); RefreshWorkspaceSummary(); };
        SelectWorkspacePage(false);
        RefreshWorkspaceSummary();
        // Release batched containers; the root layout arranges their final widths once.
        // Without batching, every Add recalculates the full AutoSize ancestor chain.
        for (int i = _deferredWorkspaceLayouts.Count - 1; i >= 0; i--)
            _deferredWorkspaceLayouts[i].ResumeLayout(false);
        _deferredWorkspaceLayouts.Clear();
    }

    private Control BuildWorkspaceNavigation()
    {
        var rail = new TableLayoutPanel
        {
            Name = "workspaceNavigation", Tag = "rail", Dock = DockStyle.Fill,
            ColumnCount = 1, RowCount = 6, Padding = new Padding(12, 19, 12, 16), Margin = Padding.Empty
        };
        DeferWorkspaceLayout(rail);
        foreach (var height in new[] { 72, 28, 100 }) rail.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        rail.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        rail.RowStyles.Add(new RowStyle(SizeType.Absolute, 100));
        rail.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        rail.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var brand = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Size = new Size(150, 74), Margin = Padding.Empty };
        var mark = new Label
        {
            Text = "L", Size = new Size(34, Design.ActionHeight), Location = new Point(0, 0),
            Font = WorkspaceFont(16F, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter,
            Name = "brandMark", Tag = "brand"
        };
        var wordmark = WorkspaceLabel("LOGER");
        wordmark.Font = WorkspaceFont(20F, FontStyle.Bold);
        wordmark.Location = new Point(43, -1);
        brand.Controls.AddRange(new Control[] { mark, wordmark });
        rail.Controls.Add(brand, 0, 0);
        rail.Controls.Add(WorkspaceLabel("РАБОЧИЙ СЕАНС", tag: "muted"), 0, 1);
        var nav = WorkspaceStack();
        _navSession = WorkspaceButton("01   Обработка", "navSession", (_, _) => SelectWorkspacePage(false), "nav");
        _navDecoder = WorkspaceButton("02   Декодирование", "navDecoder", (_, _) => SelectWorkspacePage(true), "nav");
        foreach (var button in new[] { _navSession, _navDecoder })
        {
            button.AutoSize = false; button.Dock = DockStyle.Top; button.Width = 160; button.Height = 42;
            button.TextAlign = ContentAlignment.MiddleLeft; button.Margin = new Padding(0, 0, 0, 6);
            button.Margin = new Padding(6, 0, 0, 6);
            nav.Controls.Add(button);
        }
        _navigation = new Motion(nav, nav.Invalidate, MotionCurve.Spring);
        nav.Paint += (_, e) =>
        {
            int y = _navSession.Top + (int)((_navDecoder.Top - _navSession.Top) * _navigation.Value);
            using var brush = new SolidBrush(ThemeManager.Current.Accent);
            e.Graphics.FillRectangle(brush, 0, y + LogicalToDeviceUnits(7), LogicalToDeviceUnits(3),
                Math.Max(1, _navSession.Height - LogicalToDeviceUnits(14)));
        };
        rail.Controls.Add(nav, 0, 2);
        var tools = WorkspaceStack();
        foreach (var button in new[] { buttonTrcToAsc, buttonHelp })
        {
            button.AutoSize = false; button.Dock = DockStyle.Top; button.Width = 160; button.Height = 40;
            button.TextAlign = ContentAlignment.MiddleLeft; button.Margin = new Padding(0, 0, 0, 6);
            tools.Controls.Add(button);
        }
        rail.Controls.Add(tools, 0, 4);
        _buttonTheme = WorkspaceButton("Светлая тема", "buttonTheme", (_, _) =>
            {
                if (_displaySettings.FollowWindows && !ApplyDisplaySettings(_displaySettings with { FollowWindows = false })) return;
                ThemeManager.SetMode(ThemeManager.Mode == ThemeMode.Dark ? ThemeMode.Light : ThemeMode.Dark);
            });
        _buttonTheme.AutoSize = false; _buttonTheme.Dock = DockStyle.Top; _buttonTheme.Width = 160;
        rail.Controls.Add(_buttonTheme, 0, 5);
        return rail;
    }

    private Control BuildWorkspaceHeader()
    {
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2,
            Padding = new Padding(0, 8, 0, 4), Margin = Padding.Empty, Tag = "background"
        };
        DeferWorkspaceLayout(header);
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));
        _notice = new Label
        {
            Name = "sessionNotice", Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleCenter,
            Margin = new Padding(6, 8, 6, 8), Visible = false, Tag = "background"
        };
        _noticeFade = new Motion(_notice, () =>
        {
            var palette = ThemeManager.Current;
            _notice.BackColor = UiPaint.Blend(palette.Background, palette.AccentSoft, _noticeFade!.Value);
            _notice.ForeColor = UiPaint.Blend(palette.Background, _noticeWarning ? palette.Warning : palette.Text, _noticeFade.Value);
            if (_noticeFade.Value == 0) _notice.Visible = false;
        });
        _noticeTimer = new System.Windows.Forms.Timer(components!) { Interval = 3200 };
        _noticeTimer.Tick += (_, _) => { _noticeTimer.Stop(); _noticeFade.Move(0, 150); };
        header.Controls.Add(_notice, 1, 0);
        header.SetRowSpan(_notice, 2);
        _workspaceTitle = WorkspaceLabel("Обработка логов");
        _workspaceTitle.Margin = Padding.Empty;
        _workspaceTitle.AutoSize = false;
        _workspaceTitle.AutoEllipsis = true;
        _workspaceTitle.Dock = DockStyle.Fill;
        header.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _workspaceTitle.Font = WorkspaceFont(Design.PageTitle, FontStyle.Bold);
        _workspaceSubtitle = WorkspaceLabel("Устройства, сигналы и составные параметры.", tag: "muted");
        _workspaceSubtitle.Visible = false;
        _workspaceState = WorkspaceLabel("Новый сеанс", "workspaceState", "muted");
        _workspaceState.AutoSize = false;
        _workspaceState.AutoEllipsis = true;
        header.SetRowSpan(_workspaceState, 2);
        _workspaceState.Dock = DockStyle.Fill; _workspaceState.TextAlign = ContentAlignment.MiddleRight;
        header.Controls.Add(_workspaceTitle, 0, 0);
        header.Controls.Add(_workspaceSubtitle, 0, 1); header.Controls.Add(_workspaceState, 2, 0);
        return header;
    }

    private void NotifySession(string text, bool warning = false)
    {
        if (!_workspaceReady || !Visible || IsDisposed) return;
        if (_notice.Visible && _noticeWarning && !warning) return;
        _noticeTimer.Stop();
        _noticeWarning = warning;
        _notice.Text = text;
        _notice.Visible = true;
        _sourceFilesToolTip.SetToolTip(_notice, text);
        _noticeFade.Move(1, 180);
        _noticeTimer.Start();
    }

    private Panel BuildSessionPage()
    {
        var page = new Panel { Name = "sessionPage", Dock = DockStyle.Fill, AutoScroll = true, Tag = "background" };
        DeferWorkspaceLayout(page);
        var stack = WorkspaceStack();
        stack.Tag = "background";
        var source = WorkspaceStack();
        _sourceName = WorkspaceLabel("Добавьте CAN-лог", "sourceName");
        _sourceName.Font = WorkspaceFont(Design.ValueSize, FontStyle.Bold);
        _sourceName.AutoSize = false; _sourceName.AutoEllipsis = true; _sourceName.Dock = DockStyle.Top; _sourceName.Height = 24;
        _sourceName.Paint += (_, e) =>
        {
            if (_sourceName.Padding.Left == 0) return;
            int D(int n) => LogicalToDeviceUnits(n);
            using var pen = new Pen(ThemeManager.Current.Muted, D(1));
            int y = (_sourceName.Height - D(16)) / 2;
            e.Graphics.DrawRectangle(pen, D(2), y, D(13), D(16));
            e.Graphics.DrawLine(pen, D(5), y+D(8), D(12), y+D(8));
            e.Graphics.DrawLine(pen, D(8), y+D(5), D(8), y+D(11));
        };
        _sourceName.Margin = new Padding(0, 0, 0, 4);
        _sourceInfo = WorkspaceLabel("CSV · TRC · ASC · TXT CANfox / PCAN-View", "sourceInfo", "muted");
        _sourceInfo.Dock = DockStyle.Top; _sourceInfo.AutoSize = false; _sourceInfo.Height = 20;
        _sourceInfo.Margin = new Padding(0, 0, 0, 4);
        source.Controls.Add(_sourceName); source.Controls.Add(_sourceInfo);
        source.Controls.Add(textBoxCanLog); source.Controls.Add(WorkspaceActions(buttonCANlog, buttonViewLog, buttonDtcDiagnostics));
        var hint = _dropHint = WorkspaceLabel("Перетащите файл или папку в поле источника.", tag: "muted");
        source.IncludeChild = c => c != hint || !_shortWindow;
        hint.Margin = new Padding(0, 8, 0, 0); source.Controls.Add(hint);
        _sourceCard = (WorkspaceCardPanel)WorkspaceCard("Источник данных", "01  /  ВХОДНЫЕ ДАННЫЕ", source);
        stack.Controls.Add(_sourceCard);
        var decoder = WorkspaceStack();
        _decoderName = WorkspaceLabel("Описание посылок не выбрано", "decoderName");
        _decoderName.AutoSize = false; _decoderName.Dock = DockStyle.Top; _decoderName.Height = 24; _decoderName.AutoEllipsis = true;
        _decoderName.Margin = new Padding(0, 0, 0, 4);
        _decoderInfo = WorkspaceLabel("Подключите XLSX, DBC или DBF в разделе декодирования.", "decoderInfo", "muted");
        _decoderInfo.AutoSize = false; _decoderInfo.Dock = DockStyle.Top; _decoderInfo.Height = 32;
        _decoderInfo.Margin = new Padding(0, 0, 0, 4);
        var setup = WorkspaceButton("Настроить декодирование →", "buttonDecoderSetup", (_, _) => SelectWorkspacePage(true));
        decoder.Controls.Add(_decoderName); decoder.Controls.Add(_decoderInfo); decoder.Controls.Add(WorkspaceActions(setup));
        stack.Controls.Add(WorkspaceCard("Декодирование", "02  /  КОНФИГУРАЦИЯ", decoder));
        page.Controls.Add(stack);
        return page;
    }

    private Panel BuildDecoderPage()
    {
        var page = new Panel { Name = "decoderPage", Dock = DockStyle.Fill, AutoScroll = true, Visible = false, Tag = "background" };
        DeferWorkspaceLayout(page);
        var stack = WorkspaceStack();
        stack.Tag = "background";
        var devices = WorkspaceStack();
        devices.Controls.Add(WorkspaceLabel("XLSX · DBC · DBF  /  файлы описания посылок", tag: "muted"));
        devices.Controls.Add(textBoxDevices); devices.Controls.Add(WorkspaceActions(buttonDevices, buttonDevicesCreateOrAdd));
        _clearDescription = WorkspaceButton("Убрать описание", "clearDescription", (_, _) =>
        {
            textBoxDevices.Clear();
            textBoxDevices.Focus();
        });
        _clearDescription.Enabled = false;
        devices.Controls.Add(WorkspaceActions(buttonDevicesParams, _clearDescription));
        labelFilterStatus.Margin = new Padding(0, 12, 0, 0); devices.Controls.Add(labelFilterStatus);
        stack.Controls.Add(WorkspaceCard("Описание CAN-посылок", "01  /  УСТРОЙСТВА И СИГНАЛЫ", devices));
        var composites = WorkspaceStack();
        var explanation = WorkspaceLabel("Опциональный XLSX: объединение сигналов в составные параметры.", tag: "muted");
        explanation.AutoSize = false; explanation.Dock = DockStyle.Top; explanation.Height = 40;
        composites.Controls.Add(explanation); composites.Controls.Add(textBoxComposites);
        composites.Controls.Add(WorkspaceActions(buttonComposites, buttonCompositesCreateOrAdd));
        stack.Controls.Add(WorkspaceCard("Составные параметры", "02  /  РАСШИРЕННОЕ ДЕКОДИРОВАНИЕ", composites));
        stack.Controls.Add(WorkspaceActions(WorkspaceButton("← Вернуться к обработке", "buttonBackToSession", (_, _) => SelectWorkspacePage(false))));
        page.Controls.Add(stack);
        return page;
    }

    private Control BuildExportInspector()
    {
        var inspector = new Panel
        {
            Name = "exportInspector", Dock = DockStyle.Fill,
            Tag = "surface", Padding = new Padding(Design.GroupGap), Margin = Padding.Empty
        };
        DeferWorkspaceLayout(inspector);
        UiPaint.Surface(inspector);
        var stack = WorkspaceStack();
        var heading = WorkspaceLabel("Экспорт"); heading.Font = WorkspaceFont(16F, FontStyle.Bold);
        var kicker = WorkspaceLabel("03  /  РЕЗУЛЬТАТ", tag: "muted"); kicker.Font = WorkspaceFont(Design.CaptionSize, FontStyle.Bold);
        stack.Controls.Add(kicker); stack.Controls.Add(heading);
        _exportFormat = WorkspaceLabel("CSV", "exportFormat");
        _exportFormat.Font = WorkspaceFont(Design.ValueSize, FontStyle.Bold); _exportFormat.Margin = new Padding(0, 8, 0, 4);
        _exportMode = WorkspaceLabel("Отдельный файл для каждого лога", "exportMode", "muted");
        _exportMode.AutoSize = false; _exportMode.Dock = DockStyle.Top; _exportMode.Height = 22;
        stack.Controls.Add(_exportFormat); stack.Controls.Add(_exportMode);
        labelResult.Margin = new Padding(0, 8, 0, 4); stack.Controls.Add(labelResult);
        stack.Controls.Add(textBoxOutput); stack.Controls.Add(WorkspaceActions(buttonOutput));
        stack.Controls.Add(WorkspaceActions(buttonSaveOptions));
        stack.Controls.Add(WorkspaceActions(buttonDisplaySettings));
        var readyTitle = WorkspaceLabel("ГОТОВНОСТЬ СЕАНСА", tag: "muted");
        readyTitle.Font = WorkspaceFont(Design.CaptionSize, FontStyle.Bold); readyTitle.Margin = new Padding(0, 16, 0, 10);
        stack.Controls.Add(readyTitle);
        _readinessSource = AddReadiness(stack, "Источник логов");
        _readinessDecoder = AddReadiness(stack, "Описание посылок");
        _readinessOutput = AddReadiness(stack, "Путь результата");
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
        DeferWorkspaceLayout(layout);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 118));
        var settings = new Panel { Name = "exportSettings", Dock = DockStyle.Fill, AutoScroll = true, Margin = Padding.Empty };
        DeferWorkspaceLayout(settings);
        settings.Controls.Add(stack);
        layout.Controls.Add(settings, 0, 0);
        var execution = new Panel { Dock = DockStyle.Fill, Name = "executionActions", Margin = Padding.Empty };
        _operationHint = WorkspaceLabel("Ctrl + Enter — обработать", "operationHint", "muted");
        _operationHint.AutoSize = false;
        _operationHint.AutoEllipsis = labelProgress.AutoEllipsis = true;
        _operationHint.TextAlign = ContentAlignment.MiddleCenter;
        foreach (var button in new[] { buttonProcess, buttonCancel, buttonOpenOutput })
        {
            button.Dock = DockStyle.None;
            button.AutoSize = false;
        }
        _readyOverview = WorkspaceLabel("", "readinessOverview", "muted");
        _readyOverview.AutoSize = false;
        _readyOverview.AutoEllipsis = true;
        _readyOverview.TextAlign = ContentAlignment.MiddleCenter;
        execution.Controls.Add(_readyOverview);
        _batchItem = WorkspaceLabel("", "batchItem", "muted");
        _batchItem.AccessibleName = "Позиция в пакете и имя файла";
        _batchItem.AutoSize = false;
        _batchItem.AutoEllipsis = true;
        _batchItem.Visible = false;
        execution.Controls.Add(_batchItem);
        labelProgress.Font = new Font(Design.Mono, Design.ControlSize);
        _resultAccent = new Motion(execution, execution.Invalidate, MotionCurve.Reveal);
        execution.Paint += (_, e) =>
        {
            if (IsBusy || _resultAccent.Value == 0) return;
            var p = ThemeManager.Current;
            using var brush = new SolidBrush(_workspaceErrorSummary != null ? p.Danger : p.Success);
            e.Graphics.FillRectangle(brush, 0, LogicalToDeviceUnits(55),
                execution.Width * _resultAccent.Value, LogicalToDeviceUnits(3));
        };
        progressBarProcess.Dock = labelProgress.Dock = DockStyle.None;
        execution.Controls.AddRange([buttonProcess, buttonCancel, buttonOpenOutput, progressBarProcess, labelProgress, _operationHint]);
        execution.Resize += (_, _) => LayoutExecution(execution);
        LayoutExecution(execution);
        layout.Controls.Add(execution, 0, 1);
        inspector.Controls.Add(layout);
        return inspector;
    }

    private static Label AddReadiness(Control stack, string text)
    {
        var label = WorkspaceLabel("○  " + text, tag: "muted");
        var transition = new Motion(label, label.Invalidate);
        label.TextChanged += (_, _) =>
        {
            if (!label.Text.StartsWith("✓")) return;
            transition.Move(0, 0);
            transition.Move(1, 160);
        };
        label.Paint += (_, e) =>
        {
            if (!label.Text.StartsWith("✓") || transition.Value >= 1) return;
            using var mask = new SolidBrush(Color.FromArgb((int)(255 * (1 - transition.Value)), label.BackColor));
            e.Graphics.FillRectangle(mask, 0, 0, label.LogicalToDeviceUnits(14), label.Height);
        };
        label.Dock = DockStyle.Top; label.AutoSize = false; label.AutoEllipsis = true; label.Height = 25; label.Margin = Padding.Empty;
        stack.Controls.Add(label);
        return label;
    }

    private void BuildWorkspaceJournal()
    {
        var journal = _journal = new TableLayoutPanel
        {
            Name = "operationJournal", Dock = DockStyle.Bottom, Height = 145, ColumnCount = 1, RowCount = 2,
            Padding = new Padding(14, 10, 14, 8), Margin = Padding.Empty, Tag = "surface"
        };
        DeferWorkspaceLayout(journal);
        UiPaint.Surface(journal);
        journal.RowStyles.Add(new RowStyle(SizeType.Absolute, 26)); journal.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var title = WorkspaceLabel("ЖУРНАЛ ОПЕРАЦИЙ", tag: "muted"); title.Font = WorkspaceFont(Design.CaptionSize, FontStyle.Bold);
        JournalTools(journal, title);
        journal.Controls.Add(textBoxLog, 0, 1);
        AttachJournalGrip();
    }

    private void SelectWorkspacePage(bool decoder)
    {
        if (!_workspaceReady) return;
        _navigation.Move(decoder ? 1 : 0, ModifierKeys.HasFlag(Keys.Control) ? 0 : 200);
        _sessionPage.Visible = !decoder; _decoderPage.Visible = decoder;
        (decoder ? _decoderPage : _sessionPage).BringToFront();
        _workspaceTitle.Text = decoder ? "Декодирование" : "Обработка логов";
        _workspaceSubtitle.Visible = decoder && !_shortWindow;
        _navSession.Tag = decoder ? "nav" : "nav-active"; _navDecoder.Tag = decoder ? "nav-active" : "nav";
        ThemeManager.Apply(_navSession); ThemeManager.Apply(_navDecoder);
    }

    private void WorkspaceThemeChanged(object? sender, EventArgs e)
    {
        RefreshWorkspaceSummary();
    }

    private void RefreshWorkspaceSummary()
    {
        if (!_workspaceReady || IsDisposed) return;
        var palette = ThemeManager.Current;
        var input = textBoxCanLog.Text.Trim();
        bool hasSelection = _selectedLogFiles.Length != 0;
        bool isFolder = !hasSelection && _folder;
        bool hasSource = _sourceExists && _sourceIssue == null;
        bool hasDecoder = _cachedDevices is { Count: > 0 } && !_descriptionChanged
            && !_readingComposites && _compositeIssue == null;
        string? decodeIssue = _descriptionError ?? _compositeIssue;
        bool missing = !_probing && !hasSource && input.Length > 0;
        bool hasOutput = !_probing && _outputIssue == null && !string.IsNullOrWhiteSpace(textBoxOutput.Text);
        _sourceName.Padding = !hasSelection && input.Length == 0 ? new Padding(LogicalToDeviceUnits(22), 0, 0, 0) : Padding.Empty;
        _sourceName.Text = hasSelection ? SelectedFilesText + "  ·  двойной щелчок для выбора"
            : hasSource ? Path.GetFileName(input.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) : _probing ? "Проверка источника…" : input.Length > 0 ? _sourceIssue ?? "Источник не найден" : "Добавьте CAN-лог";
        _sourceInfo.Text = hasSelection ? _selectionFormats
            : isFolder ? "Папка · " + _selectionFormats
            : hasSource ? $"{Path.GetExtension(input).TrimStart('.').ToUpperInvariant()}  /  один файл" : "CSV · TRC · ASC · TXT CANfox / PCAN-View";
        _sourceInfo.Text += _sourceSize;
        _sourceFilesToolTip.SetToolTip(_sourceInfo, _sourceInfo.Text);
        _sourceFilesToolTip.SetToolTip(_sourceName, hasSelection ? "Дважды щёлкните по полю источника или нажмите Alt+↓" : input);
        _sourceFilesToolTip.SetToolTip(textBoxOutput, textBoxOutput.Text);
        _sourceInfo.AutoEllipsis = true;
        _sourceName.ForeColor = missing ? palette.Danger : palette.Text;
        _decoderName.Text = _cachedDevices != null ? Path.GetFileName(textBoxDevices.Text) : "Описание посылок не выбрано";
        _decoderInfo.Text = _cachedDevices != null ? labelFilterStatus.Text
            + (string.IsNullOrWhiteSpace(textBoxComposites.Text) ? "" : _readingComposites
                ? "\nЧтение составных параметров…" : $"\nСоставных параметров: {_compositeCount}")
            : "Подключите XLSX, DBC или DBF в разделе декодирования.";
        if (_descriptionChanged) _decoderInfo.Text = "Файл изменён на диске. При запуске он будет перечитан.";
        if (decodeIssue != null) _decoderInfo.Text = decodeIssue;
        _decoderInfo.ForeColor = decodeIssue != null ? palette.Danger : _descriptionChanged ? palette.Warning : palette.Muted;
        if (_loadingDescription) _decoderName.Text = "Загрузка описания…";
        _sourceFilesToolTip.SetToolTip(_decoderName, textBoxDevices.Text);
        _exportFormat.Text = _saveOptions.OutputFormat switch
        {
            OutputFormat.Xlsx => "Excel / XLSX", OutputFormat.Csv => "Табличные данные / CSV", _ => "DST Connect / CSV"
        };
        _exportMode.Text = (isFolder || hasSelection) && _saveOptions.OutputFormat == OutputFormat.CsvDstConnect
            ? "TRC: отдельный файл для каждого лога"
            : isFolder || hasSelection ? _saveOptions.BatchMode switch
        {
            BatchOutputMode.MergeToSingleFile => "Объединение логов в один файл",
            BatchOutputMode.SplitTrcByDate => "TRC: отдельные результаты по датам",
            _ => "Отдельный файл для каждого лога"
        } : "Один лог → один результат";
        SetReadiness(_readinessSource, hasSource, "Источник логов", !hasSource && _probing && input.Length > 0,
            missing ? _sourceIssue ?? "Источник не найден" : null);
        SetReadiness(_readinessDecoder, hasDecoder, _descriptionChanged ? "Описание изменено" : "Описание посылок",
            _loadingDescription || _readingComposites, decodeIssue, _descriptionChanged);
        SetReadiness(_readinessOutput, hasOutput, "Путь результата", _probing, _outputIssue);
        _readyOverview.Visible = !IsBusy && !buttonOpenOutput.Visible;
        _readyOverview.Text = string.Join("    ", new[] { (_readinessSource, "Лог"), (_readinessDecoder, "Описание"), (_readinessOutput, "Вывод") }
            .Select(pair => pair.Item1.Text[0] + " " + pair.Item2));
        _sourceFilesToolTip.SetToolTip(_readyOverview, string.Join(Environment.NewLine,
            _readinessSource.Text, _readinessDecoder.Text, _readinessOutput.Text));
        _readyOverview.ForeColor = hasSource && hasDecoder && hasOutput ? palette.Success : palette.Muted;
        bool result = !IsBusy && (buttonOpenOutput.Visible || _workspaceErrorSummary != null);
        if (_accentShown != result)
        {
            _accentShown = result;
            _resultAccent.Move(result ? 1 : 0, result ? 200 : 0);
        }
        UiPaint.SetIssue(textBoxCanLog, missing);
        UiPaint.SetIssue(textBoxDevices, _descriptionError != null);
        UiPaint.SetIssue(textBoxComposites, _compositeIssue != null);
        UiPaint.SetIssue(textBoxOutput, _outputIssue != null);
        _sourceFilesToolTip.SetToolTip(_readinessOutput, _outputIssue ?? textBoxOutput.Text);
        if (!IsBusy && !buttonOpenOutput.Visible)
        {
            _operationHint.Text = _outputIssue ?? _resultInfo ?? "Ctrl + Enter — обработать";
            _operationHint.ForeColor = _outputIssue == null ? palette.Muted : palette.Danger;
        }
        _buttonTheme.Text = ThemeManager.Mode == ThemeMode.Dark ? "☀   Светлая тема" : "◐   Тёмная тема";
        if (_workspaceErrorSummary != null)
        {
            _workspaceState.Text = "●  " + _workspaceErrorSummary;
            _workspaceState.ForeColor = palette.Danger;
        }
        else if (!IsBusy)
        {
            _workspaceState.Text = buttonOpenOutput.Visible ? "●  Результат готов" : hasSource && hasDecoder && hasOutput && !_probing ? "●  Готов к обработке" : "○  Настройка сеанса";
            _workspaceState.ForeColor = buttonOpenOutput.Visible ? palette.Success : palette.Muted;
        }
        labelFilterStatus.ForeColor = palette.Muted;
        _sourceFilesToolTip.SetToolTip(_workspaceState, _workspaceState.Text);
        var brand = Controls.Find("brandMark", true).FirstOrDefault();
        if (brand != null) { brand.BackColor = palette.Accent; brand.ForeColor = palette.AccentText; }
    }

    private static void SetReadiness(Label label, bool ready, string text, bool checking, string? error, bool warning = false)
    {
        var p = ThemeManager.Current;
        label.Text = error != null ? "×  " + error : checking ? "◌  Проверка…" : warning ? "△  " + text
            : (ready ? "✓  " : "○  ") + text;
        label.ForeColor = error != null ? p.Danger : warning ? p.Warning : ready && !checking ? p.Success : p.Muted;
        label.AccessibleName = text + (error != null ? " — " + error : checking ? " — проверка" : ready ? " — готово" : "");
    }

    private void UpdateWorkspaceStatusFromLog(JournalEntry entry)
    {
        if (!_workspaceReady) return;
        string message = entry.Text;
        if (entry.Kind == ProcessingLevel.Error)
        {
            _workspaceErrorSummary = SummarizeWorkspaceError(message);
            _workspaceErrorInputs = WorkspaceInputs();
            RefreshWorkspaceSummary();
        }
        else if (entry.Kind == ProcessingLevel.Success)
        {
            ClearWorkspaceError();
            RefreshWorkspaceSummary();
        }
    }

    private string WorkspaceInputs() => string.Join('\0',
        textBoxCanLog.Text, textBoxDevices.Text, textBoxComposites.Text, textBoxOutput.Text,
        string.Join('\0', _selectedLogFiles));

    private void ClearWorkspaceError()
    {
        _workspaceErrorSummary = null;
        _workspaceErrorInputs = "";
    }

    private static bool IsWorkspaceError(string message) =>
        message.StartsWith("Ошибка", StringComparison.OrdinalIgnoreCase)
        || message.StartsWith("Критическая ошибка", StringComparison.OrdinalIgnoreCase)
        || message.StartsWith("Обработка завершилась с ошибкой", StringComparison.OrdinalIgnoreCase)
        || HasWorkspaceBatchFailures(message);

    private static bool HasWorkspaceBatchFailures(string message)
    {
        const string marker = ", с ошибками:";
        if (!message.StartsWith("Готово:", StringComparison.OrdinalIgnoreCase)) return false;
        int start = message.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (start < 0) return false;
        var count = message.AsSpan(start + marker.Length).TrimStart();
        int length = 0;
        while (length < count.Length && char.IsAsciiDigit(count[length])) length++;
        return length > 0 && int.TryParse(count[..length], out int failed) && failed > 0;
    }

    private static string SummarizeWorkspaceError(string message)
    {
        string text = message.Trim();
        if (text.StartsWith("Обработка завершилась с ошибкой", StringComparison.OrdinalIgnoreCase))
            return "Ошибка обработки";
        if (HasWorkspaceBatchFailures(text)) return "Ошибка пакетной обработки";
        if (text.StartsWith("Ошибка:", StringComparison.OrdinalIgnoreCase))
            text = text["Ошибка:".Length..].Trim();
        else if (text.StartsWith("Критическая ошибка:", StringComparison.OrdinalIgnoreCase))
            text = text["Критическая ошибка:".Length..].Trim();
        if (text.Contains("файл посылок", StringComparison.OrdinalIgnoreCase))
            return "Нужен файл посылок";
        if (text.Length > 64)
            text = text[..61] + "…";
        return string.IsNullOrEmpty(text) ? "Ошибка" : text;
    }

    private void UpdateWorkspaceBusy(bool busy)
    {
        if (busy)
        {
            CancelPathCheck();
            _probing = false;
            _accentShown = false;
            _resultAccent.Move(0, 0);
            ClearWorkspaceError();
            _resultInfo = null;
            _noticeFade.Move(0, 0);
        }
        foreach (Control control in new Control[]
        {
            textBoxCanLog, textBoxDevices, textBoxComposites, textBoxOutput,
            buttonCANlog, buttonViewLog, buttonDtcDiagnostics, buttonDevices, buttonDevicesCreateOrAdd,
            buttonDevicesParams, buttonComposites, buttonCompositesCreateOrAdd,
            buttonOutput, buttonSaveOptions, buttonDisplaySettings, buttonProcess, buttonOpenOutput, buttonTrcToAsc
        }) control.Enabled = !busy;
        _clearDescription.Enabled = !busy && textBoxDevices.TextLength != 0;
        _workspaceState.Text = busy ? "●  Выполняется операция" : "○  Настройка сеанса";
        _workspaceState.ForeColor = busy ? ThemeManager.Current.Text : ThemeManager.Current.Muted;
        UpdateExecution(busy);
        if (!busy) { ProbePaths(); RefreshWorkspaceSummary(); }
    }

    private void LayoutExecution(Panel panel)
    {
        int D(int n) => LogicalToDeviceUnits(n);
        int w = panel.ClientSize.Width;
        buttonProcess.SetBounds(0, D(10), w, D(44));
        buttonOpenOutput.SetBounds(0, D(60), w, D(34));
        _operationHint.SetBounds(0, buttonOpenOutput.Visible ? D(95) : D(62), w, D(22));
        _readyOverview.SetBounds(0, D(88), w, D(22));
        labelProgress.SetBounds(0, D(2), w, D(34));
        _batchItem.SetBounds(0, D(36), w, D(19));
        progressBarProcess.SetBounds(0, D(58), w, D(8));
        buttonCancel.SetBounds(0, D(72), w, D(40));
    }

    private void UpdateExecution(bool? running = null)
    {
        bool busy = running ?? IsBusy;
        buttonProcess.Visible = !busy;
        _readyOverview.Visible = !busy && !buttonOpenOutput.Visible;
        _operationHint.Visible = !busy;
        if (buttonOpenOutput.Visible)
            _operationHint.Text = _resultInfo ?? "Результат готов";
        LayoutExecution((Panel)buttonProcess.Parent!);
    }

    private void ResizeWorkspaceInspector()
    {
        if (!_workspaceReady || IsDisposed) return;
        bool shortWindow = ClientSize.Height < LogicalToDeviceUnits(820);
        _railWidth.Width = LogicalToDeviceUnits(shortWindow || ClientSize.Width < LogicalToDeviceUnits(1150) ? 170 : 188);
        _headerHeight.Height = LogicalToDeviceUnits(shortWindow ? 72 : 86);
        _workspaceColumns.ColumnStyles[1].Width = LogicalToDeviceUnits(_workspaceColumns.Width < LogicalToDeviceUnits(850) ? 276 : 306);
        // Width changes already trigger the native docking layout. Only crossing
        // the height threshold needs to measure the source stack again.
        if (_shortWindow == shortWindow) return;
        _shortWindow = shortWindow;
        _dropHint.Visible = !_shortWindow;
        _sourceName.Height = LogicalToDeviceUnits(_shortWindow ? 22 : 24);
        _workspaceSubtitle.Visible = _decoderPage.Visible && !_shortWindow;
        _dropHint.Parent?.PerformLayout();
    }

    private void WorkspaceKeyDown(object? sender, KeyEventArgs e)
    {
        bool handled = true;
        if (e.KeyCode == Keys.F1) buttonHelp.PerformClick();
        else if (e.Control && e.KeyCode == Keys.D1) SelectWorkspacePage(false);
        else if (e.Control && e.KeyCode == Keys.D2) SelectWorkspacePage(true);
        else if (e.Control && e.KeyCode == Keys.L) { ShowJournal(); textBoxLog.Focus(); }
        else if (e.KeyCode == Keys.Escape && IsBusy) buttonCancel.PerformClick();
        else if (e.Control && e.KeyCode == Keys.Enter && !IsBusy) buttonProcess.PerformClick();
        else if (e.Control && e.KeyCode == Keys.O && !IsBusy) { SelectWorkspacePage(false); buttonCANlog.PerformClick(); }
        else handled = false;
        if (handled) { e.Handled = true; e.SuppressKeyPress = true; }
    }

    private void SourceDragEnter(object? sender, DragEventArgs e)
    {
        bool valid = !IsBusy && e.Data?.GetData(DataFormats.FileDrop) is string[] paths && CanDrop(paths);
        e.Effect = valid ? DragDropEffects.Copy : DragDropEffects.None;
        _sourceCard.Highlight(valid);
        if (!valid && !IsBusy && e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
            NotifySession("Нужны CSV, TRC, ASC, TXT или одна папка", true);
    }

    private void SourceDragDrop(object? sender, DragEventArgs e)
    {
        _sourceCard.Highlight(false);
        if (IsBusy || e.Data?.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } paths) return;
        if (paths.Length == 1 && Directory.Exists(paths[0]))
        {
            SetLogFolder(paths[0]);
        }
        else
        {
            string[] extensions = [".csv", ".trc", ".asc", ".txt"];
            if (paths.Any(path => !File.Exists(path) || !extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)))
            {
                Report(ProcessingLevel.Error, "Ошибка: перетащите файлы CSV, TRC, ASC, TXT CANfox или одну папку логов.");
                return;
            }
            SetLogFiles(paths);
        }
        SelectWorkspacePage(false);
    }

    private void ReleaseWorkspace()
    {
        CancelPathCheck();
        _descriptionVersion++;
        _compositeVersion++;
        _descriptionCancellation?.Cancel();
        _descriptionCancellation?.Dispose();
        _descriptionCancellation = null;
        ThemeManager.ThemeChanged -= WorkspaceThemeChanged;
        foreach (var font in _workspaceFonts) font.Dispose();
        _workspaceFonts.Clear();
    }
}
