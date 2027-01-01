using System.Drawing.Drawing2D;
using Piloto.Ui;
namespace Piloto.Actions;

/// <summary>
/// Position and drawing of the annotation label (<c>label</c>) on the overlay.
/// <c>Rounded</c> is also used by the bar and the review panel for rounded corners.
/// </summary>
internal static class LabelLayout
{
    /// <summary>
    /// Places a label of the given size next to the anchor, inside the screen with an 8 px margin. With <c>pointer</c> (the
    /// <c>label</c> step) it is centered above or below the arrow; <c>Below</c> says whether it ended up below.
    /// </summary>
    internal static (Rectangle Box, bool Below) Place(Size screen, Point anchor, Size size, bool pointer, bool? belowOverride = null)
    {
        bool below = pointer && (belowOverride ?? (anchor.Y < size.Height + 40 && anchor.Y < screen.Height / 2));
        int x = pointer ? anchor.X - size.Width / 2 : anchor.X;
        int y = pointer ? below ? anchor.Y + 32 : anchor.Y - 32 - size.Height
                        : anchor.Y - (int)Math.Round(size.Height * 1.1);
        return (new Rectangle(new Point(Math.Max(8, Math.Min(x, screen.Width - size.Width - 8)),
            Math.Max(8, Math.Min(y, screen.Height - size.Height - 8))), size), below);
    }
    /// <summary>Rectangle path with corners of the given radius (limited to the rectangle's size); the caller disposes it.</summary>
    internal static GraphicsPath Rounded(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        int d = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
        if (d < 2) { path.AddRectangle(rect); return path; }
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
    /// <summary>
    /// Draws the label with the text (with an arrow when <c>pointer</c>) in the Piloto design's accent color;
    /// detects right-to-left text by the first letter.
    /// </summary>
    internal static void Draw(Graphics g, Size screen, Point anchor, string text, bool pointer, bool? belowOverride = null, float progress = 1)
    {
        // The label in the accent of the Piloto design, dark text on it (contrast 11:1).
        using var font = Fonts.Body(17, 600);
        using var blue = new SolidBrush(Tokens.Dark.Accent);
        using var ink = new SolidBrush(Tokens.Dark.AccentInk);
        using var format = new StringFormat();
        var first = text.FirstOrDefault(char.IsLetter);
        if (first is >= '\u0590' and <= '\u08ff') format.FormatFlags |= StringFormatFlags.DirectionRightToLeft;
        int maxWidth = Math.Max(1, (int)(screen.Width * .36) - 28);
        var measure = g.MeasureString(text, font, maxWidth, format);
        var size = new Size(Math.Min(maxWidth, (int)Math.Ceiling(measure.Width)) + 28,
            Math.Min(screen.Height - 16, (int)Math.Ceiling(measure.Height) + 16));
        var (box, below) = Place(screen, anchor, size, pointer, belowOverride);
        // Measure the complete label once per frame so wrapping never shifts while writing.
        float writing = pointer ? Math.Min(1, progress / .7f) : progress;
        float arrowProgress = Math.Clamp((progress - .7f) / .3f, 0, 1);
        bool rtl = format.FormatFlags.HasFlag(StringFormatFlags.DirectionRightToLeft);
        float background = Math.Min(1, writing * 4);
        float edge = rtl ? box.Right - background * box.Width : box.Left + background * box.Width;
        var state = g.Save();
        if (background < 1)
            g.SetClip(new RectangleF(rtl ? edge : box.Left - 3, box.Top - 3, background * box.Width + 3, box.Height + 6), CombineMode.Intersect);
        float shaft = Math.Clamp((arrowProgress - .35f) / .65f, 0, 1);
        if (pointer && shaft > 0)
        {
            var arrowState = g.Save();
            if (progress < 1)
            {
                float length = shaft * 33;
                g.SetClip(new RectangleF(anchor.X - 12, below ? anchor.Y + 33 - length : anchor.Y - 33,
                    24, length), CombineMode.Intersect);
            }
            int sign = below ? 1 : -1;
            Point P(int x, int y) => new(anchor.X + x, anchor.Y + y * sign);
            Point[] arrow = [anchor, P(-9, 10), P(-2, 10), P(-2, 33), P(2, 33), P(2, 10), P(9, 10)];
            using var outline = new Pen(Color.FromArgb(200, Tokens.Dark.AccentInk), 2);
            g.DrawPolygon(outline, arrow);
            g.FillPolygon(blue, arrow);
            g.Restore(arrowState);
        }
        using var shape = Rounded(box, 14);
        using var shade = new Pen(Color.FromArgb(50, 24, 43, 86), 4);
        g.DrawPath(shade, shape);
        g.FillPath(blue, shape);
        box.Inflate(-14, -8);
        var tip = new PointF(edge, box.Bottom);
        if (progress < 1 && text.Length > 0)
            tip = InkWriting.Clip(g, text, InkWriting.Ranges(text), box, font, format, writing, writing >= 1);
        g.DrawString(text, font, ink, box, format);
        g.Restore(state);
        if (progress >= 1) return;
        // Keep the animated tip on the label side of an OCR anchor. The caption is checked during playback.
        if (pointer)
            g.SetClip(below ? new Rectangle(0, anchor.Y, screen.Width, screen.Height - anchor.Y)
                : new Rectangle(0, 0, screen.Width, anchor.Y), CombineMode.Intersect);
        if (pointer && writing >= 1)
        {
            var tail = new PointF(anchor.X, anchor.Y + (below ? 33 : -33));
            tip = arrowProgress < .35f ? InkStroke.Between(tip, tail, arrowProgress / .35f)
                : InkStroke.Between(tail, anchor, (arrowProgress - .35f) / .65f);
        }
        InkPlayback.PenTip(g, tip, Tokens.Dark.Accent, Math.Min(1, (1 - progress) * 12), pointer ? below : null);
    }
}
