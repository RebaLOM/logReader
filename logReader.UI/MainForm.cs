using System.Linq;

namespace logReader.UI
{
    public partial class MainForm : Form
    {
        private static readonly IReadOnlyList<FormatConversionPair> _conversionPairs = new List<FormatConversionPair>
        {
            new("trc_to_asc", "TRC -> ASC", ".trc", ".asc"),
            new("csv_to_asc", "CSV -> ASC", ".csv", ".asc"),
        };

        private Dictionary<string, bool> _deviceEnabled = new();
        private Dictionary<string, bool[]> _paramEnabled = new();

        // Кэш описаний: перечитывается при смене пути или времени изменения файла (правка в Excel).
        private CachedFile<List<Device>> _devicesCache = new(DeviceFiles.LoadDevices);
        private readonly CachedFile<CompositeRuntime> _compositesCache = new(path => DeviceFiles.LoadComposites(path));
        private List<Device>? _cachedDevices => _devicesCache.Value;

        private sealed class SaveOptions
        {
            public OutputFormat OutputFormat { get; set; } = OutputFormat.Csv;
            public BatchOutputMode BatchMode { get; set; } = BatchOutputMode.PerInputFile;
            public LogFormatKind FolderFormatFilter { get; set; } = LogFormatKind.All;
            public DstConnectOptions DstConnect { get; set; } = new();
            public bool IncludeDeviceIdHeaderRow { get; set; }
            public double DtcTimeoutMs { get; set; } = 2000;
        }

        private readonly SaveOptions _saveOptions = new();
        private string[] _selectedLogFiles = [];
        private ToolTip _sourceFilesToolTip = null!;
        private readonly DisplaySettingsStore _displaySettingsStore;
        private DisplaySettings _displaySettings;

        /// <summary>Высота нижней панели журнала (px); сохраняется при перетаскивании разделителя.</summary>
        private int _logPanelHeight = 100;
        private bool _layingOutContentSplit;

        private CancellationTokenSource? _operation;
        private bool _closeWhenIdle;

        public MainForm() : this(new DisplaySettingsStore())
        {
        }

        internal MainForm(DisplaySettingsStore displaySettingsStore)
        {
            _displaySettingsStore = displaySettingsStore ?? throw new ArgumentNullException(nameof(displaySettingsStore));
            _displaySettings = _displaySettingsStore.Load();
            ThemeManager.Initialize();
            ApplyAppearance();
            InitializeComponent();
            Activated += (_, _) => SyncWindowsTheme();
            WireContentSplitLayout();
            UpdateDevicesCreateAddButtonState();
            UpdateCompositesCreateAddButtonState();
            UpdateFilterLabel();
            buttonOpenOutput.Visible = false;
            FormClosing += MainForm_FormClosing;
        }

        private void ApplyAppearance()
        {
            Motion.Reduced = _displaySettings.ReduceMotion;
            SyncWindowsTheme();
        }

        private void SyncWindowsTheme()
        {
            if (!_displaySettings.FollowWindows) return;
            try
            {
                const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
                var mode = Microsoft.Win32.Registry.GetValue(key, "AppsUseLightTheme", 1) is 0
                    ? ThemeMode.Dark : ThemeMode.Light;
                if (mode != ThemeManager.Mode) ThemeManager.SetMode(mode, persist: false);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            { System.Diagnostics.Debug.WriteLine(ex.Message); }
        }

        private bool IsBusy => _operation != null;
        private bool IsBatchSource => _selectedLogFiles.Length != 0 || Directory.Exists(textBoxCanLog.Text.Trim());
        private string SelectedFilesText => $"Выбрано файлов: {_selectedLogFiles.Length}";

        private static string EnsureOutputPathMatchesFormat(string path, OutputFormat outputFormat)
        {
            string trimmed = path.Trim();
            string desiredExt = LogProcessingService.GetOutputExtension(outputFormat);
            string currentExt = Path.GetExtension(trimmed);
            if (string.IsNullOrEmpty(currentExt))
                return trimmed + desiredExt;
            if (currentExt.Equals(".xlsx", StringComparison.OrdinalIgnoreCase)
                || currentExt.Equals(".csv", StringComparison.OrdinalIgnoreCase))
                return Path.ChangeExtension(trimmed, desiredExt);
            return trimmed;
        }

        private static bool LooksLikeFilePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;

            string trimmed = path.Trim();
            if (trimmed.EndsWith(Path.DirectorySeparatorChar) || trimmed.EndsWith(Path.AltDirectorySeparatorChar))
                return false;

            return !string.IsNullOrEmpty(Path.GetExtension(trimmed));
        }

