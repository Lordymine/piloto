using Piloto.Actions;
using Xunit;
namespace Piloto.Tests;

/// <summary>The zoom region maps from the 0–1000 desktop onto the (scaled) captured image.</summary>
public sealed class ZoomTests
{
    /// <summary>Both axes scale by their own factor and the result is clamped to the image.</summary>
    [Fact]
    public void TheRegionMapsFromTheDesktopToTheImage()
    {
        var desktop = new Rectangle(0, 0, 2000, 1000);
        var image = new Size(1000, 500);
        Assert.Equal(new Rectangle(0, 0, 1000, 500), ActionService.ImageRegion(new RectangleF(0, 0, 1000, 1000), desktop, image));
        Assert.Equal(new Rectangle(250, 125, 250, 125), ActionService.ImageRegion(new RectangleF(250, 250, 250, 250), desktop, image));
        Assert.Equal(new Rectangle(900, 450, 100, 50), ActionService.ImageRegion(new RectangleF(900, 900, 400, 400), desktop, image));
    }
}
