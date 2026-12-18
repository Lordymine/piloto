// A drop-down list drawn like the design's <select> — 40 px tall, 10 px corners, the low
// surface, a hairline border (the accent while focused or open) and a chevron. It is a ComboBox (DropDownList), so the
// items, SelectedItem, SelectedIndexChanged and Name that the settings code and tests use are unchanged.
using System.Drawing.Drawing2D;
using Piloto.Bar;
namespace Piloto.Ui;

/// <summary>
/// A drop-down list styled like the design's &lt;select&gt;: 40 px tall, 10 px corners, low surface, thin outline (accent when focused
/// or open) and a chevron. It is a <c>ComboBox</c> DropDownList, so items, selection and events stay the WinForms ones the settings
/// code and the tests use.
/// </summary>
internal sealed class Dropdown : ComboBox
{
    BarStyle theme = BarStyle.SystemTheme();
    bool hover, open;
    /// <summary>Creates the list in DropDownList mode, owner-drawn (rows with their own height), with up to 10 visible items.</summary>
    internal Dropdown()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw, true);
        DropDownStyle = ComboBoxStyle.DropDownList;
        DrawMode = DrawMode.OwnerDrawVariable;
        FlatStyle = FlatStyle.Flat;
        Cursor = Cursors.Hand;
        IntegralHeight = false;
        MaxDropDownItems = 10;
        ApplyMetrics();
    }
    /// <summary>The theme used for painting; assigning also sets <c>BackColor</c> and <c>ForeColor</c> (the open list) and repaints.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal BarStyle Theme { get => theme; set { theme = value; BackColor = value.T.SurfaceLow; ForeColor = value.T.Text; Invalidate(); } }
    int Px(float n) => (int)Math.Round(n * DeviceDpi / 96d);
    void ApplyMetrics()
    {
        Font = Fonts.Body(Px(14), 500);
        // The closed field: 40 px (the item height plus the frame); the open list: 32 px rows.
        ItemHeight = Px(34);
        BackColor = theme.T.SurfaceLow; ForeColor = theme.T.Text;
    }
    /// <summary>Recreates the font and the item height at the new DPI.</summary>
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); ApplyMetrics(); }
    /// <summary>Each row of the open list is 32 px (96 dpi).</summary>
    protected override void OnMeasureItem(MeasureItemEventArgs e) { e.ItemHeight = Px(32); base.OnMeasureItem(e); }
    /// <summary>Marks the list as open (accent outline) and makes sure it is at least as wide as the field.</summary>
    protected override void OnDropDown(EventArgs e)
    {
        open = true;
        DropDownWidth = Math.Max(Width, DropDownWidth);
        Invalidate();
        base.OnDropDown(e);
    }
    /// <summary>Marks the list as closed and repaints.</summary>
    protected override void OnDropDownClosed(EventArgs e) { open = false; Invalidate(); base.OnDropDownClosed(e); }
    /// <summary>Repaints the field with the chosen item.</summary>
    protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }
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
    /// <summary>Paints the closed field: rounded frame (accent when focused or open), the selected item's text and the chevron.</summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = theme.T;
        g.Clear(Parent?.BackColor is { A: 255 } back ? back : t.Surface);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f;
        var box = new RectangleF(.5f, .5f, Width - 1, Height - 1);
        bool focus = Focused || open;
        using (var path = BarStyle.Rounded(box, Tokens.RadiusField * s))
        {
            using var fill = new SolidBrush(Enabled ? t.SurfaceLow : t.Window);
            using var edge = new Pen(focus ? t.AccentText : hover ? t.Pending : t.BorderStrong, focus ? 1.6f * s : 1);
            g.FillPath(fill, path);
            g.DrawPath(edge, path);
        }
        var text = SelectedIndex >= 0 ? GetItemText(SelectedItem) : "";
        var area = new Rectangle(Px(12), 0, Width - Px(12 + 34), Height);
        TextRenderer.DrawText(g, text, Font, area, Enabled ? t.Text : t.Tertiary,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine
            | TextFormatFlags.NoPadding);
        // The chevron.
        using var pen = new Pen(Enabled ? t.Secondary : t.Faint, 1.6f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round,
            LineJoin = LineJoin.Round };
        float cx = Width - 20 * s, cy = Height / 2f;
        g.DrawLines(pen, new[] { new PointF(cx - 4.5f * s, cy - 2 * s), new PointF(cx, cy + 2.5f * s),
            new PointF(cx + 4.5f * s, cy - 2 * s) });
    }
    /// <summary>Paints a row of the open list, with a raised background when selected.</summary>
    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count) return;
        var t = theme.T;
        bool selected = e.State.HasFlag(DrawItemState.Selected);
        using var bg = new SolidBrush(selected ? t.Raised : t.SurfaceLow);
        e.Graphics.FillRectangle(bg, e.Bounds);
        var text = Rectangle.FromLTRB(e.Bounds.Left + Px(12), e.Bounds.Top, e.Bounds.Right - Px(8), e.Bounds.Bottom);
        TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, text, selected ? t.Text : t.Soft,
            TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine
                | TextFormatFlags.NoPadding);
    }
}
