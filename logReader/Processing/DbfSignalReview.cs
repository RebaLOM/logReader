using System.Globalization;
using System.Text;

namespace logReader.Processing;

internal sealed record DbfTypeFinding(int DefinitionLine, string Id, string Name, int Bits, bool Signed,
    string Unit, long Jumps, string File, long Line, string Original, string Alternative)
{
    public string Change => Signed ? "int → uint" : "uint → int";
    public string Details => $"0x{Id} · {Name} · {Change} · {Original} / {Alternative} {Unit} · " +
        $"переходов: {Jumps} · {Path.GetFileName(File)}, строка {Line}";
}

// Снимок DBF на один запуск. Решение привязано к строке определения, даже если
// имена совпадают, а один CAN ID описан несколькими блоками.
internal sealed class DbfSignalReview
{
    private readonly DbcDatabase _database;
    public IReadOnlyList<DbfTypeFinding> Findings { get; }

    private DbfSignalReview(DbcDatabase database, IReadOnlyList<DbfTypeFinding> findings)
        => (_database, Findings) = (database, findings);

    public static DbfSignalReview Scan(string dbfPath, IReadOnlyList<string> files, OutputFilter filter,
        ProcessingContext context)
    {
        context.ThrowIfCancellationRequested();
        var db = DbfFile.ReadDatabase(dbfPath);
        var tracked = new Dictionary<string, List<Tracker>>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in db.Messages.GroupBy(m => CanId.FrameKey(m.Id, m.IsExtended)))
        {
            var signals = group.SelectMany(m => m.Signals).ToList();
            if (signals.Count == 0) continue;
            var trackers = tracked[group.Key] = [];
            for (int i = 0; i < signals.Count; i++)
            {
                var s = signals[i];
                if (!filter.IsDeviceEnabled(group.Key) || !filter.IsParamEnabled(group.Key, i)
                    || s.Length < 2 || s.Factor == 0 || !double.IsFinite(s.Factor) || !double.IsFinite(s.Offset))
                    continue;
                string definition = db.Source!.Lines[s.DbfLineIndex!.Value];
                if (DbfLineParser.TryParseStartSignals(definition.Trim(), out var fields) && fields.Type is "I" or "U")
                    trackers.Add(new Tracker(group.Key, s));
            }
        }

