namespace logReader.UI;

// Decorative headings share the card surface; input controls retain their native behavior.
internal sealed class WorkspaceCardPanel : Panel
{
    private readonly string _title;
    private readonly string _eyebrow;
    private readonly Font _titleFont;
    private readonly Font _eyebrowFont;
    private readonly Control _body;
    private bool _sizing;

    public WorkspaceCardPanel(string title, string eyebrow, Font titleFont, Font eyebrowFont, Control body)
    {
        DoubleBuffered = true;
        _highlight = new Motion(this, Invalidate);
        _title = title;
        _eyebrow = eyebrow;
        _titleFont = titleFont;
        _eyebrowFont = eyebrowFont;
        _body = body;
        Tag = "surface";
        Dock = DockStyle.Top;
        Margin = new Padding(0, 0, 0, 10);
        AccessibleRole = AccessibleRole.Grouping;
        AccessibleName = title;
        AccessibleDescription = eyebrow;
        Padding = new Padding(Design.GroupGap, Design.GroupGap + HeaderHeight(), Design.GroupGap, Design.GroupGap);
        body.Dock = DockStyle.Top;
        body.Margin = Padding.Empty;
        Controls.Add(body);
        body.SizeChanged += (_, _) => UpdateHeight();
        Height = body.PreferredSize.Height + Padding.Vertical;
    }

    private Size _previousSize;

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UiPaint.InvalidateRoundedEdges(this, ref _previousSize);
    }

    private readonly Motion _highlight;
    internal void Highlight(bool active) => _highlight.Move(active ? 1 : 0, 120);

    private int HeaderHeight() => TextRenderer.MeasureText(_eyebrow, _eyebrowFont).Height + 4
        + TextRenderer.MeasureText(_title, _titleFont).Height + 12;

    private void UpdateHeight()
    {
        if (_sizing || Height == _body.Height + Padding.Vertical) return;
        _sizing = true;
        try { Height = _body.Height + Padding.Vertical; }
        finally { _sizing = false; }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width <= 2 || Height <= 2) return;
        var palette = ThemeManager.Current;
        e.Graphics.Clear(palette.Background);
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var shape = UiPaint.Rounded(Rectangle.Inflate(ClientRectangle, -1, -1), LogicalToDeviceUnits(UiPaint.CardRadius));
        using var fill = new SolidBrush(UiPaint.Blend(palette.Surface, palette.AccentSoft, _highlight.Value * .42f));
        using var border = new Pen(UiPaint.Blend(palette.Surface, palette.Accent, _highlight.Value), 2);
        e.Graphics.FillPath(fill, shape);
        e.Graphics.DrawPath(border, shape);
        int y = LogicalToDeviceUnits(16);
        int width = Math.Max(1, ClientSize.Width - LogicalToDeviceUnits(32));
        int eyebrowHeight = TextRenderer.MeasureText(e.Graphics, _eyebrow, _eyebrowFont).Height;
        TextRenderer.DrawText(e.Graphics, _eyebrow, _eyebrowFont,
            new Rectangle(LogicalToDeviceUnits(16), y, width, eyebrowHeight), ThemeManager.Current.Muted,
            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        y += eyebrowHeight + LogicalToDeviceUnits(4);
        TextRenderer.DrawText(e.Graphics, _title, _titleFont,
            new Rectangle(LogicalToDeviceUnits(16), y, width, Padding.Top - y), ThemeManager.Current.Text,
            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }
}
