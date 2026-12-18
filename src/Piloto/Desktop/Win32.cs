// The Windows functions the bar and its services call, in one place.
using System.Runtime.InteropServices;
namespace Piloto.Desktop;

/// <summary>user32, kernel32, advapi32 and shcore functions (P/Invoke) used by the bar, its actions and its window commands.</summary>
internal static class Win32
{
    /// <summary>The rectangle from GetWindowRect (physical screen px).</summary>
    [StructLayout(LayoutKind.Sequential)] internal struct Box
    {
        /// <summary>Left, top, right and bottom, in physical screen px.</summary>
        public int x, y, right, bottom;
    }

    /// <summary>The EnumWindows / EnumChildWindows callback (returns false to stop the enumeration).</summary>
    internal delegate bool WindowVisitor(nint window, nint data);

    /// <summary>user32 GetForegroundWindow: the foreground window (target of keyboard and clicks, bar check).</summary>
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    /// <summary>user32 GetAsyncKeyState: a key's state right now; tells whether the person is typing (InputGuard.Typing).</summary>
    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
    /// <summary>user32 mouse_event: clicks, wheel and drag wherever the pointer is (drives the real mouse).</summary>
    [DllImport("user32.dll")] internal static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
    /// <summary>user32 SetWindowDisplayAffinity: keeps the bar and the review panel out of screen captures.</summary>
    [DllImport("user32.dll")] internal static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
    /// <summary>user32 WindowFromPoint: the window under a screen point (physical px).</summary>
    [DllImport("user32.dll")] internal static extern IntPtr WindowFromPoint(Point pt);
    /// <summary>user32 GetAncestor: the root window or root owner (to recognize the bar).</summary>
    [DllImport("user32.dll")] internal static extern IntPtr GetAncestor(IntPtr window, uint flag);
    /// <summary>user32 SetForegroundWindow: brings a window to the foreground (window commands, return to the target).</summary>
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(nint hwnd);
    /// <summary>user32 GetWindowThreadProcessId: the process that owns a window (0 when the window is gone).</summary>
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    /// <summary>user32 IsWindowVisible: the window is visible.</summary>
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(nint hwnd);
    /// <summary>user32 IsWindowEnabled: the window accepts input.</summary>
    [DllImport("user32.dll")] internal static extern bool IsWindowEnabled(nint hwnd);
    /// <summary>user32 IsIconic: the window is minimized.</summary>
    [DllImport("user32.dll")] internal static extern bool IsIconic(nint hwnd);
    /// <summary>user32 GetWindowRect: a window's rectangle in physical px (bar bounds).</summary>
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(nint hwnd, out Box rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(nint handle, [Out] char[] title, int capacity);
    /// <summary>user32 GetShellWindow: the desktop window, the fallback focus when there is no valid target.</summary>
    [DllImport("user32.dll")] internal static extern nint GetShellWindow();
    /// <summary>
    /// user32 SetCursorPos: moves the real pointer to a point in physical px (fails with error 5 in front of an elevated window).
    /// </summary>
    [DllImport("user32.dll", SetLastError = true)] internal static extern bool SetCursorPos(int x, int y);
    /// <summary>user32 ShowWindowAsync: changes a window's show state without waiting for it.</summary>
    [DllImport("user32.dll")] internal static extern bool ShowWindowAsync(nint window, int command);
    /// <summary>user32 PostMessage: sends WM_SYSCOMMAND (maximize, minimize, restore, close) to other apps' windows.</summary>
    [DllImport("user32.dll")] internal static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
    /// <summary>user32 IsZoomed: the window is maximized.</summary>
    [DllImport("user32.dll")] internal static extern bool IsZoomed(nint window);
    /// <summary>user32 IsWindow: the handle is still a window.</summary>
    [DllImport("user32.dll")] internal static extern bool IsWindow(nint window);
    /// <summary>user32 BringWindowToTop: raises the window in z-order when bringing it to the front.</summary>
    [DllImport("user32.dll")] internal static extern bool BringWindowToTop(nint window);
    /// <summary>user32 GetWindowTextLength: length of a window's title (0 = no title, skipped).</summary>
    [DllImport("user32.dll")] internal static extern int GetWindowTextLength(nint window);
    /// <summary>user32 EnumWindows: walks the top-level windows in z-order.</summary>
    [DllImport("user32.dll")] internal static extern bool EnumWindows(WindowVisitor visit, nint data);
    /// <summary>user32 EnumChildWindows: walks the child windows (to find the app hosted in a Store frame).</summary>
    [DllImport("user32.dll")] internal static extern bool EnumChildWindows(nint parent, WindowVisitor visit, nint data);
    /// <summary>user32 GetWindowLongW: reads a window style (e.g. GWL_EXSTYLE to skip tool windows).</summary>
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] internal static extern int GetWindowStyle(nint window, int index);
    /// <summary>user32 GetWindow: a related window (GW_OWNER, to skip owned windows).</summary>
    [DllImport("user32.dll")] internal static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(nint window, [Out] char[] name, int capacity);
    /// <summary>user32 FindWindowExW: finds a window by class and title (the CoreWindow of a minimized Store app).</summary>
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowExW")] internal static extern nint FindWindowEx(nint parent,
        nint after, string? className, string? title);
    /// <summary>user32 GetWindowLongW: reads the bar's extended style before making it transparent to hit testing.</summary>
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] internal static extern int GetExStyle(nint window, int index);
    /// <summary>
    /// user32 SetWindowLongW: changes the bar's extended style (layered and click-through during UI Automation queries).
    /// </summary>
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] internal static extern int SetExStyle(nint window, int index, int value);
    /// <summary>user32 SetLayeredWindowAttributes: the bar's opacity when it becomes a layered window.</summary>
    [DllImport("user32.dll")] internal static extern bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);
    /// <summary>user32 RegisterHotKey: a global hotkey (Ctrl+Shift+Enter of the review panel).</summary>
    [DllImport("user32.dll")] internal static extern bool RegisterHotKey(nint handle, int id, uint modifiers, uint vk);
    /// <summary>user32 UnregisterHotKey: releases the registered global hotkey.</summary>
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(nint handle, int id);
    /// <summary>user32 MonitorFromPoint: the monitor that contains a point (to read its DPI).</summary>
    [DllImport("user32.dll")] internal static extern nint MonitorFromPoint(Point point, uint flags);
    /// <summary>shcore GetDpiForMonitor: a monitor's DPI, to convert physical px into logical ones.</summary>
    [DllImport("shcore.dll")] internal static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    /// <summary>kernel32 OpenProcess: opens the foreground window's process for query only (to see whether it is elevated).</summary>
    [DllImport("kernel32.dll")] internal static extern nint OpenProcess(uint access, bool inherit, uint pid);
    /// <summary>advapi32 OpenProcessToken: that process's token (TOKEN_QUERY).</summary>
    [DllImport("advapi32.dll")] internal static extern bool OpenProcessToken(nint process, uint access, out nint token);
    /// <summary>advapi32 GetTokenInformation: reads TokenElevation (does the window run as administrator?).</summary>
    [DllImport("advapi32.dll")] internal static extern bool GetTokenInformation(nint token, int kind, out int value, int length,
        out int returned);
    /// <summary>kernel32 CloseHandle: closes the process and token handles opened above.</summary>
    [DllImport("kernel32.dll")] internal static extern bool CloseHandle(nint handle);

    /// <summary>
    /// A window's title, with at most <paramref name="capacity"/> − 1 characters; "" when it has no title or the call fails
    /// (GetWindowText returns 0).
    /// </summary>
    internal static string WindowText(nint window, int capacity = 256)
    {
        var buffer = new char[capacity];
        int length = GetWindowText(window, buffer, capacity);
        return length > 0 ? new string(buffer, 0, Math.Min(length, capacity - 1)) : "";
    }

    /// <summary>A window's class name (at most 127 characters); "" when the call fails.</summary>
    internal static string ClassName(nint window)
    {
        var buffer = new char[128];
        int length = GetClassName(window, buffer, buffer.Length);
        return length > 0 ? new string(buffer, 0, Math.Min(length, buffer.Length - 1)) : "";
    }

    /// <summary>A window's process, or 0 when GetWindowThreadProcessId fails (the window is gone).</summary>
    internal static uint ProcessOf(nint window) => GetWindowThreadProcessId(window, out var pid) != 0 ? pid : 0;
}
