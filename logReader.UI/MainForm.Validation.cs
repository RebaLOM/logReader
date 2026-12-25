namespace logReader.UI;

public partial class MainForm
{
    private int _descriptionVersion;
    private bool _loadingDescription;
    private string? _lastProbedInput;

    // File readers are synchronous. Each request owns its cache, so a superseded
    // read can finish without ever replacing the user's current selection.
    private async void LoadDescription(string path)
    {
        int version = ++_descriptionVersion;
        _devicesCache.Clear();
        ResetFilters();
        _loadingDescription = IsDescriptionFile(path);
        buttonDevicesCreateOrAdd.Text = "Создать...";
        _sourceFilesToolTip.SetToolTip(textBoxDevices, path);
        UpdateFilterLabel();
        if (!_loadingDescription) return;
        labelFilterStatus.Text = "Загрузка описания…";
        try
        {
            await Task.Delay(130);
            if (version != _descriptionVersion) return;
            var cache = await Task.Run(() =>
            {
                if (!File.Exists(path)) return null;
                var loaded = new CachedFile<List<Device>>(DeviceFiles.LoadDevices);
                loaded.Get(path);
                return loaded;
            });
            if (version == _descriptionVersion && cache != null)
            {
                _devicesCache = cache;
                NotifySession($"Загружено устройств: {cache.Value!.Count}");
                buttonDevicesCreateOrAdd.Text = "Редактор";
            }
        }
        catch (Exception ex)
        {
            if (version == _descriptionVersion)
            {
                buttonDevicesCreateOrAdd.Text = "Редактор";
                Log($"Ошибка загрузки файла посылок: {ex.Message}");
            }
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

    private async void ProbePaths()
    {
        int version = ++_probeVersion;
        string input = textBoxCanLog.Text.Trim(), output = textBoxOutput.Text.Trim();
        string devices = textBoxDevices.Text.Trim(), composite = textBoxComposites.Text.Trim();
        var selected = _selectedLogFiles;
        var format = _saveOptions.OutputFormat;
        _probing = input.Length > 0 || output.Length > 0;
        if (!string.Equals(input, _lastProbedInput, StringComparison.Ordinal))
        {
            _sourceExists = _folder = false;
            _lastProbedInput = input;
        }
        _sourceSize = "";
        _outputIssue = null;
        if (!_probing) return;
        await Task.Delay(100);
        if (version != _probeVersion) return;
        var result = await Task.Run(() =>
        {
            bool folder = selected.Length == 0 && Directory.Exists(input);
            bool exists = selected.Length > 0 ? selected.All(File.Exists) : folder || File.Exists(input);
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
            return (folder, exists, size, issue: CheckDestination(output, folder || selected.Length > 0,
                format, input, devices, composite));
        });
        if (version != _probeVersion || IsDisposed) return;
        (_folder, _sourceExists, _sourceSize, _outputIssue) = result;
        _probing = false;
        RefreshWorkspaceSummary();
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
            return Directory.Exists(target) ? "Укажите имя файла" : null;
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
