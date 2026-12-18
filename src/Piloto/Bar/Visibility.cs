// The bar's visibility during actions: only restore a window we parked ourselves. User-initiated hides take priority.
namespace Piloto.Bar;

/// <summary>The bar window as the visibility controller sees it (implemented by BarWindow's adapter; safe from another thread).</summary>
internal interface IBarWindow
{
    /// <summary>The window was destroyed.</summary>
    bool IsDestroyed { get; }
    /// <summary>The window is visible.</summary>
    bool IsVisible { get; }
    /// <summary>The window is the foreground window.</summary>
    bool IsFocused { get; }
    /// <summary>The window's bounds in screen pixels (empty if they cannot be read).</summary>
    Rectangle Bounds { get; }
    /// <summary>Hides the window.</summary>
    void Hide();
    /// <summary>Shows the window without activating it.</summary>
    void ShowInactive();
}

/// <summary>
/// The bar's visibility during actions: it only restores a window it parked itself, and
/// a hide by the user takes priority. captureSafe says that the bar is excluded from screen capture (so it does not hide
/// for captures).
/// </summary>
internal sealed class Visibility(IBarWindow win, Func<bool>? captureSafe = null)
{
    /// <summary>True while the bar is hidden by Park (and not by the user).</summary>
    internal bool Parked;
    /// <summary>
    /// Parks (hides) the bar for an action: without point, for a capture; with point, only if the click lands on it. On Windows,
    /// a bar excluded from capture never hides for a capture. Returns true if it hid.
    /// </summary>
    internal bool Park(Point? point = null)
    {
        // On Windows, a bar excluded from screen capture never hides for a screenshot (no flicker while a
        // model looks); it still steps aside when a click lands under it (point given).
        if (point == null && captureSafe?.Invoke() == true) return false;
        if (win.IsDestroyed || !win.IsVisible || win.IsFocused) return false;
        if (point is Point p)
        {
            var b = win.Bounds;
            if (p.X < b.X || p.Y < b.Y || p.X >= b.X + b.Width || p.Y >= b.Y + b.Height) return false;
        }
        Parked = true;
        win.Hide();
        return true;
    }
    /// <summary>Shows again, without activating, a bar that Park hid (nothing if it was not parked).</summary>
    internal void Restore()
    {
        if (!Parked) return;
        Parked = false;
        if (!win.IsDestroyed && !win.IsVisible) win.ShowInactive();
    }

    /// <summary>
    /// watchActiveWindow(): calls onActive every intervalMs while the bar does not have focus (timer thread, not the
    /// UI thread); stops when it is destroyed. Returns the action that stops watching.
    /// </summary>
    internal static Action WatchActiveWindow(IBarWindow win, Action onActive, int intervalMs = 200)
    {
        System.Threading.Timer? timer = null;
        int stopped = 0;
        timer = new System.Threading.Timer(_ =>
        {
            if (Volatile.Read(ref stopped) != 0) return;
            if (win.IsDestroyed) { Interlocked.Exchange(ref stopped, 1); timer?.Dispose(); return; }
            if (!win.IsFocused) onActive();
        }, null, intervalMs, intervalMs);
        return () => { Interlocked.Exchange(ref stopped, 1); timer.Dispose(); };
    }
}
