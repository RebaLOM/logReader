using System.Text;

namespace logReader.Processing;

internal readonly record struct MatrixCsvTimedRow(string Line, TimeSpan Time, bool HasFraction);

internal static class MatrixCsvTiming
{
    internal const int MaximumPeriodMs = 1000;
    private const int MinimumCompleteSeconds = 5;
    private const int SampleSeconds = 25;
    private const int SampleLineLimit = 4096;

    internal static int? ResolvePeriod(int? requestedPeriodMs, IEnumerable<string> lines, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (requestedPeriodMs is int period)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(period, 1, nameof(requestedPeriodMs));
            ArgumentOutOfRangeException.ThrowIfGreaterThan(period, MaximumPeriodMs, nameof(requestedPeriodMs));
            return period;
        }

        long previous = -2, current = -1;
        int rows = 0, sampled = 0, matches10Ms = 0, matches20Ms = 0;
        foreach (string line in lines.Take(SampleLineLimit))
        {
            token.ThrowIfCancellationRequested();
            if (!TryReadRow(line, out var row)) continue;
            if (row.HasFraction) return null;

            long second = row.Time.Ticks / TimeSpan.TicksPerSecond;
            if (second == current)
            {
                rows++;
                continue;
            }

            if (IsNextSecond(previous, current) && IsNextSecond(current, second))
            {
                if (rows is >= 90 and <= 100) matches10Ms++;
                if (rows is >= 45 and <= 50) matches20Ms++;
                if (++sampled == SampleSeconds) break;
            }
            previous = current;
            current = second;
            rows = 1;
        }

        // Первая и последняя группы могут быть обрезаны. Допускаем редкие пропуски строк.
        if (sampled < MinimumCompleteSeconds) return null;
        if (matches10Ms * 5 >= sampled * 4) return 10;
        if (matches20Ms * 5 >= sampled * 4) return 20;
        return null;
    }

    internal static int? ResolvePeriod(string path, Encoding encoding, int? requestedPeriodMs, CancellationToken token)
    {
        if (requestedPeriodMs.HasValue) return ResolvePeriod(requestedPeriodMs, [], token);

        using var sample = LogFileReader.ReadLines(path, encoding).GetEnumerator();
        var header = MatrixCsvLogParser.FindHeader(sample, cancellationToken: token);
        return header == null ? null : ResolvePeriod(null, MatrixCsvLogParser.ReadDataLines(sample, header), token);
    }

    internal static IEnumerable<MatrixCsvTimedRow> ReadRows(IEnumerable<string> lines, int? periodMs,
        Action<string> warn, CancellationToken token)
    {
        int maxRows = periodMs is int period ? (MaximumPeriodMs - 1) / period + 1 : 1;
        var pending = new List<MatrixCsvTimedRow>(maxRows);
        long currentSecond = -1;
        bool preserveTime = false, warned = false;
        foreach (string line in lines)
        {
            token.ThrowIfCancellationRequested();
            if (!TryReadRow(line, out var row)) continue;

            long second = row.Time.Ticks / TimeSpan.TicksPerSecond;
            if (second != currentSecond)
            {
                foreach (var ready in ApplyPeriod(pending, periodMs.GetValueOrDefault()))
                    yield return ready;
                pending.Clear();
                currentSecond = second;
                preserveTime = false;
            }

            if (!preserveTime && !row.HasFraction && pending.Count < maxRows)
            {
                pending.Add(row);
                continue;
            }

            if (!preserveTime)
            {
                if (!row.HasFraction && !warned)
                {
                    warn(periodMs is int step
                        ? $"Некоторые секунды содержат слишком много строк для шага {step} мс. Для этих строк сохранено исходное время."
                        : "Шаг записи матричного CSV определить не удалось. Повторяющиеся метки сохранены. Шаг можно задать в параметрах сохранения.");
                    warned = true;
                }

                // Не переносим синтетическое время в следующую секунду. Буфер ограничен одним интервалом.
                foreach (var ready in pending)
                    yield return ready;
                pending.Clear();
                preserveTime = true;
            }
            yield return row;
        }

        token.ThrowIfCancellationRequested();
        foreach (var ready in ApplyPeriod(pending, periodMs.GetValueOrDefault()))
            yield return ready;
    }

    private static IEnumerable<MatrixCsvTimedRow> ApplyPeriod(List<MatrixCsvTimedRow> rows, int periodMs)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            yield return row with { Time = row.Time.Add(TimeSpan.FromMilliseconds(i * periodMs)) };
        }
    }

    private static bool TryReadRow(string line, out MatrixCsvTimedRow row)
    {
        row = default;
        int delimiter = line.IndexOf(';');
        if (delimiter <= 0) return false;
        string timeCell = line[..delimiter].Trim();
        if (!MatrixCsvLogParser.TryParseTimeCell(timeCell, out TimeSpan time)) return false;
        int fractionStart = timeCell.AsSpan().IndexOfAny('.', ',');
        row = new(line, time, fractionStart >= 0 && fractionStart < timeCell.Length - 1);
        return true;
    }

    private static bool IsNextSecond(long from, long to)
        => from >= 0 && (to == from + 1 || (from == 86399 && to == 0));
}