        private void SyncOutputFormatWithPath(string path)
        {
            string ext = Path.GetExtension(path);
            if (ext.Equals(".csv", StringComparison.OrdinalIgnoreCase))
            {
                if (_saveOptions.OutputFormat == OutputFormat.Xlsx)
                    _saveOptions.OutputFormat = OutputFormat.Csv;
            }
            else if (ext.Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
                _saveOptions.OutputFormat = OutputFormat.Xlsx;
        }

        private void buttonSaveOptions_Click(object? sender, EventArgs e)
        {
            string path = textBoxCanLog.Text.Trim();
            string? folderPath = _selectedLogFiles.Length == 0 && Directory.Exists(path) ? path : null;
            using var dlg = new SaveOptionsForm(
                _saveOptions.OutputFormat,
                _saveOptions.BatchMode,
                _saveOptions.DstConnect,
                folderPath,
                _saveOptions.FolderFormatFilter,
                _saveOptions.IncludeDeviceIdHeaderRow,
                _displaySettings.DtcInclusion,
                _saveOptions.DtcTimeoutMs,
                _displaySettings.MatrixCsvPeriodMs, _displaySettings.UseWorktableDate,
                _displaySettings.IncludeSignalDescriptions) { Icon = Icon };
            if (dlg.ShowDialog(this) != DialogResult.OK)
                return;

            ApplySaveOptions(dlg);
            ProbePaths();
        }

        private void ApplySaveOptions(SaveOptionsForm dlg)
        {
            if (!ApplyDisplaySettings(_displaySettings with
            {
                DtcInclusion = dlg.DtcInclusion,
                MatrixCsvPeriodMs = dlg.MatrixCsvPeriodMs,
                UseWorktableDate = dlg.UseWorktableDate,
                IncludeSignalDescriptions = dlg.IncludeSignalDescriptions
            }))
                return;

            _saveOptions.OutputFormat = dlg.SelectedOutputFormat;
            _saveOptions.BatchMode = dlg.SelectedBatchMode;
            if (_selectedLogFiles.Length == 0)
                _saveOptions.FolderFormatFilter = dlg.SelectedFolderFormats;
            _saveOptions.DstConnect = dlg.SelectedDstConnectOptions;
            _saveOptions.IncludeDeviceIdHeaderRow = dlg.IncludeDeviceIdHeaderRow;
            _saveOptions.DtcTimeoutMs = dlg.DtcTimeoutMs;
            NotifySession("Параметры экспорта применены");
            buttonOpenOutput.Visible = false;
            RefreshWorkspaceSummary();

            if (string.IsNullOrWhiteSpace(textBoxOutput.Text))
                return;
            if (IsBatchSource)
                return;
            if (!LooksLikeFilePath(textBoxOutput.Text))
                return;

            textBoxOutput.Text = EnsureOutputPathMatchesFormat(textBoxOutput.Text, _saveOptions.OutputFormat);
        }

        private void buttonDisplaySettings_Click(object? sender, EventArgs e)
        {
            if (IsBusy || _closeWhenIdle) return;
            using var dialog = new DisplaySettingsForm(_displaySettings) { Icon = Icon };
            if (dialog.ShowDialog(this) == DialogResult.OK && ApplyDisplaySettings(dialog.SelectedSettings))
                NotifySession("Настройки сохранены");
        }

        private bool ApplyDisplaySettings(DisplaySettings settings)
        {
            try
            {
                var normalized = settings.Normalized();
                _displaySettingsStore.Save(normalized);
                _displaySettings = normalized;
                ApplyAppearance();
                ResizeWorkspaceInspector();
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log("Не удалось сохранить настройки отображения: " + ex.Message);
                ThemedMessageBox.Show(this, "Не удалось сохранить настройки отображения. " + ex.Message,
                    "LOGER", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        private static bool IsDescriptionFile(string path)
        {
            string ext = Path.GetExtension(path);
            return ext.Equals(".xlsx", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".dbc", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".dbf", StringComparison.OrdinalIgnoreCase);
        }

        private bool IsDevicesFileSelectedAndExists()
        {
            string path = textBoxDevices.Text;
            return !string.IsNullOrWhiteSpace(path) && File.Exists(path) && IsDescriptionFile(path);
        }

        private void UpdateDevicesCreateAddButtonState()
        {
            buttonDevicesCreateOrAdd.Text = IsDevicesFileSelectedAndExists()
                ? "Редактор"
                : "Создать...";
        }

        private void EnsureFiltersMatchDevices()
        {
            if (_cachedDevices == null) return;

            foreach (var d in _cachedDevices)
            {
                if (!_deviceEnabled.ContainsKey(d.ID))
                    _deviceEnabled[d.ID] = true;

                if (!_paramEnabled.TryGetValue(d.ID, out var arr))
                {
                    _paramEnabled[d.ID] = Enumerable.Repeat(true, d.Headers.Length).ToArray();
                    continue;
                }

                if (arr.Length == d.Headers.Length) continue;

                var resized = new bool[d.Headers.Length];
                int copyLen = Math.Min(arr.Length, resized.Length);
                Array.Copy(arr, resized, copyLen);
                for (int i = copyLen; i < resized.Length; i++)
                    resized[i] = true;
                _paramEnabled[d.ID] = resized;
            }
        }

        private void UpdateFilterLabel()
        {
            var devices = _cachedDevices;
            if (devices == null || devices.Count == 0)
            {
                labelFilterStatus.Text = "Файл посылок не загружен";
                labelFilterStatus.ForeColor = ThemeManager.Current.Muted;
                return;
            }

            // Параметры выключенного устройства не участвуют в подсчёте активных фильтров.
            var filter = OutputFilter.From(_deviceEnabled, _paramEnabled);
            int enabledDevices = devices.Count(d => filter.IsDeviceEnabled(d.ID));
            int totalParams = devices.Sum(d => d.Headers.Length);
            int enabledParams = devices.Sum(d => filter.GetActiveParams(d).Length);

            labelFilterStatus.Text = $"Устройства: {enabledDevices}/{devices.Count}  Параметры: {enabledParams}/{totalParams}";
            labelFilterStatus.ForeColor = ThemeManager.Current.Muted;
        }

        private void ResetFilters()
        {
            _deviceEnabled = new();
            _paramEnabled = new();
        }

        private enum LogSourceKind { None, Files, Folder }

        private LogSourceKind ShowPickLogSourceDialog()
        {
            using var dlg = new Form
            {
                Text = "Источник логов",
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false,
                MaximizeBox = false,
                ShowInTaskbar = false,
                AutoScaleDimensions = new SizeF(7F, 15F),
                AutoScaleMode = AutoScaleMode.Font,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(12),
            };

            var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, RowCount = 2, Dock = DockStyle.Fill };
            var lbl = new Label { Text = "Выберите файлы логов или папку", AutoSize = true, Margin = new Padding(3, 3, 3, 12) };
            layout.Controls.Add(lbl, 0, 0);
            layout.SetColumnSpan(lbl, 3);

            var btnFile = new Button { Text = "&Файлы…", AutoSize = true, MinimumSize = new Size(100, 26) };
            var btnFolder = new Button { Text = "&Папка...", AutoSize = true, MinimumSize = new Size(100, 26) };
            var btnCancel = new Button { Text = "Отмена", AutoSize = true, MinimumSize = new Size(100, 26), DialogResult = DialogResult.Cancel };
            layout.Controls.Add(btnFile, 0, 1);
            layout.Controls.Add(btnFolder, 1, 1);
            layout.Controls.Add(btnCancel, 2, 1);

            var kind = LogSourceKind.None;
            btnFile.Click += (_, _) => { kind = LogSourceKind.Files; dlg.Close(); };
            btnFolder.Click += (_, _) => { kind = LogSourceKind.Folder; dlg.Close(); };

            dlg.Controls.Add(layout);
            dlg.AcceptButton = btnFile;
            dlg.CancelButton = btnCancel;

            ThemeManager.Attach(dlg);

            dlg.ShowDialog(this);
            return kind;
        }

        private void buttonCANlog_Click(object? sender, EventArgs e)
        {
            LogSourceKind kind = ShowPickLogSourceDialog();
            if (kind == LogSourceKind.None) return;

            if (kind == LogSourceKind.Files)
            {
                using var ofd = new OpenFileDialog { RestoreDirectory = true, Multiselect = true };
                ofd.Filter = "Лог файлы (*.csv;*.trc;*.asc;*.txt)|*.csv;*.trc;*.asc;*.txt|CSV (*.csv)|*.csv|pCAN (*.trc)|*.trc|ASC (*.asc)|*.asc|CANfox / PCAN-View (*.txt)|*.txt";
                if (ofd.ShowDialog(this) == DialogResult.OK)
                    SetLogFiles(ofd.FileNames);
                return;
            }

            using var fbd = new FolderBrowserDialog();
            fbd.Description = "Выберите папку с логами (.csv, .trc, .asc, .txt CANfox)";
            if (fbd.ShowDialog(this) != DialogResult.OK) return;

            SetLogFolder(fbd.SelectedPath);
        }

        private void SetLogFiles(IEnumerable<string> paths)
        {
            string[] files = paths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (files.Length == 0) return;

            _selectedLogFiles = files.Length > 1 ? files : [];
            string directory = Path.GetDirectoryName(files[0]) ?? "";
            if (files.Length == 1)
            {
                string extension = LogProcessingService.GetOutputExtension(_saveOptions.OutputFormat);
                string result = Path.GetFileNameWithoutExtension(files[0]) + "_result" + extension;
                ApplyLogSource(files[0], Path.Combine(directory, result));
            }
            else
            {
                ApplyLogSource(SelectedFilesText, Path.Combine(directory, "result"));
            }
        }

        private void SetLogFolder(string path)
        {
            _selectedLogFiles = [];
            ApplyLogSource(path, Path.Combine(path, "result"));
        }

        private void ApplyLogSource(string sourceText, string outputPath)
        {
            ClearWorkspaceError();
            textBoxCanLog.Text = sourceText;
            _sourceFilesToolTip.SetToolTip(textBoxCanLog, _selectedLogFiles.Length == 0 ? sourceText
                : string.Join(Environment.NewLine, _selectedLogFiles.Take(8)) + Environment.NewLine + "Alt+↓ — изменить список");
            NotifySession(_selectedLogFiles.Length > 0 ? SelectedFilesText : "Источник выбран");
            textBoxOutput.Text = outputPath;
            ProbePaths();
            buttonOpenOutput.Visible = false;
            RefreshWorkspaceSummary();
        }

        private void textBoxCanLog_TextChanged(object? sender, EventArgs e)
        {
            if (_selectedLogFiles.Length != 0 && textBoxCanLog.Text != SelectedFilesText)
            {
                _selectedLogFiles = [];
                _sourceFilesToolTip.SetToolTip(textBoxCanLog, "");
            }
        }

        private void buttonViewLog_Click(object? sender, EventArgs e)
        {
            string path = textBoxCanLog.Text.Trim();
            if (string.IsNullOrWhiteSpace(path))
            {
                Log("Ошибка: сначала укажите файл лога (.csv, .trc, .asc или .txt CANfox).");
                return;
            }

            if (_selectedLogFiles.Length == 0 && !Directory.Exists(path) && !File.Exists(path))
            {
                Log("Ошибка: файл лога не найден.");
                return;
            }

            using var viewForm = _selectedLogFiles.Length == 0
                ? new CanLogViewForm(path)
                : new CanLogViewForm(_selectedLogFiles);
            viewForm.ShowDialog(this);
        }

        private void buttonDtcDiagnostics_Click(object? sender, EventArgs e)
        {
            if (IsBusy || _closeWhenIdle) return;
            string path = textBoxCanLog.Text.Trim();
            if (_selectedLogFiles.Length == 0 && !File.Exists(path) && !Directory.Exists(path))
            {
                Log("Ошибка: для диагностики DTC выберите файлы или папку логов.");
                return;
            }

            using var dialog = _selectedLogFiles.Length == 0
                ? new DtcDiagnosticsForm(path, _saveOptions.DtcTimeoutMs, displayFormat: _displaySettings.DtcFormat,
                    matrixCsvPeriodMs: _displaySettings.MatrixCsvPeriodMs)
                : new DtcDiagnosticsForm(_selectedLogFiles, _saveOptions.DtcTimeoutMs, _displaySettings.DtcFormat,
                    _displaySettings.MatrixCsvPeriodMs);
            dialog.Icon = Icon;
            dialog.RestoreWidths(_displaySettings.DiagnosticWidths);
            dialog.ShowDialog(this);
            _saveOptions.DtcTimeoutMs = dialog.TimeoutMs;
            if (dialog.WidthsChanged)
                ApplyDisplaySettings(_displaySettings with { DiagnosticWidths = dialog.DiagnosticWidths });
        }

        private void buttonDevices_Click(object? sender, EventArgs e)
        {
            using var ofd = new OpenFileDialog { RestoreDirectory = true };
            ofd.Filter = "Файлы посылок (*.xlsx;*.dbc;*.dbf)|*.xlsx;*.dbc;*.dbf|Excel files (*.xlsx)|*.xlsx|DBC files (*.dbc)|*.dbc|DBF files (*.dbf)|*.dbf";
            if (ofd.ShowDialog(this) == DialogResult.OK)
                textBoxDevices.Text = ofd.FileName;
        }

        private void textBoxDevices_TextChanged(object? sender, EventArgs e)
            => LoadDescription(textBoxDevices.Text.Trim());

        private List<Device>? TryLoadDevices(string path, bool logDetails = false)
        {
            try
            {
                _descriptionVersion++;
                _loadingDescription = false;
                UpdateDevicesCreateAddButtonState();
                bool reloaded = !_devicesCache.IsCurrent(path);
                var devices = _devicesCache.Get(path, logDetails ? Log : null);
                if (reloaded) UpdateFilterLabel();
                if (reloaded && logDetails)
                    Log($"Файл посылок загружен: устройств {devices.Count}.");
                return devices;
            }
            // Ошибки разбора приходят из ClosedXML/OpenXML разных типов — для пользователя это одна ошибка загрузки.
            catch (Exception ex)
            {
                _devicesCache.Clear();
                UpdateFilterLabel();
                Log($"Ошибка загрузки файла посылок: {ex.Message}");
                return null;
            }
        }

        private void buttonDevicesCreateOrAdd_Click(object? sender, EventArgs e)
        {
            if (IsDevicesFileSelectedAndExists())
                OpenDevicesEditor();
            else
                CreateNewDevicesFile();

            UpdateDevicesCreateAddButtonState();
        }

        private void CreateNewDevicesFile()
        {
            using var kindDlg = new FileKindPromptForm();
            if (kindDlg.ShowDialog(this) != DialogResult.OK) return;
            if (kindDlg.SelectedKind == FileKindPromptForm.FileKind.None) return;

            using var sfd = new SaveFileDialog { RestoreDirectory = true };
            if (kindDlg.SelectedKind == FileKindPromptForm.FileKind.Xlsx)
            {
                sfd.Filter = "Excel files (*.xlsx)|*.xlsx";
                sfd.DefaultExt = "xlsx";
            }
            else if (kindDlg.SelectedKind == FileKindPromptForm.FileKind.Dbf)
            {
                sfd.Filter = "DBF files (*.dbf)|*.dbf";
                sfd.DefaultExt = "dbf";
            }
            else
            {
                sfd.Filter = "DBC files (*.dbc)|*.dbc";
                sfd.DefaultExt = "dbc";
            }
            sfd.AddExtension = true;
            if (sfd.ShowDialog(this) != DialogResult.OK) return;

            try
            {
                if (kindDlg.SelectedKind == FileKindPromptForm.FileKind.Xlsx)
                    DeviceExcelFile.CreateDevicesExcelTemplate(sfd.FileName);
                else if (kindDlg.SelectedKind == FileKindPromptForm.FileKind.Dbf)
                    DbfFile.CreateEmpty(sfd.FileName);
                else
                    DbcFile.CreateEmpty(sfd.FileName);

                textBoxDevices.Text = sfd.FileName;
                Log("Файл посылок создан. Откроется редактор.");

                OpenDevicesEditor();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log("Ошибка создания файла посылок: " + ex.Message);
            }
        }

        // null — файл можно открыть на запись; иначе причина, понятная пользователю.
        private static string? DescribeWriteBlock(string path)
        {
            if (!File.Exists(path)) return null;
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return "нет прав на запись (файл только для чтения или защищён)";
            }
            catch (IOException)
            {
                return "файл открыт в другой программе — закройте его и попробуйте снова";
            }
        }

        private void OpenDevicesEditor()
        {
            string path = textBoxDevices.Text;
            if (!IsDevicesFileSelectedAndExists())
            {
                Log("Ошибка: файл посылок не найден.");
                return;
            }

            string? block = DescribeWriteBlock(path);
            if (block != null)
            {
                Log("Ошибка: файл посылок: " + block + ".");
                return;
            }

            using var editor = new DevicesEditorForm(path);
            if (editor.LoadFailed)
            {
                Log("Ошибка: файл посылок не прочитан — редактор не открыт.");
                return;
            }
            editor.ShowDialog(this);

            if (editor.Modified)
            {
                buttonOpenOutput.Visible = false;
                _devicesCache.Clear();
                if (TryLoadDevices(path, logDetails: true) != null)
                {
                    EnsureFiltersMatchDevices();
                    Log("Файл посылок обновлён.");
                }
                UpdateFilterLabel();
            }
        }

        private bool IsCompositesFileSelectedAndExists()
        {
            string path = textBoxComposites.Text;
            return !string.IsNullOrWhiteSpace(path)
                && File.Exists(path)
                && Path.GetExtension(path).Equals(".xlsx", StringComparison.OrdinalIgnoreCase);
        }

        private void UpdateCompositesCreateAddButtonState()
        {
            buttonCompositesCreateOrAdd.Text = IsCompositesFileSelectedAndExists()
                ? "Редактор"
                : "Создать .xlsx";
        }

        private CompositeRuntime? EnsureCompositesLoaded()
        {
            if (!IsCompositesFileSelectedAndExists())
            {
                _compositesCache.Clear();
                return null;
            }

            return _compositesCache.Get(textBoxComposites.Text, Log);
        }

        private void textBoxComposites_TextChanged(object? sender, EventArgs e)
        {
            UpdateCompositesCreateAddButtonState();
            _compositesCache.Clear();
        }

        private void buttonComposites_Click(object? sender, EventArgs e)
        {
            using var ofd = new OpenFileDialog { RestoreDirectory = true };
            ofd.Filter = "Файл составных параметров (*.xlsx)|*.xlsx";
            if (ofd.ShowDialog(this) == DialogResult.OK)
                textBoxComposites.Text = ofd.FileName;
        }

        private void buttonCompositesCreateOrAdd_Click(object? sender, EventArgs e)
        {
            if (IsCompositesFileSelectedAndExists())
            {
                OpenCompositesEditor();
            }
            else
            {
                using var sfd = new SaveFileDialog { RestoreDirectory = true };
                sfd.Filter = "Excel files (*.xlsx)|*.xlsx";
                sfd.DefaultExt = "xlsx";
                sfd.AddExtension = true;
                if (sfd.ShowDialog(this) != DialogResult.OK) return;

                try
                {
                    CompositeExcelFile.CreateTemplate(sfd.FileName);
                    textBoxComposites.Text = sfd.FileName;
                    Log("Файл составных параметров создан. Откроется редактор.");
                    OpenCompositesEditor();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log("Ошибка создания файла составных параметров: " + ex.Message);
                }
            }

            UpdateCompositesCreateAddButtonState();
        }

        private void OpenCompositesEditor()
        {
            string path = textBoxComposites.Text;
            if (!IsCompositesFileSelectedAndExists())
            {
                Log("Ошибка: файл составных параметров не найден.");
                return;
            }

            string? block = DescribeWriteBlock(path);
            if (block != null)
            {
                Log("Ошибка: файл составных параметров: " + block + ".");
                return;
            }

            using var editor = new CompositeEditorForm(path);
            if (editor.LoadFailed)
            {
                Log("Ошибка: файл составных параметров не прочитан — редактор не открыт.");
                return;
            }
            editor.ShowDialog(this);

            if (editor.Modified)
            {
                buttonOpenOutput.Visible = false;
                _compositesCache.Clear();
                Log("Файл составных параметров обновлён.");
            }
        }

        private void buttonOutput_Click(object? sender, EventArgs e)
        {
            if (IsBatchSource)
            {
                using var folder = new FolderBrowserDialog { Description = "Выберите папку для результатов" };
                string path = textBoxOutput.Text.Trim();
                string? initialDirectory = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
                if (Directory.Exists(initialDirectory))
                    folder.SelectedPath = initialDirectory;
                if (folder.ShowDialog(this) == DialogResult.OK)
                    textBoxOutput.Text = folder.SelectedPath;
                return;
            }

            using var sfd = new SaveFileDialog { RestoreDirectory = true };
            sfd.Filter = "Excel files (*.xlsx)|*.xlsx|CSV files (*.csv)|*.csv";
            sfd.DefaultExt = LogProcessingService.GetOutputExtension(_saveOptions.OutputFormat).TrimStart('.');
            sfd.AddExtension = true;
            sfd.FilterIndex = _saveOptions.OutputFormat == OutputFormat.Xlsx ? 1 : 2;
            if (sfd.ShowDialog(this) == DialogResult.OK)
            {
                textBoxOutput.Text = sfd.FileName;
                SyncOutputFormatWithPath(sfd.FileName);
                buttonOpenOutput.Visible = false;
            }
        }

        private static bool TryResolveOutputDirectoryForBatch(string? outputPath, Action<string> log, out string outputDir)
        {
            outputDir = "";
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                log("Ошибка: не указан путь сохранения.");
                return false;
            }

            string t = outputPath.Trim();
            if (File.Exists(t))
            {
                log("Ошибка: для пакетной обработки укажите папку для результатов.");
                return false;
            }

            if (Directory.Exists(t))
            {
                outputDir = Path.GetFullPath(t);
                return true;
            }

            if (t.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)
                || t.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            {
                log("Ошибка: для пакетной обработки укажите папку для результатов.");
                return false;
            }

            try
            {
                Directory.CreateDirectory(t);
                outputDir = Path.GetFullPath(t);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                log("Ошибка: не удалось создать папку результатов: " + ex.Message);
                return false;
            }
        }

        private void textBoxOutput_TextChanged(object? sender, EventArgs e)
        {
            if (_selectedLogFiles.Length == 0 && !_folder)
                SyncOutputFormatWithPath(textBoxOutput.Text);
            buttonOpenOutput.Visible = false;
        }

        private void buttonOpenOutput_Click(object? sender, EventArgs e)
        {
            string p = textBoxOutput.Text;
            if (string.IsNullOrWhiteSpace(p))
            {
                Log("Путь не задан.");
                return;
            }

            bool exists = File.Exists(p) || Directory.Exists(p);
            if (!exists)
            {
                Log("Файл или папка не найдены.");
                return;
            }

            try
            {
                // Путь вывода выбрал пользователь; UseShellExecute открывает его ассоциацией ОС.
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = p,
                    UseShellExecute = true
                });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Log("Не удалось открыть: " + ex.Message);
            }
        }

