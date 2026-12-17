using ClosedXML.Excel;
using logReader.Processing;

namespace logReader.Tests;

public class WorktableExportTests
{
    private const string MatrixHeader = ";0CFF0008;0CFF0009\n";
    private const string Dbc = TestData.TwoMessageDbc +
        "CM_ BO_ 2365521928 \"Message\";\n" +
        "CM_ SG_ 2365521928 A1 \"Left;\n axis \\\"Y\\\"\";\n";

    [Theory]
    [InlineData(OutputFormat.Csv)]
    [InlineData(OutputFormat.Xlsx)]
    public void Merge_uses_each_files_date_and_rolls_over_at_midnight(OutputFormat format)
    {
        using var dir = new TempDir();
        string dbc = dir.Write("signals.dbc", Dbc);
        string first = dir.Write("10005934_70_20261231T235959.csv", MatrixHeader +
            "23:59:59.999;1100000000000000;\n0:0:0.000;1200000000000000;\n");
        Directory.CreateDirectory(dir.File("261214"));
        string second = dir.Write("261214/090448.csv", MatrixHeader +
            "9:4:49;1200000000000000;\n9:4:49;1300000000000000;\n");
        var result = new LogProcessingService().ProcessFolderBatch([first, second], dir.Path, dbc,
            BatchOutputMode.MergeToSingleFile, DeviceFiles.LoadDevices(dbc),
            new OutputSettings { Format = format, UseWorktableDate = true, MatrixCsvPeriodMs = 10 },
            new ProcessingContext());
        Assert.Equal(new LogProcessingService.BatchOutcome(1, 1, 0), result);
        string output = dir.File("result_matrix_csv_merged" + LogProcessingService.GetOutputExtension(format));
        string[] times;
        if (format == OutputFormat.Csv)
        {
            Assert.Equal("Шаг;Время;\"A1 (Left; axis \"\"Y\"\")\";B1", File.ReadLines(output).First());
            times = File.ReadLines(output).Skip(1).Select(line => line.Split(';')[1]).ToArray();
        }
        else
        {
            using var book = new XLWorkbook(output);
            Assert.Equal("A1 (Left; axis \"Y\")", book.Worksheet(1).Cell(1, 3).GetString());
            times = book.Worksheet(1).RowsUsed().Skip(1).Select(r => r.Cell(2).GetString()).ToArray();
        }
        Assert.Equal(["2026-12-31T23:59:59.999Z", "2027-01-01T00:00:00.000Z",
            "2026-12-14T09:04:49.000Z", "2026-12-14T09:04:49.010Z"], times);
    }

    [Fact]
    public void Step_csv_uses_filename_before_folder_and_options_do_not_change_cached_devices()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("261214"));
        var devices = DeviceFiles.LoadDevices(dir.Write("primer.dbf",
            "[START_MSG] FE20,419307523,8,1,1,X,200\n" +
            "[START_SIGNALS] JoyAtchY,8,1,0,U,200,0,1,-100.000000,1.000000,%,Джойстик НО, ось Y\n[END_MSG]\n"));
        string input = dir.Write("261214/test_2024-02-29.csv",
            "1;8:35:14;18FE2003;1;101;0;0;0;0;0;0;0\n2;8:35:13.2;18FE2003;1;102;0;0;0;0;0;0;0\n");
        string output = dir.File("result.csv");
        var service = new LogProcessingService();
        Assert.True(service.ProcessSingleFile(input, output, devices,
            new OutputSettings { UseWorktableDate = true }, new ProcessingContext()).Success);
        Assert.Equal(["Шаг;Время;JoyAtchY (Джойстик НО, ось Y)", "1;2024-02-29T08:35:14.000Z;1",
            "2;2024-02-29T08:35:13.200Z;2"], File.ReadAllLines(output));
        Assert.True(service.ProcessSingleFile(input, output, devices,
            new OutputSettings { IncludeSignalDescriptions = false }, new ProcessingContext()).Success);
        Assert.Equal(["Шаг;Время;JoyAtchY", "1;8:35:14;1", "2;8:35:13.2;2"], File.ReadAllLines(output));
    }

    [Fact]
    public void Missing_date_keeps_normal_time_and_warns_once()
    {
        using var dir = new TempDir();
        var devices = DeviceFiles.LoadDevices(dir.Write("signals.dbc", TestData.TwoMessageDbc));
        var log = new List<string>();
        string input = dir.Write("20260230.csv", MatrixHeader + "10:00:00.123;1100000000000000;\n");
        string output = dir.File("result.csv");
        Assert.True(new LogProcessingService().ProcessSingleFile(input, output, devices,
            new OutputSettings { UseWorktableDate = true }, new ProcessingContext(log.Add)).Success);
        Assert.Contains("10:00:00.123", File.ReadLines(output).Last());
        Assert.Single(log, line => line.Contains("Worktable") && line.Contains("20260230.csv"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Trc_uses_descriptions_but_ignores_worktable(bool include)
    {
        using var dir = new TempDir();
        var devices = DeviceFiles.LoadDevices(dir.Write("signals.dbc", Dbc));
        string input = dir.Write("20261126.trc", "1) 10.0 Rx 0CFF0008 8 11 00 00 00 00 00 00 00\n");
        string output = dir.File("result.csv");
        Assert.True(new LogProcessingService().ProcessSingleFile(input, output, devices,
            new OutputSettings { UseWorktableDate = true, IncludeSignalDescriptions = include },
            new ProcessingContext()).Success);
        Assert.Equal(include, File.ReadLines(output).First().Contains("Left; axis"));
        Assert.DoesNotContain("2026-11-26", File.ReadAllText(output));
    }
}
