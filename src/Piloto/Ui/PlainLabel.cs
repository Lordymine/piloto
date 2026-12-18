// A label drawn without GDI's side padding, so its text lines up exactly with the text of
// the fields and the painted titles next to it (Label adds about 2 px on the left). Single line, ellipsis when cut.
namespace Piloto.Ui;

/// <summary>
/// A single-line label painted without GDI's side padding (<c>Label</c> adds about 2 px on the left), to line up with the text of the
/// fields and painted titles next to it; ellipsis when the text does not fit.
/// </summary>
internal sealed class PlainLabel : Label
{
    /// <summary>Creates the label with its own painting (double buffered, translucent background allowed) and no mnemonics.</summary>
    internal PlainLabel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        UseMnemonic = false;
    }
    /// <summary>True when the text is wider than the label (the UI audit reports it).</summary>
    internal bool Clipped => TextRenderer.MeasureText(Text, Font, Size.Empty,
        TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width > Width + 1;
    /// <summary>
    /// Paints the text without padding, vertically centred, left or right according to <c>TextAlign</c>; gray when disabled.
    /// </summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        if (BackColor.A == 255) e.Graphics.Clear(BackColor);
        else if (Parent != null) e.Graphics.Clear(Parent.BackColor);
        var flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis
            | TextFormatFlags.VerticalCenter
            | (TextAlign is ContentAlignment.TopRight or ContentAlignment.MiddleRight or ContentAlignment.BottomRight
                ? TextFormatFlags.Right : TextFormatFlags.Left);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Enabled ? ForeColor : SystemColors.GrayText, flags);
    }
}

// Wrapping text without GDI's side padding, measured with the same flags it is drawn
// with, so labels, hints and notes line up with fields and never get cut.
/// <summary>
/// Wrapping text without GDI's padding, measured with the same flags it is painted with, so labels, hints and notes line up with the
/// fields and are never cut.
/// </summary>
internal sealed class TextBlock : Label
{
    /// <summary>
    /// The measuring and painting flags (word break, no padding, no &amp; prefix); <c>SettingsRow</c> and <c>StatusCard</c> reuse them.
    /// </summary>
    internal const TextFormatFlags Flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix
        | TextFormatFlags.TextBoxControl;
    /// <summary>Creates the block with its own painting and no mnemonics.</summary>
    internal TextBlock()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw, true);
        UseMnemonic = false;
    }
    /// <summary>The size of the text wrapped at a width (device pixels) with <c>Flags</c>; empty text measures 0×0.</summary>
    internal static Size Measure(string text, Font font, int width) =>
        text.Length == 0 ? new Size(0, 0) : TextRenderer.MeasureText(text, font, new Size(Math.Max(1, width), int.MaxValue), Flags);
    /// <summary>Measures at the maximum width (or the proposed one) and adds 1 px of width so the text is not cut.</summary>
    public override Size GetPreferredSize(Size proposedSize)
    {
        int width = MaximumSize.Width > 0 ? MaximumSize.Width : proposedSize.Width > 1 ? proposedSize.Width : int.MaxValue / 4;
        var size = Measure(Text, Font, width);
        return new Size(size.Width + 1, size.Height);
    }
    /// <summary>True when the text needs more height than the label has (the UI audit reports it).</summary>
    internal bool Clipped => Text.Length > 0 && Measure(Text, Font, Width).Height > Height + 1;
    /// <summary>Paints the text with <c>Flags</c> and ellipsis, over its own background or the parent's when its own is translucent.</summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor.A == 255 ? BackColor : Parent?.BackColor ?? SystemColors.Control);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Enabled ? ForeColor : SystemColors.GrayText,
            Flags | TextFormatFlags.EndEllipsis);
    }
}