        private HelpForm? _helpForm;

        private void buttonHelp_Click(object? sender, EventArgs e)
        {
            // Немодальная справка: один экземпляр, ссылку обнуляем при закрытии.
            if (_helpForm is { IsDisposed: false })
            {
                _helpForm.Activate();
                return;
            }

            _helpForm = new HelpForm();
            _helpForm.FormClosed += (_, _) => _helpForm = null;
            _helpForm.Show(this);
        }

        private void buttonFormatConvert_Click(object? sender, EventArgs e)
        {
            string initialPath = _selectedLogFiles.Length == 0 && File.Exists(textBoxCanLog.Text) ? textBoxCanLog.Text : "";
            using var dialog = new FormatConversionDialog(_conversionPairs, initialPath, Log, _displaySettings.MatrixCsvPeriodMs);
            dialog.ShowDialog(this);
        }

        private async void buttonDevicesParams_Click(object? sender, EventArgs e)
        {
            if (!IsDevicesFileSelectedAndExists())
            {
                Log("Ошибка: сначала укажите файл посылок (.xlsx, .dbc или .dbf).");
                return;
            }

            var devices = TryLoadDevices(textBoxDevices.Text, logDetails: true);
            if (devices == null) return;
            if (devices.Count == 0)
            {
                Log("Ошибка: устройства не загружены из файла.");
                return;
            }

            EnsureFiltersMatchDevices();

            CompositeRuntime? composites;
            try { composites = EnsureCompositesLoaded(); }
            catch (Exception ex)
            {
                Log("Ошибка загрузки составных параметров: " + ex.Message);
                return;
            }

            // Список для фильтра: устройства + составные блоки.
            var filterDevices = new List<Device>(devices);
            if (composites != null)
                filterDevices.AddRange(composites.Blocks);

            string canLogPath = textBoxCanLog.Text.Trim();
            string[] selectedFiles = _selectedLogFiles;
            LogDeviceScanResult? scan = await RunBusyAsync("Сверка с логом...", (context, token) =>
                selectedFiles.Length == 0
                    ? UnknownDevicesScanner.ScanLogDevices(canLogPath, devices, context.Log, token)
                    : UnknownDevicesScanner.ScanLogDevices(selectedFiles, devices, context.Log, token));
            if (scan == null) return;

            var missingInDevices = scan.MissingInDevices;
            // Источники составных параметров не считаем отсутствующими устройствами.
            if (composites != null)
            {
                var srcIds = new HashSet<string>(composites.SourceIds, StringComparer.OrdinalIgnoreCase);
                missingInDevices = missingInDevices.Where(id => !srcIds.Contains(id)).ToList();
            }

            using (var form = new Devices_ParametrsForm(
                filterDevices, _deviceEnabled, _paramEnabled,
                missingInDevices, scan.MatchedInDevices))
                form.ShowDialog(this);

            buttonOpenOutput.Visible = false;
            UpdateFilterLabel();
        }

