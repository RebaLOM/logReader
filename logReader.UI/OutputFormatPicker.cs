namespace logReader.UI;

// Standard radio buttons keep arrow-key navigation, a single Tab stop and
// UI Automation selection state even when Windows draws the controls.
internal sealed class OutputFormatPicker : TableLayoutPanel
{
    private readonly RadioButton[] _choices;
    internal event EventHandler? SelectedIndexChanged;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int SelectedIndex
    {
        get => Array.FindIndex(_choices, choice => choice.Checked);
        set => _choices[value].Checked = true;
    }

    internal OutputFormatPicker()
    {
        Name = "outputFormatPicker";
        AccessibleName = "Формат результата";
        Dock = DockStyle.Top;
        Height = Design.ActionHeight;
        ColumnCount = 3;
        RowCount = 1;
        RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        string[] names = ["XLSX", "CSV", "ДСТ Коннект"];
        _choices = new RadioButton[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, i == 2 ? 46 : 27));
            var choice = _choices[i] = new RadioButton
            {
                Text = names[i], Appearance = Appearance.Button, TextAlign = ContentAlignment.MiddleCenter,
                Dock = DockStyle.Fill, Margin = new Padding(0, 0, i == 2 ? 0 : 4, 0), TabIndex = i,
                AccessibleName = i == 2 ? "CSV ДСТ Коннект" : names[i], Cursor = Cursors.Hand
            };
            choice.CheckedChanged += (_, _) =>
            {
                Style(choice);
                if (choice.Checked) SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
            };
            choice.GotFocus += (_, _) => Style(choice);
            choice.LostFocus += (_, _) => Style(choice);
            Controls.Add(choice, i, 0);
        }
    }

    internal static void Style(RadioButton choice)
    {
        var p = ThemeManager.Current;
        choice.FlatStyle = SystemInformation.HighContrast ? FlatStyle.System : FlatStyle.Flat;
        choice.FlatAppearance.BorderColor = choice.Focused ? p.Focus : choice.Checked ? p.Accent : p.Border;
        choice.FlatAppearance.CheckedBackColor = p.Selection;
        choice.FlatAppearance.MouseOverBackColor = p.Hover;
        choice.FlatAppearance.MouseDownBackColor = p.Pressed;
        choice.ForeColor = p.Text;
        choice.BackColor = choice.Checked ? p.Selection : p.SurfaceAlt;
    }
}
