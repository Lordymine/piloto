// Screen capture for the models: model images are at most 1440 px and JPEG quality 78.
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
namespace Piloto.Desktop;

/// <summary>
/// Capture of the whole desktop and preparation of the images for the models (at most 1440 px on the longest side, JPEG at quality 78).
/// </summary>
/// <remarks>Everything stays in memory: nothing here writes to disk.</remarks>
internal static class Capture
{
    /// <summary>The longest side of the image sent to the model (physical px) and the JPEG quality (0–100).</summary>
    internal const int MaxSide = 1440, Quality = 78;
    static readonly ImageCodecInfo JpegCodec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
    /// <summary>Encodes the frame as JPEG for the model, shrinking it to MaxSide when larger; does not change the given frame.</summary>
    internal static byte[] Jpeg(Bitmap frame)
    {
        int width = frame.Width, height = frame.Height;
        Bitmap? scaled = null;
        if (Math.Max(width, height) > MaxSide)
        {
            (width, height) = width >= height ? (MaxSide, (int)Math.Floor(height * (double)MaxSide / width + .5))
                : ((int)Math.Floor(width * (double)MaxSide / height + .5), MaxSide);
            scaled = new Bitmap(width, height);
            using var g = Graphics.FromImage(scaled);
            // An opaque screenshot is copied, not blended, and the interpolation keeps its quality.
            g.CompositingMode = CompositingMode.SourceCopy;
            g.CompositingQuality = CompositingQuality.HighSpeed;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(frame, 0, 0, width, height);
        }
        try
        {
            using var stream = new MemoryStream();
            using var parameters = new EncoderParameters(1);
            parameters.Param[0] = new EncoderParameter(Encoder.Quality, (long)Quality);
            (scaled ?? frame).Save(stream, JpegCodec, parameters);
            return stream.ToArray();
        }
        finally { scaled?.Dispose(); }
    }
    /// <summary>The frame at the size the model sees; always a new bitmap (the caller disposes it).</summary>
    internal static Bitmap Scaled(Bitmap frame)
    {
        if (Math.Max(frame.Width, frame.Height) <= MaxSide) return new Bitmap(frame);
        var (width, height) = frame.Width >= frame.Height ? (MaxSide, (int)Math.Floor(frame.Height * (double)MaxSide / frame.Width + .5))
            : ((int)Math.Floor(frame.Width * (double)MaxSide / frame.Height + .5), MaxSide);
        var scaled = new Bitmap(width, height);
        using var g = Graphics.FromImage(scaled);
        // An opaque screenshot is copied, not blended, and the interpolation keeps its quality.
        g.CompositingMode = CompositingMode.SourceCopy;
        g.CompositingQuality = CompositingQuality.HighSpeed;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(frame, 0, 0, width, height);
        return scaled;
    }
    /// <summary>The frame as a JPEG data URL (data:image/jpeg;base64,…), the format the clients send to the providers.</summary>
    internal static string JpegDataUrl(Bitmap frame) => "data:image/jpeg;base64," + Convert.ToBase64String(Jpeg(frame));
    /// <summary>
    /// The whole desktop (every monitor) at full size (physical px), with the pointer drawn when cursor is true.
    /// The caller owns the bitmap.
    /// </summary>
    internal static Bitmap Screen(bool cursor = true)
    {
        // Short-lived WGC sessions flash a capture border on each snapshot. Keep GPU capture opt-in.
        if (Environment.GetEnvironmentVariable("PILOTO_GPU_CAPTURE") == "1" && GraphicsCapture.Screen() is { } captured)
        {
            if (cursor) DrawPointer(captured);
            return captured;
        }
        var rect = Monitors.All;
        var bmp = new Bitmap(rect.Width, rect.Height);
        try
        {
            using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(rect.Location, Point.Empty, rect.Size);
            // getDisplayMedia() composes the pointer into screen frames; so do the frames, crops and recordings here.
            if (cursor) DrawPointer(bmp);
            return bmp;
        }
        catch { bmp.Dispose(); throw; }
    }
    /// <summary>Draws the current pointer on a capture of the whole desktop (user32 GetCursorInfo and DrawIconEx).</summary>
    internal static void DrawPointer(Bitmap bmp)
    {
        var rect = Monitors.All;
        var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref info) || (info.Flags & 1) == 0 || !GetIconInfo(info.Cursor, out var icon)) return;
        if (icon.Mask != 0) DeleteObject(icon.Mask);
        if (icon.Color != 0) DeleteObject(icon.Color);
        using var g = Graphics.FromImage(bmp);
        var hdc = g.GetHdc();
        try { DrawIconEx(hdc, info.X - icon.HotX - rect.X, info.Y - icon.HotY - rect.Y, info.Cursor, 0, 0, 0, 0, 3); }
        finally { g.ReleaseHdc(hdc); }
    }
    [StructLayout(LayoutKind.Sequential)] struct CursorInfo { public int Size, Flags; public nint Cursor; public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct IconInfo { public bool IsIcon; public int HotX, HotY; public nint Mask, Color; }
    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] static extern bool GetIconInfo(nint icon, out IconInfo info);
    [DllImport("user32.dll")] static extern bool DrawIconEx(nint hdc, int x, int y, nint icon, int w, int h, int step, nint brush,
        int flags);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint obj);
}
