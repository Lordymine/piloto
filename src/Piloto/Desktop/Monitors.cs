// The monitor layout of this computer, in physical pixels.
namespace Piloto.Desktop;

/// <summary>
/// Where the screens are: the whole desktop (every monitor) is the coordinate space of the actions (0–1000 on each
/// axis), of the captures and of the pointer mapping, so a second monitor is addressed like the first.
/// </summary>
internal static class Monitors
{
    /// <summary>The bounds of every monitor together (the virtual desktop); the primary one when none is listed.</summary>
    internal static Rectangle All => System.Windows.Forms.Screen.AllScreens is { Length: > 0 } screens
        ? screens.Aggregate(Rectangle.Empty, (all, screen) => Rectangle.Union(all, screen.Bounds))
        : System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
}