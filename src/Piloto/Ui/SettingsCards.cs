// The cards of the settings window — the rounded card holding rows, the grid of option or status cards and the
// permission card. The grid and the permission card derive from ThemedPanel, the card uses its surface painting.
using Piloto.Bar;
namespace Piloto.Ui;

/// <summary>
/// A rounded-surface card with rows, with thin dividers between the visible ones. It is a <see cref="FlowLayoutPanel"/>
/// (the rows flow from top to bottom), so it implements <see cref="IThemed"/> and paints with
/// <see cref="ThemedPanel.PaintSurface"/> instead of deriving from <see cref="ThemedPanel"/>.
/// </summary>
internal sealed class SettingsCard : FlowLayoutPanel, IThemed
{
    BarStyle theme = BarStyle.SystemTheme();

    /// <summary>Creates a card with its rows (1 px under each one, where the divider is painted).</summary>
    internal SettingsCard(params Control[] rows)
    {
        FlowDirection = FlowDirection.TopDown; WrapContents = false;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
            | ControlStyles.UserPaint, true);
        // One pixel under each row: the divider is painted in that gap.
        foreach (var r in rows) { r.Margin = new Padding(0, 0, 0, 1); Controls.Add(r); }
    }

    int Px(float n) => ThemedPanel.Px(n, DeviceDpi);

    /// <summary>The card's inner width: 18 px of padding on each side, as in the design; the rows get that width.</summary>
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        Padding = new Padding(Px(18), Px(4), Px(18), Px(4));
        int inner = Width - Padding.Horizontal;
        foreach (Control c in Controls) if (c.Width != inner) c.Width = inner;
    }

    /// <summary>The card's height follows the visible rows (the width is the page's).</summary>
    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        var last = Controls.Cast<Control>().Where(c => c.Visible).OrderBy(c => c.Bottom).LastOrDefault();
        int height = (last == null ? Padding.Top : last.Bottom) + Padding.Bottom;
        if (Visible && Height != height) Height = height;
        Invalidate();
    }

    /// <inheritdoc/>
    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (Visible) PerformLayout(); }

    /// <inheritdoc/>
    public override Size GetPreferredSize(Size proposedSize) => Size;

    /// <inheritdoc/>
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        ThemedPanel.PaintSurface(g, this, theme, Tokens.RadiusCard);
        // A divider under every visible row except the last one.
        var visible = Controls.Cast<Control>().Where(c => c.Visible).ToList();
        using var line = new Pen(theme.T.Divider);
        for (int i = 0; i < visible.Count - 1; i++) g.DrawLine(line, visible[i].Left, visible[i].Bottom, visible[i].Right,
            visible[i].Bottom);
    }

    /// <inheritdoc/>
    protected override void OnPaint(PaintEventArgs e) { }

    /// <inheritdoc/>
    public void Retheme(BarStyle theme) { this.theme = theme; BackColor = theme.T.Surface; Invalidate(); }
}

/// <summary>Option or status cards side by side in equal columns (rows of <see cref="Columns"/>).</summary>
internal sealed class CardGrid : ThemedPanel
{
    /// <summary>How many cards per row.</summary>
    internal int Columns;

    /// <summary>Creates a grid with its cards.</summary>
    internal CardGrid(int columns, params Control[] cards) { Columns = columns; Controls.AddRange(cards); Margin = Padding.Empty; }

    static int CardHeight(Control c, int w) => c is OptionCard o ? o.Measure(w) : c is StatusCard sc ? sc.Measure(w) : c.Height;

    /// <inheritdoc/>
    protected override bool LayoutWhenShown => true;

    /// <summary>The height the grid needs at a width (device pixels); <c>SettingsRow</c> uses it in its layout.</summary>
    internal int Measure(int width)
    {
        var cards = Controls.Cast<Control>().Where(c => c.Visible || !IsHandleCreated).ToList();
        if (cards.Count == 0 || width <= 0) return 0;
        int columns = Math.Min(Columns, cards.Count), gap = Px(12), w = (width - gap * (columns - 1)) / columns, h = 0;
        for (int start = 0; start < cards.Count; start += columns) h += cards.Skip(start).Take(columns).Max(c => CardHeight(c, w)) + gap;
        return h - gap;
    }

    /// <inheritdoc/>
    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        var cards = Controls.Cast<Control>().Where(c => c.Visible).ToList();
        if (cards.Count == 0 || Width <= 0) return;
        int columns = Math.Min(Columns, cards.Count), gap = Px(12);
        int w = (Width - gap * (columns - 1)) / columns;
        int y = 0;
        for (int start = 0; start < cards.Count; start += columns)
        {
            var row = cards.Skip(start).Take(columns).ToList();
            int h = row.Max(c => CardHeight(c, w));
            for (int i = 0; i < row.Count; i++) row[i]
                .SetBounds(i * (w + gap), y, i == row.Count - 1 && row.Count == columns ? Width - i * (w + gap) : w, h);
            y += h + gap;
        }
        int height = y - gap;
        if (Height != height) Height = height;
    }

    /// <inheritdoc/>
    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); PerformLayout(); }

    /// <inheritdoc/>
    protected override void OnRetheme(BarStyle theme) { BackColor = theme.T.Window; }
}

