using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Piloto.Actions;

/// <summary>One user gesture, using the original artwork and the offset from the press.</summary>
internal sealed class InkDrag
{
    readonly InkDocument document;
    readonly Size size;
    internal Rectangle Clip { get; }
    internal IEnumerable<InkMark> Stationary => document.Marks.Where((_, i) => !document.Selected.Contains(i));

    InkDrag(InkDocument document, Size size, Rectangle clip)
    {
        this.document = document;
        this.size = size;
        Clip = clip;
    }

    internal static bool Moved(Point a, Point b) => Math.Abs(a.X - b.X) >= 5 || Math.Abs(a.Y - b.Y) >= 5;

    internal static InkDrag? Pick(Size size, InkMark[] marks, Interaction.Target target)
    {
        if (target.carry == null && target.drops == null) return null;
        var document = new InkDocument(size, [.. marks]);
        RectangleF region = target.Bounds(size);
        region.Inflate(1, 1);
        RectangleF? group = null;
        for (int i = 0; i < marks.Length; i++)
        {
            if (target.carry != null && !target.carry.Contains(marks[i].id)) continue;
            var bounds = document.Bounds(i);
            if (target.carry == null && !region.Contains(bounds)) continue;
            document.Select(i, true);
            group = group == null ? bounds : RectangleF.Union(group.Value, bounds);
        }
        if (group == null) return null;
        var box = Rectangle.Ceiling(group.Value);
        box.Inflate(64, 64);
        box.Intersect(new Rectangle(Point.Empty, size));
        return box.IsEmpty ? null : new InkDrag(document, size, box);
    }

    internal Bitmap PaintPiece()
    {
        var frame = new Bitmap(Clip.Width, Clip.Height, PixelFormat.Format32bppPArgb);
        try
        {
            using var g = Graphics.FromImage(frame);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(-Clip.X, -Clip.Y);
            for (int i = 0; i < document.Marks.Count; i++)
                if (document.Selected.Contains(i)) document.Marks[i].Paint(g, size);
            return frame;
        }
        catch { frame.Dispose(); throw; }
    }

    internal InkMark[] At(Size delta) => [.. document.Preview(delta)];
}
