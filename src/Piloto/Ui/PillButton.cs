// The text buttons of the Piloto design, painted with anti-aliased corners on the parent's
// background (no jagged Region). Accent (main action), Outline (secondary), Amber (confirming a hard-to-undo action),
// Ghost (quiet) and Chip (a quick suggestion: a 32 px pill). Focus shows a 2 px accent ring with a 1 px gap.
using System.Drawing.Drawing2D;
using Piloto.Bar;
namespace Piloto.Ui;

/// <summary>
/// The <c>PillButton</c> styles: Accent (main action), Outline (secondary), Amber (confirms something hard to undo), Ghost
/// (quiet) and Chip (quick suggestion, a 32 px pill).
/// </summary>
internal enum PillKind
{
    /// <summary>The main action: solid accent background, SemiBold text.</summary>
    Accent,
    /// <summary>The secondary action (default): no background, strong outline.</summary>
    Outline,
    /// <summary>Confirms a hard-to-undo action: amber background, SemiBold text.</summary>
    Amber,
    /// <summary>Quiet action: no background or outline; hover shows the raised surface.</summary>
    Ghost,
    /// <summary>Quick suggestion: a 32 px pill with corner 16 and padding 12.</summary>
    Chip
}

/// <summary>
/// The design's text button, painted with anti-aliased corners over the parent's background (no jagged Region); focus shows a 2 px accent
/// ring with a 1 px gap.
/// </summary>
internal class PillButton : Button
{
    BarStyle theme = BarStyle.SystemTheme();
    PillKind kind;
    bool hover, down;
    /// <summary>Corner radius in 96-dpi units (default <c>Tokens.RadiusButton</c>; 16 for Chip).</summary>
    internal int Corner = Tokens.RadiusButton;
    /// <summary>Text size in CSS px (96 dpi), scaled by the DPI in <c>TextFont</c>.</summary>
    internal float FontPixels = 13;
    /// <summary>Horizontal padding on each side of the text, in 96-dpi units (12 for Chip).</summary>
    internal int HorizontalPadding = 14;
    /// <summary>Creates a button of the given style (Outline by default); Chip gets corner 16 and padding 12.</summary>
    internal PillButton(PillKind kind = PillKind.Outline)
    {
        this.kind = kind;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        UseMnemonic = false;
        AccessibleRole = AccessibleRole.PushButton;
        if (kind == PillKind.Chip) { Corner = 16; HorizontalPadding = 12; }
    }
    /// <summary>The theme used for painting (light or dark); assigning repaints. Hidden from the designer.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal BarStyle Theme { get => theme; set { theme = value; Invalidate(); } }
    /// <summary>The button style; changing it repaints.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal PillKind Kind { get => kind; set { kind = value; Invalidate(); } }
    int Px(float n) => (int)Math.Round(n * DeviceDpi / 96d);
    /// <summary>
    /// The text font at the current DPI (SemiBold for Accent and Amber, Medium for the rest); new on every call, the caller disposes it.
    /// </summary>
    internal Font TextFont() => Fonts.Body(FontPixels * DeviceDpi / 96f, kind is PillKind.Accent or PillKind.Amber ? 600 : 500);
    /// <summary>The width the text needs (padding included), in device pixels, capped at <c>max</c> when given.</summary>
    internal int NaturalWidth(int? max = null)
    {
        using var font = TextFont();
        int w = TextRenderer.MeasureText(Text, font, Size.Empty,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + Px(HorizontalPadding) * 2 + Px(2);
        return max is int m ? Math.Min(m, w) : w;
    }
    /// <summary>The natural width; 36 px tall (32 for Chip), in scaled 96-dpi units.</summary>
    public override Size GetPreferredSize(Size proposedSize) => new(NaturalWidth(), Px(kind == PillKind.Chip ? 32 : 36));
    /// <summary>Updates the accessible name, repaints and asks the parent for a new layout (the width changes with the text).</summary>
    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        AccessibleName = Text;
        Invalidate();
        Parent?.PerformLayout();
    }
    /// <summary>Turns on the hover highlight and repaints.</summary>
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
    /// <summary>Turns off hover and the pressed state and repaints.</summary>
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; down = false; Invalidate(); }
    /// <summary>Marks the button as pressed and repaints.</summary>
    protected override void OnMouseDown(MouseEventArgs mevent) { base.OnMouseDown(mevent); down = true; Invalidate(); }
    /// <summary>Releases the pressed state and repaints.</summary>
    protected override void OnMouseUp(MouseEventArgs mevent) { base.OnMouseUp(mevent); down = false; Invalidate(); }
    /// <summary>Repaints to show the focus ring.</summary>
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    /// <summary>Repaints to remove the focus ring.</summary>
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    /// <summary>Repaints with the enabled or disabled colours.</summary>
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    /// <summary>
    /// Paints the background and outline according to <c>Kind</c> and the state (hover, pressed, disabled), the focus ring and the text.
    /// </summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = theme.T;
        g.Clear(Parent?.BackColor is { A: 255 } back ? back : t.Surface);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float px = DeviceDpi / 96f;
        bool focus = Focused && ShowFocusCues;
        var box = new RectangleF(.5f, .5f, Width - 1f, Height - 1f);
        var body = focus ? RectangleF.Inflate(box, -3 * px, -3 * px) : box;
        float radius = Math.Min(Corner * px, body.Height / 2);
        Color fill, edge, ink;
        bool on = Enabled;
        switch (kind)
        {
            case PillKind.Accent: fill = !on ? t.Border : down ? t.Accent : hover ? t.AccentHover : t.Accent; edge = Color.Empty; ink = on
                ? t.AccentInk : t.Tertiary; break;
            case PillKind.Amber: fill = !on ? t.Border : hover ? Tokens.Over(Color.FromArgb(40, 255, 255, 255), t.Amber) : t.Amber;
                edge = Color.Empty; ink = on ? t.AmberInk : t.Tertiary; break;
            case PillKind.Chip: fill = hover ? t.Raised : t.Chip; edge = hover ? t.BorderStrong : t.Border; ink = on ? t.Soft
                : t.Tertiary; break;
            case PillKind.Ghost: fill = hover || down ? t.Raised : Color.Empty; edge = Color.Empty; ink = on ? hover ? t.Text : t.Secondary
                : t.Faint; break;
            default: fill = hover || down ? t.Raised : Color.Empty; edge = t.BorderStrong; ink = on ? hover ? t.Text : t.Soft
                : t.Tertiary; break;
        }
        using (var path = BarStyle.Rounded(body, radius))
        {
            if (fill != Color.Empty) { using var brush = new SolidBrush(fill); g.FillPath(brush, path); }
            if (edge != Color.Empty) { using var pen = new Pen(edge, 1); g.DrawPath(pen, path); }
        }
        if (focus) BarStyle.IconButton.FocusRing(g, box, px, t.AccentText, Corner);
        using var font = TextFont();
        var text = Rectangle.Round(RectangleF.Inflate(body, -Math.Max(4, HorizontalPadding - 4) * px, 0));
        TextRenderer.DrawText(g, Text, font, text, ink,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix
            | TextFormatFlags.EndEllipsis);
    }
}
