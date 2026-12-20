using System.Runtime.InteropServices;
using Piloto.Actions;
using static Piloto.Desktop.Win32;

namespace Piloto.Desktop;

/// <summary>Private client-area pointer. Never fall back to global mouse input when a window rejects messages.</summary>
internal sealed class WindowPointer
{
    Point? position;
    internal Point Position { get => position ??= Cursor.Position; set => position = value; }
    Hit? stroke;
    nint lastClient;
    Destination? clicked;
    internal sealed record Caret(nint Handle, Point Point, int Offset, int Length, int? Anchor = null, int? Column = null)
    {
        internal int Start => Math.Min(Offset, Anchor ?? Offset);
        internal int End => Math.Max(Offset, Anchor ?? Offset);
        internal bool Selected => Start < End;
        internal bool Rich { get; init; }
        // Local to the input path. Never put a document revision into model feedback.
        internal string? Revision { get; set; }
        internal bool Multiline => (Rich || NativeEdit(Handle)) && (GetWindowStyle(Handle, -16) & 4) != 0;
        internal bool All => Selected && Start == 0 && End == Length;
        internal Caret Move(string value, string key)
        {
            if (value.Length != Length || Start < 0 || End > Length) throw Unavailable();
            var breaks = System.Globalization.StringInfo.ParseCombiningCharacters(value);
            int i = Offset == Length ? breaks.Length : Array.BinarySearch(breaks, Offset);
            if (i < 0 || Anchor is int a && a != Length && Array.BinarySearch(breaks, a) < 0) throw Unavailable();
            bool extend = key.StartsWith("shift+", StringComparison.Ordinal) || key is "backspace" or "delete";
            if (Selected && key is "backspace" or "delete") return this;
            // Logical lines, indexed by grapheme so CRLF and joined emoji stay intact.
            int? column = null;
            int Line(string direction)
            {
                bool Newline(int index) => value[breaks[index]] is '\r' or '\n';
                int first = i, last = i;
                while (first > 0 && !Newline(first - 1)) first--;
                while (last < breaks.Length && !Newline(last)) last++;
                if (direction is "up" or "down")
                {
                    int desired = Column ?? i - first;
                    column = desired;
                    if (direction == "up")
                    {
                        if (first == 0) return 0;
                        last = first = first - 1;
                        while (first > 0 && !Newline(first - 1)) first--;
                    }
                    else
                    {
                        if (last == breaks.Length) return Length;
                        first = last = last + 1;
                        while (last < breaks.Length && !Newline(last)) last++;
                    }
                    first += Math.Clamp(desired, 0, last - first);
                }
                int destination = direction == "end" ? last : first;
                return destination == breaks.Length ? Length : breaks[destination];
            }
            int next = key switch
            {
                "left" when Selected => Start,
                "right" when Selected => End,
                "home" or "end" or "up" or "down" => Line(key),
                "shift+home" or "shift+end" or "shift+up" or "shift+down" => Line(key[6..]),
                "left" or "shift+left" or "backspace" => i > 0 ? breaks[i - 1] : 0,
                "right" or "shift+right" or "delete" => i + 1 < breaks.Length ? breaks[i + 1] : Length,
                _ => throw Unavailable()
            };
            return this with { Offset = next, Column = column, Anchor = extend && next != (Anchor ?? Offset) ? Anchor ?? Offset : null };
        }
    }
    internal Caret? Edit { get; private set; }
    // A focused Edit is still the destination if the user switches controls
    // between model calls. Keep selection offsets, never the field text.
    (nint Handle, Point Point)? focusedEdit;
    Caret? savedSelection;
    internal void ResetKeyboardTarget()
    {
        clicked = null;
        Edit = null;
        focusedEdit = null;
        savedSelection = null;
    }

