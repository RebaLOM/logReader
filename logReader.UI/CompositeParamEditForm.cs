using System.Globalization;
using System.Linq;
using logReader;

namespace logReader.UI
{
    internal sealed class CompositeParamEditForm : Form
    {
        private readonly TextBox _txtBlock = new();
        private readonly TextBox _txtParam = new();
        private readonly TextBox _txtScale = new();
        private readonly TextBox _txtOffset = new();
        private readonly CheckBox _chkSigned = new();
        private readonly TextBox _txtUnit = new();
        private readonly TextBox _txtMin = new();
        private readonly TextBox _txtMax = new();

        private readonly DataGridView _grid = new();

        public CompositeSignal Signal { get; private set; } = new();

        public CompositeParamEditForm(CompositeSignal? existing)
        {
            Text = existing == null ? "Новый составной параметр" : "Изменить составной параметр";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimumSize = new Size(640, 560);
            ClientSize = new Size(640, 560);
            Icon = Application.OpenForms.OfType<MainForm>().FirstOrDefault()?.Icon;

            BuildLayout();

            if (existing != null)
                LoadFrom(existing);
            else
            {
                _txtBlock.Text = CompositeDefaults.BlockName;
                _txtScale.Text = "1";
                _txtOffset.Text = "0";
            }
            UiScaling.Apply(this);
            ThemeManager.Attach(this);
        }

