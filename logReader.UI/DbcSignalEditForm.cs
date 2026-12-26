using System.Globalization;
using System.Linq;
using logReader;
using static logReader.BitMath;

namespace logReader.UI
{
    internal sealed class DbcSignalEditForm : Form
    {
        private readonly TextBox _txtName = new();
        private readonly ComboBox _cmbType = new();
        private readonly NumericUpDown _numByteIndex = new();
        private readonly NumericUpDown _numStartBitInByte = new();
        private readonly NumericUpDown _numLength = new();
        private readonly TextBox _txtMinHex = new();
        private readonly TextBox _txtMaxHex = new();
        private readonly TextBox _txtOffset = new();
        private readonly TextBox _txtFactor = new();
        private readonly TextBox _txtUnit = new();
        private readonly RadioButton _rbIntel = new();
        private readonly RadioButton _rbMotorola = new();
        private readonly Button _btnOk = new();
        private readonly Button _btnCancel = new();
        private readonly CanPayloadGridControl _payloadGrid = new();

        private readonly int _messageDlc;
        private readonly IReadOnlyList<string> _existingSignalNames;
        private readonly IReadOnlyList<DbcSignal> _siblingSignals;
        private readonly string? _currentSignalName;
        private bool _syncingFromGrid;

        public DbcSignal Signal { get; private set; }

        public DbcSignalEditForm(
            DbcSignal? initial,
            int messageDlc,
            IEnumerable<string>? existingSignalNames = null,
            IEnumerable<DbcSignal>? siblingSignals = null,
            string? currentSignalName = null)
        {
            _messageDlc = Math.Clamp(messageDlc, 1, 8);
            _existingSignalNames = existingSignalNames != null
                ? existingSignalNames.ToList()
                : Array.Empty<string>();
            _siblingSignals = siblingSignals?.ToList() ?? new List<DbcSignal>();
            _currentSignalName = currentSignalName ?? initial?.Name;
            Signal = initial != null ? initial.Clone() : new DbcSignal();

            Text = "Свойства сигнала";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(SignalFields.Width, 540);

            Icon = Application.OpenForms.OfType<MainForm>().FirstOrDefault()?.Icon;

            BuildLayout();
            LoadFromSignal(Signal);
            WireGridSync();

            AcceptButton = _btnOk;
            CancelButton = _btnCancel;
            UiScaling.Apply(this);
            ThemeManager.Attach(this);
        }

        private void WireGridSync()
        {
            _numLength.ValueChanged += (_, _) => { RecalcHexBounds(); SyncGridFromFields(); };
            _cmbType.SelectedIndexChanged += (_, _) => RecalcHexBounds();
            _numByteIndex.ValueChanged += (_, _) => SyncGridFromFields();
            _numStartBitInByte.ValueChanged += (_, _) => SyncGridFromFields();
            _rbIntel.CheckedChanged += (_, _) => { if (_rbIntel.Checked) OnByteOrderChanged(); };
            _rbMotorola.CheckedChanged += (_, _) => { if (_rbMotorola.Checked) OnByteOrderChanged(); };
            _payloadGrid.SelectionChanged += (_, _) => SyncFieldsFromGrid();
        }

        private void OnByteOrderChanged()
        {
            if (_syncingFromGrid) return;
            _payloadGrid.IsLittleEndian = _rbIntel.Checked;
        }

        private void SyncGridFromFields()
        {
            if (_syncingFromGrid) return;
            _payloadGrid.IsLittleEndian = _rbIntel.Checked;
            _payloadGrid.SetSelectionFromFields(
                (int)_numByteIndex.Value,
                (int)_numStartBitInByte.Value,
                (int)_numLength.Value,
                _rbIntel.Checked,
                fireEvent: false);
        }

        private void SyncFieldsFromGrid()
        {
            _syncingFromGrid = true;
            _payloadGrid.ApplySelectionToFields(out int byteIndex, out int bitInByte, out int length);
            _numByteIndex.Value = Math.Clamp(byteIndex, (int)_numByteIndex.Minimum, (int)_numByteIndex.Maximum);
            _numStartBitInByte.Value = Math.Clamp(bitInByte, 0, 7);
            _numLength.Value = Math.Clamp(length, (int)_numLength.Minimum, (int)_numLength.Maximum);
            RecalcHexBounds();
            _syncingFromGrid = false;
        }

        private void BuildLayout()
        {
            var fieldsPanel = new Panel();
            SignalFields.Build(fieldsPanel, _messageDlc, _txtName, _cmbType, _numByteIndex, _numStartBitInByte,
                _numLength, _txtMinHex, _txtMaxHex, _txtOffset, _txtFactor, _txtUnit, _rbIntel, _rbMotorola);
            _payloadGrid.Dlc = _messageDlc;
            _btnOk.Click += (_, _) => OnOk();
            SignalFields.Finish(this, _btnOk, _btnCancel, _payloadGrid, fieldsPanel);
        }

        private void RefreshPayloadOverlays()
        {
            _payloadGrid.Overlays = CanPayloadGridFactory.FromDbcSignals(_siblingSignals, _currentSignalName);
        }

