// The Windows driver (IDesktop) the executor and the guard act through, with the drag stroke and the window commands.
using Piloto.Actions;
using Piloto.App;
using Piloto.Compat;
using static Piloto.Desktop.Win32;
namespace Piloto.Desktop;

/// <summary>
/// The executor's Windows driver (IDesktop): pointer, keyboard, marks, screen crops and recordings, app launching and window commands.
/// Acts through the <see cref="ActionService"/> that owns it and never decides anything on its own.
/// </summary>
/// <remarks>
/// Really drives the mouse (SetCursorPos, mouse_event), the keyboard (SendInput) and other apps' windows (WM_SYSCOMMAND).
/// </remarks>
internal sealed class DesktopDriver(ActionService actions) : IDesktop, IDisposable
{
    static string Tr(string key) => PilotContext.Tr(key);
    // No input goes to the lock screen or to a UAC prompt.
    static void Gate()
    {
        if (SecureDesktop.Active())
            throw new PausedException("Paused · The secure desktop is open (lock screen or UAC).");
    }

    /// <summary>Removes the marks and their timer (the window closes).</summary>
    public void Dispose() { ClearMarks(); clearMarks.Dispose(); }

    // IDesktop: the Windows driver.
    Rectangle IDesktop.Bounds => Monitors.All;
    string IDesktop.PointerMode => actions.PointerMode;
    bool IDesktop.Slow => PilotContext.True(actions.Context.Config["slow"]);
    Point IDesktop.Cursor() => Cursor.Position;
    // Windows refuses pointer and keyboard input from a normal app into a window that runs as administrator (UIPI), for
    // example Task Manager: the message says so instead of a generic error.
    void IDesktop.Move(Point physical)
    {
        if (SetCursorPos(physical.X, physical.Y)) { CursorOverlay.Shared.Follow(physical); return; }
        int error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
        throw new InvalidOperationException(error == 5 || ForegroundElevated()
            ? Tr(
                "This window runs as administrator (Task Manager, for example), and Windows does not let Piloto control it. To control " +
                "windows like this, open Piloto as administrator.")
            : "Windows could not move the pointer.");
    }
    // The foreground window's process is elevated, or its token cannot even be read from here (which means it is).
    static bool ForegroundElevated()
    {
        var pid = ProcessOf(GetForegroundWindow());
        if (pid == 0) return false;
        nint process = OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, pid);
        if (process == 0) return true;
        try
        {
            if (!OpenProcessToken(process, 0x0008 /* TOKEN_QUERY */, out var token)) return true;
            try { return GetTokenInformation(token, 20 /* TokenElevation */, out int elevated, 4, out _) && elevated != 0; }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }
    // Click: Windows clicks wherever the cursor is (alignment already checked it); down, then up.
    void IDesktop.Click(Point physical, string button, int count)
    {
        Gate();
        CursorOverlay.Shared.Follow(physical);
        uint down = button == "right" ? 0x08u : 0x02u;
        for (int i = 0; i < count; i++) { mouse_event(down, 0, 0, 0, 0); mouse_event(down * 2, 0, 0, 0, 0); }
    }
    // Positive dy scrolls down. The Windows wheel is positive up.
    void IDesktop.Scroll(int dy) { Gate(); mouse_event(0x800, 0, 0, unchecked((uint)-dy), 0); }
    void IDesktop.Press(string chord)
    {
        Gate();
        // Otherwise our global stop shortcut intercepts Escape before it reaches the active app.
        bool sendEscape = Js.Trim(chord).Equals("escape", StringComparison.OrdinalIgnoreCase) && actions.EscapeRegistered;
        int token = actions.Epoch;
        if (sendEscape) actions.ReleaseEscape();
        try { Native.Press(chord); }
        finally { if (sendEscape && token == actions.Epoch) actions.WatchEscape(); }
    }
    void IDesktop.Type(string text) { Gate(); Native.Type(text); }
    bool IDesktop.Typing() => InputGuard.Typing(GetAsyncKeyState);
    bool IDesktop.BarFocused() => GetForegroundWindow() == actions.Context.Window.Handle;
    bool IDesktop.Selecting => actions.Launcher.Selecting;
    int IDesktop.Picks => actions.Launcher.Picks;
    bool IDesktop.Park(Point physical) => actions.BarVisibility.Park(physical);
    Point IDesktop.Logical(Point physical) => PointerPosition.LogicalPoint(physical);
    void IDesktop.Align(Point target, Point observed) =>
        InputGuard.Align(target, observed, p => p, () => Cursor.Position, p => ((IDesktop)this).Move(p), actions.PointerMode,
            PointerPosition.LogicalPoint);
    Annotation? marks;
    readonly System.Windows.Forms.Timer clearMarks = new() { Interval = 7000 };
    // Marks accumulate and disappear 7 s after the last one.
    void IDesktop.Mark(Step step)
    {
        if (clearMarks.Tag == null)
        {
            clearMarks.Tag = true;
            clearMarks.Tick += (_, _) => { clearMarks.Stop(); var old = marks; marks = null; old?.Dispose(); };
        }
        marks ??= new Annotation(Monitors.All);
        marks.Add(step);
        clearMarks.Stop(); clearMarks.Start();
    }
    void IDesktop.Status(string text)
    {
        actions.Context.Status = text;
        // The agent's own cursor shows the action while a batch runs.
        CursorOverlay.Shared.SetStatus(text);
    }
    // Cancelling clears the overlay immediately.
    /// <summary>Removes the marks at once.</summary>
    internal void ClearMarks() { clearMarks.Stop(); var old = marks; marks = null; old?.Dispose(); }
    Task<byte[]> IDesktop.CropPng(Step step, CancellationToken ct) => RecordingService.CropPng(step);
    void IDesktop.CopyPng(byte[] png) => RecordingService.CopyPng(png);
    Task<string> IDesktop.Record(int seconds, CancellationToken ct) => actions.Recorder.Record(seconds, ct);
    async Task IDesktop.OpenProgram(string name, OpenContext? open, int index, CancellationToken ct)
    {
        // The app the bar request picked arrives as an argument of its own execution; model steps never carry one.
        if (open?.Picked is { } picked) { ct.ThrowIfCancellationRequested(); WindowsApps.Start(picked); return; }
        // The canonical chrome step of the desktop tool starts chrome.exe, never a catalog entry titled "Chrome".
        if (name == "chrome")
        {
            ct.ThrowIfCancellationRequested();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("chrome.exe") { UseShellExecute = true });
            return;
        }
        // Fixed destinations only for the canonical names of the desktop tool (an installed "paint" or "calculadora" stays itself).
        if (StepRules.AppNames.Contains(name) && Piloto.Local.LocalLaunches.Launches.TryGetValue(name, out var destination)
            && destination.Length > 0) { Piloto.Local.LocalLaunches.OpenAllowed(destination); return; }
        await actions.Launcher.OpenByName(name, open, ct, index);
    }

    // The left button, down or up, wherever the pointer is (the executor aligned it first).
    void IDesktop.Button(bool down) => mouse_event(down ? 0x02u : 0x04u, 0, 0, 0, 0);
    // An absolute move over the whole desktop (MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK): apps
    // that read pointer input (the Paint canvas) receive the stroke, which SetCursorPos alone does not guarantee.
    void IDesktop.Drag(Point physical)
    {
        CursorOverlay.Shared.Follow(physical);
        var screen = Monitors.All;
        uint nx = (uint)Math.Clamp((int)Math.Round((physical.X - screen.X) * 65535d / Math.Max(1, screen.Width - 1)), 0, 65535);
        uint ny = (uint)Math.Clamp((int)Math.Round((physical.Y - screen.Y) * 65535d / Math.Max(1, screen.Height - 1)), 0, 65535);
        mouse_event(0xC001, nx, ny, 0, 0);
        // The absolute scale can land one pixel off: the cursor ends exactly on the point, so the takeover check holds.
        if (Cursor.Position != physical) SetCursorPos(physical.X, physical.Y);
    }

    // One window command. Without a target, the active window (or, when the bar is active, the app it was
    // frozen on); with a target, the topmost window whose title or app matches it. Never a window of the bar itself.
    async Task IDesktop.Window(string command, string? target, CancellationToken ct)
    {
        var window = TargetWindow(target);
        if (window == 0) throw new InvalidOperationException(target == null ? "No active window to " + command + "."
            : "No open window matches \"" + target + "\".");
        ct.ThrowIfCancellationRequested();
        // WM_SYSCOMMAND, as the title bar buttons send it: Store apps (their frame host) honour it, also when minimized.
        void System(int code) => PostMessage(window, 0x0112 /* WM_SYSCOMMAND */, code, 0);
        switch (command)
        {
            case "maximize": System(0xF030 /* SC_MAXIMIZE */); break;
            case "minimize": System(0xF020 /* SC_MINIMIZE */); break;
            case "restore": System(0xF120 /* SC_RESTORE */); break;
            case "close": System(0xF060 /* SC_CLOSE */); break;
            case "focus":
                if (IsIconic(window))
                {
                    System(0xF120);
                    for (int i = 0; i < 20 && IsIconic(window); i++) await Task.Delay(50, ct);
                }
                DesktopWindows.FocusWindow(window);
                break;
            default: throw new InvalidDataException("Invalid window command");
        }
        // Wait briefly for the state the command asked for.
        for (int i = 0; i < 20; i++)
        {
            bool done = command switch
            {
                "maximize" => IsZoomed(window),
                "minimize" => IsIconic(window),
                "restore" => !IsZoomed(window) && !IsIconic(window),
                "close" => !IsWindow(window) || !IsWindowVisible(window),
                _ => GetForegroundWindow() == window,
            };
            if (done) return;
            await Task.Delay(50, ct);
        }
        if (command == "focus" && GetForegroundWindow() != window) throw new InvalidOperationException(
            "Windows did not bring that window to the front.");
    }
    /// <summary>
    /// Brings a window to the front; if Windows refuses, a lone Alt tap unlocks the switch (touches the focus and the keyboard).
    /// </summary>
    internal static void FocusWindow(nint window)
    {
        if (SetForegroundWindow(window) && GetForegroundWindow() == window) return;
        // Windows grants a foreground change after a keyboard event of this process: a lone Alt tap (no menu opens
        // because the window changes at once).
        Native.Send([new(18, 0, 0), new(18, 0, 2)]);
        BringWindowToTop(window);
        SetForegroundWindow(window);
    }

    // The window a command acts on, or 0.
    /// <summary>The window a command acts on, or 0.</summary>
    internal nint TargetWindow(string? target)
    {
        if (target == null)
        {
            var active = GetForegroundWindow();
            if (active != 0 && !DesktopWindows.OwnWindow(active)) return active;
            return actions.Frozen.Valid ? actions.Frozen.Window : 0;
        }
        var wanted = Js.Trim(target);
        nint exact = 0, partial = 0;
        foreach (var (window, title, app) in DesktopWindows.TopWindows())
        {
            bool same = title.Equals(wanted, StringComparison.OrdinalIgnoreCase) || app.Equals(wanted, StringComparison.OrdinalIgnoreCase);
            if (same) { exact = window; break; }
            if (partial == 0 && (title.Contains(wanted, StringComparison.OrdinalIgnoreCase)
                || app.Contains(wanted, StringComparison.OrdinalIgnoreCase)
                || wanted.Length >= 4 && app.Length >= 4 && wanted.Contains(app, StringComparison.OrdinalIgnoreCase))) partial = window;
        }
        return exact != 0 ? exact : partial;
    }
}
