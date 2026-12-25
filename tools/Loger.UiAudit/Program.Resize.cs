using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

internal static partial class Program
{
    [DllImport("gdi32.dll")]
    private static extern uint GetPixel(IntPtr dc, int x, int y);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageW(IntPtr hwnd, uint message, IntPtr buttons, IntPtr point);

    // Sample the existing window surface. PrintWindow/DrawToBitmap would force a clean repaint
    // and hide the stale rounded corners that only occur on incremental window growth.
    private static int WrongPixels(Control control, IEnumerable<Point> points, Color expected)
    {
        using var graphics = control.CreateGraphics();
        var dc = graphics.GetHdc();
        try
        {
            uint rgb = (uint)ColorTranslator.ToWin32(expected);
            return points.Count(p => GetPixel(dc, p.X, p.Y) != rgb);
        }
        finally { graphics.ReleaseHdc(dc); }
    }

    private static int ResizeAudit(string assemblyPath, string theme)
    {
        using var main = Form("MainForm");
        main.StartPosition = FormStartPosition.Manual;
        main.Location = Screen.PrimaryScreen!.WorkingArea.Location;
        main.ClientSize = new Size(1080, 850);
        Show(main);
        var times = new List<double>();
        var resizeTimes = new List<double>();
        var pages = new List<object>();
        foreach (string nav in new[] { "navDecoder", "navSession" })
        {
            main.Controls.Find(nav, true).OfType<Button>().Single().PerformClick();
            Pump();
            var cards = Descendants(main).Where(c => c.Visible && c.GetType().Name == "WorkspaceCardPanel").ToArray();
            Require(cards.Length == 2, "Expected two visible cards.");
            int missed = 0, samples = 0;
            var previous = new Dictionary<Control, int>();
            foreach (var card in cards)
                card.Paint += (_, e) =>
                {
                    // Switching the navigation width at the breakpoint can shrink a card.
                    if (!previous.Remove(card, out int x) || x >= card.Width) return;
                    samples++;
                    if (!e.ClipRectangle.Contains(x, 2)) missed++;
                };
            var points = new List<int>();
            for (int pass = 0; pass < 3; pass++)
            {
                main.ClientSize = new Size(1080, 850);
                Pump();
                points.Clear();
                for (int i = 1; i <= 36; i++)
                {
                    foreach (var card in cards) previous[card] = card.Width - 2;
                    points.Add(cards[0].Width - 2);
                    var watch = Stopwatch.StartNew();
                    main.ClientSize = new Size(1080 + i * 12, 850);
                    if (pass > 0) resizeTimes.Add(watch.Elapsed.TotalMilliseconds);
                    Pump();
                    if (pass > 0) times.Add(watch.Elapsed.TotalMilliseconds);
                }
            }
            int stale = cards.Sum(c => WrongPixels(c, points.SelectMany(x =>
                new[] { new Point(x, 2), new Point(x, c.Height - 3) }), c.BackColor));
            pages.Add(new { nav, samples, missed, stale });
            Check(nav + " repaints former corners", () =>
                Require(samples > 0 && missed == 0 && stale == 0, $"Missed {missed}/{samples}, stale pixels {stale}."));
            Capture(main, "resize-" + nav);
        }
        if (main.Controls.Find("journalGrip", true).SingleOrDefault() is Control grip)
            Check("journal drag changes height without highlighting the gap", () =>
            {
                var journal = main.Controls.Find("operationJournal", true).Single();
                int before = journal.Height;
                var trace = new List<string>();
                grip.MouseDown += (_, e) => trace.Add($"down {e.Y} capture={grip.Capture}");
                grip.MouseMove += (_, e) => trace.Add($"move {e.Y} capture={grip.Capture}");
                grip.MouseUp += (_, e) => trace.Add($"up {e.Y} capture={grip.Capture}");
                void Mouse(uint message, int y)
                {
                    SendMessageW(grip.Handle, message, message == 0x202 ? 0 : 1, (y << 16) | 50);
                    // Process paint without mixing physical cursor movement into
                    // the synthetic drag sequence sent to this specific handle.
                    grip.Update();
                }
                void CheckGap() => Require(WrongPixels(grip, Enumerable.Range(0, grip.Height)
                    .SelectMany(y => new[] { new Point(50, y), new Point(51, y) }), main.BackColor) == 0, "Grip is visible.");
                CheckGap();
                Mouse(0x201, 2);
                Mouse(0x200, -38);
                CheckGap();
                Mouse(0x202, 2);
                Pump();
                CheckGap();
                Require(journal.Height == before + 40 && !grip.Capture, $"Height {before} → {journal.Height}, capture={grip.Capture}, {string.Join(", ", trace)}");
                main.Height += 16;
                Pump();
                Require(journal.Height == before + 40, "Journal height lost on resize.");
                var toggle = main.Controls.Find("journalCollapse", true).OfType<Button>().Single();
                toggle.PerformClick();
                Pump();
                int collapsed = journal.Height;
                Require(collapsed < before, "Journal did not collapse.");
                Mouse(0x201, 2);
                Mouse(0x200, -38);
                Mouse(0x202, 2);
                Pump();
                Require(journal.Height == collapsed, "Collapsed journal should not resize.");
                toggle.PerformClick();
                Pump();
                Require(journal.Height == before + 40, "Expanded journal lost its height.");
                CheckGap();
            });
        var report = new { assemblyPath, theme, pages, frames = times.Count, resizeMs = Median(resizeTimes), medianMs = Median(times),
            p95Ms = times.Order().ElementAt((int)(times.Count * .95)), checks = Checks };
        File.WriteAllText(Path.Combine(_output, "resize.json"), JsonSerializer.Serialize(report, Json));
        Console.WriteLine(JsonSerializer.Serialize(report, Json));
        main.Close();
        return _failures == 0 ? 0 : 1;
    }
}
