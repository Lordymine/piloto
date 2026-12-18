// The selection controls of the Piloto settings.
//  • OptionCard: a selectable card (a RadioButton underneath) with a title, a description and an optional badge.
//  • Segmented: a group of options in one pill (radio semantics); the arrow keys move the selection.
//  (NavItem, the side menu item, is in NavItem.cs.)
using System.Drawing.Drawing2D;
using Piloto.Bar;
namespace Piloto.Ui;

/// <summary>
/// A selectable card (a <c>RadioButton</c> underneath) with a title, a description and an optional badge; the arrows move the selection
/// between sibling cards, like radio buttons.
/// </summary>
internal sealed class OptionCard : RadioButton
{
    BarStyle theme = BarStyle.SystemTheme();
    bool hover;
    /// <summary>The card's title (bold) and description; prefer <c>Set</c>, which also updates accessibility and repaints.</summary>
    internal string Title = "", Description = "";
    /// <summary>A small badge in the top-right corner ("In use"); empty for none.</summary>
    internal string Badge = "";
    /// <summary>Uses the low surface, for cards inside another card (the design's voice cards).</summary>
    internal bool Inset;
    /// <summary>Creates the card: its own painting, no auto-check (the click checks it) and the accessible role of a radio button.</summary>
    internal OptionCard()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw, true);
        AutoCheck = false;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.RadioButton;
        TabStop = true;
    }
    /// <summary>The theme used for painting (light or dark); assigning repaints. Hidden from the designer.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal BarStyle Theme { get => theme; set { theme = value; Invalidate(); } }
    int Px(float n) => (int)Math.Round(n * DeviceDpi / 96d);
    /// <summary>Sets the title, description and badge, updates the accessible name and description and repaints.</summary>
    internal void Set(string title, string description, string badge = "")
    {
        Title = title; Description = description; Badge = badge;
        AccessibleName = title; AccessibleDescription = description; Text = title;
        Invalidate();
    }
    /// <summary>The height the card needs at a width (device pixels); <c>CardGrid</c> uses it to even out the row.</summary>
    internal int Measure(int width)
    {
        using var small = Fonts.Body(Px(12));
        using var strong = Fonts.Body(Px(14), 600);
        int inner = width - Px(Inset ? 28 : 32);
        int title = TextRenderer.MeasureText(Title, strong, new Size(inner, int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Height;
        int text = Description.Length == 0 ? 0
            : TextRenderer.MeasureText(Description, small, new Size(inner, int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Height;
        return Px(Inset ? 14 : 16) * 2 + Math.Max(title, Px(20)) + (text > 0 ? Px(Inset ? 4 : 6) + text : 0);
    }
    /// <summary>Focuses and checks the card (if enabled) before passing the click on.</summary>
    protected override void OnClick(EventArgs e) { if (Enabled) { Focus(); if (!Checked) Checked = true; } base.OnClick(e); }
    /// <summary>The arrows are input keys, to move between the group's cards.</summary>
    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down
        || base.IsInputKey(keyData);
    /// <summary>
    /// Space and Enter check it; the arrows move focus and the check to the previous or next card (visible and enabled) of the same parent, in
    /// reading order.
    /// </summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter && Enabled) { if (!Checked) Checked = true; e.Handled = true; return; }
        if (e.KeyCode is Keys.Left or Keys.Right or Keys.Up or Keys.Down && Parent != null)
        {
            // Arrows move between the cards of the same group (enabled ones), like radio buttons.
            var group = Parent.Controls.OfType<OptionCard>().Where(c => c.Visible && c.Enabled).OrderBy(c => c.Top).ThenBy(c => c.Left)
                .ToList();
            int i = group.IndexOf(this);
            if (i >= 0 && group.Count > 1)
            {
                var next = group[(i + (e.KeyCode is Keys.Left or Keys.Up ? group.Count - 1 : 1)) % group.Count];
                next.Focus(); next.Checked = true;
            }
            e.Handled = true; return;
        }
        base.OnKeyDown(e);
    }
    /// <summary>Repaints and notifies screen readers of the state change.</summary>
    protected override void OnCheckedChanged(EventArgs e)
    {
        base.OnCheckedChanged(e);
        Invalidate();
        AccessibilityNotifyClients(AccessibleEvents.StateChange, -1);
    }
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
    /// <summary>
    /// Paints the rounded surface (accent when checked, highlight on hover), the focus ring, the badge, the title and the description.
    /// </summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = theme.T;
        g.Clear(Parent?.BackColor is { A: 255 } back ? back : t.Window);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f;
        bool focus = Focused && ShowFocusCues;
        var box = new RectangleF(.75f, .75f, Width - 1.5f, Height - 1.5f);
        var body = focus ? RectangleF.Inflate(box, -3 * s, -3 * s) : box;
        float radius = (Inset ? 14 : 16) * s;
        var baseFill = Inset ? t.SurfaceLow : t.Surface;
        Color fill = Checked ? Tokens.Over(t.AccentSoft, baseFill) : hover && Enabled ? Tokens.Over(Color.FromArgb(10, t.Text), baseFill)
            : baseFill;
        using (var path = BarStyle.Rounded(body, radius))
        {
            using var brush = new SolidBrush(fill);
            using var pen = new Pen(Checked ? t.Accent : hover && Enabled ? t.BorderStrong : t.Border, Checked ? 1.5f * s : 1);
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
        }
        if (focus) BarStyle.IconButton.FocusRing(g, box, s, t.AccentText, Inset ? 14 : 16);
        int pad = Px(Inset ? 14 : 16);
        var inner = Rectangle.Round(RectangleF.Inflate(body, -(pad - (focus ? 3 * s : 0)), -(pad - (focus ? 3 * s : 0))));
        using var strong = Fonts.Body(Px(14), 600);
        using var small = Fonts.Body(Px(12));
        int badgeWidth = 0;
        if (Badge.Length > 0)
        {
            using var badgeFont = Fonts.Body(Px(11), 600);
            var size = TextRenderer.MeasureText(Badge, badgeFont, Size.Empty, TextFormatFlags.NoPadding);
            badgeWidth = size.Width + Px(16);
            var pill = new RectangleF(inner.Right - badgeWidth, inner.Top + Px(1), badgeWidth, Px(18));
            using (var path = BarStyle.Rounded(pill, pill.Height / 2)) using (var brush =
                new SolidBrush(Enabled ? t.Accent : t.Pending)) g.FillPath(brush, path);
            TextRenderer.DrawText(g, Badge, badgeFont, Rectangle.Round(pill), t.AccentInk,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            badgeWidth += Px(8);
        }
        var flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        var titleBox = new Rectangle(inner.Left, inner.Top, inner.Width - badgeWidth, inner.Height);
        int titleHeight = Math.Max(Px(20), TextRenderer.MeasureText(Title, strong, new Size(titleBox.Width, int.MaxValue), flags).Height);
        TextRenderer.DrawText(g, Title, strong, new Rectangle(titleBox.Left, titleBox.Top, titleBox.Width, titleHeight), Enabled ? t.Text
            : t.Tertiary, flags | TextFormatFlags.VerticalCenter);
        if (Description.Length > 0)
            TextRenderer.DrawText(g, Description, small,
                new Rectangle(inner.Left, inner.Top + titleHeight + Px(Inset ? 4 : 6), inner.Width, inner.Height), Enabled ? t.Secondary
                : t.Tertiary, flags);
    }
}

/// <summary>
/// A group of options in one pill (radio button semantics): click, ←/→, Home and End change the selection; the screen reader sees a group with
/// one radio button per item.
/// </summary>
internal sealed class Segmented : Control
{
    BarStyle theme = BarStyle.SystemTheme();
    string[] items = [];
    int selected = -1, hover = -1;
    /// <summary>Raised when the selection changes through <c>SelectedIndex</c> (click, keyboard or code); <c>Display</c> does not raise it.</summary>
    internal event Action? SelectionChanged;
    /// <summary>Creates the empty group, focusable with Tab.</summary>
    internal Segmented()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.Grouping;
    }
    /// <summary>The theme used for painting (light or dark); assigning repaints. Hidden from the designer.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal BarStyle Theme { get => theme; set { theme = value; Invalidate(); } }
    int Px(float n) => (int)Math.Round(n * DeviceDpi / 96d);
    /// <summary>The option labels; if the list shrinks, the selection moves to the last item. Repaints.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal string[] Items
    {
        get => items;
        set { items = value; if (selected >= items.Length) selected = items.Length - 1; Invalidate(); }
    }
    /// <summary>
    /// The selected index (-1 = none); out-of-range values are ignored. Changing it notifies accessibility and raises
    /// <c>SelectionChanged</c>.
    /// </summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int SelectedIndex
    {
        get => selected;
        set
        {
            if (value == selected || value < -1 || value >= items.Length) return;
            selected = value;
            Invalidate();
            AccessibilityNotifyClients(AccessibleEvents.Selection, value);
            SelectionChanged?.Invoke();
        }
    }
    /// <summary>Sets the selection without raising <c>SelectionChanged</c> (hydration from the saved settings).</summary>
    internal void Display(int index) { selected = Math.Clamp(index, -1, items.Length - 1); Invalidate(); }
    Font SegmentFont(int i) => Fonts.Body(Px(13), i == selected ? 600 : 500);
    int[] Widths()
    {
        var w = new int[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            using var f = SegmentFont(i);
            w[i] = TextRenderer.MeasureText(items[i], f, Size.Empty, TextFormatFlags.NoPadding).Width + Px(28);
        }
        return w;
    }
    /// <summary>The sum of the segment widths (text + 28 px) plus 8 px; 42 px tall. Scaled 96-dpi units.</summary>
    public override Size GetPreferredSize(Size proposedSize) => new(Widths().Sum() + Px(8), Px(42));
    Rectangle Segment(int i)
    {
        var w = Widths();
        int x = Px(4);
        for (int j = 0; j < i; j++) x += w[j];
        return new Rectangle(x, Px(4), w[i], Height - Px(8));
    }
    int At(Point p) { for (int i = 0; i < items.Length; i++) if (Segment(i).Contains(p)) return i; return -1; }
    /// <summary>Updates the segment under the mouse (hover) and repaints when it changes.</summary>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int h = At(e.Location);
        if (h != hover) { hover = h; Invalidate(); }
    }
    /// <summary>Clears the hover and repaints.</summary>
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }
    /// <summary>Focuses the group and selects the clicked segment (if enabled).</summary>
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        int i = At(e.Location);
        if (i >= 0 && Enabled) SelectedIndex = i;
    }
    /// <summary>←, →, Home and End are the group's input keys.</summary>
    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right or Keys.Home or Keys.End
        || base.IsInputKey(keyData);
    /// <summary>← and → move the selection one segment; Home and End go to the first and the last.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!Enabled || items.Length == 0) { base.OnKeyDown(e); return; }
        switch (e.KeyCode)
        {
            case Keys.Left: SelectedIndex = Math.Max(0, selected - 1); e.Handled = true; return;
            case Keys.Right: SelectedIndex = Math.Min(items.Length - 1, selected + 1); e.Handled = true; return;
            case Keys.Home: SelectedIndex = 0; e.Handled = true; return;
            case Keys.End: SelectedIndex = items.Length - 1; e.Handled = true; return;
        }
        base.OnKeyDown(e);
    }
    /// <summary>Repaints to show the focus ring.</summary>
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    /// <summary>Repaints to remove the focus ring.</summary>
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    /// <summary>Repaints with the enabled or disabled colours.</summary>
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    /// <summary>Paints the pill (accent outline when focused) and each segment; the selected and the hovered ones get their own background.</summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = theme.T;
        g.Clear(Parent?.BackColor is { A: 255 } back ? back : t.Surface);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f;
        var box = new RectangleF(.5f, .5f, Width - 1, Height - 1);
        using (var path = BarStyle.Rounded(box, 12 * s))
        {
            using var fill = new SolidBrush(t.SurfaceLow);
            using var edge = new Pen(Focused && ShowFocusCues ? t.AccentText : t.BorderStrong, Focused && ShowFocusCues ? 2 * s : 1);
            g.FillPath(fill, path); g.DrawPath(edge, path);
        }
        for (int i = 0; i < items.Length; i++)
        {
            var r = Segment(i);
            if (i == selected || i == hover)
            {
                using var path = BarStyle.Rounded(r, 9 * s);
                using var fill = new SolidBrush(i == selected ? (theme.Dark ? t.Border : t.Surface)
                    : Tokens.Over(Color.FromArgb(14, t.Text), t.SurfaceLow));
                g.FillPath(fill, path);
                if (i == selected && !theme.Dark) { using var edge = new Pen(t.BorderStrong); g.DrawPath(edge, path); }
            }
            using var font = SegmentFont(i);
            TextRenderer.DrawText(g, items[i], font, r, !Enabled ? t.Faint : i == selected ? t.Text : t.Secondary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix
                    | TextFormatFlags.NoPadding);
        }
    }
    /// <summary>Exposes the group and one radio button per item to the screen reader, with the selected one checked.</summary>
    protected override AccessibleObject CreateAccessibilityInstance() => new GroupAccessible(this);
    // Screen readers see the group and one radio button per option, the selected one checked.
    sealed class GroupAccessible(Segmented owner) : ControlAccessibleObject(owner)
    {
        public override int GetChildCount() => owner.items.Length;
        public override AccessibleObject? GetChild(int index) => index >= 0 && index < owner.items.Length
            ? new Option(owner, this, index) : null;
        public override string? Value => owner.selected >= 0 ? owner.items[owner.selected] : null;
    }
    sealed class Option(Segmented owner, AccessibleObject parent, int index) : AccessibleObject
    {
        public override string? Name => owner.items[index];
        public override AccessibleRole Role => AccessibleRole.RadioButton;
        public override AccessibleStates State => AccessibleStates.Focusable
            | (owner.selected == index ? AccessibleStates.Checked : AccessibleStates.None);
        public override AccessibleObject? Parent => parent;
        public override Rectangle Bounds => owner.RectangleToScreen(owner.Segment(index));
        public override void DoDefaultAction() => owner.SelectedIndex = index;
    }
}
