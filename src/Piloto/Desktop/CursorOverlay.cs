// Our own pointer during agent actions: a layered, click-through
// window draws a smooth-following cursor, so the screen (and its captures) shows one pointer.
using System.Diagnostics;
using System.Numerics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
namespace Piloto.Desktop;

/// <summary>
/// The agent's own cursor: a per-pixel-alpha layered window that follows the pointer with a short
/// ease, alongside the system cursor. Shown around a batch of steps (a counter keeps nested
/// batches right) and restored when it ends.
/// </summary>
internal sealed class CursorOverlay : Form
{
    static CursorOverlay? shared;
    /// <summary>The one overlay (created on the UI thread).</summary>
    internal static CursorOverlay Shared => shared ??= new CursorOverlay();

    readonly System.Windows.Forms.Timer timer = new() { Interval = 16 };
    Bitmap image;
    static readonly Lazy<byte[]?> cursorData = new(InstalledIcon);
    static byte[]? InstalledIcon()
    {
        try
        {
            var packages = new Windows.Management.Deployment.PackageManager()
                .FindPackagesForUser("", "OpenAI.Codex_2p2nqsd0c76g0");
            foreach (var package in packages)
            {
                var path = Path.Combine(package.InstalledLocation.Path, "app", "resources", "skydive",
                    "CUACursor.tiff");
                if (File.Exists(path)) return File.ReadAllBytes(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or InvalidOperationException) { }
        return null;
    }

    internal static float ScaleAt(Point point) =>
        Win32.GetDpiForMonitor(Win32.MonitorFromPoint(point, 2), 0, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96f : 1f;

    internal static bool HasCuaIcon => cursorData.Value != null;
    internal static int Hotspot(float scale) => (int)Math.Round(5 * scale);

    internal static Bitmap AgentImage(float scale)
    {
        if (cursorData.Value is not { } data) return Fallback(scale);
        using var stream = new MemoryStream(data);
        using var source = new Bitmap(stream);
        if (scale > 1 && source.GetFrameCount(FrameDimension.Page) > 1)
            source.SelectActiveFrame(FrameDimension.Page, 1);
        int side = (int)Math.Round(28 * scale);
        var bitmap = new Bitmap(side, side, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.DrawImage(source, new Rectangle(0, 0, side, side), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
        return bitmap;
    }

    readonly CursorFlight flight = new();
    static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    bool reduced;
    double pulseUntil;
    Point pressed;
    int padding;
    internal void PressAt(Point point)
    {
        if (depth == 0) return;
        flight.Snap(point);
        pressed = point;
        pulseUntil = reduced ? 0 : Now + .3;
        Draw(true);
    }
    Bitmap? label;
    string status = "", labelFor = "";
    Font font;
    float scale;
    IntPtr pixels;
    Size pixelsFor;
    int depth;
    readonly System.Windows.Forms.Timer dismiss = new() { Interval = 350 };
    CursorOverlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        scale = DeviceDpi / 96f;
        image = AgentImage(scale);
        font = new Font("Segoe UI", 9 * scale);
        Size = image.Size;
        dismiss.Tick += (_, _) => { dismiss.Stop(); timer.Stop(); Hide(); };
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

    /// <summary>Shows the cursor at the point.</summary>
    internal void ShowAt(Point point)
    {
        dismiss.Stop();
        if (depth++ > 0) return;
        reduced = Bar.BarStyle.ReduceMotion;
        pulseUntil = 0;
        flight.Snap(point);
        SetStatus("");
        Draw(force: true);
        if (!Visible) Show();
        timer.Start();
    }

    /// <summary>The pointer moved: the cursor eases toward the point while shown.</summary>
    internal void Follow(Point point)
    {
        if (depth == 0) return;
        flight.Aim(point, Now, scale, reduced);
        if (!flight.Moving) Draw();
    }

    // Drags and slow moves are already interpolated by the executor.
    internal void Track(Point point)
    {
        if (depth == 0) return;
        flight.Snap(point);
        Draw();
    }

    internal async Task Arrive(CancellationToken token)
    {
        while (depth > 0 && flight.Moving && timer.Enabled)
            await Task.Delay(12, token);
    }

    /// <summary>Ends one shown batch; the last one hides the cursor.</summary>
    internal void HideOverlay(bool linger = false)
    {
        if (depth == 0 || --depth > 0) return;
        if (linger) { dismiss.Start(); return; }
        timer.Stop();
        Hide();
    }

    /// <summary>Where the cursor window is (the tests read it).</summary>
    internal Point WindowPosition => Location + new Size(padding + Hotspot(scale), padding + Hotspot(scale));

    /// <summary>The cursor window's size (the tests read it): it grows with the status label.</summary>
    internal Size WindowSize => Size;

    /// <summary>The action being run, shown in a label beside the cursor ("" hides it).</summary>
    internal void SetStatus(string text)
    {
        if (text == status) return;
        status = text;
        if (pixels != IntPtr.Zero) { DeleteObject(pixels); pixels = IntPtr.Zero; }
        if (depth > 0) Draw(force: true);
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
        int pad = (int)Math.Ceiling(7 * scale), gap = (int)Math.Ceiling(4 * scale);
        int max = (int)Math.Ceiling(360 * scale);
        var measured = TextRenderer.MeasureText(text, font);
        int width = Math.Min(max, measured.Width) + pad * 2;
        int height = Math.Max(image.Height, measured.Height + pad);
        var bitmap = new Bitmap(image.Width + gap + width, height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.DrawImageUnscaled(image, 0, 0);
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

    void Tick()
    {
        if (!flight.Moving && pulseUntil == 0) return;
        flight.Sample(Now);
        Draw(true);
    }

    // A bounded trail follows the direction of travel. The ring stays at the
    // desktop point that received the click, even as the arrow starts moving.
    Bitmap? Effects(Point at)
    {
        double now = Now;
        var delta = new Vector2(pressed.X - at.X, pressed.Y - at.Y);
        if (now >= pulseUntil || delta.Length() > 20 * scale) pulseUntil = 0;
        if (!flight.Moving && pulseUntil == 0) return null;
        return RenderEffects(Compose(), scale, flight.Velocity, delta,
            pulseUntil == 0 ? null : Math.Clamp(1 - (float)((pulseUntil - now) / .3), 0, 1));
    }

    internal static Bitmap RenderEffects(Bitmap art, float scale, Vector2 velocity, Vector2 delta, float? pulse)
    {
        int pad = (int)Math.Ceiling(40 * scale);
        int tip = pad + Hotspot(scale);
        var frame = new Bitmap(art.Width + pad * 2, art.Height + pad * 2, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(frame);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (velocity.Length() > 100 * scale)
        {
            var tail = Vector2.Normalize(velocity) * Math.Min(34 * scale, velocity.Length() * .006f);
            for (int i = 10; i > 0; i--)
            {
                float t = i / 10f;
                float r = (1 - .75f * t) * 4 * scale;
                using var ink = new SolidBrush(Color.FromArgb((int)(65 * (1 - t)), 20, 22, 26));
                g.FillEllipse(ink, tip - tail.X * t - r, tip - tail.Y * t - r, 2 * r, 2 * r);
            }
        }
        if (pulse is float progress)
        {
            float radius = scale * (4 + 13 * progress);
            using var pen = new Pen(Color.FromArgb((int)(240 * (1 - progress)), 75, 194, 255), 1.8f * scale);
            g.DrawEllipse(pen, tip + delta.X - radius, tip + delta.Y - radius, radius * 2, radius * 2);
        }
        g.DrawImageUnscaled(art, pad, pad);
        return frame;
    }

    // The cursor bitmap at the window's position (UpdateLayeredWindow, per-pixel alpha).
    void Draw(bool force = false)
    {
        var at = new Point((int)Math.Round(flight.Position.X), (int)Math.Round(flight.Position.Y));
        float dpiScale = ScaleAt(at);
        if (scale != dpiScale)
        {
            image.Dispose();
            label?.Dispose();
            label = null;
            font.Dispose();
            scale = dpiScale;
            image = AgentImage(scale);
            font = new Font("Segoe UI", 9 * scale);
            if (pixels != IntPtr.Zero) { DeleteObject(pixels); pixels = IntPtr.Zero; }
            force = true;
        }
        if (!force && WindowPosition == at && Visible && pulseUntil == 0 && padding == 0) return;
        using var effects = Effects(at);
        var picture = effects ?? Compose();
        padding = effects == null ? 0 : (effects.Width - Compose().Width) / 2;
        int inset = Hotspot(scale) + padding;
        at.Offset(-inset, -inset);
        if (effects != null && pixels != IntPtr.Zero) { DeleteObject(pixels); pixels = IntPtr.Zero; }
        if (pixelsFor != picture.Size) { if (pixels != IntPtr.Zero) DeleteObject(pixels); pixels = IntPtr.Zero; pixelsFor = picture.Size; }
        // UpdateLayeredWindow commits size, pixels and location together.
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
            if (UpdateLayeredWindow(Handle, screen, ref destination, ref size, memory, ref source, 0, ref blend, 2 /* ULW_ALPHA */))
                UpdateBounds(); // ULW moves the native window without refreshing WinForms' cached bounds.
        }
        finally
        {
            SelectObject(memory, old);
            DeleteDC(memory);
            _ = ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>Black pointer with a white outline at the requested scale.</summary>
    internal static Bitmap Image(float scale) => AgentImage(scale);

    static Bitmap Fallback(float scale)
    {
        int size = Math.Max(16, (int)Math.Ceiling(28 * scale));
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        PointF[] shape = [new(5, 5), new(11, 23), new(15, 15), new(23, 11)];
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
        using (var fill = new SolidBrush(Color.Black)) g.FillPath(fill, path);
        using (var pen = new Pen(Color.White, Math.Max(1, 1.6f * scale)) { LineJoin = LineJoin.Round })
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
            dismiss.Dispose();
        }
        base.Dispose(disposing);
    }

    [StructLayout(LayoutKind.Sequential)] struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct NativeSize { public int Width, Height; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BlendFunction { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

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