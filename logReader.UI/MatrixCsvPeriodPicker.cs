namespace logReader.UI;

internal sealed class MatrixCsvPeriodPicker : FlowLayoutPanel
{
    private readonly ComboBox _mode;
    private readonly NumericUpDown _customPeriod;
    private readonly Label _units;

    internal int? PeriodMs => _mode.SelectedIndex switch
    {
        1 => 10,
        2 => 20,
        3 => (int)_customPeriod.Value,
        _ => null
    };

    internal MatrixCsvPeriodPicker(int? currentPeriodMs)
    {
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        WrapContents = false;
        Margin = Padding.Empty;
        Controls.Add(new Label
        {
            Text = "Шаг записи исходного CSV", AutoSize = true, Margin = new Padding(0, 7, 8, 0)
        });

        _mode = new ComboBox
        {
            Name = "matrixCsvPeriodMode", AccessibleName = "Шаг записи исходного CSV",
            DropDownStyle = ComboBoxStyle.DropDownList, Width = 152
        };
        _mode.Items.AddRange(["Авто", "10 мс", "20 мс", "Свой шаг"]);
        _customPeriod = new NumericUpDown
        {
            Name = "matrixCsvCustomPeriod", AccessibleName = "Шаг записи исходного CSV, мс",
            Minimum = 1, Maximum = MatrixCsvTiming.MaximumPeriodMs,
            Value = Math.Clamp(currentPeriodMs ?? 20, 1, MatrixCsvTiming.MaximumPeriodMs), Width = 72
        };
        _units = new Label { Text = "мс", AutoSize = true, Margin = new Padding(0, 7, 0, 0) };
        Controls.Add(_mode);
        Controls.Add(_customPeriod);
        Controls.Add(_units);
        _mode.SelectedIndexChanged += (_, _) => _customPeriod.Visible = _units.Visible = _mode.SelectedIndex == 3;
        _mode.SelectedIndex = currentPeriodMs switch
        {
            10 => 1,
            20 => 2,
            >= 1 and <= MatrixCsvTiming.MaximumPeriodMs => 3,
            _ => 0
        };
    }
}
