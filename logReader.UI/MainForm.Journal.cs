using System.Collections.Concurrent;
using System.Text;

namespace logReader.UI;

public partial class MainForm
{
    private readonly record struct JournalEntry(DateTime Time, string Level, string Text);
    private readonly ConcurrentQueue<string> _messages = new();
    private readonly List<JournalEntry> _entries = [];
    private int _posted;
    private Button _collapse = null!;
    private bool _collapsed;
    private TableLayoutPanel _journal = null!;
    private readonly Panel _journalGrip = new()
    {
        Name = "journalGrip", Tag = "background", Dock = DockStyle.Bottom, Height = 5,
        Margin = Padding.Empty, Cursor = Cursors.HSplit, TabStop = false
    };
    private int? _requestedJournalHeight;

    private void Log(string message)
    {
        if (IsDisposed || Disposing) return;
        _messages.Enqueue(message);
        if (!InvokeRequired) { FlushMessages(); return; }
        if (!IsHandleCreated || Interlocked.Exchange(ref _posted, 1) != 0) return;
        try { BeginInvoke(FlushMessages); }
        catch (InvalidOperationException) when (!IsHandleCreated || IsDisposed) { Interlocked.Exchange(ref _posted, 0); }
    }

    private void FlushMessages()
    {
        Interlocked.Exchange(ref _posted, 0);
        if (IsDisposed || Disposing || _messages.IsEmpty) return;
        var batch = new StringBuilder();
        while (_messages.TryDequeue(out var message))
        {
            string level = IsWorkspaceError(message) ? "Ошибка"
                : message.Contains("предупреждение", StringComparison.OrdinalIgnoreCase) ? "Предупреждение"
                : message.Contains("успешно", StringComparison.OrdinalIgnoreCase) || message.StartsWith("Готово:") ? "Готово" : "Событие";
            _entries.Add(new(DateTime.Now, level, message));
            batch.AppendLine(message);
            UpdateWorkspaceStatusFromLog(message);
        }
        int start = textBoxLog.SelectionStart, length = textBoxLog.SelectionLength;
        bool reading = textBoxLog.Focused && (length != 0 || start < textBoxLog.TextLength);
        textBoxLog.AppendText(batch.ToString());
        if (reading) { textBoxLog.Select(start, length); textBoxLog.ScrollToCaret(); }
    }

    private void ShowJournal()
    {
        if (_collapsed) ToggleJournal();
    }