/// <summary>A permission card from the design: name, state badge, explanation and (when there is something to do) its button.</summary>
internal sealed class StatusCard : ThemedPanel
{
    /// <summary>The card's name.</summary>
    internal string Title = "";
    /// <summary>The explanation under the name.</summary>
    internal string Hint = "";
    /// <summary>The badge text ("Allowed", "Check", "Limited").</summary>
    internal string State = "";
    /// <summary>Amber badge (restricted).</summary>
    internal bool Warn;
    /// <summary>Accent badge (ready).</summary>
    internal bool Ready;
    /// <summary>The card's button; null when there is none.</summary>
    internal readonly Control? Action;

    /// <summary>Creates a card, with the button when given.</summary>
    internal StatusCard(Control? action = null)
    {
        Action = action;
        if (action != null) Controls.Add(action);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
            | ControlStyles.UserPaint, true);
        AccessibleRole = AccessibleRole.Grouping;
    }

    /// <summary>Shows a state (and redoes the grid layout: the height may change).</summary>
    internal void Set(string title, string state, string hint, bool ready, bool warn)
    {
        Title = title; State = state; Hint = hint; Ready = ready; Warn = warn;
        AccessibleName = title + " · " + state; AccessibleDescription = hint;
        Invalidate(); Parent?.PerformLayout();
    }

    int BadgeWidth()
    {
        if (State.Length == 0) return 0;
        using var badgeFont = Fonts.Body(Px(11), 600);
        return TextRenderer.MeasureText(State, badgeFont, Size.Empty, TextFormatFlags.NoPadding).Width + Px(16);
    }

    int TitleHeight(int width)
    {
        using var strong = Fonts.Body(Px(14), 600);
        return Math.Max(Px(20), TextBlock.Measure(Title, strong, width - Px(32) - BadgeWidth() - Px(8)).Height);
    }

    bool HasAction => Action != null && (Action.Visible || !IsHandleCreated);

    /// <summary>The height the card needs at a width (device pixels).</summary>
    internal int Measure(int width)
    {
        using var small = Fonts.Body(Px(12));
        int text = TextBlock.Measure(Hint, small, width - Px(32)).Height;
        return Px(16) + TitleHeight(width) + Px(10) + Math.Max(text, small.Height) + (HasAction ? Px(12 + 34) : 0) + Px(16);
    }

    /// <inheritdoc/>
    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (Action is PillButton b)
        {
            int w = Math.Min(Width - Px(32), b.NaturalWidth());
            b.SetBounds(Px(16), Height - Px(16 + 34), w, Px(34));
        }
    }

    /// <inheritdoc/>
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = Theme.T;
        PaintSurface(g, this, Theme, 16);
        using var strong = Fonts.Body(Px(14), 600);
        using var small = Fonts.Body(Px(12));
        int badgeWidth = BadgeWidth(), titleHeight = TitleHeight(Width);
        if (badgeWidth > 0) PaintBadge(g, badgeWidth);
        TextRenderer.DrawText(g, Title, strong, new Rectangle(Px(16), Px(16), Width - Px(32) - badgeWidth - Px(8), titleHeight), t.Text,
            TextBlock.Flags | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(g, Hint, small,
            new Rectangle(Px(16), Px(16) + titleHeight + Px(10), Width - Px(32),
            Height - Px(16 + 10 + 16) - titleHeight - (HasAction ? Px(12 + 34) : 0)), t.Secondary,
            TextBlock.Flags | TextFormatFlags.EndEllipsis);
    }

    // The state badge at the top right: amber when restricted, the accent when ready, neutral otherwise.
    void PaintBadge(Graphics g, int badgeWidth)
    {
        var t = Theme.T;
        using var badgeFont = Fonts.Body(Px(11), 600);
        var pill = new RectangleF(Width - Px(16) - badgeWidth, Px(16), badgeWidth, Px(20));
        var tone = Warn ? t.AmberText : Ready ? t.AccentText : t.Secondary;
        var soft = Warn ? t.AmberSoft : Ready ? Color.FromArgb(36, t.Accent) : Color.FromArgb(24, t.Text);
        using (var path = BarStyle.Rounded(pill, pill.Height / 2)) using (var fill =
            new SolidBrush(Tokens.Over(soft, t.Surface))) g.FillPath(fill, path);
        TextRenderer.DrawText(g, State, badgeFont, Rectangle.Round(pill), tone,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
    }

    /// <inheritdoc/>
    protected override void OnRetheme(BarStyle theme) { Invalidate(); }
}
