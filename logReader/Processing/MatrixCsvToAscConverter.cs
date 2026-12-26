namespace logReader.Processing
{
    internal sealed class MatrixCsvToAscConverter
    {
        public ProcessingResult Convert(string csvPath, string ascPath, ProcessingContext context, int? matrixCsvPeriodMs = null)
        {
            if (!File.Exists(csvPath))
                return context.Fail($"Ошибка: файл не найден: {csvPath}");

            try
            {
                var encoding = LogFileEncoding.Detect(csvPath);
                using var lines = LogFileReader.ReadLines(csvPath, encoding, context).GetEnumerator();
                var header = MatrixCsvLogParser.FindHeader(lines, cancellationToken: context.CancellationToken);
                if (header == null)
                    return context.Fail($"Ошибка: для конвертации нужен {LogFormatUiNames.Csv}, не {LogFormatUiNames.LegacyCsv}.");

                var period = MatrixCsvTiming.ResolvePeriod(csvPath, encoding, matrixCsvPeriodMs, context.CancellationToken);

                // В табличном CSV нет даты — берём дату изменения файла.
                DateTime fileDate = File.GetLastWriteTime(csvPath).Date;
                int frameCount = 0;
                int skippedCells = 0;
                bool hasData = false;

                SafeFileWriter.Write(ascPath, tmp =>
                {
                    using var writer = new StreamWriter(tmp, false, new System.Text.UTF8Encoding(false));
                    TimeSpan? baseTimeSpan = null;
                    TimeSpan? previousTime = null;
                    TimeSpan dayOffset = TimeSpan.Zero;
                    Span<int> msgBytes = stackalloc int[8];

                    var rows = MatrixCsvTiming.ReadRows(MatrixCsvLogParser.ReadDataLines(lines, header), period,
                        message => context.Warn("Предупреждение: " + message), context.CancellationToken);
                    foreach (var row in rows)
                    {
                        string[] parts = row.Line.Split(';');
                        TimeSpan absoluteTime = row.Time;
                        if (!baseTimeSpan.HasValue)
                        {
                            baseTimeSpan = absoluteTime;
                            VectorCanFdAscWriter.WriteHeader(writer, fileDate.Add(absoluteTime));
                        }

                        if (previousTime.HasValue && previousTime.Value - absoluteTime > TimeSpan.FromHours(12))
                            dayOffset += TimeSpan.FromDays(1);
                        previousTime = absoluteTime;
                        double offsetSec = (absoluteTime + dayOffset - baseTimeSpan.Value).TotalSeconds;

                        foreach (MatrixCsvColumn column in header.Columns)
                        {
                            if (column.ColumnIndex >= parts.Length)
                                continue;

                            string cell = parts[column.ColumnIndex];
                            if (MatrixCsvLogParser.IsCellEmpty(cell))
                                continue;

                            if (!MatrixCsvLogParser.TryParsePayloadHex(cell, msgBytes))
                            {
                                skippedCells++;
                                continue;
                            }

                            VectorCanFdAscWriter.WriteFrame(writer, offsetSec, "Rx", column.Id, msgBytes);
                            frameCount++;
                        }
                    }

                    hasData = baseTimeSpan.HasValue;
                    if (!hasData)
                        VectorCanFdAscWriter.WriteHeader(writer, DateTime.Today);
                }, cancellationToken: context.CancellationToken);

                if (!hasData)
                    context.Warn("Предупреждение: в CSV нет строк данных. Создан пустой ASC.");
                if (skippedCells > 0)
                    context.Warn($"Предупреждение: пропущено ячеек с невалидным hex: {skippedCells}.");

                context.Log($"Конвертация завершена. Записано кадров: {frameCount:N0}.");
                return ProcessingResult.Ok(ascPath, frameCount);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return context.Fail($"Ошибка конвертации: {ex.Message}");
            }
        }
    }
}
