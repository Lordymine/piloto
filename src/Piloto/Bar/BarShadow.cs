// The bar's soft shadow ("layered shadow"). A click-through layered window just below
// the bar draws, with per-pixel alpha, the blurred shadow, the listening glow and an anti-aliased copy of the capsule's
// shape. The bar itself is clipped by a Region, whose corners are stair-stepped; the pixels it leaves out show this
// smooth copy, so the corners look anti-aliased. Like the bar, it is excluded from screen capture (a model never sees
// it); if that exclusion fails, the shadow is simply never shown.
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
namespace Piloto.Bar;

/// <summary>
/// The bar's soft shadow ("layered shadow"): a click-through layered window just below the
/// bar that draws, with per-pixel alpha, the blurred shadow, the listening glow and an anti-aliased copy of the capsule's shape
/// (the corners of the bar's Region are stair-stepped; the copy hides them). It is excluded from screen capture; if the exclusion fails,
/// the shadow never appears. Created and moved by CapsuleFrame.
/// </summary>
internal sealed class BarShadow : Form
{
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UpdateLayeredWindow(nint handle, nint dest, ref Point origin, ref Size size, nint source, ref Point start, uint key,
        ref uint blend, uint flags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(nint window, uint affinity);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);

    /// <summary>A bar shape in client pixels: the capsule (with shadow) or a suggestion chip (without); empty Glow =
    /// no glow.</summary>
    internal sealed record Shape(RectangleF Rect, float Radius, Color Fill, Color Edge, bool Shadow, Color Glow);
    /// <summary>True when the layer was excluded from screen capture; without it, it is never shown.</summary>
    internal bool Excluded { get; private set; }
    string key = "";
    Rectangle placed;
    int margin;
    /// <summary>Creates the layer window (borderless, off the taskbar, always on top); the handle is created on the first Follow.</summary>
    internal BarShadow()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Text = "";
    }
    /// <summary>The layer appears without activating.</summary>
    protected override bool ShowWithoutActivation => true;
    /// <summary>Extended styles: layered, click-through, never activated, out of Alt+Tab.</summary>
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x20 | 0x8000000 | 0x80; return cp; }
    }
    /// <summary>When the handle is created, excludes the layer from screen capture (WDA_EXCLUDEFROMCAPTURE) and stores the result in Excluded.</summary>
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Excluded = SetWindowDisplayAffinity(Handle, 0x11);
    }
    /// <summary>Answers the hit test as transparent: the mouse always passes through the layer.</summary>
    protected override void WndProc(ref Message m)
    {
        // WM_NCHITTEST: always transparent to the mouse.
        if (m.Msg == 0x84) { m.Result = -1; return; }
        base.WndProc(ref m);
    }

    /// <summary>
    /// Draws the layer for a bar at bar (screen pixels) and puts it just below owner in the z-order. Only redraws when
    /// shapes, theme, size or scale change; hides itself without shapes or without the capture exclusion. UI thread.
    /// </summary>
    internal void Follow(Form owner, Rectangle bar, IReadOnlyList<Shape> shapes, BarStyle theme, float scale)
    {
        if (!IsHandleCreated) CreateHandle();
        if (!Excluded || shapes.Count == 0) { if (Visible) Hide(); return; }
        margin = MarginFor(scale);
        var bounds = Rectangle.Inflate(bar, margin, margin);
        var next = string.Join(";", shapes.Select(
            s => $"{s.Rect}|{s.Radius}|{s.Fill.ToArgb()}|{s.Edge.ToArgb()}|{s.Shadow}|{s.Glow.ToArgb()}")) + theme.Dark + bounds.Size
            + scale;
        if (next != key) { key = next; Draw(bounds, shapes, theme, scale); }
        else if (bounds != placed) Reposition(owner, bounds);
        placed = bounds;
        if (!Visible) { Show(); }
        SetWindowPos(Handle, owner.Handle, bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x10 /* NOACTIVATE */ | 0x40 /* SHOWWINDOW */);
    }
    void Reposition(Form owner, Rectangle bounds) =>
        SetWindowPos(Handle, owner.Handle, bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x10);

    void Draw(Rectangle bounds, IReadOnlyList<Shape> shapes, BarStyle theme, float scale)
    {
        using var frame = Render(bounds.Size, margin, shapes, theme, scale);
        var origin = bounds.Location; var size = bounds.Size; var start = Point.Empty;
        uint blend = 0x01FF0000;
        nint dc = CreateCompatibleDC(0), bitmap = 0, old = 0;
        if (dc == 0) return;
        try
        {
            bitmap = frame.GetHbitmap(Color.FromArgb(0));
            old = SelectObject(dc, bitmap);
            UpdateLayeredWindow(Handle, 0, ref origin, ref size, dc, ref start, 0, ref blend, 2);
        }
        finally
        {
            if (old != 0) SelectObject(dc, old);
            if (bitmap != 0) DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }
    /// <summary>The margin, in pixels, the layer covers around the bar (52 units at the given scale): where the shadow
    /// and glow fit.</summary>
    internal static int MarginFor(float scale) => (int)Math.Ceiling(52 * scale);
    /// <summary>
    /// The layer's image (premultiplied ARGB): shadow, glow and the anti-aliased shapes, margin pixels around the bar.
    /// Static for the test captures; the caller disposes the Bitmap.
    /// </summary>
    internal static Bitmap Render(Size full, int margin, IReadOnlyList<Shape> shapes, BarStyle theme, float scale)
    {
        int w = full.Width, h = full.Height;
        var frame = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        // The shadow: "0 18px 48px" of the design, a little tighter on the desktop.
        var alpha = ShadowMask(w, h, margin, shapes, scale);
        int radius = Math.Max(1, (int)Math.Round(13 * scale));
        for (int pass = 0; pass < 3; pass++) { BoxBlur(alpha, w, h, radius, true); BoxBlur(alpha, w, h, radius, false); }
        var shadow = theme.T.Shadow;
        var pixels = new byte[w * h * 4];
        for (int i = 0; i < alpha.Length; i++)
        {
            int a = alpha[i] * shadow.A / 255;
            pixels[i * 4] = (byte)(shadow.B * a / 255); pixels[i * 4 + 1] = (byte)(shadow.G * a / 255);
            pixels[i * 4 + 2] = (byte)(shadow.R * a / 255); pixels[i * 4 + 3] = (byte)a;
        }
        var bits = frame.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try { for (int y = 0; y < h; y++) Marshal.Copy(pixels, y * w * 4, bits.Scan0 + y * bits.Stride, w * 4); }
        finally { frame.UnlockBits(bits); }
        using (var g = Graphics.FromImage(frame)) PaintShapes(g, margin, shapes, scale);
        return frame;
    }
    // The alpha of the shadow-casting shapes, offset down and inset, before the blur.
    static byte[] ShadowMask(int w, int h, int margin, IReadOnlyList<Shape> shapes, float scale)
    {
        var alpha = new byte[w * h];
        using var mask = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(mask))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var s in shapes.Where(s => s.Shadow))
            {
                var r = s.Rect; r.Offset(margin, margin + 14 * scale); r.Inflate(-6 * scale, -2 * scale);
                using var path = BarStyle.Rounded(r, s.Radius);
                g.FillPath(Brushes.White, path);
            }
        }
        var data = mask.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[w * 4];
            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, w * 4);
                for (int x = 0; x < w; x++) alpha[y * w + x] = row[x * 4 + 3];
            }
        }
        finally { mask.UnlockBits(data); }
        return alpha;
    }
    // The shapes over the shadow: the listening glow, then each fill and its edge.
    static void PaintShapes(Graphics g, int margin, IReadOnlyList<Shape> shapes, float scale)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        foreach (var s in shapes)
        {
            var r = s.Rect; r.Offset(margin, margin);
            if (s.Glow.A > 0)
            {
                // The listening glow: a 4 px ring around the capsule ("0 0 0 4px").
                using var ring = BarStyle.Rounded(RectangleF.Inflate(r, 4 * scale, 4 * scale), s.Radius + 4 * scale);
                using var glow = new SolidBrush(s.Glow);
                using var inner = BarStyle.Rounded(r, s.Radius);
                using var region = new Region(ring);
                region.Exclude(inner);
                g.FillRegion(glow, region);
            }
            using var path = BarStyle.Rounded(RectangleF.Inflate(r, -.5f, -.5f), s.Radius);
            using var fill = new SolidBrush(s.Fill);
            using var edge = new Pen(s.Edge, Math.Max(1, scale));
            g.FillPath(fill, path);
            g.DrawPath(edge, path);
        }
    }
    // One pass of a box blur on an alpha plane (three passes approximate a Gaussian).
    static void BoxBlur(byte[] a, int w, int h, int r, bool horizontal)
    {
        int lines = horizontal ? h : w, length = horizontal ? w : h;
        var line = new int[length];
        int window = r * 2 + 1;
        for (int l = 0; l < lines; l++)
        {
            int Index(int i) => horizontal ? l * w + i : i * w + l;
            for (int i = 0; i < length; i++) line[i] = a[Index(i)];
            int sum = 0;
            for (int i = -r; i <= r; i++) sum += line[Math.Clamp(i, 0, length - 1)];
            for (int i = 0; i < length; i++)
            {
                a[Index(i)] = (byte)(sum / window);
                sum += line[Math.Min(length - 1, i + r + 1)] - line[Math.Max(0, i - r)];
            }
        }
    }
}