        var all = tracked.Values.SelectMany(t => t).ToArray();
        if (all.Length == 0) return new(db, []);
        var paths = files.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        for (int i = 0; i < paths.Length; i++)
        {
            context.ThrowIfCancellationRequested();
            string path = paths[i];
            foreach (var tracker in all) tracker.BreakSequence();
            try
            {
                ScanFile(path, tracked, context.Slice((double)i / paths.Length, 1d / paths.Length,
                    $"Проверка DBF · {Path.GetFileName(path)}"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
            {
                context.Warn($"Предупреждение: проверка DBF для «{Path.GetFileName(path)}» не завершена. {ex.Message}");
            }
        }

        var findings = all.Select(t => t.Finding).OfType<DbfTypeFinding>().OrderByDescending(f => f.Jumps).ToArray();
        foreach (var item in findings)
            context.Warn($"Возможная ошибка в DBF «{Path.GetFileName(dbfPath)}» · {item.Details}");
        return new(db, findings);
    }

    private static void ScanFile(string path, Dictionary<string, List<Tracker>> tracked, ProcessingContext context)
    {
        var enc = LogFileEncoding.Detect(path);
        var kind = LogFormatDetector.Detect(path, enc, context.CancellationToken);
        if (kind == LogFormatKind.None) return;
        var bytes = new int[Device.MaxDataLength];
        long lineNumber = 0;
        void Observe(string id, int length)
        {
            if (!tracked.TryGetValue(id, out var fields) &&
                (kind == LogFormatKind.Asc || id.Length > 3 || !tracked.TryGetValue(id + "x", out fields))) return;
            if (fields.Count == 0) return;
            ulong low = 0;
            for (int k = 0; k < Math.Min(length, 8); k++)
                low |= (ulong)(byte)bytes[k] << (8 * k);
            foreach (var t in fields) t.Observe(bytes, low, length, path, lineNumber);
        }

        IEnumerable<string> Lines()
        {
            foreach (string line in LogFileReader.ReadLines(path, enc, context))
            {
                lineNumber++;
                yield return line;
            }
        }

        if (kind == LogFormatKind.MatrixCsv)
        {
            using var lines = Lines().GetEnumerator();
            var header = MatrixCsvLogParser.FindHeader(lines, cancellationToken: context.CancellationToken);
            if (header == null) return;
            foreach (string line in MatrixCsvLogParser.ReadDataLines(lines, header))
            {
                string[] cells = line.Split(';');
                if (!MatrixCsvLogParser.TryParseTimeCell(cells[0], out _)) continue;
                foreach (var col in header.Columns)
                {
                    if (col.ColumnIndex >= cells.Length || MatrixCsvLogParser.IsCellEmpty(cells[col.ColumnIndex])) continue;
                    Observe(col.Id, MatrixCsvLogParser.TryParsePayloadHex(cells[col.ColumnIndex], bytes.AsSpan(0, 8)) ? 8 : 0);
                }
            }
            return;
        }

        var asc = kind == LogFormatKind.Asc ? AscFileFormat.Read(path, enc) : AscFileFormat.Default;
        foreach (string line in Lines())
        {
            string id;
            int length;
            switch (kind)
            {
                case LogFormatKind.Trc:
                    if (TrcLogParser.TryParseTrcFrameLine(line, out _, out _, out id, out _, bytes, out length))
                        Observe(id, length);
                    break;
                case LogFormatKind.Asc:
                    if (AscLogParser.TryParseFrameLine(line, asc, out _, out id, bytes, out length))
                        Observe(id, length);
                    break;
                case LogFormatKind.CanfoxTxt:
                    if (CanfoxLogParser.TryParseCanfoxFrameLine(line, out _, out _, out id, bytes, out length))
                        Observe(id, length);
                    break;
                case LogFormatKind.StepCsv:
                    if (!StepCsvLogParser.TryParseAcceptedId(line, out id)) continue;
                    var parts = line.Split(';');
                    if (!string.IsNullOrWhiteSpace(parts[0]) &&
                        !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) continue;
                    Observe(id, StepCsvLogParser.TryParsePayload(parts, bytes) ? 8 : 0);
                    break;
            }
        }
    }

    private sealed class Tracker(string id, DbcSignal signal)
    {
        // При смене знаковости разница между двумя трактовками кода равна 2^N.
        // Сравниваем в кодах до масштабирования: знак Factor и Offset не меняют критерий.
        private readonly double _tolerance = Math.ScaleB(1, signal.Length) * 0.02;
        private readonly double _jump = Math.ScaleB(1, signal.Length) * 0.98;
        private readonly int _requiredBytes = BitMath.EnumerateSignalBits(signal.StartBit, signal.Length, signal.IsLittleEndian).Max() / 8 + 1;
        private double _previous, _previousAlt;
        private bool _hasPrevious, _nearby;
        private DbfTypeFinding? _first;
        private long _jumps, _introduced;
        private bool _pending;
        // У циклического счётчика новая трактовка просто переносит разрыв на полдиапазона.
        public DbfTypeFinding? Finding => _first != null && _jumps > 2 * _introduced
            ? _first with { Jumps = _jumps } : null;

        public void BreakSequence()
        {
            _hasPrevious = _nearby = false;
            _pending = false;
            if (_jumps == 0) _first = null;
        }

        public void Observe(int[] bytes, ulong low, int length, string path, long line)
        {
            if (length < _requiredBytes ||
                !BitExtractor.TryExtract(bytes, low, signal.StartBit, signal.Length, signal.IsLittleEndian, out ulong raw))
            {
                BreakSequence();
                return;
            }
            double signed = BitExtractor.SignExtend(raw, signal.Length);
            double current = signal.IsSigned ? signed : raw;
            double alt = signal.IsSigned ? raw : signed;
            double delta = Math.Abs(current - _previous);
            double altDelta = Math.Abs(alt - _previousAlt);
            bool nearby = _hasPrevious && altDelta <= _tolerance;
            if (_hasPrevious && delta <= _tolerance && altDelta >= _jump) _introduced++;
            // Требуем хотя бы ещё один близкий отсчёт до или после перехода.
            if (_pending && nearby) _jumps++;
            if (_pending && !nearby && _jumps == 0) _first = null;
            _pending = false;
            if (nearby && delta >= _jump)
            {
                _first ??= new DbfTypeFinding(signal.DbfLineIndex!.Value, id, signal.Name, signal.Length,
                    signal.IsSigned, signal.Unit, 1, path, line,
                    Pair(_previous, current), Pair(_previousAlt, alt));
                if (_nearby) _jumps++;
                else _pending = true;
            }
            _nearby = nearby;
            _previous = current;
            _previousAlt = alt;
            _hasPrevious = true;
        }

        private string Pair(double a, double b) =>
            $"{ValueFormatter.FormatCsv(a * signal.Factor + signal.Offset)} → {ValueFormatter.FormatCsv(b * signal.Factor + signal.Offset)}";

    }

    public List<Device> CreateDevices(IReadOnlySet<int> selected)
    {
        var messages = _database.Messages.Select(m => m.Clone()).ToList();
        foreach (var signal in messages.SelectMany(m => m.Signals))
        {
            if (!selected.Contains(signal.DbfLineIndex!.Value)) continue;
            signal.IsSigned = !signal.IsSigned;
            BitMath.ComputeRawRange(signal.Length, signal.IsSigned, out long min, out long max);
            (signal.Min, signal.Max) = DbcPhysicalValue.PhysicalBoundsFromRaw(min, max, signal.Factor, signal.Offset);
        }
        return DbcDevicesLoader.LoadDevicesFromMessages(messages);
    }

    public void SaveCopy(string destination, IReadOnlySet<int> selected)
    {
        // Меняем только три поля выбранных строк, включая границы исходного кода.
        var source = _database.Source!;
        var lines = source.Lines.ToArray();
        foreach (var f in Findings.Where(f => selected.Contains(f.DefinitionLine)))
        {
            var parts = lines[f.DefinitionLine].Split(',');
            BitMath.ComputeRawRange(f.Bits, !f.Signed, out long min, out long max);
            parts[4] = f.Signed ? "U" : "I";
            parts[5] = max.ToString(CultureInfo.InvariantCulture);
            parts[6] = min.ToString(CultureInfo.InvariantCulture);
            lines[f.DefinitionLine] = string.Join(',', parts);
        }
        string temp = SafeFileWriter.CreateTempPath(destination);
        try
        {
            File.WriteAllText(temp, string.Join(source.NewLine, lines), source.Encoding);
            File.Move(temp, destination); // Только новый файл, включая случай выбора исходной DBF.
        }
        finally { SafeFileWriter.TryDelete(temp); }
    }
}