        // Длительная операция в фоне: ввод заблокирован, есть прогресс и «Отмена».
        private async Task<T?> RunBusyAsync<T>(string stage, Func<ProcessingContext, CancellationToken, T?> work)
            where T : class
        {
            using var cts = new CancellationTokenSource();
            _operation = cts;
            SetBusy(true, stage);
            var progress = new ProgressBuffer();
            _elapsed.Restart();
            using var refresh = new System.Windows.Forms.Timer { Interval = 40 };
            refresh.Tick += (_, _) =>
            {
                if (_operation != cts || cts.IsCancellationRequested) return;
                var p = progress.Read();
                int value = (int)Math.Round(Math.Clamp(p.Fraction, 0, 1) * progressBarProcess.Maximum);
                if (progressBarProcess.Value != value) progressBarProcess.Value = value;
                var elapsed = _elapsed.Elapsed;
                string eta = p.Fraction is > .05 and < 1 && elapsed.TotalSeconds >= 5
                    ? $"  ·  ≈ {TimeSpan.FromSeconds(elapsed.TotalSeconds * (1 / p.Fraction - 1)):hh\\:mm\\:ss}" : "";
                string status = $"{value / 10}%   ·   {elapsed:hh\\:mm\\:ss}{eta}";
                labelProgress.Text = status + Environment.NewLine + (string.IsNullOrEmpty(p.Stage) ? stage : p.Stage);
            };
            refresh.Start();
            var context = new ProcessingContext(Log, progress, cts.Token);

            try
            {
                return await Task.Run(() => work(context, cts.Token), cts.Token);
            }
            catch (OperationCanceledException)
            {
                _resultInfo = "Операция отменена";
                NotifySession(_resultInfo);
                Log("Операция отменена.");
                return null;
            }
            catch (Exception ex)
            {
                Log("Критическая ошибка: " + ex.Message);
                return null;
            }
            finally
            {
                refresh.Stop();
                _elapsed.Stop();
                FlushMessages();
                _operation = null;
                SetBusy(false, "");
                if (_closeWhenIdle)
                    BeginInvoke(Close);
            }
        }

