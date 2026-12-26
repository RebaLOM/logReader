using ClosedXML.Excel;
using Microsoft.VisualBasic.FileIO;
using System.Text;

namespace logReader.Processing
{
    // Step-таблица («Шаг», «Время», параметры устройств) с построчной записью в CSV или XLSX.
    // До Complete() результат пишется во временный файл; Dispose без Complete удаляет его.
    // При заполнении листа Excel создаётся следующий (Log, Log_2, …) с той же шапкой.
    internal sealed class StepOutputWriter : IDisposable
    {
        private readonly string _outputPath;
        private readonly IReadOnlyList<OutputColumnGroup> _columns;
        private readonly IReadOnlyList<string> _preamble;
        private readonly bool _includeDeviceIdRow;
        private readonly bool _includeDtc;
        private readonly bool _autoIncludeDtc;
        private readonly bool _singleDtcColumn;
        private readonly DtcDisplayFormat _dtcDisplayFormat;
        private readonly ProcessingContext _context;
        private bool _hasDtcCodes;
        private readonly List<string> _row = new();
        private string? _csvTempPath;
        private StreamWriter? _csv;
        private string? _dtcTempPath;
        private StreamWriter? _dtcCsv;
        private XLWorkbook? _workbook;
        private IXLWorksheet? _sheet;
        private int _excelRow;
        private int _sheetPart = 1;
        private readonly string _sheetBaseName = "Log";

        public long RowsWritten { get; private set; }
        public int SheetCount { get; private set; }
        internal bool HasDtcColumns => _includeDtc || (_autoIncludeDtc && _hasDtcCodes);

