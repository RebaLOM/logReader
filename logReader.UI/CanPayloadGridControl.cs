using System.ComponentModel;
using logReader;

namespace logReader.UI
{
    internal sealed record SignalOverlay(
        string Name,
        int StartBit,
        int Length,
        bool IsLittleEndian,
        Color Color,
        bool IsCurrent = false);

    internal enum CanPayloadGridMode
    {
        View,
        Edit
    }

    internal sealed class OverlaySelectedEventArgs : EventArgs
    {
        public string? OverlayName { get; init; }
    }

    internal sealed class CanPayloadGridControl : UserControl
    {
        // Размеры заданы для 96 DPI и пересчитываются в пиксели устройства.
        private int CellSize => LogicalToDeviceUnits(24);
        private int LabelColWidth => LogicalToDeviceUnits(34);
        private int HeaderRowHeight => LogicalToDeviceUnits(22);
        private int LegendRowHeight => LogicalToDeviceUnits(18);

        private static Color EmptyCell => ThemeManager.Current.SurfaceAlt;
        private static Color ConflictColor => ThemeManager.Current.Danger;

        private int _dlc = 8;
        private CanPayloadGridMode _mode = CanPayloadGridMode.View;
        private bool _showLegend = true;
        private bool _binByteMode;
        private int _binByteIndex;
        private bool _littleEndian = true;
        private int _selectionStartBit;
        private int _selectionLength = 1;
        private HashSet<int> _selectionBits = new();
        private bool _suppressSelectionEvent;

        private List<SignalOverlay> _overlays = new();
        private readonly ToolTip _tip = new();
        private int _cursorBit = -1;
        private readonly HashSet<int> _hoveredBits = [];
        private int? _keyboardAnchor;
        private readonly Motion _hover;
        private int? _dragAnchorBit;
        private int? _dragHoverBit;

        public CanPayloadGridControl()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = ThemeManager.Current.Surface;
            TabStop = true;
            AccessibleName = "Биты CAN";
            AccessibleDescription = "Стрелки — перемещение, Shift и стрелки — диапазон, пробел — применить.";
            _hover = new Motion(this, InvalidateCursor);
            Disposed += (_, _) => _tip.Dispose();
            UpdatePreferredSize();
        }

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int Dlc
        {
            get => _dlc;
            set
            {
                int v = Math.Clamp(value, 1, 8);
                if (_dlc == v) return;
                _dlc = v;
                _keyboardAnchor = null;
                _cursorBit = -1;
                UpdatePreferredSize();
                Invalidate();
            }
        }

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public CanPayloadGridMode Mode
        {
            get => _mode;
            set
            {
                if (_mode == value) return;
                _mode = value;
                Invalidate();
            }
        }

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool ShowLegend
        {
            get => _showLegend;
            set
            {
                if (_showLegend == value) return;
                _showLegend = value;
                UpdatePreferredSize();
                Invalidate();
            }
        }

        // BIN: подсветка только одной строки байта.
        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool BinByteMode
        {
            get => _binByteMode;
            set
            {
                if (_binByteMode == value) return;
                _binByteMode = value;
                Invalidate();
            }
        }

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int BinByteIndex
        {
            get => _binByteIndex;
            set
            {
                int v = Math.Clamp(value, 0, _dlc - 1);
                if (_binByteIndex == v) return;
                _binByteIndex = v;
                Invalidate();
            }
        }

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool IsLittleEndian
        {
            get => _littleEndian;
            set
            {
                if (_littleEndian == value) return;
                _littleEndian = value;
                Invalidate();
            }
        }

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public IReadOnlyList<SignalOverlay> Overlays
        {
            get => _overlays;
            set
            {
                _overlays = value?.ToList() ?? new List<SignalOverlay>();
                _hoveredBits.Clear();
                _cursorBit = -1;
                UpdatePreferredSize();
                Invalidate();
            }
        }

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int SelectionStartBit
        {
            get => _selectionStartBit;
            set => SetSelection(value, _selectionLength, fireEvent: false);
        }

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int SelectionLength
        {
            get => _selectionLength;
            set => SetSelection(_selectionStartBit, value, fireEvent: false);
        }

