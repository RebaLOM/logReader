namespace logReader.UI;

internal enum DtcInclusionMode
{
    Auto,
    Always,
    Never
}

internal sealed record DisplaySettings
{
    public Dictionary<string, int>? DiagnosticWidths { get; init; }
    public bool ReduceMotion { get; init; }
    public bool FollowWindows { get; init; }
    public bool CompactLayout { get; init; }
    public bool SingleDtcColumn { get; init; }
    public DtcDisplayFormat DtcFormat { get; init; } = DtcDisplayFormat.Compact;
    public DtcInclusionMode DtcInclusion { get; init; } = DtcInclusionMode.Auto;
    public int? MatrixCsvPeriodMs { get; init; }
    public bool UseWorktableDate { get; init; }
    public bool IncludeSignalDescriptions { get; init; } = true;

    internal DisplaySettings Normalized()
        => this with
        {
            DtcFormat = Enum.IsDefined(DtcFormat) ? DtcFormat : DtcDisplayFormat.Compact,
            DtcInclusion = Enum.IsDefined(DtcInclusion) ? DtcInclusion : DtcInclusionMode.Auto,
            MatrixCsvPeriodMs = MatrixCsvPeriodMs is >= 1 and <= MatrixCsvTiming.MaximumPeriodMs ? MatrixCsvPeriodMs : null
        };
}
