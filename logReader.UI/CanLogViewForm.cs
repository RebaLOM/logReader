using System.Linq;

namespace logReader.UI
{
    // Статистика ID лога: чтение в фоне с отменой, виртуальный список — без тысяч дочерних контролов.
    public partial class CanLogViewForm : Form
    {
        private readonly Func<CancellationToken, Dictionary<string, int>> _collectCounts;
        private readonly string? _sourceFolder;
        private readonly ListView _list = new();
        private readonly CancellationTokenSource _loading = new();
        private List<(string ID, int Count)> _packets = new();
        private List<(string ID, int Count)> _filtered = new();

        public CanLogViewForm(string sourcePath)
            : this(token => UnknownDevicesScanner.CollectLogIds(sourcePath, cancellationToken: token),
                Directory.Exists(sourcePath) ? sourcePath : null)
        {
        }

        internal CanLogViewForm(IReadOnlyList<string> sourceFiles)
            : this(token => UnknownDevicesScanner.CollectLogIds(sourceFiles, cancellationToken: token), null)
        {
        }

        private CanLogViewForm(Func<CancellationToken, Dictionary<string, int>> collectCounts, string? sourceFolder)
        {
            InitializeComponent();
            Icon = Application.OpenForms.OfType<MainForm>().FirstOrDefault()?.Icon;
            _collectCounts = collectCounts;
            _sourceFolder = sourceFolder;

            _list.Dock = DockStyle.Fill;
            _list.View = View.Details;
            _list.FullRowSelect = true;
            _list.HeaderStyle = ColumnHeaderStyle.Clickable;
            _list.VirtualMode = true;
            _list.Columns.Add("ID посылки");
            _list.Columns.Add("Кол-во посылок", -2, HorizontalAlignment.Right);
            _list.RetrieveVirtualItem += (_, e) =>
            {
                var (id, count) = _filtered[e.ItemIndex];
                e.Item = new ListViewItem(new[] { id, count.ToString("N0", System.Globalization.CultureInfo.CurrentCulture) });
            };
            int sort = -1;
            bool ascending = true;
            _list.ColumnClick += (_, e) =>
            {
                ascending = sort == e.Column ? !ascending : e.Column == 0;
                sort = e.Column;
                _packets.Sort((a, b) => (ascending ? 1 : -1) * (sort == 0
                    ? StringComparer.OrdinalIgnoreCase.Compare(a.ID, b.ID) : a.Count.CompareTo(b.Count)));
                _list.Columns[0].Text = "ID посылки" + (sort == 0 ? ascending ? " ↑" : " ↓" : "");
                _list.Columns[1].Text = "Кол-во посылок" + (sort == 1 ? ascending ? " ↑" : " ↓" : "");
                ApplyFilter();
            };
            _list.AccessibleName = "CAN ID и количество посылок";
            _list.KeyDown += (_, e) =>
            {
                if (!e.Control || e.KeyCode != Keys.C || _list.SelectedIndices.Count == 0) return;
                e.SuppressKeyPress = true;
                try { Clipboard.SetText(string.Join(Environment.NewLine, _list.SelectedIndices.Cast<int>().Select(i => _filtered[i].ID))); }
                catch (System.Runtime.InteropServices.ExternalException) { System.Media.SystemSounds.Beep.Play(); }
            };
            _list.Resize += (_, _) => FitColumns();
            scrollPanel.AutoScroll = false;
            scrollPanel.Controls.Add(_list);

            labelCount.Text = "Чтение лога…";
            textBoxSearch.Enabled = false;
            Shown += async (_, _) => await LoadAsync();
            FormClosing += (_, _) => _loading.Cancel();
            ThemeManager.Attach(this);
        }

        private async Task LoadAsync()
        {
            UseWaitCursor = true;
            try
            {
                var token = _loading.Token;
                var counts = await Task.Run(() => _collectCounts(token), token);
                if (IsDisposed) return;

                if (counts.Count == 0 && _sourceFolder != null
                    && !LogFolderScanner.EnumerateSupportedLogFiles(_sourceFolder).Any())
                {
                    ThemedMessageBox.Show(this, "В выбранной папке нет файлов .csv, .trc, .asc или .txt.",
                        "Нет логов", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    Close();
                    return;
                }

                _packets = counts.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                                 .Select(kv => (kv.Key, kv.Value))
                                 .ToList();
                textBoxSearch.Enabled = true;
                ApplyFilter();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (IsDisposed) return;
                ThemedMessageBox.Show(this, "Ошибка чтения файла: " + ex.Message,
                    "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Close();
            }
            finally
            {
                if (!IsDisposed) UseWaitCursor = false;
            }
        }

        private void ApplyFilter()
        {
            string query = textBoxSearch.Text.Trim();
            _filtered = string.IsNullOrEmpty(query)
                ? _packets
                : _packets.Where(p => p.ID.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

            int totalPackets = _packets.Sum(p => p.Count);
            int filteredPackets = _filtered.Sum(p => p.Count);
            labelCount.Text = string.IsNullOrEmpty(query)
                ? $"Уникальных ID: {_packets.Count}   Всего посылок: {totalPackets:N0}"
                : $"Найдено ID: {_filtered.Count} из {_packets.Count}   Посылок: {filteredPackets:N0} из {totalPackets:N0}";

            if (_filtered.Count == 0) labelCount.Text = query.Length == 0 ? "В логе нет посылок" : "Нет совпадений. Измените запрос.";
            _list.SelectedIndices.Clear();
            _list.VirtualListSize = _filtered.Count;
            _list.Invalidate();
            FitColumns();
        }

        private void FitColumns()
        {
            if (_list.Columns.Count < 2) return;
            int countWidth = TextRenderer.MeasureText("Кол-во посылок ↑", _list.Font).Width + 20;
            _list.Columns[1].Width = countWidth;
            _list.Columns[0].Width = Math.Max(80, _list.ClientSize.Width - countWidth);
        }

        private void textBoxSearch_TextChanged(object? sender, EventArgs e) => ApplyFilter();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _loading.Dispose();
                components?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
