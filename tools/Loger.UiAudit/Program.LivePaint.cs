using System.Diagnostics;
using System.Text.Json;

internal static partial class Program
{
    // Do not call Pump, Refresh or PrintWindow between drag messages. The mouse
    // can keep moving faster than the message queue dispatches WM_PAINT.
    private static int LivePaintAudit(string assemblyPath, string theme)
    {
        using var main = Form("MainForm");
        main.StartPosition = FormStartPosition.Manual;
        main.Location = Screen.PrimaryScreen!.WorkingArea.Location;
        main.ClientSize = new Size(1160, 900);
        Show(main);
        Control Find(string name) => main.Controls.Find(name, true).Single();
        var grip = Find("journalGrip");
        var journal = Find("operationJournal");
        var action = Find("buttonProcess");
        var copy = Find("journalCopy");
        var inspector = Find("exportInspector");
        var card = Find("sourceName").Parent!.Parent!;
        int mixed = 0, paints = 0;
        Control[] surfaces = [main, journal, inspector, card];
        foreach (var control in surfaces)
            control.Paint += (_, _) =>
            {
                paints++;
                bool light = main.BackColor.GetBrightness() > .5f;
                if (surfaces.Any(c => (c.BackColor.GetBrightness() > .5f) != light)) mixed++;
            };
        var switches = new List<double>();
        Check("switches do not paint inconsistent surface palettes", () =>
        {
            for (int i = 0; i < 6; i++)
            {
                var old = main.BackColor;
                var timer = Stopwatch.StartNew();
                ((Button)Find("buttonTheme")).PerformClick();
                Pump();
                switches.Add(timer.Elapsed.TotalMilliseconds);
                Require(main.BackColor != old && main.Visible, "Theme was not applied.");
            }
            Require(paints > 0 && mixed == 0, $"Mixed palette on {mixed}/{paints} paints.");
        });

        var costs = new List<double>();
        int missing = 0;
        Check("journal controls and export action follow every in-flight drag", () =>
        {
            void Mouse(uint message, int y) => SendMessageW(grip.Handle, message, message == 0x202 ? 0 : 1, (y << 16) | 50);
            int Y(Control control) => control.PointToScreen(Point.Empty).Y;
            int actionOffset = Y(grip) - Y(action), copyOffset = Y(copy) - Y(grip);
            int start = Y(grip);
            Mouse(0x201, 2);
            try
            {
                foreach (int delta in new[] { -48, -32, -40, 30, 45, 50, 30, -10, -25 })
                {
                    int target = Y(grip) + delta;
                    var watch = Stopwatch.StartNew();
                    Mouse(0x200, 2 + delta);
                    costs.Add(watch.Elapsed.TotalMilliseconds);
                    Require(grip.Capture && Y(grip) == target && Y(grip) - Y(action) == actionOffset
                        && Y(copy) - Y(grip) == copyOffset, "Incorrect in-flight control position.");
                    // Probe the inset fill, away from glyphs and focus borders.
                    if (WrongPixels(action, [new Point(14, action.Height / 2)], action.BackColor) != 0
                        || WrongPixels(copy, [new Point(9, copy.Height / 2)], copy.BackColor) != 0)
                        missing++;
                }
            }
            finally { Mouse(0x202, 2); Pump(); }
            Require(Y(grip) == start && missing == 0, $"Missing button pixels during {missing}/{costs.Count} moves.");
        });
        var report = new { assemblyPath, theme, switches, paints, mixed, dragMs = costs, missing, checks = Checks };
        File.WriteAllText(Path.Combine(_output, "live-paint.json"), JsonSerializer.Serialize(report, Json));
        Console.WriteLine(JsonSerializer.Serialize(report, Json));
        main.Close();
        return _failures == 0 ? 0 : 1;
    }
}
