// Window lifecycle and the visibility case of onboarding, with a fake bar.
namespace Piloto.Tests;
/// <summary>Window lifecycle and the visibility case of onboarding, with a fake bar.</summary>
internal static partial class Scenarios
{
    sealed class FakeBar(Rectangle bounds) : IBarWindow
    {
        bool destroyed, visible = true;
        internal bool Focused;
        internal int Restored;
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1513",
            Justification = "The double mimics the error of a destroyed window: the \"Object has been destroyed\" message is the expected " +
            "one; ThrowIf would change the text.")]
        void Alive() { if (destroyed) throw new ObjectDisposedException("Object has been destroyed"); }
        public bool IsDestroyed => destroyed;
        public bool IsVisible { get { Alive(); return visible; } }
        public bool IsFocused { get { Alive(); return Focused; } }
        public Rectangle Bounds { get { Alive(); return bounds; } }
        public void Hide() { Alive(); visible = false; }
        public void ShowInactive() { Alive(); visible = true; Restored++; }
        internal void Destroy() => destroyed = true;
        internal void SetVisible(bool value) => visible = value;
    }

    static void ParkDestroyed()
    {
        var win = new FakeBar(new(0, 0, 480, 94));
        var visibility = new Visibility(win);
        Check(visibility.Park(), "park live window");
        visibility.Restore();
        win.Destroy();
        Check(!visibility.Park(), "destroyed window is not parked");
        try { visibility.Restore(); Check(true, "restore does not throw"); } catch (Exception) { Check(false, "restore threw"); }
    }

    static async Task WatchPolls()
    {
        var win = new FakeBar(new(0, 0, 480, 94));
        int reads = 0;
        var stop = Visibility.WatchActiveWindow(win, () => Interlocked.Increment(ref reads), 10);
        await Task.Delay(35);
        Check(Volatile.Read(ref reads) >= 1, "polls while unfocused");
        win.Focused = true;
        int whileFocused = Volatile.Read(ref reads);
        await Task.Delay(30);
        Check(Volatile.Read(ref reads) == whileFocused, "no polling while focused");
        win.Focused = false;
        win.Destroy();
        await Task.Delay(30);
        Check(Volatile.Read(ref reads) == whileFocused, "stops on destroy");
        stop();
    }

    static async Task WatchCleanup()
    {
        var win = new FakeBar(new(0, 0, 480, 94));
        int reads = 0;
        var stop = Visibility.WatchActiveWindow(win, () => Interlocked.Increment(ref reads), 10);
        stop();
        await Task.Delay(30);
        Check(Volatile.Read(ref reads) == 0, "cleanup stops immediately");
    }

    static void CoveredTarget()
    {
        var bar = new FakeBar(new(10, 10, 100, 40));
        var v = new Visibility(bar);
        Check(!v.Park(new Point(110, 10)), "outside the bar");
        Check(v.Park(new Point(10, 10)) && !bar.IsVisible, "covered target parks");
        Check(!v.Park(), "parks once");
        v.Restore(); v.Restore();
        Check(bar.Restored == 1, "restores once without focus");
        bar.SetVisible(false);
        v.Park(); v.Restore();
        Check(!bar.IsVisible, "user hide wins");
    }
}
