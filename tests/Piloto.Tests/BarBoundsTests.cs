// Command bar bounds: compact, screen edge, another screen, small screen.
namespace Piloto.Tests;
/// <summary>
/// Command bar bounds (compact, screen edge, another screen, small screen), one block per case.
/// </summary>
internal static partial class Scenarios
{
    static readonly Rectangle barArea = new(-1440, 30, 1440, 850);
    static void BarCompact()
    {
        var bar = new BarBounds();
        var initial = bar.Place(barArea, null, 0);
        Check(initial == new Rectangle(-900, 42, 360, 62), "compact");
        var settings = bar.Place(barArea, initial, 622, true);
        Check(settings == new Rectangle(-960, 42, 480, 622), "center");
        Check(bar.Place(barArea, settings, 61.5) == initial, "round trip");
    }
    static void BarEdge()
    {
        var bar = new BarBounds();
        var dragged = new Rectangle(-360, 818, 360, 62);
        var answer = bar.Place(barArea, dragged, 211);
        Check(answer.Y == 669, "edge");
        var settings = bar.Place(barArea, answer, 622, true);
        Check(settings == new Rectangle(-480, 258, 480, 622), "clamp settings");
        Check(bar.Place(barArea, settings, 62) == dragged, "restore anchor");
    }
    static void BarOtherScreen()
    {
        var bar = new BarBounds();
        var settings = bar.Place(barArea, null, 590, true);
        var moved = settings with { X = 300, Y = -777 };
        Check(bar.Place(new Rectangle(0, -900, 1600, 900), moved, 62) == new Rectangle(360, -777, 360, 62), "second screen");
    }
    static void BarSmall()
    {
        var small = new Rectangle(0, 22, 350, 514);
        Check(new BarBounds().Place(small, null, 800, true) == small, "small screen");
    }
}
