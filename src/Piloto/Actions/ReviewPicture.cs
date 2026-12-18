using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
namespace Piloto.Actions;

/// <summary>Part of <c>Review</c> that draws the review panel's image from the stored pixels.</summary>
internal sealed partial record Review
{
    /// <summary>Marker point of a legacy <c>Plan</c>, in crop pixels (the exact point, when there is one).</summary>
    internal Point Marker(Plan step) => Exact is Point point ? new Point(point.X - Area.X, point.Y - Area.Y) : new(
        Math.Clamp((int)Math.Floor(step.x * Frame.Width / 1000d + .5) - Area.X, 0, Area.Width - 1),
        Math.Clamp((int)Math.Floor(step.y * Frame.Height / 1000d + .5) - Area.Y, 0, Area.Height - 1));

    /// <summary>Marker point of a step, in crop pixels (the step needs x and y).</summary>
    internal Point Marker(Piloto.Actions.Step step) => new(
        Math.Min(Frame.Width - 1, (int)Math.Floor(step.x!.Value * Frame.Width / 1000 + .5)) - Area.X,
        Math.Min(Frame.Height - 1, (int)Math.Floor(step.y!.Value * Frame.Height / 1000 + .5)) - Area.Y);
    /// <summary>
    /// The review panel image of a step: for <c>copy_region</c>, the region scaled down to 320×180; otherwise the crop with
    /// the blue ring at the point. Always from the observed frame, never from a later screen. The caller disposes the bitmap.
    /// </summary>
    internal Bitmap Picture(Piloto.Actions.Step step)
    {
        if (step.action == "copy_region")
            return CropPicture(step);
        var marker = Marker(step);
        return Draw(new Rectangle(Point.Empty, Area.Size), marker);
    }
    Bitmap CropPicture(Piloto.Actions.Step step)
    {
        var rect = new Rectangle((int)Math.Floor(Frame.Width * step.x!.Value / 1000), (int)Math.Floor(Frame.Height * step.y!.Value / 1000),
            Math.Max(1, (int)Math.Floor(Frame.Width * step.w!.Value / 1000)),
                Math.Max(1, (int)Math.Floor(Frame.Height * step.h!.Value / 1000)));
        rect.Intersect(new Rectangle(Point.Empty, Frame));
        using var image = Copy(rect);
        double scale = Frame.Width * step.w > Frame.Height * step.h ? 320d / rect.Width : 180d / rect.Height;
        return new Bitmap(image, Math.Max(1, (int)Math.Round(scale * rect.Width)), Math.Max(1, (int)Math.Round(scale * rect.Height)));
    }
    Bitmap Copy(Rectangle rect)
    {
        var image = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppRgb);
        var data = image.LockBits(new Rectangle(Point.Empty, image.Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        try
        {
            for (int y = 0; y < rect.Height; y++)
                Marshal.Copy(Pixels, ((y + rect.Y) * Area.Width + rect.X) * 4, data.Scan0 + y * data.Stride, rect.Width * 4);
        }
        finally { image.UnlockBits(data); }
        return image;
    }
    Bitmap Draw(Rectangle rect, Point point)
    {
        using var image = Copy(rect);
        using (var graphics = Graphics.FromImage(image))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var rim = new Pen(Color.White, 5);
            using var ring = new Pen(Color.FromArgb(20, 90, 255), 3);
            foreach (var pen in new[] { rim, ring }) graphics.DrawEllipse(pen, point.X - 8, point.Y - 8, 16, 16);
        }
        return new Bitmap(image);
    }
    /// <summary>
    /// Legacy (<c>Plan</c>) version of the review image: the scaled-down "recorte" region or the crop with the ring at the point.
    /// The caller disposes the bitmap.
    /// </summary>
    internal Bitmap Picture(Plan step)
    {
        // Use the original observation, never a later screen, for the proposal.
        var rect = step.action == "recorte" ? new Rectangle(
            Frame.Width * step.x / 1000, Frame.Height * step.y / 1000,
            Math.Max(1, Frame.Width * step.w / 1000), Math.Max(1, Frame.Height * step.h / 1000)) :
            new Rectangle(Point.Empty, Area.Size);
        using var image = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppRgb);
        var data = image.LockBits(new Rectangle(Point.Empty, image.Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        try
        {
            for (int y = 0; y < rect.Height; y++)
                Marshal.Copy(Pixels, ((y + rect.Y) * Area.Width + rect.X) * 4, data.Scan0 + y * data.Stride, rect.Width * 4);
        }
        finally { image.UnlockBits(data); }
        if (step.action == "recorte")
        {
            double scale = rect.Width > rect.Height ? 320d / rect.Width : 180d / rect.Height;
            return new Bitmap(image, Math.Max(1, (int)Math.Round(scale * rect.Width)), Math.Max(1, (int)Math.Round(scale * rect.Height)));
        }
        var point = Marker(step);
        using (var graphics = Graphics.FromImage(image))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var rim = new Pen(Color.White, 5);
            using var ring = new Pen(Color.FromArgb(20, 90, 255), 3);
            foreach (var pen in new[] { rim, ring }) graphics.DrawEllipse(pen, point.X - 8, point.Y - 8, 16, 16);
        }
        return new Bitmap(image);
    }
}

