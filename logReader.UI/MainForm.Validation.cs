namespace logReader.UI;

public partial class MainForm
{
    private int _descriptionVersion;
    private bool _loadingDescription;
    private string? _lastProbedInput;

    private Task _descriptionRead = Task.CompletedTask;
    private CancellationTokenSource? _descriptionCancellation;
    private string? _descriptionError;
    private bool _descriptionChanged;
    private string _selectionFormats = "";
    private string? _sourceIssue;
    private CancellationTokenSource? _pathCheck;
    private int _compositeCount;
    private int _compositeVersion;
    private string? _compositeIssue;
    private bool _readingComposites;
    private Button _clearDescription = null!;

    // The preview and an immediate Process click share one read. A synchronous
    // workbook parser can finish in isolation after its requester goes away.
    private void StartDescription(string path, bool resetFilters = true)
    {
        _descriptionCancellation?.Cancel();
        _descriptionCancellation?.Dispose();
        _descriptionCancellation = new();
        _descriptionRead = ReadDescriptionAsync(path, resetFilters, _descriptionCancellation.Token);
    }

    private async Task ReadDescriptionAsync(string path, bool resetFilters, CancellationToken token)
    {
        int version = ++_descriptionVersion;
        _devicesCache = new(DeviceFiles.LoadDevices);
        if (resetFilters) ResetFilters();
        _descriptionChanged = false;
        _descriptionError = path.Length > 0 && !IsDescriptionFile(path) ? "Нужен XLSX, DBC или DBF" : null;
        _loadingDescription = IsDescriptionFile(path);
        buttonDevicesCreateOrAdd.Text = "Создать...";
        _clearDescription.Enabled = !IsBusy && path.Length != 0;
        _sourceFilesToolTip.SetToolTip(textBoxDevices, path);
        UpdateFilterLabel();
        if (!_loadingDescription) return;
        labelFilterStatus.Text = "Загрузка описания…";
        try
        {
            if (resetFilters) await Task.Delay(130, token);
            var cache = await Task.Run(() =>
            {
                if (!File.Exists(path)) return null;
                var loaded = new CachedFile<List<Device>>(DeviceFiles.LoadDevices);
                loaded.Get(path);
                return loaded;
            }, token).WaitAsync(token);
            if (version != _descriptionVersion || token.IsCancellationRequested) return;
            if (cache == null) { _descriptionError = "Файл описания не найден"; return; }
            _devicesCache = cache;
            if (!resetFilters) EnsureFiltersMatchDevices();
            if (cache.Value!.Count == 0) _descriptionError = "Описание не содержит устройств";
            else if (!IsBusy) NotifySession($"Загружено устройств: {cache.Value.Count}");
            buttonDevicesCreateOrAdd.Text = "Редактор";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (version != _descriptionVersion || token.IsCancellationRequested) return;
            _descriptionError = "Не удалось прочитать описание";
            buttonDevicesCreateOrAdd.Text = "Редактор";
            Report(ProcessingLevel.Error, $"Ошибка загрузки файла посылок: {ex.Message}");
        }
        finally
        {
            if (version == _descriptionVersion && !IsDisposed)
            {
                _loadingDescription = false;
                UpdateFilterLabel();
                RefreshWorkspaceSummary();
            }
        }
    }

    private async Task<List<Device>?> GetDescriptionAsync()
    {
        string path = textBoxDevices.Text.Trim();
        if (!_loadingDescription && !_devicesCache.IsCurrent(path))
        {
            if (_cachedDevices != null) Report(ProcessingLevel.Info, $"Файл изменён на диске и перечитан: {Path.GetFileName(path)}");
            StartDescription(path, false);
        }
        int version = _descriptionVersion;
        if (!_descriptionRead.IsCompleted)
        {
            var pending = _descriptionRead;
            var ready = await RunBusyOperationAsync<List<Device>>("Чтение описания", async (_, token) =>
            {
                await pending.WaitAsync(token);
                return version == _descriptionVersion ? _cachedDevices : null;
            });
            if (ready == null || _closeWhenIdle || IsDisposed) return null;
        }
        if (version != _descriptionVersion || _cachedDevices == null) return null;
        _devicesCache.ReplayWarnings(message => Report(ProcessingLevel.Warning, message));
        return _cachedDevices;
    }

