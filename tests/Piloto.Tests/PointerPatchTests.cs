// The after-review comparison ignores the user's pointer: same content, pointer over the target in one capture and
// moved away in the other, still matches; a real change of the target still fails.
using Piloto.Actions;
namespace Piloto.Tests;
/// <summary>The after-review comparison ignores the user's pointer, but not a real change of the target.</summary>
internal static partial class Scenarios
{
    /// <summary>
    /// Compares captures with and without the pointer over the target (same) and with the target really changed (changed); used by a
    /// block of LocalCommandClientCases.cs.
    /// </summary>
    internal static (bool same, bool changed) PointerPatchCheck()
    {
        Bitmap Scene(Color button, Point? pointer)
        {
            var bmp = new Bitmap(1000, 600);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            using (var b = new SolidBrush(button)) g.FillRectangle(b, 440, 270, 120, 60);
            if (pointer is Point p) { g.FillPolygon(Brushes.Black, [p, new Point(p.X, p.Y + 22), new Point(p.X + 14, p.Y + 16)]); }
            return bmp;
        }
        var step = new Step("click", x: 500, y: 500);
        CapturedFrame Make(Color c, Point? pointer) => new(Scene(c, pointer), Scene(c, null));
        bool same = CapturedFrame.PatchMatches(Make(Color.SteelBlue, new Point(500, 300)), Make(Color.SteelBlue, null), step);
        bool changed = CapturedFrame.PatchMatches(Make(Color.SteelBlue, null), Make(Color.OrangeRed, null), step);
        return (same, changed);
    }
}