        private void SetBusy(bool busy, string stage)
        {
            UpdateWorkspaceBusy(busy);

            buttonCancel.Enabled = busy;
            buttonCancel.Visible = busy;
            progressBarProcess.Visible = busy;
            labelProgress.Visible = busy;
            progressBarProcess.Value = 0;
            labelProgress.Text = busy ? "0%   ·   00:00:00" + Environment.NewLine + stage : "";
            buttonProcess.Text = busy ? "Обработка..." : "Обработать";
            UseWaitCursor = busy;
            buttonCancel.UseWaitCursor = false;
        }

        private void buttonCancel_Click(object? sender, EventArgs e)
        {
            _operation?.Cancel();
            buttonCancel.Enabled = false;
            labelProgress.Text = "Отмена...";
        }

        private void MainForm_FormClosing(object? sender, FormClosingEventArgs e)
        {
            if (!IsBusy) return;

            var answer = ThemedMessageBox.Show(this,
                "Обработка ещё выполняется. Прервать её и закрыть программу?",
                "LOGER", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            e.Cancel = true;
            if (answer != DialogResult.Yes) return;

            // Закрываемся после отмены: фоновая операция успеет удалить временные файлы.
            _closeWhenIdle = true;
            _operation?.Cancel();
        }

        private async void buttonProcess_Click(object? sender, EventArgs e)
        {
            buttonOpenOutput.Visible = false;
            _entries.Clear();
            _resultInfo = null;
            textBoxLog.Clear();

            string canInput = textBoxCanLog.Text.Trim();
            string[] selectedFiles = _selectedLogFiles;
            string? inputFolder = selectedFiles.Length == 0 && Directory.Exists(canInput) ? canInput : null;
            bool isBatch = inputFolder != null || selectedFiles.Length != 0;
            OutputFormat outputFormat = _saveOptions.OutputFormat;

            if (string.IsNullOrWhiteSpace(canInput))
            {
                Log("Ошибка: выберите файлы или папку логов.");
                return;
            }
            if (!isBatch && !File.Exists(canInput))
            {
                Log("Ошибка: файл лога не найден.");
                return;
            }
            if (!IsDevicesFileSelectedAndExists())
            {
                Log("Ошибка: файл посылок (.xlsx, .dbc или .dbf) не найден.");
                return;
            }

            string devFull = Path.GetFullPath(textBoxDevices.Text);
            var allDevices = TryLoadDevices(textBoxDevices.Text, logDetails: true);
            if (allDevices == null) return;

            OutputSettings settings;
            try
            {
                settings = BuildOutputSettings(outputFormat);
            }
            catch (Exception ex)
            {
                Log("Ошибка загрузки составных параметров: " + ex.Message);
                return;
            }

            if (isBatch)
            {
                await ProcessBatchAsync(inputFolder, selectedFiles, devFull, allDevices, settings);
                return;
            }

            // Один файл лога — без пакетного режима.
            if (string.IsNullOrWhiteSpace(textBoxOutput.Text))
            {
                Log("Ошибка: не указан путь сохранения.");
                return;
            }

            if (Directory.Exists(textBoxOutput.Text.Trim()) || Path.EndsInDirectorySeparator(textBoxOutput.Text.Trim()))
            {
                Log("Ошибка: укажите имя выходного файла.");
                return;
            }
            string outputPath = EnsureOutputPathMatchesFormat(textBoxOutput.Text, outputFormat);
            textBoxOutput.Text = outputPath;

            if (Directory.Exists(outputPath) || Path.GetFileName(outputPath).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                Log("Ошибка: укажите имя выходного файла.");
                return;
            }
            string? parentDir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
            {
                Log($"Ошибка: директория для сохранения не существует: {parentDir}");
                return;
            }

            string outFull = Path.GetFullPath(outputPath);
            if (outFull.Equals(Path.GetFullPath(canInput), StringComparison.OrdinalIgnoreCase))
            {
                Log("Ошибка: файл вывода совпадает с файлом лога. Укажите другой путь.");
                return;
            }
            if (!string.IsNullOrWhiteSpace(settings.CompositesSourcePath)
                && outFull.Equals(Path.GetFullPath(settings.CompositesSourcePath), StringComparison.OrdinalIgnoreCase))
            {
                Log("Ошибка: файл вывода совпадает с файлом составных параметров. Укажите другой путь.");
                return;
            }
            if (outFull.Equals(devFull, StringComparison.OrdinalIgnoreCase))
            {
                Log("Ошибка: файл вывода совпадает с файлом посылок. Укажите другой путь.");
                return;
            }

            string? block = DescribeWriteBlock(outputPath);
            if (block != null)
            {
                Log("Ошибка: выходной файл: " + block + ".");
                return;
            }

            var service = new LogProcessingService();
            var result = await RunBusyAsync(Path.GetFileName(canInput), (context, _) =>
            {
                var devices = PrepareExport(devFull, [canInput], allDevices, settings, ref context);
                return devices == null ? null : service.ProcessSingleFile(canInput, outputPath, devices, settings, context);
            });
            if (result == null)
            {
                buttonOpenOutput.Visible = false;
                return;
            }

            if (result.Success)
            {
                _resultInfo = $"Строк: {result.RowsWritten:N0}  ·  {_elapsed.Elapsed.TotalSeconds:N1} с";
                Log($"Файл успешно создан (строк: {result.RowsWritten:N0}).");
                buttonOpenOutput.Visible = true;
            }
            else
            {
                Log("Обработка завершилась с ошибкой: выходной файл не создан.");
                buttonOpenOutput.Visible = false;
            }
        }

        // Вызывается в рабочем потоке до открытия выходных файлов. На весь пакет один выбор.
        private List<Device>? PrepareExport(string path, IReadOnlyList<string> files, List<Device> devices,
            OutputSettings settings, ref ProcessingContext context)
        {
            if (!Path.GetExtension(path).Equals(".dbf", StringComparison.OrdinalIgnoreCase)) return devices;
            var review = DbfSignalReview.Scan(path, files, settings.Filter, context.Slice(0, 0.3));
            context = context.Slice(0.3, 0.7, "Обработка логов");
            context.ThrowIfCancellationRequested();
            if (review.Findings.Count == 0) return devices;

            var token = context.CancellationToken;
            HashSet<int>? selected = Invoke(() =>
            {
                if (token.IsCancellationRequested) return null;
                UseWaitCursor = false;
                try
                {
                    using var dialog = new DbfSignalReviewForm(path, review);
                    if (dialog.ShowDialog(this) != DialogResult.OK) return null;
                    if (dialog.SavedPath != null) Log($"Копия DBF сохранена: {dialog.SavedPath}");
                    return dialog.SelectedLines;
                }
                finally { UseWaitCursor = true; }
            });
            context.ThrowIfCancellationRequested();
            if (selected == null)
            {
                context.Log("Обработка отменена при проверке DBF.");
                return null;
            }
            foreach (var item in review.Findings)
            {
                string decision = selected.Contains(item.DefinitionLine) ? item.Change : "оставлено по DBF";
                context.Log($"0x{item.Id} · {item.Name} · {decision}.");
            }
            context.Log($"Проверка DBF завершена. Подозрительных сигналов: {review.Findings.Count}, изменено: {selected.Count}.");
            return selected.Count == 0 ? devices : review.CreateDevices(selected);
        }

        private async Task ProcessBatchAsync(string? inputFolder, IReadOnlyList<string> selectedFiles,
            string devFull, List<Device> allDevices, OutputSettings settings)
        {
            if (!TryResolveOutputDirectoryForBatch(textBoxOutput.Text, Log, out string outputDir))
                return;

            if (string.Equals(outputDir, devFull, StringComparison.OrdinalIgnoreCase))
            {
                Log("Ошибка: папка результатов совпадает с путём к файлу посылок. Укажите другую папку.");
                return;
            }

            LogFormatKind formats = _saveOptions.FolderFormatFilter;
            if (inputFolder != null && formats == LogFormatKind.None)
            {
                Log("Ошибка: в «Параметрах экспорта» не выбран ни один формат логов для папки.");
                return;
            }

            var batchMode = _saveOptions.BatchMode;
            var service = new LogProcessingService();

            string stage = inputFolder != null ? "Поиск логов..." : "Выбранные логи";
            var outcome = await RunBusyAsync<BatchRun>(stage, (context, token) =>
            {
                IReadOnlyList<string> files = inputFolder != null
                    ? FindFolderLogs(inputFolder, formats, context, token)
                    : selectedFiles;
                if (files.Count == 0)
                    return null;

                if (inputFolder == null)
                    context.Log($"Выбрано файлов: {files.Count}.");
                context.Log($"Каталог результатов: {outputDir}");
                var devices = PrepareExport(devFull, files, allDevices, settings, ref context);
                return devices == null ? null : new BatchRun(service.ProcessFolderBatch(files, outputDir, devFull, batchMode, devices, settings, context));
            });

            if (outcome is not { Outcome: var result })
            {
                buttonOpenOutput.Visible = false;
                return;
            }

            _resultInfo = $"Создано: {result.Created}/{result.Expected}  ·  ошибок: {result.Failed}  ·  {_elapsed.Elapsed.TotalSeconds:N1} с";
            Log($"Готово: создано файлов: {result.Created} из {result.Expected}"
                + (result.Failed > 0 ? $", с ошибками: {result.Failed}." : "."));
            buttonOpenOutput.Visible = result.Created > 0;
        }

        private static IReadOnlyList<string> FindFolderLogs(string inputFolder, LogFormatKind formats,
            ProcessingContext context, CancellationToken token)
        {
            var files = new List<string>();
            int count = 0;
            foreach (string path in LogFolderScanner.EnumerateSupportedLogFiles(inputFolder))
            {
                token.ThrowIfCancellationRequested();
                count++;
                try
                {
                    var kind = LogFormatDetector.Detect(path, cancellationToken: token);
                    if (kind != LogFormatKind.None && (formats & kind) != 0)
                        files.Add(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    context.Log($"Пропуск: {Path.GetFileName(path)} — {ex.Message}");
                }
            }

            if (count == 0)
                context.Log("Ошибка: в папке не найдено файлов .csv, .trc, .asc или .txt.");
            else if (files.Count == 0)
                context.Log($"Ошибка: в папке найдено {count} файл(ов), но нет файлов выбранных форматов.");
            else
                context.Log($"Папка с логами: найдено {count} файл(ов), выбрано {files.Count}.");
            return files;
        }

        private sealed record BatchRun(LogProcessingService.BatchOutcome Outcome);

        // Снимок фильтров и настроек: фоновая обработка не видит последующих правок в окнах.
        private OutputSettings BuildOutputSettings(OutputFormat outputFormat) => new()
        {
            CompositesSourcePath = textBoxComposites.Text.Trim(),
            Format = outputFormat,
            Filter = OutputFilter.From(_deviceEnabled, _paramEnabled),
            Composites = EnsureCompositesLoaded(),
            IncludeDeviceIdHeaderRow = _saveOptions.IncludeDeviceIdHeaderRow,
            MatrixCsvPeriodMs = _displaySettings.MatrixCsvPeriodMs,
            UseWorktableDate = _displaySettings.UseWorktableDate,
            IncludeSignalDescriptions = _displaySettings.IncludeSignalDescriptions,
            IncludeDtc = _displaySettings.DtcInclusion == DtcInclusionMode.Always,
            AutoIncludeDtc = _displaySettings.DtcInclusion == DtcInclusionMode.Auto,
            SingleDtcColumn = _displaySettings.SingleDtcColumn,
            DtcDisplayFormat = _displaySettings.DtcFormat,
            DtcTimeoutMs = _saveOptions.DtcTimeoutMs,
            DstConnect = _saveOptions.DstConnect,
        };

        private void WireContentSplitLayout()
        {
            _logPanelHeight = Math.Max(
                contentSplit.Panel2MinSize,
                contentSplit.Height - contentSplit.SplitterDistance - contentSplit.SplitterWidth);

            contentSplit.SplitterMoved += (_, _) =>
            {
                if (!_layingOutContentSplit)
                    _logPanelHeight = contentSplit.Panel2.Height;
            };
            contentSplit.Resize += (_, _) => ApplyLogPanelBottomAnchor();
            Resize += (_, _) => ApplyLogPanelBottomAnchor();
            Shown += (_, _) => ApplyLogPanelBottomAnchor();
        }

        /// <summary>Держит журнал у нижнего края окна с сохранённой высотой.</summary>
        private void ApplyLogPanelBottomAnchor()
        {
            if (_layingOutContentSplit || contentSplit.Height <= 0)
                return;

            int splitter = contentSplit.SplitterWidth;
            int minLog = contentSplit.Panel2MinSize;
            int minTop = contentSplit.Panel1MinSize;
            int available = contentSplit.Height - splitter;

            if (available <= minLog + minTop)
                return;

            int minWorkspace = Math.Min(available - minLog, LogicalToDeviceUnits(494));
            int logHeight = Math.Clamp(_logPanelHeight, minLog, available - Math.Max(minTop, minWorkspace));
            int topHeight = available - logHeight;

            if (topHeight < minTop)
            {
                topHeight = minTop;
                logHeight = Math.Max(minLog, available - topHeight);
            }

            if (contentSplit.SplitterDistance == topHeight)
                return;

            _layingOutContentSplit = true;
            try
            {
                contentSplit.SplitterDistance = topHeight;
            }
            finally
            {
                _layingOutContentSplit = false;
            }

            // Keep the requested height when a smaller window temporarily constrains it.
        }
    }

    // Значение, загруженное из файла; считается актуальным, пока не изменились путь, размер и время записи.
    internal sealed class CachedFile<T> where T : class
    {
        private readonly Func<string, Action<string>, T> _load;
        private List<string> _warnings = new();
        private string _path = "";
        private DateTime _stamp;
        private long _length;

        public CachedFile(Func<string, T> load) : this((path, _) => load(path)) { }

        public CachedFile(Func<string, Action<string>, T> load) => _load = load;

        public T? Value { get; private set; }

        public bool IsCurrent(string path)
        {
            if (Value == null || !string.Equals(_path, path, StringComparison.OrdinalIgnoreCase)) return false;
            var info = new FileInfo(path);
            return info.Exists && info.LastWriteTimeUtc == _stamp && info.Length == _length;
        }

        public T Get(string path, Action<string>? log = null)
        {
            if (!IsCurrent(path))
            {
                var info = new FileInfo(path);
                if (Value != null && string.Equals(_path, path, StringComparison.OrdinalIgnoreCase))
                    log?.Invoke($"Файл изменён на диске и перечитан: {Path.GetFileName(path)}");

                var warnings = new List<string>();
                Value = _load(path, warnings.Add);
                _warnings = warnings;
                _path = path;
                _stamp = info.LastWriteTimeUtc;
                _length = info.Length;
            }

            if (log != null)
            {
                foreach (string warning in _warnings)
                    log(warning);
            }

            return Value!;
        }

        public void Clear()
        {
            Value = null;
            _path = "";
            _warnings.Clear();
        }
    }
}
