namespace logReader.UI;

// Both formats use the same bit coordinates, integer limits and conversion controls.
internal static class SignalFields
{
    internal const int Width = 704, Height = 248;

    internal static void Build(Panel host, int dlc, TextBox name, ComboBox raw, NumericUpDown firstByte,
        NumericUpDown firstBit, NumericUpDown length, TextBox min, TextBox max, TextBox offset,
        TextBox factor, TextBox unit, RadioButton intel, RadioButton motorola)
    {
        void Place(Control control, int x, int y, int width)
        {
            control.SetBounds(x, y, width, Design.FieldHeight);
            host.Controls.Add(control);
        }
        void Section(string text, int y) =>
            Place(new Label { Text = text, Tag = "muted", AutoEllipsis = true }, 16, y + 4, 136);
        void Pair(string caption, Control control, int x, int y, int labelWidth, int width)
        {
            Place(new Label { Text = caption }, x, y + 4, labelWidth);
            control.AccessibleName = caption;
            Place(control, x + labelWidth, y, width);
        }

        Section("СВОЙСТВА", 12);
        Pair("Имя", name, 158, 12, 46, 247);
        raw.DropDownStyle = ComboBoxStyle.DropDownList;
        raw.Items.AddRange(["int (знаковый)", "uint (беззнаковый)"]);
        Pair("Тип", raw, 468, 12, 38, 178);

        Section("РАСПОЛОЖЕНИЕ", 50);
        firstByte.Maximum = dlc - 1;
        firstBit.Maximum = 7;
        length.Minimum = 1;
        length.Maximum = 64;
        length.Value = 8;
        Pair("Байт", firstByte, 158, 50, 46, 86);
        Pair("Бит", firstBit, 312, 50, 52, 86);
        Pair("Длина в битах", length, 468, 50, 120, 96);
        intel.Text = "Intel — little-endian";
        motorola.Text = "Motorola — big-endian";
        Place(intel, 158, 79, 200);
        Place(motorola, 364, 79, 260);

        Section("ПРЕОБРАЗОВАНИЕ", 114);
        Pair("Сдвиг", offset, 158, 114, 46, 86);
        Pair("Множитель", factor, 312, 114, 82, 86);
        Pair("Единица", unit, 496, 114, 64, 124);
        Place(new Label { Text = "Значение = код CAN × множитель + сдвиг", Tag = "muted" }, 158, 143, 450);

        Section("ОГРАНИЧЕНИЯ", 172);
        min.ReadOnly = max.ReadOnly = true;
        Pair("Мин. код", min, 158, 172, 70, 180);
        Pair("Макс. код", max, 424, 172, 80, 180);
        Section("БИТЫ CAN", 210);
        Place(new Label { Text = "Выберите диапазон мышью или используйте Shift и стрелки.", Tag = "muted" },
            158, 214, 526);
    }

    internal static void Finish(Form form, Button ok, Button cancel, CanPayloadGridControl grid, Panel fields)
    {
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(12, 10, 12, 10), Height = 58 };
        ok.Text = "Применить";
        cancel.Text = "Отмена";
        cancel.DialogResult = DialogResult.Cancel;
        ok.Size = cancel.Size = new Size(124, Design.ActionHeight);
        bottom.Controls.AddRange([ok, cancel]);
        grid.Mode = CanPayloadGridMode.Edit;
        grid.ShowLegend = false;
        grid.Dock = DockStyle.Top;
        fields.Dock = DockStyle.Top;
        fields.Height = Height;
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, AutoScrollMinSize = new Size(Width - 8, 0) };
        fields.TabIndex = 0;
        grid.TabIndex = 1;
        scroll.Controls.Add(grid);
        scroll.Controls.Add(fields);
        form.Controls.Add(scroll);
        form.Controls.Add(bottom);
        form.Shown += (_, _) => DialogLayout.FitToWorkingArea(form);
    }
}
