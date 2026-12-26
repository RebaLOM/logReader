namespace logReader.UI
{
    internal sealed class FormatConversionDialog : Form
    {
        private readonly TextBox _inputPathTextBox;
        private readonly TextBox _outputPathTextBox;
        private readonly ComboBox _pairComboBox;
        private readonly Button _convertButton;
        private readonly Button _openButton;
        private readonly List<FormatConversionPair> _pairs;
        private readonly Action<string> _log;
        private CancellationTokenSource? _conversion;
        private readonly Label _feedback = new()
        {
            Name = "conversionStatus", AccessibleName = "Состояние конвертации", AutoEllipsis = true
        };
        private readonly LogerProgressBar _progress = new()
        {
            AccessibleName = "Ход конвертации", Visible = false, Maximum = 1000
        };

        internal event Action<ProcessingLevel, string>? Journal;

        private void Report(ProcessingLevel level, string message)
        {
            if (Journal is { } listener) listener(level, message);
            else _log(message);
            if (IsDisposed || Disposing) return;
            if (InvokeRequired)
            {
                if (IsHandleCreated) BeginInvoke(() => ShowFeedback(message, level));
                return;
            }
            ShowFeedback(message, level);
        }

        private void ShowFeedback(string message, ProcessingLevel level)
        {
            _feedback.Text = message;
            var palette = ThemeManager.Current;
            _feedback.ForeColor = level switch
            {
                ProcessingLevel.Error => palette.Danger,
                ProcessingLevel.Warning => palette.Warning,
                ProcessingLevel.Success => palette.Success,
                _ => palette.Text
            };
        }
        private readonly int? _matrixCsvPeriodMs;
        private bool _suppressOutputTextChanged;
        private bool _outputEditedByUser;
        private string? _convertedOutputPath;

        internal FormatConversionDialog(
            IEnumerable<FormatConversionPair> pairs,
            string initialPath,
            Action<string> log, int? matrixCsvPeriodMs = null)
        {
            _pairs = pairs.ToList();
            _log = log;
            _matrixCsvPeriodMs = matrixCsvPeriodMs;
            if (_pairs.Count == 0)
                throw new ArgumentException("Должна быть доступна хотя бы одна пара конвертации.", nameof(pairs));

            Text = "Смена формата";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(672, 468);

            var inputPathLabel = new Label { AutoSize = true, Text = "Файл для конвертации:" };

            _inputPathTextBox = new TextBox { Text = initialPath };
            _inputPathTextBox.AccessibleName = "Файл для конвертации";
            _inputPathTextBox.TextChanged += (_, _) =>
            {
                ClearConversionResult();
                UpdateDefaultOutputPath();
                UpdateConvertButtonState();
            };

            var browseInputButton = new Button { Text = "Обзор" };
            browseInputButton.Click += (_, _) => BrowseInputFile();

            var pairLabel = new Label { AutoSize = true, Text = "Преобразование:" };

            _pairComboBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            _pairComboBox.DisplayMember = nameof(FormatConversionPair.DisplayName);
            foreach (var pair in _pairs)
                _pairComboBox.Items.Add(pair);
            _pairComboBox.SelectedIndex = 0;
            _pairComboBox.SelectedIndexChanged += (_, _) =>
            {
                ClearConversionResult();
                UpdateDefaultOutputPath();
                UpdateConvertButtonState();
            };

            var outputPathLabel = new Label { AutoSize = true, Text = "Файл после конвертации:" };

            _outputPathTextBox = new TextBox();
            _outputPathTextBox.AccessibleName = "Файл после конвертации";
            _outputPathTextBox.TextChanged += (_, _) =>
            {
                if (!_suppressOutputTextChanged)
                {
                    _outputEditedByUser = true;
                    ClearConversionResult();
                }
                UpdateConvertButtonState();
            };

            var browseOutputButton = new Button { Text = "Обзор" };
            browseOutputButton.Click += (_, _) => BrowseOutputFile();

            _convertButton = new Button { Text = "Преобразовать" };
            _convertButton.Click += convertButton_Click;

            _openButton = new Button { Text = "Открыть", Enabled = false };
            _openButton.Click += openButton_Click;

            var cancelButton = new Button { Text = "Закрыть", DialogResult = DialogResult.Cancel };

            cancelButton.Click += (_, _) =>
            {
                if (_conversion == null) return;
                _conversion.Cancel();
                _feedback.Text = "Отмена…";
            };
            FormClosing += (_, e) =>
            {
                if (_conversion == null) return;
                e.Cancel = true;
                _conversion.Cancel();
                _feedback.Text = "Отмена…";
            };
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 8, Padding = Design.DialogInsets
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 116));
            foreach (int height in new[] { 22, 46, 22, 46, 22, 46, 14 })
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            void Row(int index, Label caption, Control field, Button? browse = null)
            {
                layout.Controls.Add(caption, 0, index);
                layout.SetColumnSpan(caption, 2);
                field.Dock = DockStyle.Top;
                field.Margin = new Padding(3, 5, 6, 3);
                field.AccessibleName = caption.Text;
                layout.Controls.Add(field, 0, index + 1);
                if (browse == null) layout.SetColumnSpan(field, 2);
                else
                {
                    browse.Size = new Size(110, Design.ActionHeight);
                    browse.AccessibleName = browse.Text + " — " + caption.Text;
                    layout.Controls.Add(browse, 1, index + 1);
                }
            }
            Row(0, inputPathLabel, _inputPathTextBox, browseInputButton);
            Row(2, pairLabel, _pairComboBox);
            Row(4, outputPathLabel, _outputPathTextBox, browseOutputButton);
            _progress.Dock = _feedback.Dock = DockStyle.Fill;
            layout.Controls.Add(_progress, 0, 6);
            layout.Controls.Add(_feedback, 0, 7);
            layout.SetColumnSpan(_progress, 2);
            layout.SetColumnSpan(_feedback, 2);
            var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft,
                Height = Design.FooterHeight, Padding = Design.DialogInsets, Tag = "background" };
            _convertButton.Tag = "primary";
            _convertButton.Size = new Size(154, Design.ActionHeight);
            _openButton.Size = cancelButton.Size = new Size(114, Design.ActionHeight);
            footer.Controls.AddRange([_convertButton, _openButton, cancelButton]);
            Controls.Add(layout);
            Controls.Add(footer);
            Controls.Add(DialogLayout.Header(this, "Инструменты", "Конвертация логов"));
            Shown += (_, _) => DialogLayout.FitToWorkingArea(this);

            AcceptButton = _convertButton;
            CancelButton = cancelButton;

            UpdateDefaultOutputPath();
            UpdateConvertButtonState();
            UiScaling.Apply(this);
            ThemeManager.Attach(this);
        }

        private async void convertButton_Click(object? sender, EventArgs e)
        {
            if (!TryPrepareConversion(
                    out string inputPath,
                    out string outPath,
                    out FormatConversionPair pair))
            {
                return;
            }

            ClearConversionResult();
            using var cts = new CancellationTokenSource();
            _conversion = cts;
            _progress.Value = 0;
            _feedback.Text = "Преобразование…";
            _feedback.ForeColor = ThemeManager.Current.Text;
            var progress = new Progress<ProcessingProgress>(p =>
            {
                if (_conversion == cts && !cts.IsCancellationRequested)
                {
                    _progress.Value = (int)(Math.Clamp(p.Fraction, 0, 1) * 1000);
                    _feedback.Text = $"Преобразование  ·  {_progress.Value / 10}%";
                }
            });
            var context = new ProcessingContext(progress: progress, cancellationToken: cts.Token) { Journal = Report };
            SetUiBusy(true);
            bool success;
            try
            {
                success = await Task.Run(() => RunConversion(inputPath, outPath, pair, context));
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                Report(ProcessingLevel.Info, "Преобразование отменено.");
                return;
            }
            catch (Exception ex)
            {
                Report(ProcessingLevel.Error, "Критическая ошибка: " + ex.Message);
                success = false;
            }
            finally
            {
                _conversion = null;
                SetUiBusy(false);
            }

            if (success)
            {
                SetConversionResult(outPath);
                ShowFeedback("Файл сохранён: " + outPath, ProcessingLevel.Success);
            }
        }

        private void openButton_Click(object? sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_convertedOutputPath))
            {
                Report(ProcessingLevel.Error, "Нет файла для открытия. Сначала выполните преобразование.");
                return;
            }

            if (!File.Exists(_convertedOutputPath))
            {
                Report(ProcessingLevel.Error, "Файл не найден: " + _convertedOutputPath);
                ClearConversionResult();
                return;
            }

            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = _convertedOutputPath,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                Report(ProcessingLevel.Error, "Не удалось открыть: " + ex.Message);
            }
        }

        private void SetConversionResult(string outPath)
        {
            _convertedOutputPath = Path.GetFullPath(outPath);
            _openButton.Enabled = true;
        }

        private void ClearConversionResult()
        {
            _convertedOutputPath = null;
            _feedback.Text = "";
            _openButton.Enabled = false;
        }

        private bool TryPrepareConversion(
            out string inputPath,
            out string outPath,
            out FormatConversionPair pair)
        {
            inputPath = _inputPathTextBox.Text.Trim();
            outPath = _outputPathTextBox.Text.Trim();
            pair = SelectedPair;

            if (string.IsNullOrWhiteSpace(inputPath))
            {
                Report(ProcessingLevel.Error, "Ошибка: файл лога не найден.");
                return false;
            }
            if (Directory.Exists(inputPath))
            {
                Report(ProcessingLevel.Error, "Ошибка: для конвертации нужно выбрать файл, а не папку.");
                return false;
            }
            if (!File.Exists(inputPath))
            {
                Report(ProcessingLevel.Error, "Ошибка: файл лога не найден.");
                return false;
            }

            string inputExt = Path.GetExtension(inputPath);
            if (!inputExt.Equals(pair.SourceExtension, StringComparison.OrdinalIgnoreCase))
            {
                Report(ProcessingLevel.Error, $"Ошибка: выбранный файл не соответствует формату источника ({pair.SourceExtension}).");
                return false;
            }

            if (string.IsNullOrWhiteSpace(outPath))
            {
                Report(ProcessingLevel.Error, "Ошибка: укажите путь выходного файла.");
                return false;
            }

            if (!Path.GetExtension(outPath).Equals(pair.TargetExtension, StringComparison.OrdinalIgnoreCase))
                outPath = Path.ChangeExtension(outPath, pair.TargetExtension);

            string? outDir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
            {
                Report(ProcessingLevel.Error, $"Ошибка: директория для сохранения не существует: {outDir}");
                return false;
            }

            string outFull = Path.GetFullPath(outPath);
            string inFull = Path.GetFullPath(inputPath);
            if (outFull.Equals(inFull, StringComparison.OrdinalIgnoreCase))
            {
                Report(ProcessingLevel.Error, "Ошибка: файл вывода совпадает с файлом лога. Укажите другой путь.");
                return false;
            }

            if (File.Exists(outPath))
            {
                try { using var fs = new FileStream(outPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
                catch
                {
                    Report(ProcessingLevel.Error, "Ошибка: выходной файл уже открыт в другой программе. Закройте его и попробуйте снова.");
                    return false;
                }
            }

            if (!string.Equals(_outputPathTextBox.Text.Trim(), outPath, StringComparison.OrdinalIgnoreCase))
            {
                _suppressOutputTextChanged = true;
                _outputPathTextBox.Text = outPath;
                _suppressOutputTextChanged = false;
            }

            outPath = outFull;
            return true;
        }

        private bool RunConversion(string inputPath, string outPath, FormatConversionPair pair, ProcessingContext context)
        {
            ProcessingResult result = pair.Id switch
            {
                "trc_to_asc" => new TrcToAscConverter().Convert(inputPath, outPath, context),
                "csv_to_asc" => new MatrixCsvToAscConverter().Convert(inputPath, outPath, context, _matrixCsvPeriodMs),
                _ => context.Fail($"Ошибка: конвертация {pair.DisplayName} пока не поддерживается.")
            };
            return result.Success;
        }

        private void SetUiBusy(bool busy)
        {
            _progress.Visible = busy;
            if (CancelButton is Button close)
            {
                close.Text = busy ? "Отменить" : "Закрыть";
                close.DialogResult = busy ? DialogResult.None : DialogResult.Cancel;
            }
            _inputPathTextBox.Enabled = !busy;
            _outputPathTextBox.Enabled = !busy;
            _pairComboBox.Enabled = !busy;
            foreach (Control control in Controls)
            {
                if (control is Button button
                    && button != _convertButton
                    && button != _openButton && button != CancelButton)
                {
                    button.Enabled = !busy;
                }
            }

            _convertButton.Enabled = !busy
                && _pairComboBox.SelectedItem != null
                && !string.IsNullOrWhiteSpace(_inputPathTextBox.Text)
                && !string.IsNullOrWhiteSpace(_outputPathTextBox.Text);
            _convertButton.Text = busy ? "Преобразование..." : "Преобразовать";

            if (busy)
                _openButton.Enabled = false;
            else if (!string.IsNullOrEmpty(_convertedOutputPath))
                _openButton.Enabled = true;

            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        private void BrowseInputFile()
        {
            var pair = SelectedPair;
            using var ofd = new OpenFileDialog { RestoreDirectory = true };
            string sourceExt = pair.SourceExtension.TrimStart('.');
            ofd.Filter = $"{sourceExt.ToUpperInvariant()} (*{pair.SourceExtension})|*{pair.SourceExtension}|Все файлы (*.*)|*.*";
            if (ofd.ShowDialog(this) == DialogResult.OK)
                _inputPathTextBox.Text = ofd.FileName;
        }

        private void BrowseOutputFile()
        {
            var pair = SelectedPair;
            using var sfd = new SaveFileDialog { RestoreDirectory = true };
            string targetExt = pair.TargetExtension.TrimStart('.');
            sfd.Filter = $"{targetExt.ToUpperInvariant()} (*{pair.TargetExtension})|*{pair.TargetExtension}|Все файлы (*.*)|*.*";
            sfd.DefaultExt = targetExt;
            sfd.AddExtension = true;
            if (!string.IsNullOrWhiteSpace(_outputPathTextBox.Text))
                sfd.FileName = _outputPathTextBox.Text;
            else if (!string.IsNullOrWhiteSpace(_inputPathTextBox.Text))
                sfd.FileName = BuildDefaultOutputPath(_inputPathTextBox.Text, pair.TargetExtension);

            if (sfd.ShowDialog(this) == DialogResult.OK)
                _outputPathTextBox.Text = sfd.FileName;
        }

        private void UpdateDefaultOutputPath()
        {
            string input = _inputPathTextBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(input))
                return;

            if (_outputEditedByUser)
                return;

            string defaultOutput = BuildDefaultOutputPath(input, SelectedPair.TargetExtension);
            _suppressOutputTextChanged = true;
            _outputPathTextBox.Text = defaultOutput;
            _suppressOutputTextChanged = false;
        }

        private static string BuildDefaultOutputPath(string inputPath, string targetExtension)
        {
            string directory = Path.GetDirectoryName(inputPath) ?? "";
            string name = Path.GetFileNameWithoutExtension(inputPath);
            return Path.Combine(directory, name + targetExtension);
        }

        private FormatConversionPair SelectedPair => (FormatConversionPair)_pairComboBox.SelectedItem!;

        private void UpdateConvertButtonState()
        {
            _convertButton.Enabled = _pairComboBox.SelectedItem != null
                && !string.IsNullOrWhiteSpace(_inputPathTextBox.Text)
                && !string.IsNullOrWhiteSpace(_outputPathTextBox.Text);
        }
    }

    internal sealed class FormatConversionPair
    {
        internal FormatConversionPair(string id, string displayName, string sourceExtension, string targetExtension)
        {
            Id = id;
            DisplayName = displayName;
            SourceExtension = sourceExtension;
            TargetExtension = targetExtension;
        }

        internal string Id { get; }
        internal string DisplayName { get; }
        internal string SourceExtension { get; }
        internal string TargetExtension { get; }

        public override string ToString() => DisplayName;
    }
}
