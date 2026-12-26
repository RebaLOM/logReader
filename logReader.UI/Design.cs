using System.Drawing.Drawing2D;

namespace logReader.UI;

// Logical pixels. WinForms scales layout values, painted geometry uses LogicalToDeviceUnits.
internal static class Design
{
    internal const string Face = "Segoe UI", Mono = "Consolas";
    internal const float PageTitle = 21, DialogTitle = 18, CardTitle = 14, ValueSize = 12,
        SectionTitle = 11, BodySize = 10, ControlSize = 9, CaptionSize = 8;
    internal const int Gap = 8, Inset = 12, GroupGap = 16, SectionGap = 24,
        FieldHeight = 24, ToolbarHeight = 28, ActionHeight = 34, FooterHeight = 62,
        CardRadius = 12, ButtonRadius = 8, FieldRadius = 6;
    internal static Padding DialogInsets => new(SectionGap, 12, SectionGap, 10);
    internal static Padding ActionMargin => new(0, 0, Gap, 0);
    internal static Font TitleFont(float size) => new(Face, size, FontStyle.Bold);
}

// Preserve CheckBox accessibility and Space-key behaviour for binary preferences.
internal sealed class PreferenceSwitch : CheckBox
{
    private readonly Motion _position;
    public PreferenceSwitch()
    {
        DoubleBuffered = true;
        _position = new Motion(this, Invalidate, MotionCurve.Symmetric);
        CheckedChanged += (_, _) => _position.Move(Checked ? 1 : 0, 140);
        Cursor = Cursors.Hand;
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        Size size = TextRenderer.MeasureText(Text, Font);
        return new(size.Width + LogicalToDeviceUnits(46), Math.Max(size.Height + 4, LogicalToDeviceUnits(26)));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int D(int n) => LogicalToDeviceUnits(n);
        var p = ThemeManager.Current;
        var bounds = new Rectangle(D(2), (Height - D(18)) / 2, D(32), D(18));
        using var shape = UiPaint.Rounded(bounds, bounds.Height / 2);
        using var track = new SolidBrush(UiPaint.Blend(p.Muted, p.Accent, _position.Value));
        g.FillPath(track, shape);
        using var knob = new SolidBrush(UiPaint.Blend(Color.White, p.AccentText, _position.Value));
        g.FillEllipse(knob, bounds.Left + D(2) + D(14) * _position.Value, bounds.Top + D(2), D(14), D(14));
        TextRenderer.DrawText(g, Text, Font, new Rectangle(D(39), 0, Math.Max(0, Width - D(39)), Height),
            Enabled ? p.Text : p.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        if (Focused) ControlPaint.DrawFocusRectangle(g, ClientRectangle, p.Text, BackColor);
    }
}

internal static class ActionIcons
{
    // Do not trade a caption for a glyph when a dialog has a narrow action row.
    internal static void Draw(Graphics g, Button button, ref Rectangle text, string caption, ThemePalette palette)
    {
        string key = caption.TrimStart('&').Split(' ', '.', '…')[0];
        string? kind = key switch
        {
            "Выбрать" or "Обзор" or "Файлы" or "Папка" or "Открыть" => "folder",
            "Добавить" or "Создать" or "Новый" => "plus",
            "Удалить" or "Очистить" => "delete",
            "Изменить" or "Редактор" or "Редактировать" => "edit",
            "Скопировать" or "Копировать" => "copy",
            "Параметры" or "Настройки" or "Настроить" => "options",
            "Диагностика" or "Анализировать" => "pulse",
            "Excel" or "DBC" or "DBF" => "file",
            _ => null
        };
        if (kind == null) return;
        int span = button.LogicalToDeviceUnits(19);
        int width = TextRenderer.MeasureText(g, caption, button.Font, Size.Empty,
            TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
        if (width + span + button.LogicalToDeviceUnits(8) > text.Width) return;
        float scale = button.DeviceDpi / 96f;
        var saved = g.Save();
        g.TranslateTransform(text.X + (text.Width - width - span) / 2f, text.Y + (text.Height - scale * 14) / 2);
        g.ScaleTransform(scale, scale);
        using var pen = new Pen(button.Enabled ? button.ForeColor : palette.Disabled, 1.35f)
            { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        switch (kind)
        {
            case "folder": g.DrawPolygon(pen, new Point[] { new(1,2),new(5,2),new(7,4),new(13,4),new(13,12),new(1,12) }); break;
            case "plus": g.DrawLine(pen,7,2,7,12); g.DrawLine(pen,2,7,12,7); break;
            case "delete": g.DrawLine(pen,1,3,13,3); g.DrawLine(pen,5,1,9,1);
                g.DrawLines(pen, new Point[] { new(3,3),new(4,13),new(10,13),new(11,3) }); break;
            case "edit": g.DrawPolygon(pen, new Point[] { new(1,13),new(2,9),new(10,1),new(13,4),new(5,12) }); break;
            case "copy": g.DrawRectangle(pen,5,5,8,8); g.DrawLines(pen,new Point[] { new(3,9),new(1,9),new(1,1),new(9,1),new(9,3) }); break;
            case "pulse": g.DrawLines(pen, new Point[] { new(0,7),new(3,7),new(5,2),new(9,12),new(11,7),new(14,7) }); break;
            case "file": g.DrawRectangle(pen,2,1,10,12); g.DrawLine(pen,5,5,9,5); g.DrawLine(pen,5,9,9,9); break;
            case "options":
                foreach (int i in new[] { 4, 10 })
                {
                    g.DrawLine(pen,1,i,i-2,i); g.DrawEllipse(pen,i-2,i-2,4,4); g.DrawLine(pen,i+2,i,13,i);
                }
                break;
        }
        g.Restore(saved);
        text.X += span;
        text.Width -= span;
    }
}
