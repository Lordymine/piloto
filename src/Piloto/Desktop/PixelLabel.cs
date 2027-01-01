using Piloto.Actions;

namespace Piloto.Desktop;

/// <summary>Read a visible caption locally. Keep only its original pixel patch while the arrow exists.</summary>
internal sealed class PixelLabel(Rectangle area, byte[] patch)
{
    internal Point Center => new(area.Left + area.Width / 2, area.Top + area.Height / 2);
    // Keep the arrow outside the caption so it cannot invalidate its own pixel check.
    internal bool Below(Rectangle desktop) => area.Top - desktop.Top < desktop.Bottom - area.Bottom;
    internal Point ArrowTip(Rectangle desktop) => new(Center.X, Below(desktop)
        ? Math.Min(desktop.Bottom - 1, area.Bottom + 5) : Math.Max(desktop.Top, area.Top - 5));
    long nextCheck;
    Size lastOffset;

    static byte[] Pixels(Bitmap bitmap) => Review.Capture(bitmap, new Plan("ocr", "", 0, 0)).Pixels;

    internal static async Task<PixelLabel?> Find(Rectangle desktop, string label, CancellationToken token)
    {
        if (token.IsCancellationRequested) return null;
        try
        {
            using var original = Capture.Screen(cursor: false);
            if (desktop.Size != original.Size) return null;
            double scale = Math.Min(1, Math.Sqrt(4000000d / original.Width / original.Height));
            using var reduced = scale < 1 ? new Bitmap(original, (int)(original.Width * scale), (int)(original.Height * scale)) : null;
            var frame = reduced ?? original;
            if (await Pointing.ReadArea(frame, label, token) is not Rectangle box || token.IsCancellationRequested) return null;
            double sx = original.Width / (double)frame.Width, sy = original.Height / (double)frame.Height;
            var crop = Rectangle.FromLTRB((int)(box.Left * sx), (int)(box.Top * sy),
                (int)Math.Ceiling(box.Right * sx), (int)Math.Ceiling(box.Bottom * sy));
            if (!new Rectangle(Point.Empty, original.Size).Contains(crop) || crop.Width * crop.Height > 250000) return null;
            using var sample = original.Clone(crop, original.PixelFormat);
            crop.Offset(desktop.Location);
            return new PixelLabel(crop, Pixels(sample));
        }
        catch (Exception e) when (e is ArgumentException or System.ComponentModel.Win32Exception or
            System.Runtime.InteropServices.ExternalException or InvalidOperationException) { return null; }
    }

    internal bool Unchanged(Size offset)
    {
        if (offset == lastOffset && Environment.TickCount64 < nextCheck) return true;
        nextCheck = Environment.TickCount64 + 200;
        lastOffset = offset;
        try
        {
            using var current = new Bitmap(area.Width, area.Height);
            using (var g = Graphics.FromImage(current)) g.CopyFromScreen(area.Location + offset, Point.Empty, area.Size);
            return patch.AsSpan().SequenceEqual(Pixels(current));
        }
        catch (Exception e) when (e is ArgumentException or System.ComponentModel.Win32Exception or
            System.Runtime.InteropServices.ExternalException or InvalidOperationException) { return false; }
    }
}
