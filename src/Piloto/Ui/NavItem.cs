// NavItem, one section of the side menu of the Piloto settings (dot, name, hint); the current one is filled.
using System.Drawing.Drawing2D;
using Piloto.Bar;
namespace Piloto.Ui;

/// <summary>
/// An item of the settings side menu (dot, name, hint); the current one is filled and ↑/↓ move focus between the items.
/// </summary>
internal sealed class NavItem : Button
{
    BarStyle theme = BarStyle.SystemTheme();
    bool hover;
    /// <summary>The hint line under the name; also the accessible description while the item is not the current one.</summary>
    internal string Hint = "";
    bool current;
    /// <summary>True for the open section: fills the background, lights the dot and announces "Current section" to the screen reader.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool Current
    {
        get => current;
        set
        {
            if (current == value) return;
            current = value;
            AccessibleDescription = value ? Piloto.Infrastructure.I18n.Tr("Current section") : Hint;
            Invalidate();
        }
    }
    /// <summary>Creates the item as a hand-painted flat button, with the accessible role of a tab.</summary>
    internal NavItem()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        UseMnemonic = false;
        AccessibleRole = AccessibleRole.PageTab;
    }
    /// <summary>The theme used for painting (light or dark); assigning repaints. Hidden from the designer.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal BarStyle Theme { get => theme; set { theme = value; Invalidate(); } }
    int Px(float n) => (int)Math.Round(n * DeviceDpi / 96d);
    /// <summary>The text becomes the accessible name; repaints.</summary>
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); AccessibleName = Text; Invalidate(); }
    /// <summary>Turns on the hover highlight and repaints.</summary>
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
    /// <summary>Turns off the hover highlight and repaints.</summary>
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
    /// <summary>Repaints to show the focus ring.</summary>
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    /// <summary>Repaints to remove the focus ring.</summary>
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    /// <summary>Repaints with the enabled or disabled colours.</summary>
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    /// <summary>↑ and ↓ are input keys, to move between the menu items.</summary>
    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Up or Keys.Down || base.IsInputKey(keyData);
    /// <summary>↑ and ↓ move focus to the previous or next item (visible and enabled); Enter and Space open it through the button.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        // ↑/↓ move between the sections; Enter (or Space) opens the focused one.
        if (e.KeyCode is Keys.Up or Keys.Down && Parent != null)
        {
            var items = Parent.Controls.OfType<NavItem>().Where(n => n.Visible && n.Enabled).OrderBy(n => n.Top).ToList();
            int i = items.IndexOf(this);
            if (i >= 0) items[Math.Clamp(i + (e.KeyCode == Keys.Up ? -1 : 1), 0, items.Count - 1)].Focus();
            e.Handled = true; return;
        }
        base.OnKeyDown(e);
    }
    /// <summary>Paints the background (current or hover), the focus ring, the dot (accent when current), the name and the hint.</summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = theme.T;
        g.Clear(Parent?.BackColor is { A: 255 } back ? back : t.SurfaceLow);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f;
        bool focus = Focused && ShowFocusCues;
        var box = new RectangleF(.5f, .5f, Width - 1, Height - 1);
        var body = focus ? RectangleF.Inflate(box, -3 * s, -3 * s) : box;
        if (current || hover)
        {
            using var path = BarStyle.Rounded(body, 12 * s);
            using var fill = new SolidBrush(current ? t.Raised : Tokens.Over(Color.FromArgb(theme.Dark ? 10 : 16, t.Text), t.SurfaceLow));
            g.FillPath(fill, path);
        }
        if (focus) BarStyle.IconButton.FocusRing(g, box, s, t.AccentText, 12);
        using (var dot = new SolidBrush(current ? t.Accent : t.Pending)) g.FillEllipse(dot, 12 * s, Height / 2f - 4 * s, 8 * s, 8 * s);
        using var strong = Fonts.Body(Px(14), 600);
        using var small = Fonts.Body(Px(12));
        int left = Px(32), width = Width - left - Px(10);
        int lineA = strong.Height, lineB = small.Height, top = (Height - lineA - lineB - Px(1)) / 2;
        var flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(g, Text, strong, new Rectangle(left, top, width, lineA), Enabled ? t.Text : t.Tertiary, flags);
        TextRenderer.DrawText(g, Hint, small, new Rectangle(left, top + lineA + Px(1), width, lineB), t.Tertiary, flags);
    }
}
