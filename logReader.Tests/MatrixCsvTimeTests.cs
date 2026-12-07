using ClosedXML.Excel;
using logReader.Processing;

namespace logReader.Tests;

public class MatrixCsvTimeTests
{
    [Theory]
    [InlineData(OutputFormat.Csv)]
    [InlineData(OutputFormat.Xlsx)]
    public void Merged_output_restores_each_files_period_without_repeating_a_second(OutputFormat format)
    {
        using var dir = new TempDir();
        string dbc = dir.Write("devices.dbc", TestData.TwoMessageDbc);
        string first = dir.Write("a.csv", Matrix(14, 10, 0, [2, 50, 49, 50, 50, 50, 50, 2]));
        string second = dir.Write("b.csv", Matrix(14, 10, 21, [2, 100, 99, 100, 100, 100, 100, 2]));
        var journal = new List<string>();
        var result = new LogProcessingService().ProcessFolderBatch([first, second], dir.Path, dbc,
            BatchOutputMode.MergeToSingleFile, DeviceFiles.LoadDevices(dbc), new OutputSettings { Format = format },
            new ProcessingContext(journal.Add));
        Assert.Equal(new LogProcessingService.BatchOutcome(1, 1, 0), result);
        string output = dir.File("result_matrix_csv_merged" + LogProcessingService.GetOutputExtension(format));
        string[] times;
        if (format == OutputFormat.Csv)
            times = File.ReadLines(output).Skip(1).Select(line => line.Split(';')[1]).ToArray();
        else
        {
            using var workbook = new XLWorkbook(output);
            times = workbook.Worksheet(1).RowsUsed().Skip(1).Select(row => row.Cell(2).GetString()).ToArray();
        }

        Assert.Equal(["14:10:01.980", "14:10:02.000", "14:10:02.020"], times.Skip(51).Take(3));
        Assert.Equal(["14:10:22.980", "14:10:22.990", "14:10:23.000", "14:10:23.010"], times.Skip(403).Take(4));
        Assert.Contains(journal, line => line.Contains("a.csv»") && line.Contains("20 мс"));
        Assert.Contains(journal, line => line.Contains("b.csv»") && line.Contains("10 мс"));
    }

    [Theory]
    [InlineData(null, 50)]
    [InlineData(20, 51)]
    public void Ambiguous_or_overfull_seconds_keep_recorded_time_and_warn(int? periodMs, int rows)
    {
        using var dir = new TempDir();
        string input = dir.Write("input.csv", Matrix(14, 10, 22, [rows, 2]));
        string output = dir.File("result.csv");
        var journal = new List<string>();
        var devices = DeviceFiles.LoadDevices(dir.Write("devices.dbc", TestData.TwoMessageDbc));
        Assert.True(new LogProcessingService().ProcessSingleFile(input, output, devices,
            new OutputSettings { MatrixCsvPeriodMs = periodMs }, new ProcessingContext(journal.Add)).Success);
        var times = File.ReadLines(output).Skip(1).Select(line => line.Split(';')[1]).ToArray();
        Assert.Equal(rows + 2, times.Length);
        Assert.All(times.Take(rows), time => Assert.Equal("14:10:22.000", time));
        Assert.Equal("14:10:23.000", times[rows]);
        Assert.Single(journal, line => line.Contains("Предупреждение (input.csv)"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(10)]
    public void Explicit_fractions_including_duplicate_zero_are_preserved(int? periodMs)
    {
        using var dir = new TempDir();
        const string payload = ";1100000000000000;";
        string input = dir.Write("input.csv", ";0CFF0008;0CFF0009\n" + string.Join('\n',
            new[] { "14:10:22.000", "14:10:22.000", "14:10:22,010" }.Select(time => time + payload)));
        string output = dir.File("result.csv");
        var devices = DeviceFiles.LoadDevices(dir.Write("devices.dbc", TestData.TwoMessageDbc));
        Assert.True(new LogProcessingService().ProcessSingleFile(input, output, devices,
            new OutputSettings { MatrixCsvPeriodMs = periodMs }, new ProcessingContext()).Success);
        Assert.Equal(["14:10:22.000", "14:10:22.000", "14:10:22.010"],
            File.ReadLines(output).Skip(1).Select(line => line.Split(';')[1]));
    }

    [Fact]
    public void Converter_and_diagnostics_use_the_same_custom_period()
    {
        using var dir = new TempDir();
        var frames = LocarusDtcTests.Frames([new DtcCode(32770, 0)], 1);
        string payload = string.Join(';', frames.Select(frame => string.Concat(frame.Bytes.Select(b => b.ToString("X2")))));
        string input = dir.Write("input.csv", ";18FE2503;18FE2603;18FE2703\n" + string.Join('\n',
            Enumerable.Repeat("14:10:22;" + payload, 3)));
        string asc = dir.File("result.asc");
        Assert.True(new MatrixCsvToAscConverter().Convert(input, asc, new ProcessingContext(), 15).Success);
        var offsets = File.ReadLines(asc).Skip(3).Select(line => line.TrimStart().Split(' ')[0]).Distinct().ToArray();
        Assert.Equal(["0.000000", "0.015000", "0.030000"], offsets);
        var result = DtcAnalysisService.Analyze(input, matrixCsvPeriodMs: 15);
        Assert.Equal(["14:10:22.000", "14:10:22.015", "14:10:22.030"], result.Observations.Select(o => o.TimeText));
    }

    [RealFixtureFact("LOGER_TEST_DATA_ROOT")]
    public void Sample_file_first_data_row_parses()
    {
        string root = UserFixtureFiles.Root!;
        Assert.True(Directory.Exists(root), "Configured real fixture directory does not exist.");
        var files = UserFixtureFiles.Enumerate(root, ".csv")
            .Where(file => MatrixCsvLogParser.LooksLikeMatrixCsv(file)).ToArray();
        Assert.NotEmpty(files);
        foreach (string file in files)
        {
            string clock = FirstDataRow(file).Split(';')[0].Trim().Replace(',', '.');
            Assert.True(TimeOfDayParse.TryParse(clock, out var parsed), $"Unparsed first timestamp: {file}");
            Assert.Equal(TimeSpan.Parse(clock, System.Globalization.CultureInfo.InvariantCulture), parsed);
        }
    }

    private static string FirstDataRow(string path)
    {
        var encoding = LogFileEncoding.Detect(path);
        using var lines = LogFileReader.ReadLines(path, encoding).GetEnumerator();
        string? firstDataLine = MatrixCsvLogParser.FindHeader(lines)?.FirstDataLine;
        Assert.NotNull(firstDataLine);
        return firstDataLine;
    }

    private static string Matrix(int hour, int minute, int firstSecond, int[] counts)
        => ";0CFF0008;0CFF0009\n" + string.Join('\n', counts.SelectMany((count, i) =>
            Enumerable.Repeat(FormattableString.Invariant($"{hour:00}:{minute:00}:{firstSecond + i:00};1100000000000000;"), count)));
}
