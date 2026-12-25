namespace logReader.UI;

internal sealed class DisplaySettingsForm : Form
{
    internal DisplaySettings SelectedSettings { get; private set; }

    internal DisplaySettingsForm(DisplaySettings current)
    {
        ArgumentNullException.ThrowIfNull(current);
        SelectedSettings = current.Normalized();

        Text = "Настройки отображения";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(24);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 7,
            Margin = Padding.Empty,
            MinimumSize = new Size(560, 0)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int row = 0; row < root.RowCount; row++)
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        root.Controls.Add(new Label
        {
            Text = "Формат кода DTC:",
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 6)
        }, 0, 0);

        var format = new ComboBox
        {
            Name = "dtcDisplayFormat",
            AccessibleName = "Формат отображения DTC",
            DropDownStyle = ComboBoxStyle.DropDownList,
            Dock = DockStyle.Top,
            MinimumSize = new Size(560, 0),
            Margin = new Padding(0, 0, 0, 8)
        };
        format.Items.AddRange(["12345.0", "SPN 12345 / FMI 0"]);
        format.SelectedIndex = SelectedSettings.DtcFormat == DtcDisplayFormat.Detailed ? 1 : 0;
        root.Controls.Add(format, 0, 1);

        root.Controls.Add(new Label
        {
            Text = "До точки указан SPN, после — FMI. Выбранный вид используется в диагностике и в результатах CSV/XLSX.",
            AutoSize = true,
            MaximumSize = new Size(560, 0),
            Tag = "muted",
            Margin = new Padding(0, 0, 0, 18)
        }, 0, 2);

        var singleColumn = new CheckBox
        {
            Name = "singleDtcColumn",
            Text = "Выводить DTC в одном столбце",
            AutoSize = true,
            Tag = "background",
            Checked = SelectedSettings.SingleDtcColumn,
            Margin = new Padding(0, 0, 0, 18)
        };
        root.Controls.Add(singleColumn, 0, 3);

        var preview = new TableLayoutPanel
        {
            ColumnCount = 6, RowCount = 1, Tag = "surface-alt", Padding = new Padding(8),
            Height = 78, Margin = new Padding(0, 0, 0, 16), Dock = DockStyle.Top
        };
        var slots = new Label[preview.ColumnCount];
        for (int i = 0; i < slots.Length; i++)
        {
            preview.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / slots.Length));
            slots[i] = new Label
            {
                Name = i == 0 ? "dtcPreview" : $"dtcPreview{i + 1}", Dock = DockStyle.Fill,
                Tag = "surface-alt", Margin = new Padding(4), UseMnemonic = false
            };
            preview.Controls.Add(slots[i], i, 0);
        }
        var example = new DtcSnapshot(0, [DtcSlot.Present(new(12345, 0)), DtcSlot.Empty,
            DtcSlot.Present(new(523, 2)), DtcSlot.Unknown, DtcSlot.Empty, DtcSlot.Empty], 2, false, "");
        void Preview()
        {
            var mode = format.SelectedIndex == 1 ? DtcDisplayFormat.Detailed : DtcDisplayFormat.Compact;
            bool single = singleColumn.Checked;
            var headers = DtcOutput.GetHeaders(single);
            var fields = DtcOutput.Fields(example, mode, single).ToArray();
            preview.SuspendLayout();
            for (int i = 0; i < slots.Length; i++)
            {
                slots[i].Visible = i < headers.Length;
                if (i < headers.Length)
                {
                    string value = single ? fields[i] : fields[i].Replace(" / ", " /" + Environment.NewLine);
                    slots[i].Text = headers[i] + Environment.NewLine + value;
                }
            }
            preview.SetColumnSpan(slots[0], single ? slots.Length : 1);
            preview.ResumeLayout(true);
        }
        format.SelectedIndexChanged += (_, _) => Preview();
        singleColumn.CheckedChanged += (_, _) => Preview();
        Preview();
        root.Controls.Add(preview, 0, 4);
        var appearance = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, Margin = new Padding(0,0,0,16) };
        CheckBox Option(string name, string title, bool value)
        {
            var option = new CheckBox { Name = name, Text = title, AutoSize = true, Checked = value,
                Tag = "background", Margin = new Padding(0,4,16,4) };
            appearance.Controls.Add(option);
            return option;
        }
        var system = Option("followWindows", "Тема Windows", SelectedSettings.FollowWindows);
        var compact = Option("compactLayout", "Компактный вид", SelectedSettings.CompactLayout);
        var motion = Option("reduceMotion", "Отключить анимации", SelectedSettings.ReduceMotion);
        root.Controls.Add(appearance, 0, 5);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Margin = Padding.Empty
        };
        var cancel = new Button
        {
            Name = "displaySettingsCancel",
            Text = "Отмена",
            TabIndex = 1,
            AutoSize = true,
            MinimumSize = new Size(100, 34),
            DialogResult = DialogResult.Cancel,
            Margin = Padding.Empty
        };
        var ok = new Button
        {
            Name = "displaySettingsOk",
            Text = "OK",
            TabIndex = 0,
            AutoSize = true,
            MinimumSize = new Size(100, 34),
            DialogResult = DialogResult.OK,
            Margin = new Padding(0, 0, 8, 0)
        };
        ok.Click += (_, _) => SelectedSettings = SelectedSettings with
        {
            FollowWindows = system.Checked, CompactLayout = compact.Checked, ReduceMotion = motion.Checked,
            SingleDtcColumn = singleColumn.Checked,
            DtcFormat = format.SelectedIndex == 1 ? DtcDisplayFormat.Detailed : DtcDisplayFormat.Compact
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        root.Controls.Add(buttons, 0, 6);

        Controls.Add(root);
        AcceptButton = ok;
        CancelButton = cancel;
        UiScaling.Apply(this);
        ThemeManager.Attach(this);
    }
}