        public event EventHandler? SelectionChanged;
        public event EventHandler<OverlaySelectedEventArgs>? OverlaySelected;

        public void SetSelection(int startBit, int length, bool fireEvent = true)
        {
            length = Math.Max(1, length);
            if (_selectionStartBit == startBit && _selectionLength == length
                && _selectionBits.Count > 0)
            {
                return;
            }

            _selectionStartBit = startBit;
            _selectionLength = length;
            RebuildSelectionBits();
            Invalidate();

            if (fireEvent && !_suppressSelectionEvent)
                SelectionChanged?.Invoke(this, EventArgs.Empty);
        }

        private void RebuildSelectionBits()
        {
            _selectionBits = new HashSet<int>(
                BitMath.EnumerateSignalBits(_selectionStartBit, _selectionLength, _littleEndian));
        }

        public void SetSelectionFromFields(int byteIndex, int bitInByte, int length, bool littleEndian, bool fireEvent = true)
        {
            _littleEndian = littleEndian;
            int start = BitMath.CellToGlobalBit(byteIndex, bitInByte);
            SetSelection(start, length, fireEvent);
        }

        public void ApplySelectionToFields(out int byteIndex, out int bitInByte, out int length)
        {
            byteIndex = _selectionStartBit / 8;
            bitInByte = _selectionStartBit % 8;
            length = _selectionLength;
        }

        public static Color ColorForSignalName(string name) =>
            CanPayloadGridPalette.ColorForName(name);

