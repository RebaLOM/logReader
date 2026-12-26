namespace logReader.Processing
{
    // pCAN .trc и CANfox/PCAN-View .txt → time-series.
    internal sealed class PCanLogProcessor
    {
        public ProcessingResult Process(
            string trcPath,
            List<Device> devices,
            string outputPath,
            OutputSettings settings,
            ProcessingContext context,
            LogFormatKind? format = null)
        {
            if (!File.Exists(trcPath)) return context.Fail($"Ошибка: файл не найден: {trcPath}");

            var composites = settings.Composites;
            var filter = settings.Filter;

            // Устройства кешируются в UI — сброс перед каждым прогоном.
            DeviceFiles.ResetState(devices);
            composites?.Reset();

            var encoding = LogFileEncoding.Detect(trcPath);
            bool isCanfox = format.HasValue
                ? format == LogFormatKind.CanfoxTxt
                : CanfoxLogParser.LooksLikeCanfoxLog(trcPath, encoding, context.CancellationToken);

            if (!isCanfox && TrcLogParser.ParseStartTime(trcPath, encoding) == null)
                context.Warn("Предупреждение: в .trc нет Start time — время в выводе как мс от начала записи.");

            var deviceByID = CanId.IndexDevices(devices, allowUntypedIds: true);

            // pCAN TRC — мс от начала записи; CANfox — время суток.
            var collector = new TimeSeriesCollector(
                CompositeOutput.WithComposites(devices, composites),
                filter,
                isCanfox ? TimeAxisKind.TimeOfDay : TimeAxisKind.Milliseconds,
                settings.CollectDtc ? settings.DtcTimeoutMs : null);

            Span<int> bytes = stackalloc int[Device.MaxDataLength];
            DateOnly? dtcFirstDate = null;
            try
            {
                foreach (var line in LogFileReader.ReadLines(trcPath, encoding, context.Slice(0, 0.8)))
                {
                    string id;
                    int parsedByteCount;
                    double timeVal;
                    double dtcTimeVal;
                    bool diagnosticOnly = false;

                    if (isCanfox)
                    {
                        if (!CanfoxLogParser.TryParseCanfoxFrameLine(line, out DateOnly date, out timeVal, out id, bytes, out parsedByteCount))
                        {
                            if (!settings.CollectDtc || !DtcFrameBoundary.TryCanfox(line, out date, out timeVal, out id)) continue;
                            diagnosticOnly = true;
                            parsedByteCount = 0;
                        }
                        dtcFirstDate ??= date;
                        dtcTimeVal = timeVal + (date.DayNumber - dtcFirstDate.Value.DayNumber);
                    }
                    else
                    {
                        if (!TrcLogParser.TryParseTrcFrameLine(line, out decimal timeMsRaw, out _, out id, out _, bytes, out parsedByteCount))
                        {
                            if (!settings.CollectDtc || !DtcFrameBoundary.TryTrc(line, out _, out timeMsRaw, out id)) continue;
                            diagnosticOnly = true;
                            parsedByteCount = 0;
                        }
                        timeVal = (double)timeMsRaw;
                        dtcTimeVal = timeVal;
                    }

                    collector.ObserveDtc(id, bytes[..parsedByteCount], dtcTimeVal);
                    if (diagnosticOnly) continue;
                    composites?.OnMessage(id, bytes, parsedByteCount);
                    CompositeOutput.EmitTriggered(composites, id, timeVal, collector, filter);

                    if (!deviceByID.TryGetValue(id, out Device? device)) continue;
                    if (!filter.IsDeviceEnabled(device.ID)) continue;

                    device.SetPayload(bytes[..parsedByteCount]);
                    device.Decode();
                    collector.Record(device, timeVal);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return context.Fail($"Ошибка чтения файла: {ex.Message}");
            }

            return TimeSeriesOutputWriter.Write(collector, outputPath, settings, "pCAN Log", context.Slice(0.8, 0.2));
        }
    }
}
