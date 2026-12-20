using System.Runtime.InteropServices;
using Piloto.Actions;
using static Piloto.Desktop.Win32;

namespace Piloto.Desktop;

internal sealed partial class DesktopDriver
{
    [StructLayout(LayoutKind.Sequential)]
    struct ThreadInfo
    {
        internal uint Size, Flags;
        internal nint Active, Focus, Capture, Menu, Move, Caret;
        internal int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    static extern bool GetGUIThreadInfo(uint thread, ref ThreadInfo info);

    // A top-level HWND alone cannot distinguish two inputs in the same window.
    internal sealed record Recipient(nint Window, nint Control, uint Thread, uint Process)
    {
        internal static Recipient? Current()
        {
            nint window = GetForegroundWindow();
            uint thread = GetWindowThreadProcessId(window, out uint process);
            ThreadInfo info = new() { Size = (uint)Marshal.SizeOf<ThreadInfo>() };
            if (thread == 0 || process == Environment.ProcessId || !GetGUIThreadInfo(thread, ref info) ||
                info.Active != window || info.Focus == 0 || GetAncestor(info.Focus, 2) != window ||
                GetWindowThreadProcessId(info.Focus, out uint owner) != thread || owner != process ||
                window != GetForegroundWindow()) return null;
            return new(window, info.Focus, thread, process);
        }
    }

    Recipient? recipient;
    IDisposable? IDesktop.BeginKeyboard()
    {
        if (!Independent) return null;
        if (recipient != null || Recipient.Current() is not { } current)
            throw new PausedException("Paused · Couldn’t verify the focused field.");
        recipient = current;
        return new KeyboardScope(this);
    }

    sealed class KeyboardScope(DesktopDriver driver) : IDisposable
    {
        public void Dispose() => driver.recipient = null;
    }
}
