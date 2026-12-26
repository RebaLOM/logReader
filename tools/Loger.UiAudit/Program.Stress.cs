using System.Diagnostics;
using System.Text;
using System.Text.Json;

internal static partial class Program
{
    // Same through-UI workload for old and new assemblies. No project reference.
    private static int WorkspaceStress(int iterations, string theme)
    {
        PrepareFixtures(out _, out string dbc, out _, out _);
        string log = Path.Combine(_output, "measure.trc");
        using (var writer = new StreamWriter(log, false, new UTF8Encoding(false)))
            for (int i = 1; i <= 50000; i++)
                writer.WriteLine(FormattableString.Invariant($"{i,7}) {i * 10.0,12:F1}  Rx     0CFF0008  8  11 00 00 00 00 00 00 00"));

        using var main = Form("MainForm");
        Show(main);
        string csv = Path.Combine(_output, "measure.csv");
        SetInput(main, log, dbc, csv);
        var process = Field<Button>(main, "buttonProcess");
        var session = main.Controls.Find("navSession", true).OfType<Button>().Single();
        var decoder = main.Controls.Find("navDecoder", true).OfType<Button>().Single();
        var toggle = main.Controls.Find("buttonTheme", true).OfType<Button>().Single();
        var times = new List<double>();
        var memory = new List<object>();
        var actionMs = new List<double>();
        var startMs = new List<double>();
        var themeMs = new List<double>();
        using var current = Process.GetCurrentProcess();
        string? reference = null;
        for (int i = 0; i <= iterations; i++)
        {
            for (int pass = 0; pass < 10; pass++)
            {
                long clicked = Stopwatch.GetTimestamp();
                decoder.PerformClick();
                main.Update();
                if (i > 0) actionMs.Add(Stopwatch.GetElapsedTime(clicked).TotalMilliseconds);
                Pump();
                session.PerformClick(); Pump();
            }
            long switched = Stopwatch.GetTimestamp();
            toggle.PerformClick(); Pump();
            if (i > 0) themeMs.Add(Stopwatch.GetElapsedTime(switched).TotalMilliseconds);
            toggle.PerformClick(); Pump();
            var timer = Stopwatch.StartNew();
            process.PerformClick();
            main.Update();
            if (i > 0) startMs.Add(timer.Elapsed.TotalMilliseconds);
            Until(() => Get(main, "_operation") == null && Field<Button>(main, "buttonOpenOutput").Visible,
                "50k-frame export", 60000);
            timer.Stop();
            if (i > 0) times.Add(timer.Elapsed.TotalMilliseconds);
            string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(csv)));
            reference ??= hash;
            Require(reference == hash, "Non-repeatable export.");
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            current.Refresh();
            memory.Add(new { pass = i, managed = GC.GetTotalMemory(false), workingSet = current.WorkingSet64,
                gdi = Native.GetGuiResources(current.Handle, 0), user = Native.GetGuiResources(current.Handle, 1) });
        }
        var idle = Stopwatch.StartNew();
        var cpu = current.TotalProcessorTime;
        while (idle.ElapsedMilliseconds < 3000) { Application.DoEvents(); Thread.Sleep(10); }
        double idleCpuMs = (current.TotalProcessorTime - cpu).TotalMilliseconds;
        main.Close(); Pump();
        var report = new { theme, iterations, frames = 50000, csvSha256 = reference, elapsedMs = times,
            medianMs = Median(times), memory, actionMs, startMs, themeMs, idleCpuMs, note = "First export excluded. Includes UI dispatch. Memory sampled after forced GC." };
        File.WriteAllText(Path.Combine(_output, "stress.json"), JsonSerializer.Serialize(report, Json));
        Console.WriteLine($"Median {report.medianMs:F1} ms, CSV {reference}");
        return 0;
    }
}
