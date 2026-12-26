using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace logReader.UI;

// One clock per UI thread. Only live transitions hold references to controls.
internal enum MotionCurve { Response, Symmetric, Reveal, Spring }

internal sealed class Motion(Control owner, Action invalidate, MotionCurve curve = MotionCurve.Response)
{
    [ThreadStatic] private static Clock? _clock;
    internal static bool Reduced { get; set; }
    internal static bool Allowed => !Reduced && !SystemInformation.HighContrast && SystemParametersInfo(0x1042, 0, out bool enabled, 0) && enabled;

    // SPI_GETCLIENTAREAANIMATION follows the Windows accessibility setting.
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfo(uint action, uint param, out bool value, uint flags);
    internal float Value { get; private set; }
    private float _from, _to;
    private long _start;
    private int _duration;

    internal void Move(float target, int milliseconds = 140)
    {
        if (target == _to && _duration > 0 && milliseconds > 0) return;
        _from = Value;
        _to = target;
        if (milliseconds <= 0 || !Allowed || !owner.Visible || !owner.IsHandleCreated || Value == target)
        {
            _clock?.Remove(this);
            _duration = 0;
            Value = target;
            if (!owner.IsDisposed) invalidate();
            return;
        }
        _start = Stopwatch.GetTimestamp();
        _duration = milliseconds;
        (_clock ??= new Clock()).Add(this);
    }

    private void Tick(Clock clock)
    {
        if (owner.IsDisposed || !owner.IsHandleCreated || !owner.Visible || !Allowed)
        {
            clock.Remove(this);
            Value = _to;
            _duration = 0;
            if (!owner.IsDisposed) invalidate();
            return;
        }
        float t = Math.Min(1, (float)Stopwatch.GetElapsedTime(_start).TotalMilliseconds / _duration);
        Value = t >= 1 ? _to : _from + (_to - _from) * Evaluate(curve, t);
        if (t >= 1) { _duration = 0; clock.Remove(this); }
        invalidate();
    }

    internal static float Evaluate(MotionCurve curve, float t)
    {
        if (t <= 0 || t >= 1) return Math.Clamp(t, 0, 1);
        // Critically damped unit step, normalized to land exactly at the end.
        if (curve == MotionCurve.Spring) return (1 - (1 + 8*t) * MathF.Exp(-8*t)) / (1 - 9*MathF.Exp(-8));
        (float x1, float y1, float x2, float y2) = curve switch
        {
            MotionCurve.Symmetric => (.77f, 0f, .175f, 1f),
            MotionCurve.Reveal => (.32f, .72f, 0f, 1f),
            _ => (.23f, 1f, .32f, 1f)
        };
        static float Cubic(float a, float b, float u) =>
            3 * u * (1-u) * ((1-u)*a + u*b) + u*u*u;
        float lo = 0, hi = 1;
        for (int i = 0; i < 13; i++)
        {
            float u = (lo + hi) / 2;
            if (Cubic(x1, x2, u) < t) lo = u;
            else hi = u;
        }
        return Cubic(y1, y2, (lo+hi)/2);
    }

    private sealed class Clock
    {
        private readonly HashSet<Motion> _active = [];
        private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
        public Clock()
        {
            _timer.Tick += (_, _) =>
            {
                foreach (var item in _active.ToArray())
                    if (_active.Contains(item)) item.Tick(this);
            };
        }
        public void Add(Motion item) { _active.Add(item); _timer.Start(); }
        public void Remove(Motion item) { if (_active.Remove(item) && _active.Count == 0) _timer.Stop(); }
    }
}

internal static class UiPaint
{
    internal const int CardRadius = Design.CardRadius, ButtonRadius = Design.ButtonRadius;

    // Mask only foreground content. Native hit testing and tab order remain available.
    internal static Action Reveal(Control control, int duration)
    {
        var fade = new Motion(control, control.Invalidate, MotionCurve.Reveal);
        fade.Move(1, 0);
        control.Paint += (_, e) =>
        {
            if (fade.Value >= 1 || SystemInformation.HighContrast) return;
            using var brush = new SolidBrush(Color.FromArgb((int)(255 * (1 - fade.Value)), control.BackColor));
            e.Graphics.FillRectangle(brush, control.ClientRectangle);
        };
        return () =>
        {
            if (!control.Visible || !Motion.Allowed) return;
            fade.Move(0, 0);
            fade.Move(1, duration);
        };
    }
    internal static Color Blend(Color a, Color b, float weight)
    {
        int Mix(int x, int y) => (int)Math.Round(x + (y - x) * weight);
        return Color.FromArgb(Mix(a.R, b.R), Mix(a.G, b.G), Mix(a.B, b.B));
    }

