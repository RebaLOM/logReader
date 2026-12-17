using logReader.Processing;

namespace logReader.Tests;

public class DbfSignalReviewTests
{
    private const string Dbf =
        "[START_MSG] Motor,291,8,2,1,S,\n" +
        "[START_SIGNALS] MLD_Actual_Speed,16,1,0,I,32767,-32768,1,-30000,1,rpm,custom,,\n" +
        "[START_SIGNALS] Torque,16,4,0,U,65535,0,0,5,-0.5,Nm,,,\n" +
        "[END_MSG]\n// Сохранить комментарий\n";
    private const string Header = "Данные рейса\n\n;123;124\n";
    private const string Frames =
        "12:00:00;FC7FFFFE00000000;\n12:00:01;E67FFFFF00000000;\n12:00:02;0680000000000000;\n";

    [Fact]
    public void Mixed_byte_orders_and_signs_are_reviewed_independently_and_copy_preserves_unrelated_data()
    {
        using var dir = new TempDir();
        string dbf = dir.Write("source.dbf", Dbf);
        string log = dir.Write("a.csv", Header + Frames);
        var messages = new List<string>();
        var review = DbfSignalReview.Scan(dbf, [log], OutputFilter.All, new ProcessingContext(messages.Add));
        Assert.Equal(2, review.Findings.Count);
        var speed = review.Findings.Single(f => f.Signed);
        Assert.Equal("int → uint", speed.Change);
        Assert.Equal("2742 → -62762", speed.Original);
        Assert.Equal("2742 → 2774", speed.Alternative);
        Assert.Equal(6, speed.Line);
        Assert.Contains(messages, m => m.Contains("0x123") && m.Contains("MLD_Actual_Speed")
            && m.Contains("int → uint") && m.Contains("2774"));
        var torque = review.Findings.Single(f => !f.Signed);
        Assert.Equal("uint → int", torque.Change);
        Assert.Equal("5,5 → 5", torque.Alternative);

        var selected = new HashSet<int> { speed.DefinitionLine };
        string copy = dir.File("copy.dbf");
        review.SaveCopy(copy, selected);
        Assert.Throws<IOException>(() => review.SaveCopy(dbf, selected));
        Assert.Equal(Dbf, File.ReadAllText(dbf));
        Assert.Equal(Dbf.Replace(",I,32767,-32768,", ",U,65535,0,"), File.ReadAllText(copy));
        Assert.False(DbfFile.Read(copy)[0].Signals[0].IsSigned);
        Assert.True(DbfFile.Read(dbf)[0].Signals[0].IsSigned);
        var edited = Assert.IsType<DynamicDevice>(Assert.Single(review.CreateDevices(selected)));
        Assert.All(edited.Instructions, field => Assert.False(field.SignedRaw));
        var original = Assert.IsType<DynamicDevice>(Assert.Single(review.CreateDevices(new HashSet<int>())));
        Assert.True(original.Instructions[0].SignedRaw);
        Assert.False(original.Instructions[1].SignedRaw);
        var reverse = new HashSet<int> { torque.DefinitionLine };
        review.SaveCopy(dir.File("reverse.dbf"), reverse);
        Assert.Contains(",I,32767,-32768,0,5,-0.5,Nm", File.ReadAllText(dir.File("reverse.dbf")));
    }

    [Fact]
    public void Choice_applies_to_the_whole_batch_even_before_evidence_appears()
    {
        using var dir = new TempDir();
        string dbf = dir.Write("source.dbf", Dbf);
        string[] logs = [dir.Write("a.csv", Header + "12:00:00;0680000000000000;\n"), dir.Write("b.csv", Header + Frames)];
        var filter = OutputFilter.From(null, new Dictionary<string, bool[]> { ["123"] = [true, false] });
        var review = DbfSignalReview.Scan(dbf, logs, filter, new ProcessingContext());
        var f = Assert.Single(review.Findings);
        Assert.Equal(logs[1], f.File);
        var devices = review.CreateDevices(new HashSet<int> { f.DefinitionLine });
        var output = Directory.CreateDirectory(dir.File("results")).FullName;
        var batch = new LogProcessingService().ProcessFolderBatch(logs, output, dbf, BatchOutputMode.PerInputFile,
            devices, new OutputSettings { Filter = filter }, new ProcessingContext());
        Assert.Equal(2, batch.Created);
        foreach (var path in Directory.GetFiles(output, "*.csv"))
            Assert.EndsWith(";2774", File.ReadLines(path).Last());
    }

    [Fact]
    public void No_cross_file_transitions_no_cyclic_counter_or_unrelated_jump_and_no_filtered_fields()
    {
        using var dir = new TempDir();
        string dbf = dir.Write("source.dbf", Dbf);
        string a = dir.Write("a.csv", Header + "12:00:00;FC7F000000000000;\n12:00:01;E67F000000000000;\n");
        string b = dir.Write("b.csv", Header + "12:00:00;0680000000000000;\n12:00:01;0580000000000000;\n");
        string other = dir.Write("other.csv", Header +
            "12:00:00;3075000000000000;\n12:00:01;3075000000000000;\n12:00:02;75E8000000000000;\n");
        Assert.Empty(DbfSignalReview.Scan(dbf, [a,b,other], OutputFilter.All, new()).Findings);
        var disabled = OutputFilter.From(new Dictionary<string, bool> { ["123"] = false }, null);
        Assert.Empty(DbfSignalReview.Scan(dbf, [dir.Write("off.csv", Header + Frames)], disabled, new()).Findings);
        string counter = dir.Write("counter.dbf", Dbf.Replace("16,1,0,I,32767,-32768", "8,1,0,U,255,0"));
        string cycles = dir.Write("cycles.csv", Header + string.Concat(Enumerable.Range(0, 512)
            .Select(i => $"12:00:00;{i % 256:X2}00000000000000;\n")));
        Assert.Empty(DbfSignalReview.Scan(counter, [cycles], OutputFilter.All, new()).Findings);
        Assert.Throws<OperationCanceledException>(() => DbfSignalReview.Scan(dbf, [a], OutputFilter.All,
            new ProcessingContext(cancellationToken: new CancellationToken(true))));
    }

    [Theory]
    [InlineData("log.trc", "1) 1.0 Rx 123 2 FC 7F\n2) 2.0 Rx 123 2 06 80\n3) 3.0 Rx 123 2 07 80\n")]
    [InlineData("log.asc", "base hex timestamps absolute\n0.1 1 123 Rx d 2 FC 7F\n0.2 1 123 Rx d 2 06 80\n0.3 1 123 Rx d 2 07 80\n")]
    [InlineData("log.txt", "2026.01.01 10:00:00.001 - 123 2 FC 7F\n2026.01.01 10:00:00.002 - 123 2 06 80\n2026.01.01 10:00:00.003 - 123 2 07 80\n")]
    [InlineData("log.csv", "1;10:00:00;123;1;252;127;0;0;0;0;0;0\n2;10:00:01;123;1;6;128;0;0;0;0;0;0\n3;10:00:02;123;1;7;128;0;0;0;0;0;0\n")]
    public void Other_log_formats_use_their_own_parsers(string file, string input)
    {
        using var dir = new TempDir();
        var result = DbfSignalReview.Scan(dir.Write("a.dbf", Dbf), [dir.Write(file, input)], OutputFilter.All, new());
        Assert.Equal("2764 → 2774", Assert.Single(result.Findings).Alternative);
    }
}
