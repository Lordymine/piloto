using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Piloto.Actions;

namespace Piloto.Desktop;

/// <summary>Swallow premature clicks on the pending artwork, never activate a target or take focus.</summary>
internal sealed class PreviewGuard(Rectangle area) : Annotation(area)
{
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle &= ~0x20; return cp; }
    }

    protected override void WndProc(ref Message m)
    {
        // WM_MOUSEACTIVATE / MA_NOACTIVATEANDEAT
        if (m.Msg == 0x21) { m.Result = 4; return; }
        base.WndProc(ref m);
    }

    internal void Protect(Point origin, IEnumerable<InkMark> marks, IEnumerable<Rectangle> targets)
    {
        Cursor = Cursors.AppStarting;
        using var image = Mask(Size, marks, targets);
        Present(image, false);
        Location = origin;
    }

    internal static Bitmap Mask(Size size, IEnumerable<InkMark> marks, IEnumerable<Rectangle> targets)
    {
        var image = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        try
        {
            using var g = Graphics.FromImage(image);
            g.CompositingMode = CompositingMode.SourceCopy;
            using var brush = new SolidBrush(Color.FromArgb(1, Color.Black));
            foreach (var box in targets) g.FillRectangle(brush, box);
            foreach (var mark in marks)
            {
                using var path = new GraphicsPath();
                mark.Trace(path, size);
                if (path.PointCount == 0) continue;
                var bounds = mark.Backed ? (RectangleF)mark.BackingBox(path.GetBounds()) : path.GetBounds();
                // Text gaps and the inside of small button outlines belong to the button.
                // A large frame or an open polyline must not block the workspace inside it.
                if (mark.action is "text" or "label" ||
                    mark.action is "rect" or "box" or "ellipse" && bounds.Width <= size.Width * .4f && bounds.Height <= size.Height * .4f)
                {
                    bounds.Inflate(6, 6);
                    g.FillRectangle(brush, bounds);
                }
                else
                {
                    if (mark.action is "fill" or "platter" || mark.fill != null && mark.action is "box" or "rect" or "ellipse")
                        g.FillPath(brush, path);
                    using var edge = new Pen(brush, mark.width + 8) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
                    g.DrawPath(edge, path);
                }
            }
            return image;
        }
        catch { image.Dispose(); throw; }
    }
}