        private void RecalcHexBounds()
        {
            var tmp = new DbcSignal
            {
                Length = (int)_numLength.Value,
                IsSigned = _cmbType.SelectedIndex == 0
            };
            ComputeRawRange(tmp.Length, tmp.IsSigned, out long rawMin, out long rawMax);
            _txtMinHex.Text = FormatRawBound(rawMin, tmp.Length, tmp.IsSigned);
            _txtMaxHex.Text = FormatRawBound(rawMax, tmp.Length, tmp.IsSigned);
        }

        private void LoadFromSignal(DbcSignal s)
        {
            _txtName.Text = s.Name;
            _cmbType.SelectedIndex = s.IsSigned ? 0 : 1;

            int byteIndex = s.Length > 0 ? s.StartBit / 8 : 0;
            int bitInByte = s.StartBit % 8;

            if (byteIndex > (int)_numByteIndex.Maximum) byteIndex = (int)_numByteIndex.Maximum;
            _numByteIndex.Value = Math.Max(0, byteIndex);
            _numStartBitInByte.Value = Math.Max(0, Math.Min(7, bitInByte));
            _numLength.Value = Math.Max(1, Math.Min(64, s.Length == 0 ? 8 : s.Length));

            _txtOffset.Text = s.Offset.ToString(CultureInfo.InvariantCulture);
            _txtFactor.Text = s.Factor.ToString(CultureInfo.InvariantCulture);
            _txtUnit.Text = s.Unit ?? "";

            _rbIntel.Checked = s.IsLittleEndian;
            _rbMotorola.Checked = !s.IsLittleEndian;

            long rawMin, rawMax;
            ComputeRawRange(s.Length, s.IsSigned, out rawMin, out rawMax);
            _txtMinHex.Text = FormatRawBound(rawMin, s.Length, s.IsSigned);
            _txtMaxHex.Text = FormatRawBound(rawMax, s.Length, s.IsSigned);

            RefreshPayloadOverlays();
            SyncGridFromFields();
        }

        private void OnOk()
        {
            string name = _txtName.Text.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                ThemedMessageBox.Show(this, "Введите имя сигнала.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                UiPaint.FocusIssue(_txtName);
                return;
            }

            if (name.Any(char.IsWhiteSpace))
            {
                ThemedMessageBox.Show(this, "Имя сигнала не должно содержать пробелов.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                UiPaint.FocusIssue(_txtName);
                return;
            }
            if (!DbcLineParser.IsValidSymbolName(name))
            {
                ThemedMessageBox.Show(this,
                    "Недопустимое имя сигнала. " + DbcLineParser.SymbolNameRulesHint,
                    "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                UiPaint.FocusIssue(_txtName);
                return;
            }
            if (_existingSignalNames.Any(x => x.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                ThemedMessageBox.Show(this, "Сигнал с таким именем уже существует.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                UiPaint.FocusIssue(_txtName);
                return;
            }

            int byteIndex = (int)_numByteIndex.Value;
            int bitInByte = (int)_numStartBitInByte.Value;
            int length = (int)_numLength.Value;

            int globalStartBit = byteIndex * 8 + bitInByte;
            bool littleEndian = !_rbMotorola.Checked;
            int payloadBits = _messageDlc * 8;

            if (!SignalFitsInDlc(globalStartBit, length, littleEndian, payloadBits))
            {
                ThemedMessageBox.Show(this,
                    $"Сигнал выходит за пределы DLC ({_messageDlc} байт).",
                    "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!NumberParseHelper.TryParseOrDefault(_txtFactor.Text, 1.0, out double factor))
            {
                ThemedMessageBox.Show(this, "Проверьте множитель.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                UiPaint.FocusIssue(_txtFactor);
                return;
            }
            if (double.IsNaN(factor) || double.IsInfinity(factor))
            {
                ThemedMessageBox.Show(this, "Factor: значение должно быть конечным числом.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                UiPaint.FocusIssue(_txtFactor);
                return;
            }
            if (!NumberParseHelper.TryParseOrDefault(_txtOffset.Text, 0.0, out double offset))
            {
                ThemedMessageBox.Show(this, "Проверьте сдвиг.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                UiPaint.FocusIssue(_txtOffset);
                return;
            }
            if (double.IsNaN(offset) || double.IsInfinity(offset))
            {
                ThemedMessageBox.Show(this, "Offset: значение должно быть конечным числом.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                UiPaint.FocusIssue(_txtOffset);
                return;
            }

            bool isSigned = _cmbType.SelectedIndex == 0;

            Signal = new DbcSignal
            {
                Name = name,
                StartBit = globalStartBit,
                Length = length,
                IsLittleEndian = littleEndian,
                IsSigned = isSigned,
                Factor = factor == 0 ? 1.0 : factor,
                Offset = offset,
                Unit = _txtUnit.Text.Trim(),
                Receiver = Signal.Receiver ?? "Vector__XXX",
                MultiplexIndicator = Signal.MultiplexIndicator,
                ValueType = Signal.ValueType,
                Description = Signal.Description,
                OriginName = Signal.OriginName,
                TrailingLines = Signal.TrailingLines,
            };

            ComputeRawRange(Signal.Length, Signal.IsSigned, out long rawMin, out long rawMax);
            (Signal.Min, Signal.Max) = DbcPhysicalValue.PhysicalBoundsFromRaw(
                rawMin, rawMax, Signal.Factor, Signal.Offset);

            DialogResult = DialogResult.OK;
            Close();
        }

    }
}
