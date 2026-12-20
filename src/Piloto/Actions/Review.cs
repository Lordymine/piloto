using System.Drawing.Imaging;
using System.Runtime.InteropServices;
namespace Piloto.Actions;

/// <summary>
/// The reference crop of a reviewed step: the frame size, the compared area, its
/// BGRA pixels and, optionally, the exact click point. Stored before approval and compared with the screen before
/// running ("The target changed"); it also produces the review panel image (ReviewPicture.cs).
/// </summary>
internal sealed partial record Review(Size Frame, Rectangle Area, byte[] Pixels, Point? Exact = null)
{
    static byte[] Read(Bitmap image, Rectangle rect)
    {
        var pixels = new byte[rect.Width * rect.Height * 4];
        var data = image.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int i = 0; i < rect.Height; i++) Marshal.Copy(data.Scan0 + i * data.Stride, pixels, i * rect.Width * 4, rect.Width * 4);
        }
        finally { image.UnlockBits(data); }
        return pixels;
    }
    /// <summary>
    /// Legacy version (<c>Plan</c>): a 240×108 crop around a click ("clicar", "duplo", "direito"), otherwise the whole
    /// frame. Also used by Pointing's OCR only to read the frame's pixels.
    /// </summary>
    public static Review Capture(Bitmap image, Plan step, Point? exact = null)
    {
        int width = image.Width, height = image.Height;
        var area = new Rectangle(0, 0, width, height);
        if (step.action is "clicar" or "duplo" or "direito")
        {
            int w = Math.Min(240, width), h = Math.Min(108, height);
            int x = Math.Clamp((int)Math.Floor((exact?.X ?? step.x * width / 1000d) - w / 2d + .5), 0, width - w);
            int y = Math.Clamp((int)Math.Floor((exact?.Y ?? step.y * height / 1000d) - h / 2d + .5), 0, height - h);
            area = new(x, y, w, h);
        }
        return new(image.Size, area, Read(image, area), exact);
    }
    static int Round(double v) => (int)Math.Floor(v + .5);
    // The region with the step's own coordinates: a 240×108 patch around a click, else the frame.
    /// <summary>
    /// The region with the step's own coordinates: a 240×108 crop around a click or the start of
    /// a drag, with <c>Focus</c> at the point; for the other actions, the whole frame.
    /// </summary>
    public static Review Capture(Bitmap image, Piloto.Actions.Step step)
    {
        int width = image.Width, height = image.Height;
        var area = new Rectangle(0, 0, width, height);
        // A drag is compared like a click, around its start point: over the whole frame, any change anywhere (the
        // clock, the shape just drawn and still selected) failed it almost every time.
        if ((step.action.Contains("click") || step.action is "drag" or "set_value" or "append_text") && step.x is double sx && step.y is double sy)
        {
            int w = Math.Min(240, width), h = Math.Min(108, height);
            area = new(Math.Min(width - w, Math.Max(0, Round(sx * width / 1000 - w / 2d))),
                Math.Min(height - h, Math.Max(0, Round(sy * height / 1000 - h / 2d))), w, h);
            return new(image.Size, area, Read(image, area)) { Focus =
                new(Round(sx * width / 1000) - area.X, Round(sy * height / 1000) - area.Y) };
        }
        return new(image.Size, area, Read(image, area));
    }
    // The point of a click or drag inside the patch. Only the target itself (a 48×48 box around the point) must stay
    // the same; the rest of the patch fails only when most of it changed (another page or window). A player's clock or
    // progress bar next to its pause button kept every click there from running.
    /// <summary>
    /// The click or drag point inside the crop, in crop pixels; null = compare the whole crop.
    /// </summary>
    internal Point? Focus { get; init; }
    const int Reach = 24;
    /// <summary>
    /// The screen still matches the reference. With <c>Focus</c>: the target (48×48 around the point) can barely change and the
    /// rest of the crop only fails if more than 30% changed. Without focus: fails above 0.3% of the pixels (max. 320).
    /// A different frame size never matches.
    /// </summary>
    public bool Matches(Bitmap image)
    {
        if (image.Size != Frame) return false;
        var next = Read(image, Area);
        if (Focus is Point f)
        {
            int core = 0, coreChanged = 0, rest = 0, restChanged = 0;
            for (int i = 0; i < Pixels.Length; i += 4)
            {
                int p = i / 4, x = p % Area.Width, y = p / Area.Width;
                bool changed = Math.Abs(next[i] - Pixels[i]) + Math.Abs(next[i + 1] - Pixels[i + 1])
                    + Math.Abs(next[i + 2] - Pixels[i + 2]) > 84;
                if (Math.Abs(x - f.X) <= Reach && Math.Abs(y - f.Y) <= Reach) { core++; if (changed) coreChanged++; }
                else { rest++; if (changed) restChanged++; }
            }
            return coreChanged <= Math.Max(8, core / 100) && restChanged <= rest * 3 / 10;
        }
        int count = 0, limit = Math.Min(320, (int)Math.Ceiling(Pixels.Length / 4 * .003));
        for (int i = 0; i < Pixels.Length; i += 4)
            if (Math.Abs(next[i] - Pixels[i]) + Math.Abs(next[i + 1] - Pixels[i + 1]) + Math.Abs(next[i + 2] - Pixels[i + 2]) > 84
                && ++count > limit) return false;
        return true;
    }
}


