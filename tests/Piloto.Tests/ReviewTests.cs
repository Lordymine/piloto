using Piloto.Actions;
namespace Piloto.Tests;
/// <summary>
/// The review capture (marker, blue ring, original crop) and the detection of a changed target (block "review").
/// </summary>
internal static partial class Scenarios
{
    static void ReviewTests()
    {
        using var frame = new Bitmap(800, 600);
        using (var g = Graphics.FromImage(frame))
        {
            g.Clear(Color.Navy);
            g.FillRectangle(Brushes.Red, 400, 300, 200, 150);
        }
        foreach (int coord in new[] { 0, 500, 999 })
        {
            var p = new Plan("clicar", "", coord, coord);
            var review = Review.Capture(frame, p);
            var point = review.Marker(p);
            Check(point.X + review.Area.X == Math.Min(799, (int)Math.Floor(coord * .8 + .5)), "review x");
            Check(point.Y + review.Area.Y == Math.Min(599, (int)Math.Floor(coord * .6 + .5)), "review y");
            using var picture = review.Picture(p);
            var edge = picture.GetPixel(point.X + (coord == 999 ? -8 : 8), point.Y);
            Check(edge.B > 200 && edge.R < 100, "blue ring");
            Check(review.Matches(frame), "annotation does not modify target");
        }
        var clip = new Plan("recorte", "", 500, 500, 250, 250);
        var saved = Review.Capture(frame, clip);
        using (var g = Graphics.FromImage(frame)) g.Clear(Color.Green);
        using var crop = saved.Picture(clip);
        Check(crop.Width == 320 && crop.GetPixel(80, 80).R == 255, "original region");
        Check(!saved.Matches(frame), "changed clipboard region");
    }
}
