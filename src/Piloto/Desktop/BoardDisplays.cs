namespace Piloto.Desktop;

/// <summary>Session-only placement preference. Captures and actions always keep desktop coordinates.</summary>
internal sealed class BoardDisplays
{
    internal sealed record Display(string Name, Rectangle Bounds, Rectangle Work, bool Primary);

    internal static Display[] Current() => Screen.AllScreens
        .Select(s => new Display(s.DeviceName, s.Bounds, s.WorkingArea, s.Primary))
        .OrderByDescending(s => s.Primary).ThenBy(s => s.Bounds.Left).ThenBy(s => s.Bounds.Top).ToArray();

    internal string? Preferred { get; private set; }
    internal void Choose(string? name) => Preferred = name;

    internal Display Resolve(Display[] layout, Point pointer)
    {
        if (layout.FirstOrDefault(d => d.Name == Preferred) is { } chosen) return chosen;
        Preferred = null;
        static double Distance(Rectangle bounds, Point p)
        {
            double x = p.X - Math.Clamp(p.X, bounds.Left, bounds.Right - 1);
            double y = p.Y - Math.Clamp(p.Y, bounds.Top, bounds.Bottom - 1);
            return x * x + y * y;
        }
        return layout.MinBy(d => Distance(d.Bounds, pointer))!;
    }

    internal string Hint(Display[] layout, Point pointer)
    {
        var chosen = Resolve(layout, pointer);
        if (layout.Length < 2 && Preferred == null) return "";
        var desktop = layout.Select(d => d.Bounds).Aggregate(Rectangle.Union);
        string Area(Display d, int i)
        {
            var r = d.Work;
            // Round inwards so taskbars and gaps are never recommended as drawing space.
            int left = (int)Math.Ceiling(1000d * (r.Left - desktop.Left) / desktop.Width);
            int top = (int)Math.Ceiling(1000d * (r.Top - desktop.Top) / desktop.Height);
            int right = (int)Math.Floor(1000d * (r.Right - desktop.Left) / desktop.Width);
            int bottom = (int)Math.Floor(1000d * (r.Bottom - desktop.Top) / desktop.Height);
            return $"#{i + 1} [{left},{top},{right},{bottom}]";
        }
        return "Display work areas in global 0-1000 coordinates [left,top,right,bottom]: " +
            string.Join(", ", layout.Select(Area)) + ". Place new drawings, games and controls on display #" +
            (Array.IndexOf(layout, chosen) + 1) + " unless requested otherwise. Keep each scene inside one work area. " +
            "For pointing, mark the actual visible target on any display. Never remap input coordinates." +
            (Preferred == null ? "" : $" Interactive canvas override: for interact: only, the full 0-1000 canvas is the selected {chosen.Work.Width}x{chosen.Work.Height} work area. Use that local space for all interactive marks, buttons and motion. Ordinary drawings and desktop commands stay global.");
    }
}
