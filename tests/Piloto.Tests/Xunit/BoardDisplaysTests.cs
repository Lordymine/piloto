using Xunit;

namespace Piloto.Tests;

/// <summary>Desktop placement with negative origins, different display sizes and taskbar exclusions.</summary>
public sealed class BoardDisplaysTests
{
    static readonly BoardDisplays.Display Main = new("A", new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), true);
    static readonly BoardDisplays.Display Left = new("B", new(-1280, -360, 1280, 1440), new(-1240, -360, 1240, 1440), false);

    /// <summary>Only the agent position or a valid user-selected display drives the choice.</summary>
    [Fact]
    public void PointerPinAndDisconnect()
    {
        BoardDisplays.Display[] layout = [Main, Left];
        var displays = new BoardDisplays();
        Assert.Equal(Left, displays.Resolve(layout, new(-1, 50)));
        Assert.Equal(Main, displays.Resolve(layout, new(0, 50)));
        Assert.Equal(Main, displays.Resolve(layout, new(1500, -40)));
        Assert.Equal(Left, displays.Resolve(layout, new(-1270, 50)));
        displays.Choose("B");
        Assert.Equal(Left, displays.Resolve(layout, new(1200, 500)));
        Assert.Equal(Main, displays.Resolve([Main], new(-1200, 500)));
        Assert.Null(displays.Preferred);
    }

    /// <summary>Normalized rectangle edges round into the usable area on each display.</summary>
    [Fact]
    public void GlobalWorkAreas()
    {
        var displays = new BoardDisplays();
        Assert.Empty(displays.Hint([Main], default));
        var hint = displays.Hint([Main, Left], new(-100, -100));
        Assert.Contains("#1 [400,250,1000,972]", hint);
        Assert.Contains("#2 [13,0,400,1000]", hint);
        Assert.Contains("on display #2", hint);
        Assert.DoesNotContain("override", hint);
        displays.Choose("A");
        Assert.Contains("selected 1920x1040 work area", displays.Hint([Main, Left], new(-100, -100)));
    }
}