    internal static GraphicsPath Rounded(Rectangle bounds, int radius)
    {
        int d = Math.Max(1, Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height)));
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    // Windows preserves existing pixels during expansion, including the old
    // rounded corners. Invalidate those edges as well as the new ones.
    internal static void InvalidateRoundedEdges(Control control, ref Size previous)
    {
        Size size = control.ClientSize;
        int inset = control.LogicalToDeviceUnits(CardRadius) + 2;
        if (previous.IsEmpty || (size.Width != previous.Width && size.Height != previous.Height))
            control.Invalidate();
        else if (size.Width != previous.Width)
        {
            int x = Math.Max(0, Math.Min(size.Width, previous.Width) - inset);
            control.Invalidate(new Rectangle(x, 0, size.Width - x, size.Height));
        }
        else if (size.Height != previous.Height)
        {
            int y = Math.Max(0, Math.Min(size.Height, previous.Height) - inset);
            control.Invalidate(new Rectangle(0, y, size.Width, size.Height - y));
        }
        previous = size;
    }

    internal static void Surface(Control control)
    {
        control.Paint += (_, e) =>
        {
            if (control.Width < 4 || control.Height < 4) return;
            var g = e.Graphics;
            g.Clear(ThemeManager.Current.Background);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = Rounded(control.ClientRectangle, control.LogicalToDeviceUnits(CardRadius));
            using var brush = new SolidBrush(ThemeManager.Current.Surface);
            g.FillPath(brush, path);
        };
        Size previous = control.ClientSize;
        control.Resize += (_, _) => InvalidateRoundedEdges(control, ref previous);
    }

    private sealed class FieldState { internal bool Error; }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, FieldState> Fields = new();
    public static void SetIssue(TextBox field, bool error)
    {
        var state = Fields.GetOrCreateValue(field);
        if (state.Error == error) return;
        state.Error = error;
        field.Parent?.Invalidate(Rectangle.Inflate(field.Bounds, 3, 3));
    }

    internal static void FocusIssue(TextBox field)
    {
        SetIssue(field, true);
        field.TextChanged -= ClearIssue;
        field.TextChanged += ClearIssue;
        field.Focus();
        field.SelectAll();

        static void ClearIssue(object? sender, EventArgs e)
        {
            if (sender is not TextBox changed) return;
            changed.TextChanged -= ClearIssue;
            SetIssue(changed, false);
        }
    }

    internal static void FocusLine(Control field, Control panel)
    {
        Rectangle Region() => Rectangle.Inflate(field.Bounds, panel.LogicalToDeviceUnits(3), panel.LogicalToDeviceUnits(3));
        var line = new Motion(field, () => panel.Invalidate(Region()));
        field.GotFocus += (_, _) => line.Move(1, 120);
        field.LostFocus += (_, _) => line.Move(0, 100);
        panel.Paint += (_, e) =>
        {
            bool error = Fields.GetOrCreateValue(field).Error;
            if ((!error && line.Value <= 0) || !field.Visible || field.Parent != panel || !e.ClipRectangle.IntersectsWith(Region())) return;
            var p = ThemeManager.Current;
            int edge = panel.LogicalToDeviceUnits(2);
            using var pen = new Pen(error ? p.Invalid : Blend(panel.BackColor, p.Focus, line.Value), edge);
            var bounds = Rectangle.Inflate(field.Bounds, edge / 2, edge / 2);
            using var outline = Rounded(bounds, panel.LogicalToDeviceUnits(Design.FieldRadius));
            e.Graphics.DrawPath(pen, outline);
        };
    }

    internal static void AttachCheck(CheckBox check)
    {
        bool pointer = false;
        check.MouseDown += (_, _) => pointer = true;
        check.MouseUp += (_, _) => pointer = false;
        check.KeyDown += (_, _) => pointer = false;
        var value = new Motion(check, check.Invalidate);
        value.Move(check.Checked ? 1 : 0, 0);
        check.CheckedChanged += (_, _) => value.Move(check.Checked ? 1 : 0, pointer ? 130 : 0);
        check.Paint += (_, e) =>
        {
            if (SystemInformation.HighContrast || check.CheckAlign != ContentAlignment.MiddleLeft
                || check.Appearance != Appearance.Normal || check.ThreeState || check.RightToLeft == RightToLeft.Yes) return;
            int side = check.LogicalToDeviceUnits(13);
            var box = new Rectangle(check.Padding.Left, check.Padding.Top + (check.Height - check.Padding.Vertical - side) / 2, side, side);
            var p = ThemeManager.Current;
            using var clear = new SolidBrush(check.BackColor);
            if (!check.Enabled)
            {
                e.Graphics.FillRectangle(clear, check.ClientRectangle);
                int start = box.Right + check.LogicalToDeviceUnits(4);
                TextRenderer.DrawText(e.Graphics, check.Text, check.Font,
                    new Rectangle(start, check.Padding.Top, Math.Max(0, check.Width - start), check.Height - check.Padding.Vertical),
                    p.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            }
            e.Graphics.FillRectangle(clear, box);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = Rounded(box, check.LogicalToDeviceUnits(3));
            using var brush = new SolidBrush(Blend(p.SurfaceAlt, check.Enabled ? p.Accent : p.Border, value.Value));
            using var edge = new Pen(check.Checked && check.Enabled ? p.Accent : p.Muted);
            e.Graphics.FillPath(brush, path);
            e.Graphics.DrawPath(edge, path);
            if (value.Value <= 0) return;
            using var mark = new Pen(check.Enabled ? p.AccentText : p.Muted, Math.Max(1.5f, side / 7f));
            var state = e.Graphics.Save();
            e.Graphics.SetClip(new RectangleF(box.X, box.Y, side * value.Value, side), CombineMode.Intersect);
            e.Graphics.DrawLines(mark, new PointF[] { new(box.X+side*.2f, box.Y+side*.5f),
                new(box.X+side*.42f,box.Y+side*.72f), new(box.X+side*.84f,box.Y+side*.25f) });
            e.Graphics.Restore(state);
        };
    }

    internal static void Attach(Button button)
    {
        var hover = new Motion(button, button.Invalidate);
        var press = new Motion(button, button.Invalidate);
        Motion? themeIcon = null;
        if (button.Name == "buttonTheme")
        {
            themeIcon = new Motion(button, button.Invalidate, MotionCurve.Symmetric);
            themeIcon.Move(1, 0);
            button.TextChanged += (_, _) =>
            {
                if (!button.Visible || !button.Focused || !Motion.Allowed) return;
                themeIcon.Move(0, 0);
                themeIcon.Move(1, 180);
            };
        }
        button.MouseEnter += (_, _) => hover.Move(1, 120);
        button.MouseLeave += (_, _) => { hover.Move(0, 120); press.Move(0, 100); };
        button.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) press.Move(1, 70); };
        button.MouseUp += (_, _) => press.Move(0, 100);
        button.MouseCaptureChanged += (_, _) => { if (!button.Capture) press.Move(0, 100); };
        button.EnabledChanged += (_, _) => { hover.Move(0, 0); press.Move(0, 0); };
        button.Paint += (_, e) =>
        {
            if (SystemInformation.HighContrast || button.Image != null || button.Height < 12 || button.Width < 12) return;
            var g = e.Graphics;
            var p = ThemeManager.Current;
            bool primary = button.Enabled && button.Tag as string == "primary";
            bool nav = (button.Tag as string)?.StartsWith("nav", StringComparison.Ordinal) == true;
            bool secondary = button.BackColor == p.SurfaceAlt;
            var hoverColor = secondary ? p.Hover : Blend(button.BackColor, primary ? Color.White : p.Accent, primary ? .18f : .10f);
            var fill = Blend(button.BackColor, hoverColor, hover.Value);
            fill = secondary ? Blend(fill, p.Pressed, press.Value) : Blend(fill, Color.Black, press.Value * .15f);
            var border = button.Focused ? (primary ? p.AccentText : p.Focus)
                : nav || primary ? fill : Blend(p.Border, p.Muted, hover.Value);
            var rect = Rectangle.Inflate(button.ClientRectangle, -1, -1);
            int radius = button.LogicalToDeviceUnits(ButtonRadius);
            g.Clear(button.Parent?.BackColor ?? p.Background);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var shape = Rounded(rect, radius);
            using var brush = new SolidBrush(fill);
            using var pen = new Pen(border, button.Focused ? 2 : 1);
            g.FillPath(brush, shape);
            g.DrawPath(pen, shape);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            if (!Control.ModifierKeys.HasFlag(Keys.Alt)) flags |= TextFormatFlags.HidePrefix;
            if (button.TextAlign == ContentAlignment.MiddleLeft)
            {
                int inset = button.LogicalToDeviceUnits(10);
                rect.X += inset;
                rect.Width = Math.Max(1, rect.Width - inset);
            }
            else flags |= TextFormatFlags.HorizontalCenter;
            string caption = button.Text;
            if (button.Name is "navSession" or "navDecoder" or "buttonTrcToAsc" or "buttonHelp" or "buttonTheme")
            {
                DrawIcon(g, button, rect, p, themeIcon?.Value ?? 1);
                rect.X = button.LogicalToDeviceUnits(36);
                rect.Width = button.Width - rect.X - 3;
                flags &= ~TextFormatFlags.HorizontalCenter;
                caption = button.Name switch
                {
                    "navSession" => "Обработка", "navDecoder" => "Декодирование",
                    "buttonTheme" => ThemeManager.Mode == ThemeMode.Dark ? "Светлая тема" : "Тёмная тема",
                    "buttonHelp" => "Справка   F1", _ => caption
                };
            }
            else if (button.TextAlign == ContentAlignment.MiddleCenter)
                ActionIcons.Draw(g, button, ref rect, caption, p);
            TextRenderer.DrawText(g, caption, button.Font, rect, button.Enabled ? button.ForeColor : p.Disabled, flags);
        };
    }

    private static void DrawIcon(Graphics g, Button b, Rectangle bounds, ThemePalette p, float turn)
    {
        var state = g.Save();
        float s = b.DeviceDpi / 96f;
        g.TranslateTransform(s * 11, bounds.Top + bounds.Height / 2f - s * 8);
        g.ScaleTransform(s, s);
        using var pen = new Pen(b.Enabled ? b.ForeColor : p.Muted, 1.5f) { LineJoin = LineJoin.Round };
        switch (b.Name)
        {
            case "navSession":
                g.DrawLines(pen, new Point[] { new(0,8), new(4,8), new(6,2), new(10,14), new(12,8), new(16,8) });
                break;
            case "navDecoder":
                foreach (int i in new[] { 3, 8, 13 })
                {
                    int x = i == 8 ? 11 : 5;
                    g.DrawLine(pen, 1,i,x-2,i); g.DrawEllipse(pen,x-2,i-2,4,4); g.DrawLine(pen,x+2,i,15,i);
                }
                break;
            case "buttonTrcToAsc":
                g.DrawLines(pen, new Point[] { new(1,5), new(15,5), new(11,1) });
                g.DrawLines(pen, new Point[] { new(15,11), new(1,11), new(5,15) });
                break;
            case "buttonHelp":
                g.DrawEllipse(pen,1,1,14,14); g.DrawArc(pen,6,4,4,4,180,270);
                g.DrawLine(pen,8,8,8,10); g.DrawLine(pen,8,11,8,12);
                break;
            default:
                // Keep the new palette fully opaque. Only the glyph turns.
                g.TranslateTransform(8, 8);
                g.RotateTransform((turn - 1) * 36);
                g.TranslateTransform(-8, -8);
                if (ThemeManager.Mode == ThemeMode.Dark)
                {
                    g.DrawEllipse(pen,4,4,8,8);
                    for (int i = 0; i < 8; i++)
                    {
                        float a = i * MathF.PI / 4;
                        g.DrawLine(pen,8+6*MathF.Cos(a),8+6*MathF.Sin(a),8+8*MathF.Cos(a),8+8*MathF.Sin(a));
                    }
                }
                else
                {
                    g.DrawArc(pen,1,1,14,14,20,245);
                    g.DrawBezier(pen,7,1,5,8,11,12,15,10);
                }
                break;
        }
        g.Restore(state);
    }
}

// Keep the native range/value contract for UI Automation.
internal sealed class LogerProgressBar : ProgressBar
{
    private readonly Motion _fill;
    internal void Freeze() => _fill.Move(_fill.Value, 0);
    public LogerProgressBar()
    {
        _fill = new Motion(this, Invalidate);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public new int Value
    {
        get => base.Value;
        set
        {
            base.Value = value;
            _fill.Move((float)(value - Minimum) / Math.Max(1, Maximum - Minimum), value == Minimum || value == Maximum ? 0 : 120);
        }
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 2 || Height < 2) return;
        var p = ThemeManager.Current;
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? p.Surface);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var track = UiPaint.Rounded(ClientRectangle, Height / 2);
        using var background = new SolidBrush(p.Border);
        g.FillPath(background, track);
        if (_fill.Value <= 0) return;
        using var bar = new SolidBrush(SystemInformation.HighContrast ? SystemColors.Highlight : p.Accent);
        g.SetClip(new Rectangle(0, 0, (int)Math.Ceiling(Width * _fill.Value), Height), CombineMode.Intersect);
        g.FillPath(bar, track);
    }
}
