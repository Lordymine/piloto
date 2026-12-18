// The pointer in logical pixels (DIPs).
using static Piloto.Desktop.Win32;
namespace Piloto.Desktop;

/// <summary>The pointer position in logical pixels, relative to the origin of its own screen.</summary>
internal static class PointerPosition
{
    /// <summary>The cursor in DIPs: on a screen at 200%, 12 physical pixels are 6 logical ones.</summary>
    internal static Point LogicalCursor() => LogicalPoint(Cursor.Position);

    /// <summary>Relative to the origin of the point's own screen, so distances on one screen scale and nothing jumps.</summary>
    internal static Point LogicalPoint(Point p)
    {
        uint dpi = GetDpiForMonitor(MonitorFromPoint(p, 2), 0, out var x, out _) == 0 && x > 0 ? x : 96;
        return LogicalPoint(p, Screen.FromPoint(p).Bounds.Location, dpi);
    }

    /// <summary>A physical point, given the screen origin and the DPI, in logical pixels.</summary>
    internal static Point LogicalPoint(Point p, Point origin, uint dpi)
    {
        double scale = dpi / 96.0;
        return new Point(origin.X + (int)Math.Round((p.X - origin.X) / scale), origin.Y + (int)Math.Round((p.Y - origin.Y) / scale));
    }
}
