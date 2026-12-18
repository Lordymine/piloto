// The app a request acts on, and the bar's own windows.
using System.Diagnostics;
using static Piloto.Desktop.Win32;
namespace Piloto.Desktop;

/// <summary>A window of another app that the bar remembers as the target of a request.</summary>
internal record struct Destination(nint Window, uint ProcessId)
{
    /// <summary>Still the same visible, enabled, non-minimized window of the same process, and never the bar.</summary>
    public bool Valid => Window != 0 && GetWindowThreadProcessId(Window, out var pid) != 0 && pid == ProcessId
        && pid != Environment.ProcessId && IsWindowVisible(Window) && IsWindowEnabled(Window) && !IsIconic(Window) && !IsBar(Window);

    /// <summary>The target's process name ("No target" when it is gone; "Unavailable" when it cannot be read), in the UI language.</summary>
    public string Name
    {
        get
        {
            try
            {
                if(!Valid)return Piloto.Infrastructure.I18n.Tr("No target");
                using var proc=Process.GetProcessById((int)ProcessId);
                return proc.ProcessName;
            }
            catch { return Piloto.Infrastructure.I18n.Tr("Unavailable"); }
        }
    }

    /// <summary>The title of the bar window.</summary>
    internal const string BarTitle = "Piloto";

    /// <summary>
    /// The window (or its root owner) is the Piloto bar, from this or another instance: the title is <see cref="BarTitle"/> and the
    /// process is a Piloto executable.
    /// </summary>
    internal static bool IsBar(nint handle)
    {
        var owner = GetAncestor(handle, 3);
        var root = owner != 0 ? owner : handle;
        if (WindowText(root, 96) != BarTitle || GetWindowThreadProcessId(root, out var pid) == 0) return false;
        if (pid == Environment.ProcessId) return true;
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            return proc.ProcessName.StartsWith("Piloto", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
    }
}