    private async void CheckChangedDescription()
    {
        if (!_workspaceReady || IsBusy || _loadingDescription || _cachedDevices == null || _descriptionChanged) return;
        var cache = _devicesCache;
        string path = textBoxDevices.Text.Trim();
        bool current = await Task.Run(() => cache.IsCurrent(path)).ConfigureAwait(false);
        if (!current) PostPreview(() =>
        {
            if (cache != _devicesCache || IsBusy) return;
            _descriptionChanged = true;
            buttonOpenOutput.Visible = false;
            NotifySession("Описание изменено на диске", true);
            RefreshWorkspaceSummary();
        });
    }

    private Task _compositeRead = Task.CompletedTask;
    private void PreviewComposites() => _compositeRead = ReadCompositesAsync();

    private async Task<bool> WaitForCompositesAsync()
    {
        string path = textBoxComposites.Text.Trim();
        if (path.Length == 0) return true;
        if (!_readingComposites && !_compositesCache.IsCurrent(path)) PreviewComposites();
        int version = _compositeVersion;
        if (!_compositeRead.IsCompleted)
        {
            Task pending = _compositeRead;
            var completed = await RunBusyOperationAsync<object>("Чтение составных параметров", async (_, token) =>
            {
                await pending.WaitAsync(token);
                return new object();
            });
            if (completed == null || _closeWhenIdle || IsDisposed) return false;
        }
        if (version != _compositeVersion) return false;
        if (_compositeIssue == null && _compositesCache.IsCurrent(path)) return true;
        Report(ProcessingLevel.Error, "Ошибка: " + (_compositeIssue ?? "файл составных параметров изменился при чтении."));
        return false;
    }

