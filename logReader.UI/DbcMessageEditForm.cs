using System.Globalization;
using System.Linq;
using logReader;

namespace logReader.UI
{
    internal sealed class DbcMessageEditForm : Form
    {
        private readonly TextBox _txtName = new();
        private readonly TextBox _txtId = new();
        private readonly NumericUpDown _numDlc = new();
        private readonly RadioButton _rbStandard = new();
        private readonly RadioButton _rbExtended = new();
        private readonly ComboBox? _dbfDataFormat;
        private readonly DataGridView _grid = new();
        private readonly Button _btnAdd = new();
        private readonly Button _btnEdit = new();
        private readonly Button _btnDelete = new();
        private readonly Button _btnSave = new();
        private readonly TextBox _txtSearch = new();
        private readonly ComboBox _cmbType = MessageEditFormHelpers.MakeSignalTypeFilterCombo(includeBin: false);
        private readonly ComboBox _cmbOrder = MessageEditFormHelpers.MakeByteOrderFilterCombo();
        private readonly TextBox _txtLenMin = MessageEditFormHelpers.MakeFilterTextBox();
        private readonly TextBox _txtLenMax = MessageEditFormHelpers.MakeFilterTextBox();
        private readonly Label _lblFilterStatus = new();
        private readonly CanPayloadGridControl _payloadGrid = new();

        private IReadOnlyDictionary<string, Color> _signalColors =
            new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);
        private string? _highlightedSignalName;
        private bool _syncingPayloadSelection;

        public DbcMessage Message { get; private set; }
        private readonly List<DbcSignal> _signals;
        private bool _dirty;
        private bool _suppressClosePrompt;
        private bool _saved;
        private readonly string _baseTitle;

        public DbcMessageEditForm(DbcMessage? initial) : this(initial, isDbf: false) { }

        public DbcMessageEditForm(DbcMessage? initial, bool isDbf)
        {
            Message = initial != null ? initial.Clone() : new DbcMessage();
            _signals = new List<DbcSignal>(Message.Signals);

            if (isDbf)
            {
                _dbfDataFormat = new ComboBox
                {
                    Name = "dbfDataFormat", AccessibleName = "Порядок байтов посылки",
                    DropDownStyle = ComboBoxStyle.DropDownList, Width = 132
                };
                _dbfDataFormat.Items.AddRange(["Little Endian", "Big Endian"]);
            }

            string format = isDbf ? "DBF" : "DBC";
            _baseTitle = initial == null ? $"Новая посылка ({format})" : $"Редактирование посылки ({format})";
            Text = _baseTitle;
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(1000, 500);
            ClientSize = new Size(1000, 500);

            Icon = Application.OpenForms.OfType<MainForm>().FirstOrDefault()?.Icon;

            BuildLayout();
            WireDirtyTracking();
            LoadFromMessage(Message);
            FormClosing += OnFormClosing;

            AcceptButton = _btnSave;
            UiScaling.Apply(this);
            ThemeManager.Attach(this);
        }

        private void WireDirtyTracking()
        {
            _txtName.TextChanged += (_, _) => MarkDirty();
            _txtId.TextChanged += (_, _) => MarkDirty();
            _numDlc.ValueChanged += (_, _) =>
            {
                MarkDirty();
                RefreshPayloadGrid();
            };
            _rbStandard.CheckedChanged += (_, _) => { if (_rbStandard.Checked) MarkDirty(); };
            _rbExtended.CheckedChanged += (_, _) => { if (_rbExtended.Checked) MarkDirty(); };
            if (_dbfDataFormat != null)
                _dbfDataFormat.SelectedIndexChanged += (_, _) => MarkDirty();
        }

        private void MarkDirty()
        {
            if (_dirty) return;
            _dirty = true;
            UpdateTitle();
        }

        private void UpdateTitle() => Text = _dirty ? _baseTitle + " *" : _baseTitle;

