// The top-level windows of other apps, by z-order, and how to bring one to the front.
using static Piloto.Desktop.Win32;
namespace Piloto.Desktop;

/// <summary>The windows of other apps that a window command can act on.</summary>
internal static class DesktopWindows
{
    static string ClassOf(nint window) => ClassName(window);

    /// <summary>
    /// Brings a window to the front (a lone Alt tap lets Windows grant the switch). Touches the focus and the keyboard.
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

    /// <summary>A window of this process or of the bar.</summary>
    internal static bool OwnWindow(nint window) => GetWindowThreadProcessId(window, out var pid) == 0 || pid == Environment.ProcessId
        || Destination.IsBar(window);

    // Visible top-level app windows in z-order (topmost first): handle, title and process name (the hosted app for a
    // Store app's frame).
    /// <summary>Visible top-level app windows in z-order (topmost first): handle, title and process name.</summary>
    internal static List<(nint Window, string Title, string App)> TopWindows()
    {
        var found = new List<(nint, string, string)>();
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || OwnWindow(window) || GetWindow(window, 4 /* GW_OWNER */) != 0) return true;
            if ((GetWindowStyle(window, -20) & 0x80 /* WS_EX_TOOLWINDOW */) != 0) return true;
            // A Store app's content window: it leaves its frame while minimized; the frame is the window to command.
            if (ClassOf(window) == "Windows.UI.Core.CoreWindow") return true;
            int length = GetWindowTextLength(window);
            if (length == 0) return true;
            found.Add((window, WindowText(window, length + 1), ProcessName(window)));
            return true;
        }, 0);
        return found;
    }
    /// <summary>The process name of a window (the hosted app, for a Store app's frame); "" when it cannot be read.</summary>
    internal static string ProcessName(nint window)
    {
        var pid = ProcessOf(window);
        string name;
        try { using var process = System.Diagnostics.Process.GetProcessById((int)pid); name = process.ProcessName; }
        catch (Exception) { return ""; }
        if (!name.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase)) return name;
        // A Store app's frame: the app is the child window of another process.
        uint hosted = 0;
        EnumChildWindows(window, (child, _) =>
        {
            if (GetWindowThreadProcessId(child, out var other) != 0 && other != pid) { hosted = other; return false; }
            return true;
        }, 0);
        // Minimized, the content window leaves the frame: it is a top-level CoreWindow with the same title.
        if (hosted == 0)
        {
            var title = WindowText(window);
            var content = title.Length > 0 ? FindWindowEx(0, 0, "Windows.UI.Core.CoreWindow", title) : 0;
            if (content != 0 && GetWindowThreadProcessId(content, out var other) != 0 && other != pid) hosted = other;
        }
        if (hosted == 0) return name;
        try { using var app = System.Diagnostics.Process.GetProcessById((int)hosted); return app.ProcessName; }
        catch (Exception) { return name; }
    }
}
