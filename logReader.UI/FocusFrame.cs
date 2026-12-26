using System.Runtime.InteropServices;

namespace logReader.UI;

// Draw over the native border. Docked fields may have no space in their parent
// and TextBox borders are outside the client area.
internal sealed class FocusFrame : NativeWindow
{
    private readonly Control _field;
    private readonly Motion _focus;
    private bool _error;

    internal FocusFrame(Control field)
    {
        _field = field;
        _focus = new Motion(field, RefreshFrame);
        field.HandleCreated += (_, _) => AssignHandle(field.Handle);
        field.HandleDestroyed += (_, _) => ReleaseHandle();
        field.Enter += (_, _) => _focus.Move(1, 120);
        field.Leave += (_, _) => _focus.Move(0, 100);
        if (field.IsHandleCreated) AssignHandle(field.Handle);
        if (field.ContainsFocus) _focus.Move(1, 0);
    }

    internal bool Error
    {
        set
        {
            if (_error == value) return;
            _error = value;
            RefreshFrame();
        }
    }

    private void RefreshFrame()
    {
        if (Handle == IntPtr.Zero || !_field.Visible) return;
        if (_error || _focus.Value > 0) DrawFrame();
        else ThemeManager.InvalidateFrame(Handle); // Restore the native border on blur.
    }

    protected override void WndProc(ref Message m)
    {
        const int WmPaint = 0x000F, WmNcPaint = 0x0085, WmPrint = 0x0317, PrfNonClient = 0x0002;
        base.WndProc(ref m);
        if (m.Msg is WmPaint or WmNcPaint) DrawFrame();
        else if (m.Msg == WmPrint && ((long)m.LParam & PrfNonClient) != 0) DrawFrame(m.WParam);
    }

    private void DrawFrame(IntPtr target = default)
    {
        if ((!_error && _focus.Value <= 0) || Handle == IntPtr.Zero || SystemInformation.HighContrast
            || _field.Width < 2 || _field.Height < 2) return;

        IntPtr dc = target != IntPtr.Zero ? target : GetWindowDC(Handle);
        if (dc == IntPtr.Zero) return;
        try
        {
            var p = ThemeManager.Current;
            using var g = Graphics.FromHdc(dc);
            using var pen = new Pen(_error ? p.Invalid : UiPaint.Blend(p.Border, p.Focus, _focus.Value));
            g.DrawRectangle(pen, 0, 0, _field.Width - 1, _field.Height - 1);
        }
        finally
        {
            if (target == IntPtr.Zero) ReleaseDC(Handle, dc);
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
}