    Caret? Selection()
    {
        if (focusedEdit is not { } field || clicked is not { Valid: true } root) return null;
        var edit = field.Handle;
        if (WindowFromPoint(field.Point) != edit || GetAncestor(edit, 2) != root.Window ||
            !NativeEdit(edit) || !IsWindowEnabled(edit) || (GetWindowStyle(edit, -16) & 0x820) != 0 ||
            Query(edit, 0xE, 0, 0, 0x22, 200, out var length) == 0 || length < 0 || length > 65534 ||
            Query(edit, 0xB0, 0, 0, 0x22, 200, out var selection) == 0) return null;
        int first = (int)selection & 65535, last = (int)((uint)selection >> 16);
        return last < first || last > length ? null :
            new Caret(edit, field.Point, last, (int)length, first == last ? null : first);
    }

    internal void RememberSelection()
    {
        if (focusedEdit is not { } field || Edit != null) return;
        savedSelection = DesktopDriver.Recipient.Current()?.Control == field.Handle ? Selection() : null;
    }

    internal Caret? ResolveEdit()
    {
        if (Edit is { Length: < 0 }) throw Unavailable();
        if (Edit != null || focusedEdit is not { } field) return Edit;
        if (DesktopDriver.Recipient.Current()?.Control == field.Handle) return null;
        if (savedSelection == null || Selection() != savedSelection) throw Unavailable();
        UpdateCaret(savedSelection);
        return Edit;
    }
    internal void UpdateCaret(Caret caret)
    {
        if (clicked is not { Valid: true } root || GetAncestor(caret.Handle, 2) != root.Window ||
            WindowFromPoint(caret.Point) != caret.Handle || !PrivateField(root.Window, caret.Handle)) throw Unavailable();
        Edit = caret;
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    static extern nint Query(nint window, uint message, nint param, nint data, uint flags, uint timeout, out nint result);

    internal static bool NativeEdit(nint window)
    {
        string name = ClassName(window);
        return name.Equals("Edit", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("WindowsForms10.EDIT.", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool RichEdit(nint window)
    {
        string name = ClassName(window);
        return name.Equals("RICHEDIT50W", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("WindowsForms10.RICHEDIT50W.", StringComparison.OrdinalIgnoreCase);
    }

    // A different native text box can keep the user's input even in the same foreground window.
    internal static bool PrivateField(nint root, nint edit)
    {
        if (root == 0 || edit == 0 || GetAncestor(edit, 2) != root) return false;
        if (root != GetForegroundWindow()) return true;
        return DesktopDriver.Recipient.Current() is { } user && user.Window == root &&
            user.Control != edit && (NativeEdit(user.Control) || RichEdit(user.Control)) && (GetWindowStyle(user.Control, -16) & 0x20) == 0;
    }

    void PlaceCaret(nint window, Point point, nint at)
    {
        // RichEdit uses a pointer parameter for EM_CHARFROMPOS. Resolve the point through
        // TextPattern in the isolated UIA worker before any editing becomes possible.
        if (RichEdit(window))
        {
            UpdateCaret(new Caret(window, point, -1, -1) { Rich = true });
            return;
        }
        if ((GetWindowStyle(window, -16) & 0x820) != 0 || !IsWindowEnabled(window) ||
            Query(window, 0xE, 0, 0, 0x22, 200, out var length) == 0 || length < 0 || length > 65534 ||
            Query(window, 0xD7, 0, at, 0x22, 200, out var character) == 0 || character == -1) throw Unavailable();
        UpdateCaret(new Caret(window, point, Math.Min((int)length, (int)character & 65535), (int)length));
    }
    internal bool KeyboardAligned => clicked is not Destination last ||
        last.Valid && last.Window == GetForegroundWindow() &&
        (focusedEdit is not { } original || DesktopDriver.Recipient.Current()?.Control == original.Handle);

    internal void RememberTarget(nint window)
    {
        var root = GetAncestor(window, 2);
        ResetKeyboardTarget();
        clicked = new Destination(root, ProcessOf(root));
    }

    [DllImport("user32.dll")] static extern bool ScreenToClient(nint window, ref Point point);
    [DllImport("user32.dll")] static extern bool GetClientRect(nint window, out Rectangle bounds);

    static PausedException Unavailable() => new("Paused · Independent pointer unavailable for this window.");
    // Bind the actual child window, root and client coordinates. A different app can
    // cover the point during the glide, even when the physical mouse never moves.
    sealed record Hit(nint Window, uint Process, nint Root, nint Client, bool PrivateEdit);
    Hit? pinned;

    sealed class Binding(WindowPointer owner, Hit expected) : IDisposable
    {
        public void Dispose()
        {
            if (ReferenceEquals(owner.pinned, expected)) owner.pinned = null;
        }
    }

    internal IDisposable Pin(Point point)
    {
        if (pinned != null) throw Unavailable();
        pinned = Resolve(point);
        return new Binding(this, pinned);
    }

    Hit Resolve(Point point)
    {
        var hit = At(point) ?? throw Unavailable();
        if (pinned != null && pinned != hit) throw Unavailable();
        return hit;
    }

    static Hit? At(Point point)
    {
        var window = WindowFromPoint(point);
        if (window == 0 || DesktopWindows.OwnWindow(window) || !GetClientRect(window, out var bounds)
            || !ScreenToClient(window, ref point) || !bounds.Contains(point)) return null;
        var root = GetAncestor(window, 2);
        var pid = ProcessOf(window);
        if (pid == 0 || root == 0 || !IsWindowEnabled(window) || !IsWindowEnabled(root)) return null;
        // Changing focus during the glide must not turn a private click into global typing.
        return new Hit(window, pid, root, Pack(point), (NativeEdit(window) || RichEdit(window)) && PrivateField(root, window));
    }

    static bool SameWindow(Hit hit) => ProcessOf(hit.Window) == hit.Process && GetAncestor(hit.Window, 2) == hit.Root;

    internal static nint Pack(Point p)
    {
        if (p.X is < short.MinValue or > short.MaxValue || p.Y is < short.MinValue or > short.MaxValue) throw Unavailable();
        return (p.Y << 16) | (ushort)p.X;
    }

    static nint Client(nint window, Point point) => ScreenToClient(window, ref point) ? Pack(point) : throw Unavailable();

    static void Send(nint window, uint message, nint buttons, nint coordinates)
    {
        if (!PostMessage(window, message, buttons, coordinates)) throw Unavailable();
    }

    internal void Hover()
    {
        // Moving the visual pointer still works over title bars and non-client areas.
        if (At(Position) is { } hit) Send(hit.Window, 0x200, 0, hit.Client);
    }

    internal void Click(Point point, bool right, int count)
    {
        Position = point;
        var hit = Resolve(point);
        var window = hit.Window;
        RememberTarget(window);
        var at = hit.Client;
        if (!right && count == 1 && hit.PrivateEdit)
        {
            PlaceCaret(window, point, at);
            return;
        }
        if (!right && count == 1 && (NativeEdit(window) || RichEdit(window))) focusedEdit = (window, point);
        Send(window, 0x200, 0, at);
        for (int i = 0; i < count; i++)
        {
            Send(window, right ? 0x204u : i == 0 ? 0x201u : 0x203u, right ? 2 : 1, at);
            Send(window, right ? 0x205u : 0x202u, 0, at);
        }
    }

    internal void Scroll(int dy) => Send(Resolve(Position).Window, 0x20A, -dy << 16, Pack(Position));

    internal void Button(bool down)
    {
        if (down)
        {
            var hit = Resolve(Position);
            var window = hit.Window;
            RememberTarget(window);
            lastClient = hit.Client;
            Send(window, 0x201, 1, lastClient);
            stroke = hit;
        }
        else if (stroke is { } held)
        {
            stroke = null;
            if (SameWindow(held)) Send(held.Window, 0x202, 0, lastClient);
        }
    }

    internal void Drag(Point point)
    {
        Position = point;
        if (stroke is not { } held) return;
        if (!SameWindow(held)) throw Unavailable();
        lastClient = Client(held.Window, point);
        Send(held.Window, 0x200, 1, lastClient);
    }
}