    private void AttachJournalGrip()
    {
        // A plain background gap keeps mouse capture without SplitContainer's
        // focus rectangle or reversible dotted drag line.
        contentSplit.Controls.Add(_journalGrip);
        contentSplit.Controls.Add(_journal);
        int? anchor = null;
        _journalGrip.MouseDown += (_, e) =>
        {
            if (_collapsed || e.Button != MouseButtons.Left) return;
            anchor = e.Y;
            _journalGrip.Capture = true;
        };
        _journalGrip.MouseMove += (_, e) =>
        {
            if (anchor is not int offset || !_journalGrip.Capture || _collapsed) return;
            int height = _journal.Height + offset - e.Y;
            int next = ClampJournalHeight(height);
            if (next == _journal.Height) return;
            _requestedJournalHeight = next;
            _journal.Height = next;
            // Mouse movement can starve queued WM_PAINT messages. Flush only
            // invalidated regions of the docked workspace before the next move.
            ThemeManager.PaintPendingChanges(contentSplit);
        };
        _journalGrip.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) _journalGrip.Capture = false;
        };
        _journalGrip.MouseCaptureChanged += (_, _) => { if (!_journalGrip.Capture) anchor = null; };
        int lastHeight = -1;
        contentSplit.Resize += (_, _) =>
        {
            if (lastHeight == contentSplit.ClientSize.Height) return;
            lastHeight = contentSplit.ClientSize.Height;
            UpdateJournalHeight();
        };
        Shown += (_, _) => UpdateJournalHeight();
    }

    private int ClampJournalHeight(int requested)
    {
        int min = LogicalToDeviceUnits(80);
        int max = contentSplit.ClientSize.Height - _journalGrip.Height - LogicalToDeviceUnits(400);
        return Math.Clamp(requested, min, Math.Max(min, max));
    }

    private void UpdateJournalHeight()
    {
        int available = contentSplit.ClientSize.Height - _journalGrip.Height;
        int initial = Math.Min(LogicalToDeviceUnits(145), available - LogicalToDeviceUnits(494));
        int height = _collapsed ? LogicalToDeviceUnits(46) : ClampJournalHeight(_requestedJournalHeight ?? initial);
        if (_journal.Height != height) _journal.Height = height;
    }

    private void ToggleJournal()
    {
        _collapsed = !_collapsed;
        _journalGrip.Capture = false;
        _journalGrip.Cursor = _collapsed ? Cursors.Default : Cursors.HSplit;
        textBoxLog.Visible = !_collapsed;
        _collapse.Text = _collapsed ? "Развернуть" : "Свернуть";
        UpdateJournalHeight();
    }

    private void JournalTools(TableLayoutPanel journal, Label title)
    {
        var line = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        title.Dock = DockStyle.Left;
        title.Padding = new Padding(0,4,0,0);
        line.Controls.Add(title);
        Button Action(string caption, string id, EventHandler click)
        {
            var button = new Button { Dock = DockStyle.Right, Text = caption, Name = id, Width = 104, Cursor = Cursors.Hand };
            button.Click += click;
            line.Controls.Add(button);
            return button;
        }
        Action("Поиск и фильтр", "journalSearch", (_, _) => BrowseJournal());
        Action("Копировать", "journalCopy", (_, _) =>
        {
            if (CopyText(textBoxLog.Text)) NotifySession("Журнал скопирован");
        });
        Action("Очистить", "journalClear", (_, _) => { _entries.Clear(); textBoxLog.Clear(); });
        _collapse = Action("Свернуть", "journalCollapse", (_, _) => ToggleJournal());
        journal.Controls.Add(line, 0, 0);
    }

    private static bool CopyText(string text)
    {
        if (text.Length == 0) return false;
        try { Clipboard.SetText(text); return true; }
        catch (System.Runtime.InteropServices.ExternalException) { System.Media.SystemSounds.Beep.Play(); return false; }
    }

    private void BrowseJournal()
    {
        using var dialog = new Form { Text = "Журнал операций · снимок на " + DateTime.Now.ToString("HH:mm:ss"),
            ClientSize = new Size(900, 520), MinimumSize = new Size(620, 320), StartPosition = FormStartPosition.CenterParent,
            Padding = new Padding(16) };
        var search = new TextBox { Dock = DockStyle.Fill, PlaceholderText = "Поиск по сообщениям", AccessibleName = "Поиск в журнале" };
        var level = new ComboBox { Dock = DockStyle.Left, Width = 160, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Уровень" };
        level.Items.AddRange(["Все сообщения","Ошибка","Предупреждение","Готово","Событие"]);
        level.SelectedIndex = 0;
        var line = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(0, 0, 0, 8) };
        var searchBox = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 0, 8, 0) };
        searchBox.Controls.Add(search);
        var copy = new Button { Text = "Скопировать", Dock = DockStyle.Right, Width = 120 };
        var close = new Button { Text = "Закрыть", Dock = DockStyle.Right, Width = 96, DialogResult = DialogResult.Cancel };
        line.Controls.AddRange([searchBox, level, copy, close]);
        dialog.CancelButton = close;
        dialog.Shown += (_, _) => search.Focus();
        var grid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, RowHeadersVisible = false, AllowUserToAddRows = false,
            VirtualMode = true, AllowUserToDeleteRows = false, AccessibleName = "Сообщения журнала" };
        grid.Columns.Add("time", "Время");
        grid.Columns.Add("level", "Уровень");
        grid.Columns[1].Width = 140;
        grid.Columns.Add("message", "Сообщение");
        grid.Columns[2].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        foreach (DataGridViewColumn column in grid.Columns) column.SortMode = DataGridViewColumnSortMode.NotSortable;
        var snapshot = _entries.ToArray();
        JournalEntry[] rows = snapshot;
        void Filter()
        {
            rows = snapshot.Where(r => (level.SelectedIndex == 0 || level.Text == r.Level)
                && r.Text.Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
            grid.RowCount = rows.Length;
            grid.Invalidate();
        }
        grid.CellValueNeeded += (_, e) =>
        {
            if ((uint)e.RowIndex >= rows.Length) return;
            var row = rows[e.RowIndex];
            e.Value = e.ColumnIndex switch { 0 => row.Time.ToString("HH:mm:ss"), 1 => row.Level, _ => row.Text };
        };
        grid.CellFormatting += (_, e) =>
        {
            if ((uint)e.RowIndex >= rows.Length || e.ColumnIndex != 1 || e.CellStyle == null) return;
            var p = ThemeManager.Current;
            e.CellStyle.ForeColor = rows[e.RowIndex].Level switch
            {
                "Ошибка" => p.Danger, "Готово" => p.Success, "Предупреждение" => ThemeManager.Mode == ThemeMode.Dark ? p.Accent : Color.SaddleBrown, _ => p.Text
            };
        };
        search.TextChanged += (_, _) => Filter();
        level.SelectedIndexChanged += (_, _) => Filter();
        copy.Click += (_, _) => CopyText(string.Join(Environment.NewLine, rows.Select(r => $"{r.Time:HH:mm:ss}  {r.Level}  {r.Text}")));
        Filter();
        dialog.Controls.AddRange([grid, line]);
        UiScaling.Apply(dialog);
        ThemeManager.Attach(dialog);
        dialog.ShowDialog(this);
    }

    // Reading the latest sample caps UI work even when a parser posts thousands of updates.
    private sealed class ProgressBuffer : IProgress<ProcessingProgress>
    {
        private ProcessingProgress _latest;
        private readonly object _gate = new();
        public void Report(ProcessingProgress value) { lock (_gate) _latest = value; }
        internal ProcessingProgress Read() { lock (_gate) return _latest; }
    }
}