        public StepOutputWriter(string outputPath, OutputFormat format, IReadOnlyList<OutputColumnGroup> columns, bool includeDeviceIdRow,
            bool includeDtc = false, bool autoIncludeDtc = false, DtcDisplayFormat dtcDisplayFormat = DtcDisplayFormat.Compact,
            ProcessingContext? context = null, IReadOnlyList<string>? preamble = null, bool singleDtcColumn = false)
        {
            _outputPath = outputPath;
            _columns = columns;
            _preamble = preamble ?? [];
            _includeDeviceIdRow = includeDeviceIdRow;
            _includeDtc = includeDtc;
            _autoIncludeDtc = autoIncludeDtc;
            _singleDtcColumn = singleDtcColumn;
            _dtcDisplayFormat = dtcDisplayFormat;
            _context = context ?? new ProcessingContext();

            try
            {
                if (format == OutputFormat.Xlsx)
                {
                    _workbook = new XLWorkbook();
                    StartNewSheet();
                    return;
                }

                _csvTempPath = SafeFileWriter.CreateTempPath(outputPath);
                _csv = new StreamWriter(_csvTempPath, false, CsvOutput.Encoding);
                foreach (string line in _preamble)
                    _csv.WriteLine(line);
                WriteCsvHeaders(includeDeviceIdRow);
                if (autoIncludeDtc && !includeDtc)
                {
                    _dtcTempPath = SafeFileWriter.CreateTempPath(outputPath);
                    _dtcCsv = new StreamWriter(_dtcTempPath, false, CsvOutput.Encoding);
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void WriteRow(int step, string time, DtcSnapshot? dtc = null)
        {
            if (!_hasDtcCodes && DtcOutput.HasCodes(dtc))
            {
                if (_workbook != null && _autoIncludeDtc && !_includeDtc && _singleDtcColumn)
                    FillEarlierDtcRows(_workbook);
                _hasDtcCodes = true;
            }
            if (_sheet != null)
            {
                if (_excelRow > ExcelLayoutBuilder.RowsPerSheet)
                    StartNewSheet();

                _sheet.Cell(_excelRow, 1).Value = step;
                _sheet.Cell(_excelRow, 2).Value = time;
                int col = 3;
                foreach (var group in _columns)
                    foreach (int idx in group.ParamIndexes)
                        ExcelLayoutBuilder.SetCellValue(_sheet.Cell(_excelRow, col++), group.Device, idx);
                if (HasDtcColumns) DtcOutput.WriteFields(_sheet, _excelRow, col, dtc, _dtcDisplayFormat, _singleDtcColumn);
                _excelRow++;
            }
            else
            {
                _row.Clear();
                _row.Add(step.ToString(System.Globalization.CultureInfo.InvariantCulture));
                // Колонка времени — как в логе (HH:mm:ss[.fff]), без замены точки на запятую.
                _row.Add(CsvOutput.Text(time));
                foreach (var group in _columns)
                    foreach (int idx in group.ParamIndexes)
                        _row.Add(group.Device.FormatValue(idx));
                if (_includeDtc) _row.AddRange(DtcOutput.Fields(dtc, _dtcDisplayFormat, _singleDtcColumn));
                CsvOutput.WriteRow(_csv!, _row);
                if (_dtcCsv != null) CsvOutput.WriteRow(_dtcCsv, DtcOutput.Fields(dtc, _dtcDisplayFormat, _singleDtcColumn));
            }

            RowsWritten++;
        }

        private void FillEarlierDtcRows(XLWorkbook workbook)
        {
            int column = 3 + _columns.Sum(group => group.ParamIndexes.Length);
            string emptyValue = DtcOutput.Fields(null, _dtcDisplayFormat, singleColumn: true).Single();
            foreach (var sheet in workbook.Worksheets)
            {
                int first = 1 + ExcelLayoutBuilder.HeaderRowCount(_includeDeviceIdRow)
                    + (sheet.Position == 1 ? _preamble.Count : 0);
                int last = sheet.Position == SheetCount ? _excelRow - 1 : ExcelLayoutBuilder.RowsPerSheet;
                if (first <= last)
                    sheet.Range(first, column, last, column).Value = emptyValue;
            }
        }

        public void Complete()
        {
            _context.ThrowIfCancellationRequested();
            if (_workbook != null)
            {
                SafeFileWriter.Write(_outputPath, tmp =>
                {
                    foreach (var ws in _workbook.Worksheets)
                    {
                        if (HasDtcColumns && !_includeDtc)
                            DtcOutput.WriteHeaders(ws, 3 + _columns.Sum(c => c.ParamIndexes.Length), _includeDeviceIdRow, false,
                                rowOffset: ws.Position == 1 ? _preamble.Count : 0, singleColumn: _singleDtcColumn);
                        ExcelLayoutBuilder.AutoFitColumns(ws);
                        ExcelLayoutBuilder.EnsureStepColumnMinWidth(ws);
                    }
                    _workbook.SaveAs(tmp);
                    _context.ThrowIfCancellationRequested();
                }, cancellationToken: _context.CancellationToken);
                return;
            }

            _csv!.Dispose();
            _csv = null;
            _dtcCsv?.Dispose();
            _dtcCsv = null;
            if (_dtcTempPath != null && HasDtcColumns)
            {
                CompleteAutomaticCsv();
                return;
            }
            _context.ThrowIfCancellationRequested();
            SafeFileWriter.Publish(_csvTempPath!, _outputPath);
            _csvTempPath = null;
        }

        public void Dispose()
        {
            _csv?.Dispose();
            _dtcCsv?.Dispose();
            SafeFileWriter.TryDelete(_csvTempPath);
            SafeFileWriter.TryDelete(_dtcTempPath);
            _workbook?.Dispose();
        }

        // Numeric CSV remains untouched if no DTC is found. Otherwise add the
        // spooled text fields after reading each complete (possibly multiline)
        // CSV record, so quoted parameter headings are preserved verbatim.
        private void CompleteAutomaticCsv()
        {
            string mergedPath = SafeFileWriter.CreateTempPath(_outputPath);
            try
            {
                using (var numeric = new StreamReader(_csvTempPath!, CsvOutput.Encoding))
                using (var diagnostics = new StreamReader(_dtcTempPath!, CsvOutput.Encoding))
                using (var merged = new StreamWriter(mergedPath, false, CsvOutput.Encoding))
                {
                    for (int i = 0; i < _preamble.Count; i++)
                        merged.WriteLine(numeric.ReadLine());

                    int recordIndex = 0;
                    int headerRows = _includeDeviceIdRow ? 2 : 1;
                    while (ReadCsvRecord(numeric) is { } record)
                    {
                        if ((recordIndex & 4095) == 0) _context.ThrowIfCancellationRequested();
                        merged.Write(record);
                        merged.Write(CsvOutput.Delimiter);
                        if (recordIndex < headerRows)
                            merged.Write(string.Join(CsvOutput.Delimiter, recordIndex == headerRows - 1
                                ? DtcOutput.GetHeaders(_singleDtcColumn) : Enumerable.Repeat("", DtcOutput.GetHeaders(_singleDtcColumn).Length)));
                        else
                            merged.Write(diagnostics.ReadLine() ?? throw new InvalidDataException("Нарушено соответствие строк DTC."));
                        merged.WriteLine();
                        recordIndex++;
                    }
                }
                _context.ThrowIfCancellationRequested();
                SafeFileWriter.Publish(mergedPath, _outputPath);
                SafeFileWriter.TryDelete(_csvTempPath);
                _csvTempPath = null;
            }
            finally { SafeFileWriter.TryDelete(mergedPath); }
        }

        private static string? ReadCsvRecord(StreamReader reader)
        {
            var record = new StringBuilder();
            bool quoted = false;
            while (reader.Read() is var value && value >= 0)
            {
                char current = (char)value;
                if (current == '"')
                {
                    record.Append(current);
                    if (quoted && reader.Peek() == '"') record.Append((char)reader.Read());
                    else quoted = !quoted;
                    continue;
                }
                if (!quoted && current is '\r' or '\n')
                {
                    if (current == '\r' && reader.Peek() == '\n') reader.Read();
                    return record.ToString();
                }
                record.Append(current);
            }
            return record.Length == 0 ? null : record.ToString();
        }

        private void StartNewSheet()
        {
            string name = ExcelLayoutBuilder.SheetNameForPart(_sheetBaseName, _sheetPart);
            _sheet = _workbook!.Worksheets.Add(name);
            int preambleRows = _sheetPart == 1 ? _preamble.Count : 0;
            for (int i = 0; i < preambleRows; i++)
            {
                string[] fields = ReadPreambleFields(_preamble[i]);
                for (int j = 0; j < fields.Length; j++)
                    if (fields[j].Length > 0)
                        _sheet.Cell(i + 1, j + 1).Value = fields[j];
            }
            _excelRow = ExcelLayoutBuilder.BuildStepLogHeaders(_sheet, _columns, _includeDeviceIdRow, preambleRows);
            if (_includeDtc)
                DtcOutput.WriteHeaders(_sheet, 3 + _columns.Sum(c => c.ParamIndexes.Length), _includeDeviceIdRow, false, preambleRows, _singleDtcColumn);
            SheetCount = _sheetPart;
            _sheetPart++;
        }

        private static string[] ReadPreambleFields(string line)
        {
            if (line.Contains('"'))
            {
                using var parser = new TextFieldParser(new StringReader(line)) { TrimWhiteSpace = false };
                parser.SetDelimiters(CsvOutput.Delimiter.ToString());
                try
                {
                    if (parser.ReadFields() is { } fields)
                        return fields;
                }
                catch (MalformedLineException)
                {
                    // Сохраняем исходный текст, если кавычки в шапке использованы вне правил CSV.
                }
            }

            return line.Split(CsvOutput.Delimiter);
        }

        private void WriteCsvHeaders(bool includeDeviceIdRow)
        {
            // «Шаг»/«Время» всегда в строке с именами параметров; строка ID — только CAN ID.
            if (includeDeviceIdRow)
            {
                var idRow = new List<string> { "", "" };
                foreach (var group in _columns)
                {
                    idRow.Add(CsvOutput.Text(group.Device.ID));
                    for (int i = 1; i < group.ParamIndexes.Length; i++)
                        idRow.Add("");
                }
                if (_includeDtc) idRow.AddRange(Enumerable.Repeat("", DtcOutput.GetHeaders(_singleDtcColumn).Length));
                CsvOutput.WriteRow(_csv!, idRow);
            }

            var headerRow = new List<string> { "Шаг", "Время" };
            foreach (var group in _columns)
                headerRow.AddRange(group.Headers.Select(CsvOutput.Text));
            if (_includeDtc) headerRow.AddRange(DtcOutput.GetHeaders(_singleDtcColumn));
            CsvOutput.WriteRow(_csv!, headerRow);
        }
    }
}
