using System.Diagnostics;
using System.Runtime.InteropServices;

internal static partial class Program
{
    private static bool _checkFields;
    private static readonly HashSet<Control> CheckedFields = new();

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);

    private static void CheckDiagnosticFields(string trc)
    {
        using var form = Form("DtcDiagnosticsForm", trc);
        Show(form);
        Until(() => Field<NumericUpDown>(form, "_timeout").Enabled, "DTC analysis", 10000);
        Capture(form, "diagnostics");
        form.Close();
    }

    private static void CheckFields(Form form, string name)
    {
        Control? previous = null;
        var original = Descendants(form).FirstOrDefault(c => c.Focused);
        foreach (var field in Descendants(form).Where(c => c is ComboBox or UpDownBase
            || c is TextBox { ReadOnly: false } && c.Parent is not UpDownBase).ToArray())
        {
            if (!field.Visible || !field.Enabled || !CheckedFields.Add(field)) continue;
            Check($"field {name} {field.GetType().Name} {field.Name} #{CheckedFields.Count}", () =>
            {
                if (!InViewport(field)) ScrollIntoView(field);
                field.Focus();
                var watch = Stopwatch.StartNew();
                Until(() => watch.ElapsedMilliseconds >= 180, "focus animation", 2000);
                Require(InViewport(field), "Field clipped by its parent.");
                Require(field.ContainsFocus, "Could not focus field.");
                CheckPerimeter(field);
                field.Refresh();
                Pump();
                CheckPerimeter(field);
                if (previous != null && InViewport(previous)) CheckPerimeter(previous, focused: false);
                previous = field;
            });
        }
        if (original?.CanFocus == true) original.Focus();
    }

    // Sample the live, non-client border. PrintWindow would force a clean repaint.
    private static void CheckPerimeter(Control field, bool focused = true)
    {
        var palette = _ui.GetType("logReader.UI.ThemeManager")!.GetProperty("Current")!.GetValue(null)!;
        uint expected = (uint)ColorTranslator.ToWin32((Color)palette.GetType().GetProperty("Focus")!.GetValue(palette)!);
        var dc = GetWindowDC(field.Handle);
        Require(dc != IntPtr.Zero, "Window DC unavailable.");
        try
        {
            int x = field.Width - 1, y = field.Height - 1;
            int Mismatch(int i, int j) => (GetPixel(dc, i, j) == expected) == focused ? 0 : 1;
            int top = 0, bottom = 0, left = 0, right = 0;
            for (int i = 0; i <= x; i++) { top += Mismatch(i, 0); bottom += Mismatch(i, y); }
            for (int j = 0; j <= y; j++) { left += Mismatch(0, j); right += Mismatch(x, j); }
            Require(top + bottom + left + right == 0,
                $"Incorrect frame for {field.Name} {field.Size}, focus={focused}: T{top} B{bottom} L{left} R{right}.");
        }
        finally { ReleaseDC(field.Handle, dc); }
    }
}