        private void BuildLayout()
        {
            var top = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 6,
                Padding = new Padding(12, 12, 12, 6),
            };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));

            top.Controls.Add(MessageEditFormHelpers.MakeLabel("Имя"), 0, 0);
            _txtName.Dock = DockStyle.Fill;
            top.Controls.Add(_txtName, 1, 0);

            top.Controls.Add(MessageEditFormHelpers.MakeLabel("ID (hex)"), 2, 0);
            _txtId.Dock = DockStyle.Fill;
            top.Controls.Add(_txtId, 3, 0);

            top.Controls.Add(MessageEditFormHelpers.MakeLabel("DLC"), 4, 0);
            _numDlc.Minimum = 1;
            _numDlc.Maximum = 8;
            _numDlc.Value = 8;
            _numDlc.Dock = DockStyle.Left;
            _numDlc.Width = 60;
            top.Controls.Add(_numDlc, 5, 0);

            var fmtPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Padding = new Padding(Design.Inset, 0, Design.Inset, 6),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false
            };
            fmtPanel.Controls.Add(MessageEditFormHelpers.MakeLabel("Формат:"));
            _rbStandard.Text = "Standard (11-bit)";
            _rbStandard.AutoSize = true;
            _rbStandard.Margin = new Padding(8, 3, 8, 0);
            _rbExtended.Text = "Extended (29-bit)";
            _rbExtended.AutoSize = true;
            _rbExtended.Margin = new Padding(8, 3, 8, 0);
            fmtPanel.Controls.Add(_rbStandard);
            fmtPanel.Controls.Add(_rbExtended);
            if (_dbfDataFormat != null)
            {
                fmtPanel.Controls.Add(MessageEditFormHelpers.MakeLabel("Порядок байтов посылки"));
                fmtPanel.Controls.Add(_dbfDataFormat);
            }

            var signalButtons = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Padding = new Padding(Design.Inset, 0, Design.Inset, 6),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false
            };
            _btnAdd.Text = "Добавить сигнал";
            _btnAdd.AutoSize = true;
            _btnAdd.Click += (_, _) => AddSignal();
            _btnEdit.Text = "Изменить";
            _btnEdit.AutoSize = true;
            _btnEdit.Click += (_, _) => EditSignal();
            _btnDelete.Text = "Удалить";
            _btnDelete.AutoSize = true;
            _btnDelete.Click += (_, _) => DeleteSignal();
            MessageEditFormHelpers.ConfigureSignalActions(signalButtons, _btnAdd, _btnEdit, _btnDelete);

            var filterPanel = BuildSignalFilterPanel();

            _lblFilterStatus.Dock = DockStyle.Top;
            _lblFilterStatus.AutoSize = false;
            _lblFilterStatus.Height = 22;
            _lblFilterStatus.Padding = new Padding(12, 0, 12, 2);
            _lblFilterStatus.ForeColor = Color.DimGray;

            _grid.Dock = DockStyle.Fill;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.AllowUserToResizeRows = false;
            _grid.RowHeadersVisible = false;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.MultiSelect = false;
            _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            _grid.ReadOnly = true;
            _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) EditSignal(); };
            _grid.Columns.Add("Name", "Имя");
            _grid.Columns.Add("ByteIdx", "Байт");
            _grid.Columns.Add("StartBit", "Бит");
            _grid.Columns.Add("Length", "Длина");
            _grid.Columns.Add("Type", "Тип");
            _grid.Columns.Add("Factor", "Множитель");
            _grid.Columns.Add("Offset", "Сдвиг");
            _grid.Columns.Add("Unit", "Ед.");
            _grid.Columns.Add("Order", "Порядок");
            MessageEditFormHelpers.AddSignalColorColumn(_grid);
            MessageEditFormHelpers.MakeGridColumnsNotSortable(_grid);
            MessageEditFormHelpers.ApplySignalListColumnWeights(_grid);
            MessageEditFormHelpers.WireSignalColorColumnPainting(_grid, GetColorForGridRow);

            var gridHost = MessageEditFormHelpers.BuildSignalListWithPayloadGrid(_grid, _payloadGrid);
            WirePayloadSelectionSync();

            var bottom = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(Design.Inset),
                Height = Design.FooterHeight,
                WrapContents = false
            };
            _btnSave.Text = "Сохранить изменения";
            _btnSave.AutoSize = true;
            _btnSave.MinimumSize = new Size(168, Design.ActionHeight);
            _btnSave.Click += (_, _) => SaveChanges();
            bottom.Controls.Add(_btnSave);

            Controls.Add(gridHost);
            Controls.Add(_lblFilterStatus);
            Controls.Add(filterPanel);
            Controls.Add(signalButtons);
            Controls.Add(fmtPanel);
            Controls.Add(top);
            Controls.Add(bottom);
        }

        private Panel BuildSignalFilterPanel()
        {
            var panel = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Padding = new Padding(12, 0, 12, 4),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true
            };

            _txtSearch.Width = 160;
            _txtSearch.Margin = new Padding(3, 3, 8, 0);
            _txtSearch.PlaceholderText = "Имя сигнала…";
            _txtLenMin.PlaceholderText = "—";
            _txtLenMax.PlaceholderText = "—";

            void OnFilterChanged(object? s, EventArgs e) => RefreshGrid();
            _txtSearch.TextChanged += OnFilterChanged;
            _cmbType.SelectedIndexChanged += OnFilterChanged;
            _cmbOrder.SelectedIndexChanged += OnFilterChanged;
            _txtLenMin.TextChanged += OnFilterChanged;
            _txtLenMax.TextChanged += OnFilterChanged;

            panel.Controls.Add(MessageEditFormHelpers.MakeLabel("Поиск:"));
            panel.Controls.Add(_txtSearch);
            panel.Controls.Add(MessageEditFormHelpers.MakeLabel("Тип:"));
            panel.Controls.Add(_cmbType);
            panel.Controls.Add(MessageEditFormHelpers.MakeLabel("Длина от:"));
            panel.Controls.Add(_txtLenMin);
            panel.Controls.Add(MessageEditFormHelpers.MakeLabel("до:"));
            panel.Controls.Add(_txtLenMax);
            panel.Controls.Add(MessageEditFormHelpers.MakeLabel("Порядок:"));
            panel.Controls.Add(_cmbOrder);

            return panel;
        }

        private bool TryGetSignalLengthFilters(out int? lenMin, out int? lenMax)
        {
            lenMin = lenMax = null;
            if (!MessageEditFormHelpers.TryParseOptionalInt(_txtLenMin.Text, out lenMin)) return false;
            if (!MessageEditFormHelpers.TryParseOptionalInt(_txtLenMax.Text, out lenMax)) return false;
            return true;
        }

        private bool PassesSignalTypeFilter(DbcSignal s)
        {
            return _cmbType.SelectedIndex switch
            {
                1 => s.IsSigned,
                2 => !s.IsSigned,
                _ => true
            };
        }

        private bool PassesByteOrderFilter(bool isLittleEndian)
        {
            return _cmbOrder.SelectedIndex switch
            {
                1 => isLittleEndian,
                2 => !isLittleEndian,
                _ => true
            };
        }

        private void LoadFromMessage(DbcMessage m)
        {
            _txtName.Text = m.Name;
            _txtId.Text = CanId.Format(m.Id, m.IsExtended);
            _numDlc.Value = Math.Clamp(m.Dlc, 1, 8);
            _rbExtended.Checked = m.IsExtended;
            _rbStandard.Checked = !m.IsExtended;
            if (_dbfDataFormat != null)
                _dbfDataFormat.SelectedIndex = (int)m.DbfDataFormat;
            RefreshGrid();
            _dirty = false;
            UpdateTitle();
        }

        private void RefreshGrid()
        {
            _syncingPayloadSelection = true;
            try
            {
                _grid.Rows.Clear();
                string query = _txtSearch.Text.Trim();

                if (!TryGetSignalLengthFilters(out int? lenMin, out int? lenMax))
                {
                    _lblFilterStatus.Text = "Фильтр: неверное число в «Длина»";
                    _highlightedSignalName = null;
                    RefreshPayloadGrid();
                    return;
                }

                int shown = 0;
                for (int i = 0; i < _signals.Count; i++)
                {
                    var s = _signals[i];
                    if (!MessageEditFormHelpers.TextMatchesQuery(s.Name, query)) continue;
                    if (!PassesSignalTypeFilter(s)) continue;
                    if (!PassesByteOrderFilter(s.IsLittleEndian)) continue;
                    if (!MessageEditFormHelpers.InOptionalRange(s.Length, lenMin, lenMax)) continue;

                    int byteIdx = s.Length > 0 ? s.StartBit / 8 : 0;
                    int bitInByte = s.StartBit % 8;

                    int rowIdx = _grid.Rows.Add(
                        "",
                        s.Name,
                        byteIdx.ToString(CultureInfo.InvariantCulture),
                        bitInByte.ToString(CultureInfo.InvariantCulture),
                        s.Length.ToString(CultureInfo.InvariantCulture),
                        s.IsSigned ? "int" : "unsigned",
                        s.Factor.ToString(CultureInfo.InvariantCulture),
                        s.Offset.ToString(CultureInfo.InvariantCulture),
                        s.Unit ?? "",
                        s.IsLittleEndian ? "Intel" : "Motorola");
                    _grid.Rows[rowIdx].Tag = i;
                    shown++;
                }

                _lblFilterStatus.Text = shown == _signals.Count
                    ? $"Показано: {shown}"
                    : $"Показано: {shown} из {_signals.Count}";

                if (_highlightedSignalName != null
                    && !_signals.Any(s => s.Name.Equals(_highlightedSignalName, StringComparison.OrdinalIgnoreCase)))
                {
                    _highlightedSignalName = null;
                }

                RefreshPayloadGrid();
            }
            finally
            {
                _syncingPayloadSelection = false;
            }
        }

        private void RefreshPayloadGrid(string? highlightName = null)
        {
            if (highlightName != null)
                _highlightedSignalName = highlightName;

            _signalColors = CanPayloadGridPalette.AssignColors(_signals.Select(s => s.Name));
            _payloadGrid.Dlc = (int)_numDlc.Value;
            _payloadGrid.Overlays = CanPayloadGridFactory.FromDbcSignals(
                _signals,
                _highlightedSignalName,
                _signalColors);
            _grid.Invalidate();
        }

        private Color? GetColorForGridRow(int rowIndex)
        {
            if (rowIndex < 0 || rowIndex >= _grid.Rows.Count)
                return null;
            if (_grid.Rows[rowIndex].Cells["Name"].Value is not string name)
                return null;
            return _signalColors.TryGetValue(name, out Color c) ? c : null;
        }

        private void WirePayloadSelectionSync()
        {
            _grid.SelectionChanged += (_, _) =>
            {
                if (_syncingPayloadSelection) return;

                int idx = SelectedIndex();
                if (idx < 0 || idx >= _signals.Count)
                {
                    _highlightedSignalName = null;
                    RefreshPayloadGrid();
                    return;
                }

                _highlightedSignalName = _signals[idx].Name;
                RefreshPayloadGrid(_highlightedSignalName);
            };

            _payloadGrid.OverlaySelected += (_, e) =>
            {
                if (_syncingPayloadSelection) return;

                _syncingPayloadSelection = true;
                try
                {
                    if (string.IsNullOrEmpty(e.OverlayName))
                    {
                        _highlightedSignalName = null;
                        _grid.ClearSelection();
                    }
                    else
                    {
                        _highlightedSignalName = e.OverlayName;
                        MessageEditFormHelpers.SelectRowByName(_grid, e.OverlayName);
                    }

                    RefreshPayloadGrid(_highlightedSignalName);
                }
                finally
                {
                    _syncingPayloadSelection = false;
                }
            };
        }

        private int SelectedIndex() => MessageEditFormHelpers.SelectedSourceIndex(_grid);

        private void SelectRowBySourceIndex(int sourceIndex)
            => MessageEditFormHelpers.SelectRowBySourceIndex(_grid, sourceIndex);

        private void AddSignal()
        {
            using var dlg = new DbcSignalEditForm(
                null,
                (int)_numDlc.Value,
                _signals.Select(s => s.Name),
                _signals);
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            _signals.Add(dlg.Signal);
            MarkDirty();
            RefreshGrid();
            SelectRowBySourceIndex(_signals.Count - 1);
        }

        private void EditSignal()
        {
            int idx = SelectedIndex();
            if (idx < 0 || idx >= _signals.Count) return;

            using var dlg = new DbcSignalEditForm(
                _signals[idx],
                (int)_numDlc.Value,
                _signals.Where((_, i) => i != idx).Select(s => s.Name),
                _signals,
                _signals[idx].Name);
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            if (_signals
                .Where((s, i) => i != idx)
                .Any(s => s.Name.Equals(dlg.Signal.Name, StringComparison.OrdinalIgnoreCase)))
            {
                ThemedMessageBox.Show(this, "Сигнал с таким именем уже существует.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _signals[idx] = dlg.Signal;
            MarkDirty();
            RefreshGrid();
            SelectRowBySourceIndex(idx);
        }

        private void DeleteSignal()
        {
            int idx = SelectedIndex();
            if (idx < 0 || idx >= _signals.Count) return;

            var confirm = ThemedMessageBox.ConfirmDelete(
                this,
                $"Удалить сигнал '{_signals[idx].Name}'?",
                "Подтверждение",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;

            _signals.RemoveAt(idx);
            _highlightedSignalName = null;
            MarkDirty();
            RefreshGrid();
        }

        private void SaveChanges()
        {
            if (!TryCommitChanges())
                return;

            _dirty = false;
            _saved = true;
            UpdateTitle();
        }

        private void OnFormClosing(object? sender, FormClosingEventArgs e)
        {
            string description = string.IsNullOrWhiteSpace(_txtName.Text)
                ? _baseTitle
                : $"Посылка: {_txtName.Text.Trim()}";

            MessageEditFormHelpers.ResolveFormCloseWithDirty(
                this,
                e,
                _dirty,
                _suppressClosePrompt,
                description,
                () =>
                {
                    if (!TryCommitChanges())
                        return false;
                    _suppressClosePrompt = true;
                    _dirty = false;
                    _saved = true;
                    return true;
                });

            if (e.Cancel)
                return;

            DialogResult = _saved ? DialogResult.OK : DialogResult.Cancel;
        }

        private bool TryCommitChanges()
        {
            string name = _txtName.Text.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                ThemedMessageBox.Show(this, "Введите имя посылки.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                UiPaint.FocusIssue(_txtName);
                return false;
            }
            if (name.Any(char.IsWhiteSpace))
            {
                ThemedMessageBox.Show(this, "Имя посылки не должно содержать пробелов.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                UiPaint.FocusIssue(_txtName);
                return false;
            }
            if (!DbcLineParser.IsValidSymbolName(name))
            {
                ThemedMessageBox.Show(this,
                    "Недопустимое имя посылки. " + DbcLineParser.SymbolNameRulesHint,
                    "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                UiPaint.FocusIssue(_txtName);
                return false;
            }

            bool isExtended = _rbExtended.Checked;
            if (!MessageEditFormHelpers.TryParseHexId(_txtId.Text, isExtended, out uint id, out string idError))
            {
                ThemedMessageBox.Show(this, idError, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                UiPaint.FocusIssue(_txtId);
                return false;
            }

            if (_signals.Count == 0)
            {
                var cont = ThemedMessageBox.Show(
                    this,
                    "У посылки нет ни одного сигнала. Продолжить?",
                    "Подтверждение",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (cont != DialogResult.Yes) return false;
            }

            int dlc = (int)_numDlc.Value;
            foreach (var s in _signals)
            {
                if (!DbcLineParser.IsValidSymbolName(s.Name))
                {
                    ThemedMessageBox.Show(
                        this,
                        $"Сигнал '{s.Name}': недопустимое имя. {DbcLineParser.SymbolNameRulesHint}",
                        "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
                if (!SignalFitsInDlc(s, dlc))
                {
                    ThemedMessageBox.Show(
                        this,
                        $"Сигнал '{s.Name}' выходит за пределы DLC={dlc} байт.",
                        "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
            }

            Message = new DbcMessage
            {
                Name = name,
                Id = id,
                IsExtended = isExtended,
                Dlc = dlc,
                DbfDataFormat = _dbfDataFormat == null
                    ? Message.DbfDataFormat
                    : (DbfMessageDataFormat)_dbfDataFormat.SelectedIndex,
                Transmitter = Message.Transmitter ?? "Vector__XXX",
                Signals = new List<DbcSignal>(_signals),
                OriginId = Message.OriginId,
                ExtraLines = Message.ExtraLines,
            };

            return true;
        }

        private static bool SignalFitsInDlc(DbcSignal s, int dlc)
            => BitMath.SignalFitsInDlc(s.StartBit, s.Length, s.IsLittleEndian, dlc * 8);
    }
}
