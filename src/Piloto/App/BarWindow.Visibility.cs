// The bar window as the visibility controller (Bar/Visibility.cs) sees it: the controller, the window adapter read
// from the watcher thread, and the hit-test pass-through during UI Automation queries.
using Piloto.Bar;
using static Piloto.Desktop.Win32;
namespace Piloto.App;

internal partial class BarWindow
{
    Visibility? barVisibility;
    /// <summary>
    /// The bar's visibility during actions, created on first read. The bar is excluded from screen
    /// capture (WDA_EXCLUDEFROMCAPTURE, turned on in Shown): captures ignore it, so it never needs to hide for one.
    /// </summary>
    internal Visibility BarVisibility => barVisibility ??= new Visibility(new WindowAdapter(this), () => excluded);
    // Hit-test pass-through for the bar during UI Automation queries: layered + transparent, alpha 255, so nothing
    // changes on screen. Nested queries share one shield.
    int shields;
    int savedExStyle;
    Unshield? BarPassThrough()
    {
        if (IsDisposed || !IsHandleCreated) return null;
        void Apply(bool on)
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (on)
            {
                if (shields++ > 0) return;
                savedExStyle = GetExStyle(Handle, -20);
                // SetWindowLong returns the previous style (0 on failure). A failure only leaves the bar hit-testable
                // during this query, and the release below writes the saved style either way: nothing to undo.
                _ = SetExStyle(Handle, -20, savedExStyle | 0x80000 | 0x20);
                if ((savedExStyle & 0x80000) == 0) SetLayeredWindowAttributes(Handle, 0, 255, 2);
            }
            else if (--shields == 0) _ = SetExStyle(Handle, -20, savedExStyle);
        }
        if (InvokeRequired) Invoke(() => Apply(true)); else Apply(true);
        return new Unshield(() =>
        {
            try { if (InvokeRequired) BeginInvoke(() => Apply(false)); else Apply(false); } catch (InvalidOperationException) { }
        });
    }
    sealed class Unshield(Action release) : IDisposable
    {
        int done;
        public void Dispose() { if (Interlocked.Exchange(ref done, 1) == 0) release(); }
    }
    // The bar as the visibility controller sees it. Safe to query from the watcher thread.
    sealed class WindowAdapter(BarWindow pilot) : IBarWindow
    {
        readonly nint handle = pilot.Handle;
        public bool IsDestroyed => pilot.IsDisposed;
        public bool IsVisible => IsWindowVisible(handle);
        public bool IsFocused => GetForegroundWindow() == handle;
        public Rectangle Bounds => GetWindowRect(handle, out var r) ? Rectangle.FromLTRB(r.x, r.y, r.right, r.bottom) : Rectangle.Empty;
        public void Hide() => pilot.Invoke(pilot.Hide);
        public void ShowInactive() => pilot.Invoke(pilot.Show);
    }
}
