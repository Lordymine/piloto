// A capture of the whole desktop as the models receive it.
using Piloto.Infrastructure;
namespace Piloto.Actions;

/// <summary>
/// A captured frame, identified by the JPEG data URL the model receives (a change the encoding
/// loses is not a change). Keeps the decoded image the model saw and the same capture without the pointer.
/// </summary>
internal sealed class CapturedFrame(Bitmap image, Bitmap? pointerless = null)
{
    /// <summary>The capture at the model's size.</summary>
    internal Bitmap Image => image;
    string? url;
    /// <summary>The JPEG data URL the model receives.</summary>
    internal string Url => url ??= Piloto.Desktop.Capture.JpegDataUrl(image);
    // The review decodes the data URL the model received before comparing or showing a region.
    Bitmap? seen;
    /// <summary>The decoded image of <see cref="Url"/> (what the model saw).</summary>
    internal Bitmap Seen => seen ??= new Bitmap(new MemoryStream(Convert.FromBase64String(Url[(Url.IndexOf(',') + 1)..])));
    // The same capture without the pointer, encoded the same way: the after-review comparison never mistakes the
    // user's own pointer (moving to the review panel) for a changed target. Models still receive the pointer.
    Bitmap? clean;
    /// <summary>The same capture without the pointer, encoded the same way.</summary>
    internal Bitmap Clean => pointerless == null ? Seen
        : clean ??= new Bitmap(new MemoryStream(Convert.FromBase64String(Piloto.Desktop.Capture.JpegDataUrl(pointerless).Split(',')[1])));
    /// <summary>The frame's image inside a region of it, in pixels (clamped to the image); a frame with no pointerless copy.</summary>
    internal CapturedFrame Crop(Rectangle region)
    {
        var area = Rectangle.Intersect(region, new Rectangle(Point.Empty, image.Size));
        if (area == new Rectangle(Point.Empty, image.Size)) return this;
        if (area.Width < 1 || area.Height < 1) return this;
        var cropped = new Bitmap(area.Width, area.Height);
        using (var g = Graphics.FromImage(cropped)) g.DrawImage(image, new Rectangle(Point.Empty, area.Size), area, GraphicsUnit.Pixel);
        return new CapturedFrame(cropped);
    }

    /// <summary>Two frames are equal when the JPEG data URL is the same (ordinal comparison).</summary>
    public override bool Equals(object? obj) => obj is CapturedFrame other
        && (ReferenceEquals(this, other) || string.Equals(other.Url, Url, StringComparison.Ordinal));
    /// <summary>Hash of the JPEG data URL, consistent with Equals.</summary>
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Url);

    /// <summary>
    /// The guard's comparison of a step's target in two frames; a change is logged with the
    /// two crops.
    /// </summary>
    internal static bool PatchMatches(object old, object? current, Step step)
    {
        if (old is not CapturedFrame a || current is not CapturedFrame b) return false;
        if (Equals(a, b) || Review.Capture(a.Clean, step).Matches(b.Clean)) return true;
        // Diagnostics: the two compared crops, so a "target changed" can be seen afterwards.
        try
        {
            using var seen = Review.Capture(a.Clean, step).Picture(step);
            using var now = Review.Capture(b.Clean, step).Picture(step);
            string first = seen == null ? "" : DiagnosticLog.Save(seen, "target-seen"), second = now == null ? ""
                : DiagnosticLog.Save(now, "target-now");
            DiagnosticLog.Write($"target changed: {step.action} at {step.x},{step.y}; crops {first} {second}");
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or OutOfMemoryException) { }
        return false;
    }
}