        // Форма масштабирует размер контрола сама; здесь размер считается от DPI, поэтому
        // после масштабирования его пересчитываем, а не умножаем повторно.
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        {
            base.ScaleControl(factor, specified);
            UpdatePreferredSize();
        }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            UpdatePreferredSize();
            Invalidate();
        }

        private void UpdatePreferredSize()
        {
            int gridH = HeaderRowHeight + _dlc * CellSize + LogicalToDeviceUnits(8);
            int legendH = _showLegend && _overlays.Count > 0 ? LogicalToDeviceUnits(6) + _overlays.Count * LegendRowHeight : 0;
            int w = LabelColWidth + 8 * CellSize + LogicalToDeviceUnits(16);
            int h = gridH + legendH + LogicalToDeviceUnits(4);
            MinimumSize = new Size(w, h);
            Size = new Size(w, h);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.Clear(BackColor);

            int payloadBits = _dlc * 8;
            var owners = new SignalOverlay?[payloadBits];
            var overlapCount = new int[payloadBits];
            BuildOwnership(owners, overlapCount, payloadBits);

            bool viewHighlightActive = _mode == CanPayloadGridMode.View && _overlays.Any(o => o.IsCurrent);
            var currentOverlayBits = new HashSet<int>();
            if (viewHighlightActive)
            {
                foreach (var ov in _overlays.Where(o => o.IsCurrent))
                {
                    foreach (int bit in BitMath.EnumerateSignalBits(ov.StartBit, ov.Length, ov.IsLittleEndian))
                    {
                        if (bit >= 0 && bit < payloadBits)
                            currentOverlayBits.Add(bit);
                    }
                }
            }

            using var gridPen = new Pen(ThemeManager.Current.Border);
            using var selectionPen = new Pen(ThemeManager.Current.Accent, Math.Max(2, LogicalToDeviceUnits(2)));
            using var previewBrush = new SolidBrush(Color.FromArgb(90, ThemeManager.Current.Accent));
            HashSet<int>? preview = null;
            if (_dragAnchorBit is int anchor && _dragHoverBit is int hover
                && TryPreviewBits(anchor, hover, payloadBits, out var previewBits))
                preview = previewBits;

            for (int row = 0; row < _dlc; row++)
            {
                if (_binByteMode && row != _binByteIndex)
                    continue;

                int y = HeaderRowHeight + row * CellSize;
                string rowLabel = $"B{row}";
                TextRenderer.DrawText(g, rowLabel, Font, new Rectangle(0, y, LabelColWidth - 4, CellSize),
                    ForeColor, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);

                for (int col = 0; col < 8; col++)
                {
                    int bitInByte = 7 - col;
                    int global = BitMath.CellToGlobalBit(row, bitInByte);
                    if (global >= payloadBits) continue;

                    var rect = CellRect(row, col);
                    if (!e.ClipRectangle.IntersectsWith(Rectangle.Inflate(rect, 1, 1))) continue;
                    bool dimmed = !_binByteMode && owners[global] != null && (
                        (_mode == CanPayloadGridMode.Edit && !owners[global]!.IsCurrent)
                        || (viewHighlightActive && !owners[global]!.IsCurrent));

                    Color fill = EmptyCell;
                    var owner = owners[global];
                    if (owner != null)
                        fill = dimmed ? Blend(owner.Color, EmptyCell, 0.55f) : owner.Color;

                    if (overlapCount[global] > 1)
                        fill = Blend(ConflictColor, fill, 0.45f);

                    if (_hoveredBits.Contains(global))
                        fill = UiPaint.Blend(fill, ThemeManager.Current.Accent, (global == _cursorBit ? .6f : .32f) * _hover.Value);
                    using var brush = new SolidBrush(fill);
                    g.FillRectangle(brush, rect);
                    g.DrawRectangle(gridPen, rect);
                    if (Focused && _cursorBit == global)
                        ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(rect, -3, -3), ForeColor, fill);

                    bool selected = (_mode == CanPayloadGridMode.Edit && _selectionBits.Contains(global))
                                    || (viewHighlightActive && currentOverlayBits.Contains(global));
                    if (selected)
                        g.DrawRectangle(selectionPen, Rectangle.Inflate(rect, -1, -1));

                    if (preview != null && preview.Contains(global))
                        g.FillRectangle(previewBrush, rect);
                }
            }

            for (int col = 0; col < 8; col++)
            {
                int bitInByte = 7 - col;
                int x = LabelColWidth + col * CellSize;
                TextRenderer.DrawText(g, bitInByte.ToString(System.Globalization.CultureInfo.InvariantCulture), Font,
                    new Rectangle(x, 2, CellSize, HeaderRowHeight - 2),
                    ThemeManager.Current.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }

            if (_showLegend && _overlays.Count > 0)
                PaintLegend(g);
            if (_mode == CanPayloadGridMode.Edit)
            {
                int x = LabelColWidth + 8 * CellSize + LogicalToDeviceUnits(24);
                if (Width - x >= LogicalToDeviceUnits(175))
                {
                    var selection = preview ?? _selectionBits;
                    string hint = $"Выделено бит: {selection.Count}" + Environment.NewLine
                        + (_littleEndian ? "Intel · little-endian" : "Motorola · big-endian") + Environment.NewLine + Environment.NewLine
                        + "Стрелки — перемещение" + Environment.NewLine + "Shift + стрелки — диапазон" + Environment.NewLine + "Пробел — применить";
                    TextRenderer.DrawText(g, hint, Font, new Rectangle(x, HeaderRowHeight, Width - x, Height - HeaderRowHeight),
                        ThemeManager.Current.Muted, TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
                }
            }
        }

        private void PaintLegend(Graphics g)
        {
            int y = HeaderRowHeight + _dlc * CellSize + LogicalToDeviceUnits(8);
            int swatchSize = LogicalToDeviceUnits(12);
            int textLeft = LogicalToDeviceUnits(22);
            foreach (var ov in _overlays.DistinctBy(o => o.Name))
            {
                var swatch = new Rectangle(LogicalToDeviceUnits(4), y + (LegendRowHeight - swatchSize) / 2, swatchSize, swatchSize);
                using var brush = new SolidBrush(ov.Color);
                g.FillRectangle(brush, swatch);
                g.DrawRectangle(Pens.Gray, swatch);
                TextRenderer.DrawText(g, ov.Name, Font, new Rectangle(textLeft, y, Width - textLeft - 2, LegendRowHeight),
                    ForeColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                y += LegendRowHeight;
            }
        }

        private Rectangle CellRect(int row, int col)
        {
            int x = LabelColWidth + col * CellSize;
            int y = HeaderRowHeight + row * CellSize;
            return new Rectangle(x + 1, y + 1, CellSize - 2, CellSize - 2);
        }

        private bool TryHitTest(Point client, out int globalBit)
        {
            globalBit = -1;
            int payloadBits = _dlc * 8;
            for (int row = 0; row < _dlc; row++)
            {
                if (_binByteMode && row != _binByteIndex) continue;
                for (int col = 0; col < 8; col++)
                {
                    if (!CellRect(row, col).Contains(client)) continue;
                    int bitInByte = 7 - col;
                    globalBit = BitMath.CellToGlobalBit(row, bitInByte);
                    return globalBit < payloadBits;
                }
            }
            return false;
        }

        private void InvalidateCursor()
        {
            foreach (int bit in _hoveredBits)
                Invalidate(Rectangle.Inflate(CellRect(bit / 8, 7 - bit % 8), 2, 2));
            if (_cursorBit < 0) _hoveredBits.Clear();
        }

        private void CursorAt(int bit, bool keyboard)
        {
            if ((uint)bit >= _dlc * 8) return;
            if (_cursorBit == bit && !keyboard) return;
            InvalidateCursor();
            _cursorBit = bit;
            var owners = new SignalOverlay?[_dlc * 8];
            var overlaps = new int[owners.Length];
            BuildOwnership(owners, overlaps, owners.Length);
            _hoveredBits.Clear();
            _hoveredBits.Add(bit);
            bool intel = owners[bit]?.IsLittleEndian ?? _littleEndian;
            string info = $"Байт {bit / 8}, бит {bit % 8}  ·  {(intel ? "Intel" : "Motorola")}";
            if (owners[bit] is { } signal)
            {
                info += $"  ·  {signal.Name} ({signal.Length} бит)";
                _hoveredBits.UnionWith(BitMath.EnumerateSignalBits(signal.StartBit, signal.Length, intel)
                    .Where(b => (uint)b < owners.Length));
            }
            if (overlaps[bit] > 1) info += $"  ·  Пересечение сигналов: {overlaps[bit]}";
            AccessibleDescription = info;
            _tip.SetToolTip(this, info);
            _hover.Move(0, 0);
            _hover.Move(1, keyboard ? 0 : 100);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!Focused) { InvalidateCursor(); _cursorBit = -1; _hover.Move(0, 0); }
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            if (_dlc > 0) CursorAt(_binByteMode ? _binByteIndex * 8 : Math.Clamp(_selectionStartBit, 0, _dlc * 8 - 1), true);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            _keyboardAnchor = null;
            _hover.Move(0, 0);
        }

        protected override bool IsInputKey(Keys keyData) =>
            (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Space || base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (_dlc < 1 || e.KeyCode is not (Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Space)) return;
            e.SuppressKeyPress = true;
            int bit = Math.Clamp(_cursorBit, 0, _dlc * 8 - 1);
            int row = bit / 8, index = bit % 8;
            switch (e.KeyCode)
            {
                case Keys.Up: row--; break;
                case Keys.Down: row++; break;
                case Keys.Left: index++; break;
                case Keys.Right: index--; break;
                case Keys.Space:
                    if (_mode == CanPayloadGridMode.Edit) CommitRange(_keyboardAnchor ?? bit, bit);
                    else HandleViewModeClick(CellRect(row, 7 - index).Location);
                    _keyboardAnchor = null;
                    return;
            }
            if (e.Shift) _keyboardAnchor ??= bit; else _keyboardAnchor = null;
            int next = (_binByteMode ? _binByteIndex : Math.Clamp(row, 0, _dlc - 1)) * 8 + Math.Clamp(index, 0, 7);
            CursorAt(next, true);
            if (_mode == CanPayloadGridMode.Edit && _keyboardAnchor is int start) CommitRange(start, next);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            _keyboardAnchor = null;

            if (_mode == CanPayloadGridMode.View)
            {
                HandleViewModeClick(e.Location);
                return;
            }

            if (_mode != CanPayloadGridMode.Edit) return;
            if (!TryHitTest(e.Location, out int bit)) return;
            _dragAnchorBit = bit;
            Capture = true;
            PreviewRange(bit);
        }

        private void HandleViewModeClick(Point location)
        {
            if (!TryHitTest(location, out int bit))
            {
                OverlaySelected?.Invoke(this, new OverlaySelectedEventArgs { OverlayName = null });
                return;
            }

            int payloadBits = _dlc * 8;
            var owners = new SignalOverlay?[payloadBits];
            var overlapCount = new int[payloadBits];
            BuildOwnership(owners, overlapCount, payloadBits);

            string? name = bit >= 0 && bit < payloadBits ? owners[bit]?.Name : null;
            OverlaySelected?.Invoke(this, new OverlaySelectedEventArgs { OverlayName = name });
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!TryHitTest(e.Location, out int bit))
            {
                if (!Focused && _cursorBit != -1) { _cursorBit = -1; InvalidateCursor(); _tip.SetToolTip(this, null); }
                return;
            }
            if (_dragAnchorBit == null) { CursorAt(bit, false); return; }
            if (_dragHoverBit == bit) return;
            PreviewRange(bit);
        }

        private void PreviewRange(int target)
        {
            if (_dragAnchorBit is not int anchor) return;
            if (_dragHoverBit is int last && TryPreviewBits(anchor, last, _dlc * 8, out var previous))
                InvalidateRange(previous);
            _dragHoverBit = target;
            bool valid = TryPreviewBits(anchor, target, _dlc * 8, out var bits);
            InvalidateRange(bits);
            AccessibleDescription = valid
                ? $"Выделено бит: {bits.Count}  ·  {(_littleEndian ? "Intel" : "Motorola")}" : "Недопустимый диапазон";
            _tip.SetToolTip(this, AccessibleDescription);
        }

        private void InvalidateRange(IEnumerable<int> bits)
        {
            foreach (int bit in bits)
                Invalidate(Rectangle.Inflate(CellRect(bit / 8, 7 - bit % 8), 2, 2));
            int x = LabelColWidth + 8 * CellSize;
            if (Width > x) Invalidate(new Rectangle(x, 0, Width - x, Height));
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (Capture || !_dragAnchorBit.HasValue) return;
            _dragAnchorBit = _dragHoverBit = null;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragAnchorBit is not int anchor) return;

            Capture = false;
            if (TryHitTest(e.Location, out int target)) CommitRange(anchor, target);
            _dragAnchorBit = _dragHoverBit = null;
            _cursorBit = -1;
            if (TryHitTest(e.Location, out int end)) CursorAt(end, false);
            Invalidate();
        }

        private void CommitRange(int anchor, int target)
        {
            int payloadBits = _dlc * 8;
            bool built = _binByteMode
                ? TryBuildBinSelection(anchor, target, out int binStart, out int binLen)
                : BitMath.TryBuildSelectionFromGlobalBits(anchor, target, _littleEndian, payloadBits, out binStart, out binLen);

            if (built)
            {
                _suppressSelectionEvent = true;
                SetSelection(binStart, binLen, fireEvent: false);
                _suppressSelectionEvent = false;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private bool TryBuildBinSelection(int anchor, int target, out int startBit, out int length)
        {
            startBit = 0;
            length = 0;
            int row = _binByteIndex;
            if (anchor / 8 != row || target / 8 != row) return false;
            int lo = Math.Min(anchor, target);
            int hi = Math.Max(anchor, target);
            startBit = lo;
            length = hi - lo + 1;
            return length > 0;
        }

        private bool TryPreviewBits(int anchor, int hover, int payloadBits, out HashSet<int> bits)
        {
            bits = new HashSet<int>();
            if (_binByteMode)
            {
                if (!TryBuildBinSelection(anchor, hover, out int start, out int len)) return false;
                foreach (int b in BitMath.EnumerateSignalBits(start, len, littleEndian: true))
                    bits.Add(b);
                return true;
            }

            if (!BitMath.TryBuildSelectionFromGlobalBits(anchor, hover, _littleEndian, payloadBits, out int startBit, out int length))
                return false;
            foreach (int b in BitMath.EnumerateSignalBits(startBit, length, _littleEndian))
                bits.Add(b);
            return true;
        }

        private void BuildOwnership(SignalOverlay?[] owners, int[] overlapCount, int payloadBits)
        {
            foreach (var ov in _overlays)
            {
                foreach (int bit in BitMath.EnumerateSignalBits(ov.StartBit, ov.Length, ov.IsLittleEndian))
                {
                    if (bit < 0 || bit >= payloadBits) continue;
                    overlapCount[bit]++;
                    owners[bit] ??= ov;
                }
            }
        }

        private static Color Blend(Color a, Color b, float t)
        {
            float u = 1f - t;
            return Color.FromArgb(
                255,
                (int)(a.R * t + b.R * u),
                (int)(a.G * t + b.G * u),
                (int)(a.B * t + b.B * u));
        }
    }

    internal static class CanPayloadGridPalette
    {
        private static readonly Color[] Colors =
        {
            Color.FromArgb(91, 141, 239),
            Color.FromArgb(246, 153, 63),
            Color.FromArgb(87, 187, 138),
            Color.FromArgb(214, 96, 150),
            Color.FromArgb(168, 118, 220),
            Color.FromArgb(60, 170, 193),
            Color.FromArgb(220, 176, 74),
            Color.FromArgb(140, 150, 165),
            Color.FromArgb(111, 183, 128),
            Color.FromArgb(196, 120, 90),
            Color.FromArgb(120, 145, 210),
            Color.FromArgb(175, 130, 190),
            Color.FromArgb(100, 175, 160),
            Color.FromArgb(210, 140, 120),
            Color.FromArgb(130, 160, 100),
            Color.FromArgb(170, 110, 110),
        };

        public static Color ColorForName(string name)
        {
            if (string.IsNullOrEmpty(name)) return Colors[0];
            return Colors[PaletteIndex(name)];
        }

        public static IReadOnlyDictionary<string, Color> AssignColors(IEnumerable<string> names)
        {
            var map = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);
            var used = new HashSet<int>();
            foreach (string name in names)
            {
                if (string.IsNullOrEmpty(name) || map.ContainsKey(name))
                    continue;

                int preferred = PaletteIndex(name);
                int idx = FindFreeIndex(preferred, used);
                used.Add(idx);
                map[name] = Colors[idx];
            }
            return map;
        }

        private static int FindFreeIndex(int preferred, HashSet<int> used)
        {
            if (!used.Contains(preferred))
                return preferred;
            for (int offset = 1; offset < Colors.Length; offset++)
            {
                int idx = (preferred + offset) % Colors.Length;
                if (!used.Contains(idx))
                    return idx;
            }
            return preferred;
        }

        // Math.Abs(int.MinValue) бросает OverflowException — берём хеш без знакового бита.
        private static int PaletteIndex(string name) => (StableHash(name) & int.MaxValue) % Colors.Length;

        private static int StableHash(string s)
        {
            unchecked
            {
                int h = 17;
                foreach (char c in s)
                    h = h * 31 + char.ToUpperInvariant(c);
                return h;
            }
        }
    }
}
