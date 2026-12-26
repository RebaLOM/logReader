namespace logReader.Processing
{
    internal enum ProcessingLevel { Info, Warning, Error, Success }
    internal readonly record struct BatchItem(int Index, int Count, string Name);

    public readonly record struct ProcessingProgress(string? Stage, double Fraction)
    {
        internal BatchItem? Item { get; init; }
    }

    // Журнал, прогресс и отмена для длительных операций; дочерний контекст отображает
    // прогресс своей части (например, одного файла пакета) в общий диапазон.
    public sealed class ProcessingContext
    {
        private readonly Action<string>? _log;
        private readonly IProgress<ProcessingProgress>? _progress;
        private readonly double _from;
        private readonly double _span;
        private readonly string? _stage;

        public ProcessingContext(
            Action<string>? log = null,
            IProgress<ProcessingProgress>? progress = null,
            CancellationToken cancellationToken = default)
            : this(log, progress, 0, 1, null, cancellationToken)
        {
        }

        private ProcessingContext(
            Action<string>? log,
            IProgress<ProcessingProgress>? progress,
            double from,
            double span,
            string? stage,
            CancellationToken cancellationToken)
        {
            _log = log;
            _progress = progress;
            CancellationToken = cancellationToken;
            _from = from;
            _span = span;
            _stage = stage;
        }

        public CancellationToken CancellationToken { get; }

        internal Action<ProcessingLevel, string>? Journal { get; init; }
        private BatchItem? Item { get; init; }

        private void Report(ProcessingLevel level, string message)
        {
            if (Journal != null) Journal(level, message);
            else _log?.Invoke(message);
        }

        public void Log(string message) => Report(ProcessingLevel.Info, message);
        internal void Warn(string message) => Report(ProcessingLevel.Warning, message);
        internal void Error(string message) => Report(ProcessingLevel.Error, message);

        public ProcessingResult Fail(string error)
        {
            Error(error);
            return ProcessingResult.Fail(error);
        }

        public void ThrowIfCancellationRequested() => CancellationToken.ThrowIfCancellationRequested();

        public void ReportProgress(double fraction)
            => _progress?.Report(new ProcessingProgress(_stage, _from + _span * Math.Clamp(fraction, 0, 1)) { Item = Item });

        // Часть [from, from + span] текущего диапазона прогресса.
        public ProcessingContext Slice(double from, double span, string? stage = null)
            => new(_log, _progress, _from + _span * from, _span * span, stage ?? _stage, CancellationToken)
                { Journal = Journal, Item = Item };

        // Aggregated TRC and CSV readers may have their own set of source files.
        internal ProcessingContext FileSlice(int index, int count, string name, string stage)
            => new(_log, _progress, _from + _span * ((double)index / count), _span * (1.0 / count),
                stage, CancellationToken) { Journal = Journal, Item = new(index + 1, count, name) };
    }

    public sealed record ProcessingResult(bool Success, string? OutputPath, long RowsWritten, string? Error)
    {
        public static ProcessingResult Ok(string outputPath, long rows) => new(true, outputPath, rows, null);

        public static ProcessingResult Fail(string error) => new(false, null, 0, error);
    }

    public sealed class OutputSettings
    {
        public OutputFormat Format { get; init; } = OutputFormat.Csv;
        public OutputFilter Filter { get; init; } = OutputFilter.All;
        internal string? CompositesSourcePath { get; init; }
        public CompositeRuntime? Composites { get; init; }
        public bool IncludeDeviceIdHeaderRow { get; init; }
        public bool UseWorktableDate { get; init; }
        public bool IncludeSignalDescriptions { get; init; } = true;
        public int? MatrixCsvPeriodMs { get; init; }
        public bool IncludeDtc { get; init; }
        public bool AutoIncludeDtc { get; init; } = true;
        public bool SingleDtcColumn { get; init; } = true;
        public DtcDisplayFormat DtcDisplayFormat { get; init; } = DtcDisplayFormat.Compact;
        public double DtcTimeoutMs { get; init; } = 2000;
        public DstConnectOptions DstConnect { get; init; } = new();

        public bool HasComposites => Composites != null && !Composites.IsEmpty;
        internal bool CollectDtc => IncludeDtc || AutoIncludeDtc;
    }
}