        private void BuildLayout()
        {
            var top = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 5,
                AutoSize = true,
                Padding = new Padding(12, 12, 12, 6)
            };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 124));
            for (int i = 0; i < 2; i++)
            {
                top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86));
                top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            }
            void Section(string title, int row) => top.Controls.Add(new Label
                { Text = title, AutoSize = true, Tag = "muted", Margin = new Padding(3, 8, 3, 3) }, 0, row);
            Section("СВОЙСТВА", 0);
            Section("ПЕРЕСЧЁТ", 1);
            Section("ФОРМАТ", 2);
            Section("ОГРАНИЧЕНИЯ", 3);

            top.Controls.Add(new Label { Text = "Блок", Anchor = AnchorStyles.Left, AutoSize = true, Margin = new Padding(3, 8, 3, 3) }, 1, 0);
            _txtBlock.Dock = DockStyle.Fill;
            top.Controls.Add(_txtBlock, 2, 0);

            top.Controls.Add(new Label { Text = "Параметр", Anchor = AnchorStyles.Left, AutoSize = true, Margin = new Padding(3, 8, 3, 3) }, 3, 0);
            _txtParam.Dock = DockStyle.Fill;
            top.Controls.Add(_txtParam, 4, 0);

            top.Controls.Add(new Label { Text = "Множитель", Anchor = AnchorStyles.Left, AutoSize = true, Margin = new Padding(3, 8, 3, 3) }, 1, 1);
            _txtScale.Dock = DockStyle.Fill;
            top.Controls.Add(_txtScale, 2, 1);

            top.Controls.Add(new Label { Text = "Смещение", Anchor = AnchorStyles.Left, AutoSize = true, Margin = new Padding(3, 8, 3, 3) }, 3, 1);
            _txtOffset.Dock = DockStyle.Fill;
            top.Controls.Add(_txtOffset, 4, 1);

            top.Controls.Add(new Label { Text = "Единица", Anchor = AnchorStyles.Left, AutoSize = true, Margin = new Padding(3, 8, 3, 3) }, 1, 2);
            _txtUnit.Dock = DockStyle.Fill;
            top.Controls.Add(_txtUnit, 2, 2);

            _chkSigned.Text = "Знаковый (signed)";
            _chkSigned.AutoSize = true;
            _chkSigned.Anchor = AnchorStyles.Left;
            _chkSigned.Margin = new Padding(3, 6, 3, 3);
            top.Controls.Add(_chkSigned, 4, 2);

            top.Controls.Add(new Label { Text = "Минимум", Anchor = AnchorStyles.Left, AutoSize = true, Margin = new Padding(3, 8, 3, 3) }, 1, 3);
            _txtMin.Dock = DockStyle.Fill;
            top.Controls.Add(_txtMin, 2, 3);

            top.Controls.Add(new Label { Text = "Максимум", Anchor = AnchorStyles.Left, AutoSize = true, Margin = new Padding(3, 8, 3, 3) }, 3, 3);
            _txtMax.Dock = DockStyle.Fill;
            top.Controls.Add(_txtMax, 4, 3);

            var info = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = false,
                Height = 36,
                Padding = new Padding(12, 4, 12, 0),
                ForeColor = Color.DimGray,
                Text = "Части идут от старших битов к младшим. Alt+↑/↓ меняет их порядок. "
                     + "Триггер определяет, при получении какой посылки формируется значение."
            };

            _grid.Dock = DockStyle.Fill;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToResizeRows = false;
            _grid.RowHeadersVisible = false;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.MultiSelect = false;
            _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            _grid.EditMode = DataGridViewEditMode.EditOnEnter;

            var colSource = new DataGridViewTextBoxColumn { Name = "SourceID", HeaderText = "SourceID (hex)", FillWeight = 40 };
            var colByte = new DataGridViewTextBoxColumn { Name = "Byte", HeaderText = "Байт (0–7)", FillWeight = 15 };
            var colBitStart = new DataGridViewTextBoxColumn { Name = "BitStart", HeaderText = "Бит (0–7)", FillWeight = 17 };
            var colBitLen = new DataGridViewTextBoxColumn { Name = "BitLen", HeaderText = "Длина (1–8)", FillWeight = 16 };
            var colTrigger = new DataGridViewCheckBoxColumn { Name = "Trigger", HeaderText = "Триггер", FillWeight = 12 };
            _grid.Columns.AddRange(colSource, colByte, colBitStart, colBitLen, colTrigger);

            // Один триггер на параметр — иначе момент формирования значения неоднозначен.
            _grid.CellValueChanged += (_, e) =>
            {
                if (e.RowIndex < 0) return;
                if (_grid.Columns[e.ColumnIndex].Name != "Trigger") return;
                if (_grid.Rows[e.RowIndex].Cells["Trigger"].Value is bool on && on)
                {
                    for (int r = 0; r < _grid.Rows.Count; r++)
                        if (r != e.RowIndex)
                            _grid.Rows[r].Cells["Trigger"].Value = false;
                }
            };
            _grid.CurrentCellDirtyStateChanged += (_, _) =>
            {
                if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewCheckBoxCell)
                    _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };

            var gridHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Design.Inset, 0, Design.Inset, 6) };
            gridHost.Controls.Add(_grid);

            var pieceBtns = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Padding = new Padding(12, 0, 12, 0),
                WrapContents = false
            };
            var btnAddPiece = new Button { Text = "Добавить часть", AutoSize = true };
            btnAddPiece.Click += (_, _) => _grid.Rows.Add("", "0", "0", "8", false);
            var btnDelPiece = new Button { Text = "Удалить часть", AutoSize = true };
            btnDelPiece.Click += (_, _) => { if (_grid.CurrentRow != null) _grid.Rows.Remove(_grid.CurrentRow); };
            var btnUp = new Button { Text = "Вверх", AutoSize = true };
            btnUp.Click += (_, _) => MoveRow(-1);
            var btnDown = new Button { Text = "Вниз", AutoSize = true };
            btnDown.Click += (_, _) => MoveRow(+1);
            foreach (var action in new[] { btnAddPiece, btnDelPiece, btnUp, btnDown })
                action.MinimumSize = new Size(0, Design.ToolbarHeight);
            pieceBtns.Controls.AddRange(new Control[] { btnAddPiece, btnDelPiece, btnUp, btnDown });

            var bottom = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(Design.Inset),
                Height = Design.FooterHeight,
                WrapContents = false
            };
            var btnOk = new Button { Text = "OK", Width = 100, DialogResult = DialogResult.None };
            btnOk.Click += BtnOk_Click;
            var btnCancel = new Button { Text = "Отмена", Width = 100, DialogResult = DialogResult.Cancel };
            btnOk.Text = "Применить";
            btnOk.Height = btnCancel.Height = Design.ActionHeight;
            bottom.Controls.Add(btnOk);
            bottom.Controls.Add(btnCancel);

            var sequence = new Label { Dock = DockStyle.Bottom, Height = 26, AutoEllipsis = true, Tag = "muted", Padding = new Padding(12, 0, 0, 0) };
            var allocation = new Panel { Dock = DockStyle.Bottom, Height = 10, Name = "bitAllocation",
                AccessibleName = "Распределение битов от старших к младшим" };
            allocation.Paint += (_, e) =>
            {
                var parts = _grid.Rows.Cast<DataGridViewRow>().Where(row => !row.IsNewRow)
                    .Select(row => int.TryParse(row.Cells[3].Value?.ToString(), out int bits) ? Math.Clamp(bits, 0, 64) : 0).ToArray();
                var p = ThemeManager.Current;
                int total = parts.Sum(), used = 0, x = 12;
                if (total == 0) return;
                for (int i = 0; i < parts.Length; i++)
                {
                    used += parts[i];
                    int end = 12 + (int)((allocation.Width - 24) * (double)used / total);
                    using var brush = new SolidBrush(_grid.CurrentCell?.RowIndex == i ? p.Accent : i % 2 == 0 ? p.Muted : p.Success);
                    if (end > x) e.Graphics.FillRectangle(brush, x, 0, end - x - 1, allocation.Height);
                    x = end;
                }
            };
            _grid.CurrentCellChanged += (_, _) => allocation.Invalidate();
            void UpdateSequence()
            {
                allocation.Invalidate();
                sequence.Text = "Старшие → младшие    " + string.Join("  →  ", _grid.Rows.Cast<DataGridViewRow>()
                    .Where(row => !row.IsNewRow).Select(row => $"{row.Cells[0].Value} [{row.Cells[3].Value} бит]"));
            }
            _grid.RowsAdded += (_, _) => UpdateSequence();
            _grid.RowsRemoved += (_, _) => UpdateSequence();
            _grid.CellValueChanged += (_, _) => UpdateSequence();
            _grid.KeyDown += (_, e) =>
            {
                if (!e.Alt || e.KeyCode is not (Keys.Up or Keys.Down)) return;
                e.SuppressKeyPress = true;
                MoveRow(e.KeyCode == Keys.Up ? -1 : 1);
            };
            Controls.Add(gridHost);
            Controls.Add(allocation);
            Controls.Add(sequence);
            Controls.Add(pieceBtns);
            Controls.Add(info);
            Controls.Add(top);
            Controls.Add(bottom);

            AcceptButton = btnOk;
            CancelButton = btnCancel;
        }

        private void MoveRow(int delta)
        {
            if (_grid.CurrentRow == null) return;
            int idx = _grid.CurrentRow.Index;
            int target = idx + delta;
            if (target < 0 || target >= _grid.Rows.Count) return;

            var values = new object?[_grid.Columns.Count];
            for (int c = 0; c < _grid.Columns.Count; c++)
                values[c] = _grid.Rows[idx].Cells[c].Value;

            _grid.Rows.RemoveAt(idx);
            _grid.Rows.Insert(target, 1);
            for (int c = 0; c < _grid.Columns.Count; c++)
                _grid.Rows[target].Cells[c].Value = values[c];
            _grid.Rows[target].Selected = true;
            _grid.CurrentCell = _grid.Rows[target].Cells[0];
        }

        private void LoadFrom(CompositeSignal sig)
        {
            _txtBlock.Text = sig.Block;
            _txtParam.Text = sig.Param;
            _txtScale.Text = sig.Scale.ToString(CultureInfo.InvariantCulture);
            _txtOffset.Text = sig.Offset.ToString(CultureInfo.InvariantCulture);
            _chkSigned.Checked = sig.Signed;
            _txtUnit.Text = sig.Unit ?? "";
            _txtMin.Text = sig.Min?.ToString(CultureInfo.InvariantCulture) ?? "";
            _txtMax.Text = sig.Max?.ToString(CultureInfo.InvariantCulture) ?? "";

            string trigger = string.IsNullOrWhiteSpace(sig.TriggerId) ? sig.ResolveDefaultTriggerId() : sig.TriggerId;
            int lastTriggerIdx = -1;
            for (int i = 0; i < sig.Pieces.Count; i++)
                if (string.Equals(sig.Pieces[i].SourceId, trigger, StringComparison.OrdinalIgnoreCase))
                    lastTriggerIdx = i;

            for (int i = 0; i < sig.Pieces.Count; i++)
            {
                var p = sig.Pieces[i];
                _grid.Rows.Add(
                    p.SourceId,
                    p.Byte.ToString(CultureInfo.InvariantCulture),
                    p.BitStart.ToString(CultureInfo.InvariantCulture),
                    p.BitLen.ToString(CultureInfo.InvariantCulture),
                    i == lastTriggerIdx);
            }
        }

        private void BtnOk_Click(object? sender, EventArgs e)
        {
            _grid.EndEdit();

            string param = _txtParam.Text.Trim();
            if (string.IsNullOrWhiteSpace(param))
            {
                Warn("Укажите имя параметра."); UiPaint.FocusIssue(_txtParam);
                return;
            }

            string block = _txtBlock.Text.Trim();
            if (string.IsNullOrWhiteSpace(block)) block = CompositeDefaults.BlockName;

            if (!NumberParseHelper.TryParseOrDefault(_txtScale.Text, 1.0, out double scale)) { Warn("Проверьте множитель."); UiPaint.FocusIssue(_txtScale); return; }
            if (!NumberParseHelper.TryParseOrDefault(_txtOffset.Text, 0.0, out double offset)) { Warn("Проверьте смещение."); UiPaint.FocusIssue(_txtOffset); return; }

            if (!TryParseOptional(_txtMin.Text, out double? min)) { Warn("Проверьте минимум."); UiPaint.FocusIssue(_txtMin); return; }
            if (!TryParseOptional(_txtMax.Text, out double? max)) { Warn("Проверьте максимум."); UiPaint.FocusIssue(_txtMax); return; }
            if (min.HasValue && max.HasValue && min.Value > max.Value)
            { Warn("Минимум не может быть больше максимума."); UiPaint.FocusIssue(_txtMin); return; }

            var pieces = new List<CompositePiece>();
            string? triggerId = null;

            foreach (DataGridViewRow row in _grid.Rows)
            {
                if (row.IsNewRow) continue;

                string rawSrc = (row.Cells["SourceID"].Value?.ToString() ?? "").Trim();
                if (string.IsNullOrWhiteSpace(rawSrc)) continue;
                if (!CanId.TryNormalize(rawSrc, out string src, allowTrailingX: true))
                { Warn($"Кусок '{rawSrc}': SourceID должен быть CAN ID в hex (до 1FFFFFFF)."); return; }

                if (!TryParseInt(row.Cells["Byte"].Value, out int b) || b < 0 || b > 7)
                { Warn($"Кусок '{src}': Byte должен быть 0..7."); return; }
                if (!TryParseInt(row.Cells["BitStart"].Value, out int bs) || bs < 0 || bs > 7)
                { Warn($"Кусок '{src}': BitStart должен быть 0..7."); return; }
                if (!TryParseInt(row.Cells["BitLen"].Value, out int bl) || bl < 1 || bl > 8)
                { Warn($"Кусок '{src}': BitLen должен быть 1..8."); return; }
                if (bs + bl > 8)
                { Warn($"Кусок '{src}': BitStart+BitLen не должны превышать 8."); return; }

                pieces.Add(new CompositePiece(src, b, bs, bl));

                if (row.Cells["Trigger"].Value is bool on && on)
                    triggerId = src;
            }

            if (pieces.Count == 0)
            {
                Warn("Добавьте хотя бы один кусок.");
                return;
            }

            Signal = new CompositeSignal
            {
                Block = block,
                Param = param,
                Pieces = pieces,
                Scale = scale,
                Offset = offset,
                Signed = _chkSigned.Checked,
                Unit = _txtUnit.Text.Trim(),
                Min = min,
                Max = max,
                TriggerId = triggerId ?? pieces[^1].SourceId
            };

            DialogResult = DialogResult.OK;
            Close();
        }

        private void Warn(string msg)
            => ThemedMessageBox.Show(this, msg, "Проверка", MessageBoxButtons.OK, MessageBoxIcon.Warning);

        private static bool TryParseInt(object? value, out int result)
        {
            result = 0;
            string s = value?.ToString()?.Trim() ?? "";
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
        }

        // Пустое Min/Max — без ограничения; непустой мусор — ошибка ввода, не null.
        private static bool TryParseOptional(string text, out double? value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(text)) return true;
            if (!NumberParseHelper.TryParseDouble(text, out double d)) return false;
            value = d;
            return true;
        }
    }
}
