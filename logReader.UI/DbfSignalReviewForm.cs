namespace logReader.UI;

internal sealed class DbfSignalReviewForm : Form
{
    private readonly DataGridView _grid = new()
    {
        Name = "dbfSignals", Dock = DockStyle.Fill, RowHeadersVisible = false,
        AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
        AccessibleName = "Возможные ошибки типов сигналов"
    };
    private readonly CheckBox _save = new()
    {
        Name = "saveDbfCopy", Text = "Сохранить исправленную копию DBF…",
        AutoSize = true, Enabled = false, Anchor = AnchorStyles.Left, Tag = "surface-alt"
    };
    private readonly Button _next = new() { AutoSize = true, MinimumSize = new Size(205, 36), Tag = "primary" };
    private readonly Label _source = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };

    public HashSet<int> SelectedLines => _grid.Rows.Cast<DataGridViewRow>()
        .Where(r => r.Cells[0].Value is true).Select(r => ((DbfTypeFinding)r.Tag!).DefinitionLine).ToHashSet();

    public DbfSignalReviewForm(string dbfPath, DbfSignalReview review)
    {
        Text = "Проверка сигналов DBF";
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(1020, 324 + 36 * Math.Clamp(review.Findings.Count, 1, 10));
        MinimumSize = new Size(760, 390);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        var header = DialogLayout.Header(this, $"Проверка DBF   /   {Path.GetFileName(dbfPath)}",
            $"Возможные ошибки типа сигнала ({review.Findings.Count})",
            new Label { Text = "Отметьте сигналы для пересчёта во всех выбранных логах. Исходная DBF останется без изменений." });

        _grid.RowTemplate.Height = 36;
        _grid.Columns.Add(new DataGridViewCheckBoxColumn
        {
            Name = "apply", HeaderText = "Изменить", FillWeight = 80, MinimumWidth = 78,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        void Column(string title, int width) => _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = title, FillWeight = width, MinimumWidth = width * 3 / 4,
            ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable
        });
        Column("CAN ID", 100);
        Column("Сигнал", 210);
        Column("Смена типа", 144);
        Column("Скачки", 77);
        Column("По DBF", 150);
        Column("После смены", 150);
        Column("Ед.", 55);
        foreach (var f in review.Findings)
        {
            int row = _grid.Rows.Add(false, f.Id, f.Name, f.Change, f.Jumps, f.Original, f.Alternative, f.Unit);
            _grid.Rows[row].Tag = f;
        }
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CellValueChanged += (_, _) => { UpdateSelection(); _grid.Invalidate(); };
        _grid.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.CellStyle == null || e.ColumnIndex is not (3 or 6)) return;
            bool apply = _grid.Rows[e.RowIndex].Cells[0].Value is true;
            if (!apply) return;
            e.CellStyle.ForeColor = ThemeManager.Current.Success;
            e.CellStyle.SelectionForeColor = ThemeManager.Current.Success;
            e.CellStyle.BackColor = ThemeManager.Current.AccentSoft;
        };
        _grid.SelectionChanged += (_, _) => ShowSource();
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(24, 0, 24, 0) };
        var notes = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 68, ColumnCount = 1, RowCount = 2 };
        notes.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        notes.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        notes.Controls.Add(_source, 0, 0);
        notes.Controls.Add(new Label
        {
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Tag = "muted", AutoEllipsis = true,
            Text = "Проверьте назначение сигнала. У счётчиков переход через границу диапазона может быть штатным."
        }, 0, 1);
        body.Controls.Add(_grid);
        body.Controls.Add(notes);

        var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(100, 36) };
        var actions = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = 74, ColumnCount = 3, RowCount = 1,
            Padding = new Padding(21, 12, 21, 12), Tag = "surface-alt"
        };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actions.Controls.Add(_save, 0, 0);
        actions.Controls.Add(_next, 1, 0);
        actions.Controls.Add(cancel, 2, 0);
        _next.Anchor = cancel.Anchor = AnchorStyles.Right;
        _next.Click += (_, _) =>
        {
            if (_save.Checked && !SaveCopy(dbfPath, review)) return;
            DialogResult = DialogResult.OK;
        };
        AcceptButton = _next;
        CancelButton = cancel;
        Controls.Add(body);
        Controls.Add(actions);
        Controls.Add(header);
        UpdateSelection();
        UiScaling.Apply(this);
        ThemeManager.Attach(this);
        Shown += (_, _) => { DialogLayout.FitToWorkingArea(this); ShowSource(); };
    }

    public string? SavedPath { get; private set; }

    private void ShowSource()
    {
        if (_grid.CurrentRow?.Tag is DbfTypeFinding f)
            _source.Text = $"Пример из «{Path.GetFileName(f.File)}», строка {f.Line}   ·   {f.Name}   ·   строка DBF {f.DefinitionLine + 1}";
    }

    private void UpdateSelection()
    {
        int count = SelectedLines.Count;
        _save.Enabled = count > 0;
        if (count == 0) _save.Checked = false;
        _next.Text = count == 0 ? "Оставить как в DBF" : $"Применить выбранные ({count})";
    }

    private bool SaveCopy(string source, DbfSignalReview review)
    {
        using var picker = new SaveFileDialog
        {
            Title = "Сохранить исправленную DBF под новым именем",
            InitialDirectory = Path.GetDirectoryName(source),
            FileName = Path.GetFileNameWithoutExtension(source) + "_fixed.dbf",
            Filter = "BUSMASTER (*.dbf)|*.dbf", DefaultExt = "dbf", OverwritePrompt = false, RestoreDirectory = true
        };
        if (picker.ShowDialog(this) != DialogResult.OK) return false;
        try
        {
            if (File.Exists(picker.FileName) || !Path.GetExtension(picker.FileName).Equals(".dbf", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Укажите новое имя файла с расширением .dbf. Перезапись существующих файлов отключена.");
            review.SaveCopy(picker.FileName, SelectedLines);
            SavedPath = picker.FileName;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ThemedMessageBox.Show(this, ex.Message, "Не удалось сохранить копию DBF", icon: MessageBoxIcon.Warning);
            return false;
        }
    }
}
