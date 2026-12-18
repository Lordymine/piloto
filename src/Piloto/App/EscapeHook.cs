// Escape as a global shortcut: while registered (RegisterHotKey), Escape alone goes only to Piloto; the executor unregisters it around a pressed "escape" so the key reaches the active app.
using System.Runtime.InteropServices;
namespace Piloto.App;

/// <summary>
/// Esc as a global key: while registered, Esc alone goes only to Piloto and
/// calls the given action. Created and controlled by ActionService, which unregisters it around an executor "escape".
/// </summary>
internal sealed class EscapeHook : NativeWindow, IDisposable
{
    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint window, int id);
    const int Id = 0x1B1B, HotKey = 0x0312;
    readonly Action pressed;
    bool registered;
    /// <summary>Creates the hidden window that receives the key; pressed runs on the UI thread on every Esc (repeats included).</summary>
    internal EscapeHook(Action pressed) { this.pressed = pressed; CreateHandle(new CreateParams()); }
    /// <summary>True while Esc is registered as a global key.</summary>
    internal bool Registered => registered;
    /// <summary>
    /// Registers Esc as a global key. Another app may own Esc: then the bar's own Esc still works. Registers
    /// without MOD_NOREPEAT: holding Esc repeats, and a repeat within 1 s closes.
    /// </summary>
    internal void Register() { if (!registered) registered = RegisterHotKey(Handle, Id, 0, 0x1B); }
    /// <summary>Releases Esc to the active app (no effect if it was not registered).</summary>
    internal void Unregister() { if (registered) { UnregisterHotKey(Handle, Id); registered = false; } }
    /// <summary>Receives WM_HOTKEY for the registered Esc and calls the action; everything else gets the default handling.</summary>
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == HotKey && (int)m.WParam == Id) { pressed(); return; }
        base.WndProc(ref m);
    }
    /// <summary>Unregisters Esc and destroys the hidden window.</summary>
    public void Dispose() { Unregister(); DestroyHandle(); }
}
