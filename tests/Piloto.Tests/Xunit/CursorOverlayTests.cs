// The agent's own cursor image.
using Xunit;
using System.Numerics;
namespace Piloto.Tests;
/// <summary>The cursor drawn for the overlay.</summary>
public sealed class CursorOverlayTests
{
    /// <summary>Equal elapsed times give the same location even with dropped frames.</summary>
    [Fact]
    public void TravelByTime()
    {
        var a = new CursorFlight();
        var b = new CursorFlight();
        foreach (var path in new[] { a, b })
        {
            path.Snap(new Point(-900, 200));
            path.Aim(new Point(300, 800), 2, 1, false);
        }
        for (int i = 1; i < 8; i++) a.Sample(2 + i * .01);
        a.Sample(2.08);
        b.Sample(2.08);
        Assert.Equal(a.Position, b.Position);
        Assert.Equal(a.Velocity, b.Velocity);
        Assert.InRange(a.Position.X, -899, 299);
        Assert.True(a.Velocity.X > 0);
        a.Sample(2.5);
        Assert.Equal(new System.Numerics.Vector2(300, 800), a.Position);
        Assert.False(a.Moving);
        Assert.Equal(System.Numerics.Vector2.Zero, a.Velocity);
    }

    /// <summary>Interrupting a flight starts from the actual location. Reduced motion is immediate.</summary>
    [Fact]
    public void RedirectAndReduce()
    {
        var path = new CursorFlight();
        path.Aim(new Point(1200, 500), 0, 1, false);
        path.Sample(.05);
        var mid = path.Position;
        path.Aim(new Point(-100, 250), .05, 1, false);
        Assert.Equal(mid, path.Position);
        path.Sample(.09);
        Assert.True(path.Position.X < mid.X);
        path.Aim(new Point(12, 34), .09, 2, true);
        Assert.False(path.Moving);
        Assert.Equal(new System.Numerics.Vector2(12, 34), path.Position);
    }

    /// <summary>A moving arrow leaves a tail behind it and the click ring at its original point.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void EffectsStayAligned(int scale)
    {
        using var arrow = CursorOverlay.Image(scale);
        using var moving = CursorOverlay.RenderEffects(arrow, scale, new Vector2(5000 * scale, 0), default, null);
        int tip = 40 * scale + CursorOverlay.Hotspot(scale);
        Assert.True(moving.GetPixel(tip - 12 * scale, tip).A > 0);
        Assert.Equal(0, moving.GetPixel(tip + 25 * scale, tip).A);
        using var clicked = CursorOverlay.RenderEffects(arrow, scale, default, new Vector2(-16 * scale, 0), .5f);
        int center = tip - 16 * scale;
        Assert.True(clicked.GetPixel(center, tip - 11 * scale).B > 180);
        Assert.Equal(0, clicked.GetPixel(tip, tip - 11 * scale).A);
        Assert.Equal(0, clicked.GetPixel(center, tip).A);
    }

    /// <summary>The arrow scales with the screen: opaque inside, transparent at the corner.</summary>
    [Fact]
    public void DrawsAnArrowAtAnyScale()
    {
        using var small = CursorOverlay.Image(1f);
        Assert.Equal(28, small.Width);
        Assert.True(small.GetPixel(10, 10).A > 200);
        Assert.True(small.GetPixel(10, 10).R < 40);
        Assert.Contains(Enumerable.Range(4, 6).Select(x => small.GetPixel(x, 8)), p => p.A > 60 && p.R > 180);
        Assert.Equal(0, small.GetPixel(27, 27).A);
        using var large = CursorOverlay.Image(2f);
        Assert.Equal(56, large.Width);
        Assert.True(large.GetPixel(20, 20).R < 40 && large.GetPixel(20, 20).A > 200);
    }
}