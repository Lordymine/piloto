// Our own pointer during agent actions: the system cursor is hidden and a layered, click-through
// window draws a smooth-following cursor, so the screen (and its captures) shows one pointer.
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
namespace Piloto.Desktop;

/// <summary>
/// The agent's own cursor: a per-pixel-alpha layered window that follows the pointer with a short
/// ease, while the system cursor is hidden. Shown around a batch of steps (a counter keeps nested
/// batches right) and restored when it ends.
/// </summary>
internal sealed class CursorOverlay : Form
{
    static CursorOverlay? shared;
    /// <summary>The one overlay (created on the UI thread).</summary>
    internal static CursorOverlay Shared => shared ??= new CursorOverlay();

    readonly System.Windows.Forms.Timer timer = new() { Interval = 16 };
    Bitmap image;
    Bitmap? label;
    string status = "", labelFor = "";
    readonly Font font;
    IntPtr pixels;
    Size pixelsFor;
    PointF shown, target;
    int depth;
    bool shownOnce;
    CursorOverlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        image = Image(DeviceDpi / 96f);
        font = new Font("Segoe UI", 9f * DeviceDpi / 96f);
        Size = image.Size;
        timer.Tick += (_, _) => Tick();
    }

    /// <inheritdoc/>
    protected override bool ShowWithoutActivation => true;

    /// <summary>
    /// Keeps the agent's cursor out of every capture (WDA_EXCLUDEFROMCAPTURE): the model sees the pointer drawn
    /// into the frame instead, and the guard compares frames without this overlay changing under it.
    /// </summary>
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _ = SetWindowDisplayAffinity(Handle, 0x11 /* WDA_EXCLUDEFROMCAPTURE */);
    }
    /// <inheritdoc/>
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= 0x80000 /* WS_EX_LAYERED */ | 0x20 /* WS_EX_TRANSPARENT */ | 0x8000000 /* WS_EX_NOACTIVATE */
                | 0x80 /* WS_EX_TOOLWINDOW */;
            return parameters;
        }
    }

    /// <summary>Shows the cursor at the point (the system cursor is hidden while it is shown).</summary>
    internal void ShowAt(Point point)
    {
        target = shown = point;
        if (depth++ > 0) return;
        if (!shownOnce) { Show(); shownOnce = true; }
        _ = ShowCursor(false);
        timer.Start();
        Draw();
    }

    /// <summary>The pointer moved: the cursor eases toward the point while shown.</summary>
    internal void Follow(Point point) => target = point;

    /// <summary>Ends one shown batch; the last one hides the cursor and restores the system one.</summary>
    internal void HideOverlay()
    {
        if (depth == 0 || --depth > 0) return;
        timer.Stop();
        Hide();
        _ = ShowCursor(true);
    }

    /// <summary>Where the cursor window is (the tests read it).</summary>
    internal Point WindowPosition => Location;

    /// <summary>The cursor window's size (the tests read it): it grows with the status label.</summary>
    internal Size WindowSize => Size;

    /// <summary>The action being run, shown in a label beside the cursor ("" hides it).</summary>
    internal void SetStatus(string text)
    {
        if (text == status) return;
        status = text;
        Draw(force: true);
    }

    // The cursor plus the status label (cached until the status changes).
    Bitmap Compose()
    {
        if (status.Length == 0) return image;
        if (label != null && labelFor == status) return label;
        label?.Dispose();
        label = Labelled(status);
        labelFor = status;
        return label;
    }

    // The arrow with a rounded dark pill holding the text, clipped to a readable width.
    Bitmap Labelled(string text)
    {
        float scale = DeviceDpi / 96f;
        int pad = (int)Math.Ceiling(7 * scale), gap = (int)Math.Ceiling(4 * scale);
        int max = (int)Math.Ceiling(360 * scale);
        var measured = TextRenderer.MeasureText(text, font);
        int width = Math.Min(max, measured.Width) + pad * 2;
        int height = Math.Max(image.Height, measured.Height + pad);
        var bitmap = new Bitmap(image.Width + gap + width, height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.DrawImage(image, 0, 0);
        var pill = new Rectangle(image.Width + gap, 0, width, height);
        using (var path = Round(pill, (int)Math.Ceiling(5 * scale)))
        using (var brush = new SolidBrush(Color.FromArgb(215, 22, 22, 22)))
        using (var pen = new Pen(Color.FromArgb(120, 255, 255, 255), Math.Max(1, scale)))
        {
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
            var inner = Rectangle.Inflate(pill, -pad, 0);
            using var format = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            using var white = new SolidBrush(Color.White);
            g.DrawString(text, font, white, inner, format);
        }
        return bitmap;
    }

    static GraphicsPath Round(Rectangle r, int radius)
    {
        int d = Math.Max(1, radius * 2);
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    // One frame: ease toward the target, then move the layered window (only when it changed).
    void Tick()
    {
        var dx = target.X - shown.X;
        var dy = target.Y - shown.Y;
        if (Math.Abs(dx) < 1 && Math.Abs(dy) < 1) { shown = target; return; }
        shown = new PointF(shown.X + dx * .45f, shown.Y + dy * .45f);
        Draw();
    }

    // The cursor bitmap at the window's position (UpdateLayeredWindow, per-pixel alpha).
    void Draw(bool force = false)
    {
        var at = new Point((int)Math.Round(shown.X), (int)Math.Round(shown.Y));
        if (!force && Location == at && Visible) return;
        var picture = Compose();
        if (Size != picture.Size) Size = picture.Size;
        if (pixelsFor != picture.Size) { if (pixels != IntPtr.Zero) DeleteObject(pixels); pixels = IntPtr.Zero; pixelsFor = picture.Size; }
        Location = at;
        var screen = GetDC(IntPtr.Zero);
        var memory = CreateCompatibleDC(screen);
        pixels = pixels == IntPtr.Zero ? picture.GetHbitmap(Color.FromArgb(0)) : pixels;
        var old = SelectObject(memory, pixels);
        try
        {
            var destination = new NativePoint { X = at.X, Y = at.Y };
            var size = new NativeSize { Width = picture.Width, Height = picture.Height };
            var source = default(NativePoint);
            var blend = new BlendFunction { SourceConstantAlpha = 255, AlphaFormat = 1 /* AC_SRC_ALPHA */ };
            UpdateLayeredWindow(Handle, screen, ref destination, ref size, memory, ref source, 0, ref blend, 2 /* ULW_ALPHA */);
        }
        finally
        {
            SelectObject(memory, old);
            DeleteDC(memory);
            _ = ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>The cursor image (an arrow with a dark outline) at the given scale; the tests check it.</summary>
    internal static Bitmap Image(float scale)
    {
        int size = Math.Max(16, (int)Math.Ceiling(28 * scale));
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        PointF[] shape = [new(0, 0), new(0, 20), new(5, 15), new(8, 22), new(11, 21), new(8, 14), new(14, 14)];
        var path = new GraphicsPath();
        path.AddPolygon(shape.Select(p => new PointF(p.X * scale, p.Y * scale)).ToArray());
        using (var shadow = (GraphicsPath)path.Clone())
        {
            using var offset = new Matrix();
            offset.Translate(1.5f * scale, 1.5f * scale);
            shadow.Transform(offset);
            using var brush = new SolidBrush(Color.FromArgb(80, 0, 0, 0));
            g.FillPath(brush, shadow);
        }
        using (var fill = new SolidBrush(Color.White)) g.FillPath(fill, path);
        using (var pen = new Pen(Color.FromArgb(230, 20, 20, 20), Math.Max(1, 1.6f * scale)) { LineJoin = LineJoin.Round })
            g.DrawPath(pen, path);
        path.Dispose();
        return bitmap;
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            image.Dispose();
            label?.Dispose();
            font.Dispose();
            if (pixels != IntPtr.Zero) DeleteObject(pixels);
            if (depth > 0) { depth = 0; _ = ShowCursor(true); }
        }
        base.Dispose(disposing);
    }

    [StructLayout(LayoutKind.Sequential)] struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct NativeSize { public int Width, Height; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BlendFunction { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
    [DllImport("user32.dll")] static extern int ShowCursor(bool show);
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr window, IntPtr destinationDc, ref NativePoint destination,
        ref NativeSize size, IntPtr sourceDc, ref NativePoint source, int color, ref BlendFunction blend, int flags);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
}