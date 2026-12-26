using logReader.Processing;

namespace logReader.Tests;

public sealed class ProcessingFeedbackTests
{
    private sealed class Capture : IProgress<ProcessingProgress>
    {
        public ProcessingProgress Last { get; private set; }
        public void Report(ProcessingProgress value) => Last = value;
    }

    [Fact]
    public void Nested_progress_keeps_file_and_stage_separate()
    {
        var progress = new Capture();
        var context = new ProcessingContext(progress: progress);
        var writing = context.FileSlice(1, 4, "a.trc", "read").Slice(.5, .5, "write");
        writing.ReportProgress(.5);
        Assert.Equal("write", progress.Last.Stage);
        Assert.Equal(new BatchItem(2, 4, "a.trc"), progress.Last.Item);
        Assert.Equal(.4375, progress.Last.Fraction);
    }

    [Fact]
    public void Levels_are_independent_of_words_and_plain_callbacks_still_receive_every_message()
    {
        var entries = new List<(ProcessingLevel, string)>();
        var context = new ProcessingContext { Journal = (level, message) => entries.Add((level, message)) };
        var file = context.FileSlice(0, 1, "a.trc", "read").Slice(0, .5);
        file.Log("Ошибка.trc");
        file.Warn("Unknown format");
        file.Fail("Busy");
        Assert.Equal([(ProcessingLevel.Info, "Ошибка.trc"), (ProcessingLevel.Warning, "Unknown format"),
            (ProcessingLevel.Error, "Busy")], entries);
        var text = new List<string>();
        var legacy = new ProcessingContext(text.Add).Slice(0, 1);
        legacy.Log("one");
        legacy.Warn("two");
        legacy.Fail("three");
        Assert.Equal(["one", "two", "three"], text);
    }
}
