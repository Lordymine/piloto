// The agent's own cursor image.
using Xunit;
namespace Piloto.Tests;
/// <summary>The cursor drawn for the overlay.</summary>
public sealed class CursorOverlayTests
{
    /// <summary>The arrow scales with the screen: opaque inside, transparent at the corner.</summary>
    [Fact]
    public void DrawsAnArrowAtAnyScale()
    {
        using var small = CursorOverlay.Image(1f);
        Assert.Equal(28, small.Width);
        Assert.True(small.GetPixel(1, 10).A > 0);
        Assert.Equal(0, small.GetPixel(27, 27).A);
        using var large = CursorOverlay.Image(2f);
        Assert.Equal(56, large.Width);
    }
}