    private async Task ReadCompositesAsync()
    {
        int version = ++_compositeVersion;
        string path = textBoxComposites.Text.Trim();
        _compositesCache = new(path => DeviceFiles.LoadComposites(path));
        _compositeCount = 0;
        _compositeIssue = null;
        _readingComposites = path.Length != 0;
        buttonCompositesCreateOrAdd.Text = "Создать .xlsx";
        if (!_readingComposites) return;
        try
        {
            await Task.Delay(160);
            if (version != _compositeVersion) return;
            var cache = await Task.Run(() =>
            {
                if (!File.Exists(path) || !Path.GetExtension(path).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
                    return null;
                var loaded = new CachedFile<CompositeRuntime>(p => DeviceFiles.LoadComposites(p));
                loaded.Get(path);
                return loaded;
            });
            if (version != _compositeVersion || IsDisposed) return;
            if (cache == null) _compositeIssue = "Проверьте файл составных параметров";
            else
            {
                _compositesCache = cache;
                _compositeCount = cache.Value!.Blocks.Sum(b => b.Headers.Length);
                buttonCompositesCreateOrAdd.Text = "Редактор";
            }
        }
        catch (Exception ex)
        {
            if (version != _compositeVersion || IsDisposed) return;
            _compositeIssue = "Ошибка составных параметров";
            Report(ProcessingLevel.Error, $"Ошибка загрузки составных параметров: {ex.Message}");
        }
        finally
        {
            if (version == _compositeVersion && !IsDisposed)
            {
                _readingComposites = false;
                RefreshWorkspaceSummary();
            }
        }
    }

    // A window can close while a network path is being probed. Do not retain or
    // post through the STA synchronization context after its message loop exits.
    private void PostPreview(Action update)
    {
        if (!IsHandleCreated || IsDisposed || Disposing) return;
        try { BeginInvoke(() => { if (!IsDisposed && !Disposing) update(); }); }
        catch (InvalidOperationException) when (!IsHandleCreated || IsDisposed || Disposing) { }
    }

    private void CancelPathCheck()
    {
        _probeVersion++;
        _pathCheck?.Cancel();
        _pathCheck?.Dispose();
        _pathCheck = null;
    }

    private static string? CheckSource(string input, bool folder, string[] selected, LogFormatKind formats, CancellationToken token)
    {
        if (input.Length == 0) return null;
        if (folder && formats == LogFormatKind.None) return "Выберите форматы логов";
        try
        {
            if (folder)
            {
                foreach (string file in LogFolderScanner.EnumerateSupportedLogFiles(input))
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        if ((LogFormatDetector.Detect(file, cancellationToken: token) & formats) != 0) return null;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
                return "В папке нет подходящих логов";
            }
            if (selected.Length != 0)
            {
                foreach (string file in selected)
                {
                    token.ThrowIfCancellationRequested();
                    if (!File.Exists(file)) return "Один из файлов недоступен";
                }
                return null;
            }
            if (!File.Exists(input)) return "Источник не найден";
            return LogFormatDetector.Detect(input, cancellationToken: token) == LogFormatKind.None
                ? "Формат лога не распознан" : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return "Не удалось прочитать источник";
        }
    }

    private async void ProbePaths()
    {
        CancelPathCheck();
        int version = _probeVersion;
        string input = textBoxCanLog.Text.Trim(), output = textBoxOutput.Text.Trim();
        string devices = textBoxDevices.Text.Trim(), composite = textBoxComposites.Text.Trim();
        var selected = _selectedLogFiles;
        var format = _saveOptions.OutputFormat;
        var formats = _saveOptions.FolderFormatFilter;
        _selectionFormats = selected.Length == 0
            ? string.Join(" · ", Enum.GetValues<LogFormatKind>()
                .Where(kind => kind != LogFormatKind.All && (formats & kind) != 0).Select(LogFormatUiNames.GetLabel))
            : string.Join(" · ", selected.Select(p => Path.GetExtension(p).TrimStart('.').ToUpperInvariant()).Distinct());
        _probing = input.Length > 0 || output.Length > 0;
        if (!string.Equals(input, _lastProbedInput, StringComparison.Ordinal))
        {
            _sourceExists = _folder = false;
            _lastProbedInput = input;
        }
        _sourceSize = "";
        _outputIssue = _sourceIssue = null;
        if (!_probing || IsBusy) { _probing = false; return; }
        _pathCheck = new();
        var token = _pathCheck.Token;
        try
        {
            await Task.Delay(100, token).ConfigureAwait(false);
            // ConfigureAwait(false) resumes the delayed check off the UI thread.
            token.ThrowIfCancellationRequested();
            bool folder = selected.Length == 0 && Directory.Exists(input);
            string? sourceIssue = CheckSource(input, folder, selected, formats, token);
            bool exists = input.Length > 0 && sourceIssue == null;
            string size = "";
            if (exists && !folder)
            {
                try
                {
                    long bytes = selected.Length == 0 ? new FileInfo(input).Length : selected.Sum(p => new FileInfo(p).Length);
                    size = bytes < 1024 * 1024 ? $"  ·  {bytes / 1024d:N1} КБ" : $"  ·  {bytes / 1048576d:N1} МБ";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            token.ThrowIfCancellationRequested();
            string? outputIssue = CheckDestination(output, folder || selected.Length > 0, format, input, devices, composite);
            PostPreview(() =>
            {
                if (version != _probeVersion) return;
                (_folder, _sourceExists, _sourceSize, _outputIssue) = (folder, exists, size, outputIssue);
                _sourceIssue = sourceIssue;
                _probing = false;
                RefreshWorkspaceSummary();
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            PostPreview(() =>
            {
                if (version != _probeVersion) return;
                _sourceExists = _probing = false;
                _sourceIssue = "Ошибка проверки источника";
                _sourceFilesToolTip.SetToolTip(textBoxCanLog, ex.Message);
                RefreshWorkspaceSummary();
            });
        }
    }

    internal static string? CheckDestination(string output, bool batch, OutputFormat format, params string[] inputs)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        try
        {
            if (batch)
            {
                if (Directory.Exists(output)) return null;
                if (File.Exists(output) || Path.GetExtension(output).ToLowerInvariant() is ".csv" or ".xlsx")
                    return "Нужна папка результатов";
                // Batch processing creates missing directories. Never create them in a preview.
                var dir = new DirectoryInfo(output);
                while (dir != null && !dir.Exists)
                {
                    if (File.Exists(dir.FullName) || dir.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                        return "Недопустимый путь папки";
                    dir = dir.Parent;
                }
                return dir == null ? "Диск недоступен" : null;
            }
            if (Directory.Exists(output) || Path.EndsInDirectorySeparator(output)) return "Укажите имя файла";
            var target = Path.GetFullPath(EnsureOutputPathMatchesFormat(output, format));
            if (Path.GetFileName(target).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return "Недопустимое имя файла";
            if (!Directory.Exists(Path.GetDirectoryName(target))) return "Папка не найдена";
            foreach (string input in inputs)
                if (!string.IsNullOrWhiteSpace(input) && target.Equals(Path.GetFullPath(input), StringComparison.OrdinalIgnoreCase))
                    return "Совпадает с исходным файлом";
            if (Directory.Exists(target)) return "Укажите имя файла";
            return DescribeWriteBlock(target);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        { return "Проверьте путь результата"; }
    }

    private static bool CanDrop(string[] paths) => paths.Length == 1 && Directory.Exists(paths[0])
        || paths.Length > 0 && paths.All(path => Path.GetExtension(path).ToLowerInvariant() is ".csv" or ".trc" or ".txt" or ".asc");

    private void ConfigureSource()
    {
        textBoxCanLog.PlaceholderText = "Файл, несколько файлов или папка";
        textBoxDevices.PlaceholderText = "Описание XLSX, DBC или DBF";
        textBoxComposites.PlaceholderText = "Необязательно";
        textBoxOutput.PlaceholderText = "Файл или папка результатов";
        foreach (var target in new Control[] { _sourceCard, _sourceCard.Controls[0], _sourceName, _sourceInfo, _dropHint })
        {
            target.AllowDrop = true;
            target.DragEnter += SourceDragEnter;
            target.DragDrop += SourceDragDrop;
            target.DragLeave += (_, _) => _sourceCard.Highlight(false);
        }
        textBoxCanLog.DragLeave += (_, _) => _sourceCard.Highlight(false);
        _sessionPage.DragLeave += (_, _) => _sourceCard.Highlight(false);
        _sourceName.DoubleClick += (_, _) => EditSelection();
        textBoxCanLog.DoubleClick += (_, _) => EditSelection();
        textBoxCanLog.KeyDown += (_, e) =>
        {
            if (e.Alt && e.KeyCode == Keys.Down) { EditSelection(); e.SuppressKeyPress = true; }
        };
    }

    private void EditSelection()
    {
        if (IsBusy || _selectedLogFiles.Length == 0) return;
        using var dialog = new Form { Text = "Файлы для обработки", ClientSize = new Size(740, 410),
            MinimumSize = new Size(460, 300), StartPosition = FormStartPosition.CenterParent, Padding = new Padding(16) };
        var list = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, HorizontalScrollbar = true,
            AccessibleName = "Отмеченные файлы останутся в сеансе" };
        foreach (var path in _selectedLogFiles) list.Items.Add(path, true);
        var ok = new Button { Text = "Применить", AutoSize = true, Height = 34, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Отмена", AutoSize = true, Height = 34, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 44 };
        buttons.Controls.AddRange([ok, cancel]);
        list.ItemCheck += (_, e) => ok.Enabled = list.CheckedItems.Count + (e.NewValue == CheckState.Checked ? 1 : -1) > 0;
        dialog.Controls.Add(list);
        dialog.Controls.Add(buttons);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        UiScaling.Apply(dialog);
        ThemeManager.Attach(dialog);
        if (dialog.ShowDialog(this) != DialogResult.OK || list.CheckedItems.Count == _selectedLogFiles.Length) return;
        string output = textBoxOutput.Text;
        SetLogFiles(list.CheckedItems.Cast<string>());
        if (_selectedLogFiles.Length > 0) textBoxOutput.Text = output;
    }
}
