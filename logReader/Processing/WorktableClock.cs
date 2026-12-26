using System.Globalization;
using System.Text.RegularExpressions;

namespace logReader.Processing;

// Каждый входной CSV имеет собственную начальную дату, в том числе при объединении.
internal sealed class WorktableClock
{
    private static readonly Regex DatePattern = new(@"(?<![0-9])(?:[0-9]{8}|[0-9]{4}-[0-9]{2}-[0-9]{2})(?![0-9])");
    private DateTime _date;
    private TimeSpan? _previous;

    private WorktableClock(DateTime date) => _date = date;

    public static WorktableClock? ForFile(string path, ProcessingContext context)
    {
        string file = Path.GetFileNameWithoutExtension(path);
        string folder = Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(path))) ?? "";
        var date = FindDate(file) ?? FindDate(folder);
        // Папки чёрного ящика имеют вид ГГММДД. Шестизначное имя файла — время.
        if (date == null && folder.Length == 6 && folder.All(char.IsAsciiDigit))
            date = FindDate("20" + folder);
        if (date.HasValue) return new WorktableClock(date.Value);

        context.Warn($"Предупреждение: для «{Path.GetFileName(path)}» не найдена дата в имени файла или папки. Формат даты Worktable не применён, исходный формат времени сохранён.");
        return null;
    }

    private static DateTime? FindDate(string name)
    {
        foreach (Match match in DatePattern.Matches(name))
            if (DateTime.TryParseExact(match.Value, match.Length == 8 ? "yyyyMMdd" : "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                return date;
        return null;
    }

    public string Format(TimeSpan time)
    {
        if (_previous is { } previous && previous - time > TimeSpan.FromHours(12))
            _date = _date.AddDays(1);
        _previous = time;
        // Worktable требует буквальную Z без перевода часов в другой часовой пояс.
        return _date.Add(time).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
    }
}
