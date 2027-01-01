// The fixed UI Automation helper of WindowsControls, run as "Piloto --uia".
// It lives in its own process: a single provider call can block indefinitely, and the app kills it.
// Only a PID, window token, point, the value to write and a fixed acknowledgement ever travel over stdin.
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using Piloto.Actions;
namespace Piloto.Desktop;

/// <summary>The UI Automation helper of WindowsControls, run in a process of its own as "Piloto --uia".</summary>
/// <remarks>
/// Reads the controls of the active window (never password boxes, texts or values) and, when asked, invokes a button through the
/// InvokePattern or writes a value into a text box or combo box through the ValuePattern. Only a PID, the window token, a point,
/// the value to write and a fixed acknowledgement travel over stdin.
/// </remarks>
internal static class UiaWorker
{
    /// <summary>A control read: id (SHA-256 hash), role, name and rectangle in physical screen px.</summary>
    internal sealed class ControlInfo
    {
        /// <summary>Opaque id (hash), role ("button", "link"…) and accessible name of the control.</summary>
        public string id = "", role = "", name = "";
        /// <summary>
        /// Read only as a hint for the agent (its window contains the point, but the UI Automation hit test stops at an ancestor, as
        /// in WinUI apps such as Paint); never a click target.
        /// </summary>
        public bool loose;
        /// <summary>The control's rectangle in physical screen px.</summary>
        public double x, y, width, height;
        /// <summary>Same id, role, name and rectangle (confirms the target before invoking).</summary>
        public bool Same(ControlInfo? other) => other != null && id == other.id && role == other.role && name == other.name &&
            x == other.x && y == other.y && width == other.width && height == other.height;
    }

    sealed class ActiveWindow
    {
        [DllImport("user32.dll")] static extern nint GetForegroundWindow();
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(nint window, out int pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(nint window);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(nint window);
        [DllImport("user32.dll")] static extern bool IsIconic(nint window);
        [DllImport("user32.dll")] static extern nint SetThreadDpiAwarenessContext(nint context);
        [DllImport("user32.dll")] static extern nint GetAncestor(nint window, int flags);
        [DllImport("user32.dll")] static extern nint WindowFromPoint(Pixel point);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern nint SendMessageTimeout(nint window, uint message, nint param, string text,
            uint flags, uint timeout, out nint result);
        [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
        static extern nint SendNumber(nint window, uint message, nint param, nint data,
            uint flags, uint timeout, out nint result);
        struct Pixel { public int x, y; }

        public string window = "";
        public List<ControlInfo> controls = [];
        // The window's readable text (agent mode): the focused control, its value, its selection and the document text.
        public string focused = "", field = "", selected = "", document = "";
        readonly nint handle;
        readonly int owner, self;
        // The window belongs to a password manager: no text or value is read from it.
        readonly bool sensitive;
        readonly AutomationElement root;
        readonly CacheRequest cache = new();
        readonly TreeWalker walker = TreeWalker.ControlViewWalker;
        readonly Stopwatch timer = Stopwatch.StartNew();
        int remaining = 512;
        AutomationElement? target;

        static string Identity(AutomationElement element, string prefix)
        {
            var id = element.GetRuntimeId();
            if (id == null || id.Length == 0) throw new InvalidOperationException();
            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(prefix + ":" + string.Join(".", id))));
        }

        // The agent's extra roles (text boxes, combo boxes, list and tree items, menus); never a password box.
        readonly bool extended;
        // A targeted probe: every role is mapped for it, even outside a snapshot.
        readonly bool targeted;
        readonly Pixel? fieldPoint;
        public ActiveWindow(int self, bool extended = false, bool targeted = false, (int X, int Y)? point = null)
        {
            this.self = self;
            this.extended = extended;
            this.targeted = targeted;
            if (extended) remaining = 768;
            // PER_MONITOR_AWARE_V2 keeps the native hit test in UIA physical pixels.
            if (SetThreadDpiAwarenessContext(-4) == 0) throw new InvalidOperationException();
            if (point is { } p) fieldPoint = new Pixel { x = p.X, y = p.Y };
            handle = CurrentRoot();
            if (GetWindowThreadProcessId(handle, out owner) == 0) owner = 0;
            if (self <= 0 || owner == self || owner <= 0 || !Active()) throw new InvalidOperationException();
            root = AutomationElement.FromHandle(handle);
            if (root.Current.ProcessId == self || root.Current.IsPassword
                || root.Current.IsOffscreen) throw new InvalidOperationException();
            using (var app = Process.GetProcessById(owner))
            {
                window = Identity(root, owner + ":" + app.StartTime.Ticks + ":" + handle);
                sensitive = Sensitive(app.ProcessName);
                if (sensitive && fieldPoint != null) throw new InvalidOperationException();
            }
            foreach (var property in new[] { AutomationElement.ControlTypeProperty, AutomationElement.ProcessIdProperty,
                AutomationElement.IsPasswordProperty,
                AutomationElement.IsOffscreenProperty, AutomationElement.IsEnabledProperty, AutomationElement.BoundingRectangleProperty })
                cache.Add(property);
        }

        nint CurrentRoot() => fieldPoint is Pixel point ? GetAncestor(WindowFromPoint(point), 2) : GetForegroundWindow();
        public bool Active() => handle != 0 && CurrentRoot() == handle && GetWindowThreadProcessId(handle, out var pid) != 0
            && pid == owner &&
            IsWindowVisible(handle) && IsWindowEnabled(handle) && !IsIconic(handle);

        bool Allowed(AutomationElement element)
        {
            var info = element.Cached;
            var type = info.ControlType;
            return info.ProcessId > 0 && info.ProcessId != self && info.IsEnabled && !info.IsPassword && !info.IsOffscreen &&
                (extended || targeted || type != ControlType.Edit && type != ControlType.ComboBox && type != ControlType.Slider)
                    && type != ControlType.Spinner
                    && type != ControlType.Window;
        }

        string? Role(ControlType type) =>
            type == ControlType.Button ? "button" : type == ControlType.Hyperlink ? "link" : type == ControlType.CheckBox ? "checkbox" :
            type == ControlType.TabItem ? "tab" : type == ControlType.RadioButton ? "radio" : type == ControlType.MenuItem ? "menuitem" :
            !extended && !targeted ? null :
            type == ControlType.Edit ? "textbox" : type == ControlType.ComboBox ? "combobox" : type == ControlType.Slider ? "slider" :
            type == ControlType.ListItem || type == ControlType.DataItem ? "listitem" :
            type == ControlType.TreeItem ? "treeitem" : type == ControlType.Menu ? "menu" : null;

        AutomationElement? Hit(int x, int y)
        {
            var hwnd = WindowFromPoint(new Pixel { x = x, y = y });
            if (hwnd == 0 || GetAncestor(hwnd, 2 /* GA_ROOT */) != handle) return null;
            var element = AutomationElement.FromPoint(new System.Windows.Point(x, y));
            // A button's caption or icon can be the deepest element at its center.
            for (int i = 0; i < 4 && element != null; i++)
            {
                var type = element.Current.ControlType;
                if (type != ControlType.Text && type != ControlType.Image) return element;
                element = walker.GetParent(element);
            }
            return null;
        }

        ControlInfo? Read(AutomationElement element)
        {
            var info = element.Cached;
            var role = info.ControlType == ControlType.Document && (targeted || extended) &&
                WindowPointer.RichEdit(element.Current.NativeWindowHandle) ? "textbox" : Role(info.ControlType);
            var box = info.BoundingRectangle;
            if (role == null || box.IsEmpty || box.Width < 1 || box.Height < 1) return null;
            int x = checked((int)Math.Floor(box.X + box.Width / 2)), y = checked((int)Math.Floor(box.Y + box.Height / 2));
            var hit = Hit(x, y);
            bool loose = false;
            if (hit == null || !Automation.Compare(element, hit))
            {
                if (!extended || hit == null || !Contains(hit, element)) return null;
                loose = true;
            }
            if (role == "button" && (bool)element.GetCurrentPropertyValue(AutomationElement.IsTogglePatternAvailableProperty)) role =
                "switch";
            // Never cache Name across the tree or inspect text/value patterns.
            var name = element.Current.Name;
            if (string.IsNullOrWhiteSpace(name) || name.Length > 96) return null;
            return new ControlInfo { id = Identity(element, info.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                role = role, name = name, x = box.X, y = box.Y, width = box.Width, height = box.Height, loose = loose };
        }
        // The hit is an ancestor of the element (at most 12 levels up).
        bool Contains(AutomationElement hit, AutomationElement element)
        {
            var node = walker.GetParent(element);
            for (int i = 0; i < 12 && node != null && !Automation.Compare(node, root); i++, node = walker.GetParent(node))
                if (Automation.Compare(node, hit)) return true;
            return node != null && Automation.Compare(hit, root);
        }

        // The agent's extended read has a longer budget (still well inside the helper's 1850 ms).
        bool Done() => remaining <= 0 || timer.ElapsedMilliseconds >= (extended ? 1300 : 600) || controls.Count >= 96;
        public void Walk() => Visit(root, 0);

        static readonly int[] sampleOffsets = [5, 2, 8, 1, 9];

        // Search only visible portions of other windows. The worker returns one matching row,
        // never the rest of a background tree or the text of its document.
        internal static string? Locate(int self, Map.Query query)
        {
            if (SetThreadDpiAwarenessContext(-4) == 0) return null;
            var timer = Stopwatch.StartNew();
            var desktop = System.Windows.Forms.SystemInformation.VirtualScreen;
            var visible = new List<(int X, int Y)>();
            var foreground = GetForegroundWindow();
            Win32.EnumWindows((hwnd, _) =>
            {
                if (hwnd == foreground || !IsWindowVisible(hwnd) || IsIconic(hwnd) || !IsWindowEnabled(hwnd) ||
                    GetWindowThreadProcessId(hwnd, out var pid) == 0 || pid == self ||
                    !Win32.GetWindowRect(hwnd, out var rect)) return true;
                var bounds = Rectangle.Intersect(desktop, Rectangle.FromLTRB(rect.x, rect.y, rect.right, rect.bottom));
                if (bounds.Width < 15 || bounds.Height < 15) return true;
                foreach (int y in sampleOffsets)
                    foreach (int x in sampleOffsets)
                    {
                        var probe = new Pixel { x = bounds.Left + bounds.Width * x / 10, y = bounds.Top + bounds.Height * y / 10 };
                        if (GetAncestor(WindowFromPoint(probe), 2) != hwnd) continue;
                        visible.Add((probe.x, probe.y));
                        return visible.Count < 8;
                    }
                return true;
            }, 0);
            string? match = null;
            foreach (var at in visible)
            {
                if (timer.ElapsedMilliseconds > 1350) break;
                try
                {
                    var view = new ActiveWindow(self, extended: true, point: at);
                    if (view.handle == foreground) continue;
                    view.remaining = 320;
                    view.Walk();
                    if (!view.Active()) continue;
                    var entries = view.controls.Where(c => !c.loose).Select(c =>
                        new Map.Entry(c.id, c.name, c.role, new Map.Box(c.x, c.y, c.width, c.height)));
                    var candidates = Map.Candidates(Map.Build(view.window, entries, desktop, true), query);
                    if (candidates.Count == 0) continue;
                    if (match != null || candidates.Count > 1)
                    {
                        // An explicit ambiguous response prevents a weaker OCR match from selecting a row.
                        view.controls.Clear();
                        return Json(view);
                    }
                    view.controls.RemoveAll(c => c.id != candidates[0].Target.Id);
                    match = Json(view);
                }
                catch (Exception e) when (e is InvalidOperationException or ElementNotAvailableException or
                    COMException or ArgumentException or UnauthorizedAccessException) { }
            }
            return match;
        }
        void Visit(AutomationElement parent, int depth)
        {
            if (depth >= 32 || Done()) return;
            var node = walker.GetFirstChild(parent, cache);
            while (node != null && !Done())
            {
                remaining--;
                if (Allowed(node))
                {
                    if (Read(node) is ControlInfo row) controls.Add(row);
                    Visit(node, depth + 1);
                }
                if (Done()) return;
                node = walker.GetNextSibling(node, cache);
            }
        }

        /// <summary>
        /// Reads the text of the window in agent mode: the focused control (never a password one), its value, its
        /// selected text and the document text, each bounded. Any failure leaves them empty.
        /// </summary>
        public void ReadText()
        {
            if (!extended || sensitive) return;
            try
            {
                var element = AutomationElement.FocusedElement;
                if (element != null && element.Current.ProcessId == owner && !element.Current.IsPassword)
                {
                    var type = element.Current.ControlType;
                    focused = Short((extended ? Role(type) ?? "" : "") + (Role(type) == null ? "" : ": ") + element.Current.Name, 300);
                    // The value of the focused field (never a password one): what a typing step can be checked against.
                    if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var value))
                        field = Short(((ValuePattern)value).Current.Value, 300);
                    if (element.TryGetCurrentPattern(TextPattern.Pattern, out var pattern))
                        selected = Short(string.Join("\n", ((TextPattern)pattern).GetSelection().Cast<TextPatternRange>()
                            .Select(range => range.GetText(1000))), 1000);
                }
                if (root.TryGetCurrentPattern(TextPattern.Pattern, out var text))
                    document = Short(((TextPattern)text).DocumentRange.GetText(4000), 4000);
            }
            catch (Exception) { }
        }

        static string Short(string? text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var clean = new string(text.Where(c => c is '\n' or '\t' or >= ' ').ToArray());
            return clean.Length > max ? clean[..max] + "…" : clean;
        }

        // The initial identity is supplied by the verified label lookup. Never look up another
        // row at the old location after a scroll. Return only offsets within the original window.
        internal void Follow(string id, string name, StreamWriter output)
        {
            if (target == null || sensitive || controls.Count != 1 ||
                controls[0].role is not ("listitem" or "treeitem")) return;
            while (timer.ElapsedMilliseconds < 8000 && Win32.GetWindowRect(handle, out var rect))
            {
                var current = target.GetUpdatedCache(cache);
                if (!Allowed(current) || Read(current) is not { } row || row.id != id || row.name != name ||
                    !Win32.GetWindowRect(handle, out var after)) return;
                if (after.x == rect.x && after.y == rect.y)
                {
                    var x = (int)Math.Floor(row.x + row.width / 2) - rect.x;
                    var y = (int)Math.Floor(row.y + row.height / 2) - rect.y;
                    output.WriteLine(FormattableString.Invariant($"{x},{y}"));
                }
                Thread.Sleep(110);
            }
        }

        public void Probe(int x, int y, bool field = false, bool toggle = false, bool read = false)
        {
            var hit = Hit(x, y);
            if (hit == null) return;
            var node = hit.GetUpdatedCache(cache);
            var ancestor = node;
            for (int depth = 0; depth < 32 && ancestor != null; depth++)
            {
                if (!Allowed(ancestor)) return;
                ancestor = walker.GetParent(ancestor, cache);
                if (ancestor != null && Automation.Compare(ancestor, root))
                {
                    var row = Read(node);
                    if (row == null) return;
                    // Each write targets only a control that accepts it (never a password box, already excluded).
                    if (read ? false : toggle ? !ToggleRole(row.role)
                            || !(node.TryGetCurrentPattern(TogglePattern.Pattern, out _)
                                || node.TryGetCurrentPattern(SelectionItemPattern.Pattern, out _)
                                || node.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out _))
                        : field ? row.role is not ("textbox" or "combobox" or "slider")
                            || !(node.TryGetCurrentPattern(ValuePattern.Pattern, out _) || node.TryGetCurrentPattern(RangeValuePattern.Pattern, out _))
                        : row.role != "button" || !node.TryGetCurrentPattern(InvokePattern.Pattern, out _)) return;
                    // Some providers (including Chrome) activate the window on SetValue.
                    // Never offer a background write unless we can use direct Edit messages.
                    if (field && fieldPoint is Pixel at && handle != GetForegroundWindow() &&
                        !BackgroundEdit(node, at, row.role, out _)) return;
                    target = node;
                    controls.Add(row);
                    return;
                }
            }
        }

        /// <summary>Reads the value and the text of the probed control (never a password box), each bounded.</summary>
        public void ReadTarget()
        {
            if (target == null || sensitive) return;
            try
            {
                var current = target.GetUpdatedCache(cache);
                if (current.Current.IsPassword) return;
                if (target.TryGetCurrentPattern(ValuePattern.Pattern, out var value))
                    field = Short(((ValuePattern)value).Current.Value, 1000);
                if (target.TryGetCurrentPattern(TextPattern.Pattern, out var text))
                    document = Short(((TextPattern)text).DocumentRange.GetText(2000), 2000);
            }
            catch (Exception) { }
        }

        public bool Press()
        {
            if (target == null || controls.Count != 1 || controls[0].role != "button"
                || !target.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern)) return false;
            var current = target.GetUpdatedCache(cache);
            if (!Allowed(current) || !controls[0].Same(Read(current)) || !current.Current.IsEnabled || !Active()) return false;
            ((InvokePattern)pattern).Invoke();
            return true;
        }

        // The roles an accessibility activation covers: a check, a choice or an expansion.
        static bool ToggleRole(string role) => role is "checkbox" or "radio" or "switch" or "tab" or "menuitem" or "listitem"
            or "treeitem" or "combobox" or "menu";
        public bool Toggle()
        {
            if (target == null || controls.Count != 1 || !ToggleRole(controls[0].role)) return false;
            var current = target.GetUpdatedCache(cache);
            if (!Allowed(current) || !controls[0].Same(Read(current)) || !current.Current.IsEnabled || !Active()) return false;
            try
            {
                if (current.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle))
                {
                    ((TogglePattern)toggle).Toggle();
                    return true;
                }
                if (current.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var expand))
                {
                    var state = ((ExpandCollapsePattern)expand).Current.ExpandCollapseState;
                    if (state == ExpandCollapseState.Collapsed) ((ExpandCollapsePattern)expand).Expand();
                    else if (state == ExpandCollapseState.Expanded) ((ExpandCollapsePattern)expand).Collapse();
                    else return false;
                    return true;
                }
                if (current.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var select))
                {
                    ((SelectionItemPattern)select).Select();
                    return true;
                }
            }
            catch (Exception) { }
            return false;
        }

        bool BackgroundEdit(AutomationElement node, Pixel at, string role, out nint edit)
        {
            edit = node.Current.NativeWindowHandle;
            if (role != "textbox" || edit == 0 || edit != WindowFromPoint(at) || GetAncestor(edit, 2) != handle ||
                GetWindowThreadProcessId(edit, out int pid) == 0 || pid != owner ||
                (Win32.GetWindowStyle(edit, -16) & 0x820) != 0) return false;
            return WindowPointer.NativeEdit(edit) || WindowPointer.RichEdit(edit);
        }

        // RichEdit 4.1 uses a single CR per paragraph in both TextPattern and EM_SETSEL.
        // Reject unsupported providers and embedded objects whose offsets can differ.
        static string RichValue(AutomationElement node, out TextPattern pattern)
        {
            pattern = (TextPattern)node.GetCurrentPattern(TextPattern.Pattern);
            var value = pattern.DocumentRange.GetText(65535);
            if (value.Length > 65534 || value.IndexOfAny(['\n', '\0', '\uFFFC']) >= 0)
                throw new InvalidOperationException();
            return value;
        }

        static string Revision(string value) => Convert.ToHexString(SHA256.HashData(Encoding.Unicode.GetBytes(value)));
        public string? WrittenRevision { get; private set; }

        // Keep document content in the helper. Return offsets and an opaque change check.
        public JsonObject Navigate(JsonObject request, string key)
        {
            if (target == null || fieldPoint is not Pixel at || !Active() ||
                !BackgroundEdit(target, at, controls.Single().role, out var edit) || !WindowPointer.PrivateField(handle, edit) || (long)request["editHandle"]! != edit ||
                !target.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) || target.Current.IsPassword)
                throw new InvalidOperationException();
            var caret = new WindowPointer.Caret(edit, new Point(at.x, at.y), (int)request["offset"]!,
                (int)request["editLength"]!, (int?)request["anchor"], (int?)request["column"]);
            string value;
            if (WindowPointer.RichEdit(edit))
            {
                value = RichValue(target, out var rich);
                if (key == "point")
                {
                    var position = rich.RangeFromPoint(new System.Windows.Point(at.x, at.y));
                    var prefix = rich.DocumentRange;
                    prefix.MoveEndpointByRange(TextPatternRangeEndpoint.End, position, TextPatternRangeEndpoint.Start);
                    var before = prefix.GetText(65535);
                    if (!value.StartsWith(before, StringComparison.Ordinal)) throw new InvalidOperationException();
                    var placed = new WindowPointer.Caret(edit, caret.Point, before.Length, value.Length);
                    placed.Move(value, "home"); // also checks the grapheme boundary
                    return new JsonObject { ["offset"] = before.Length, ["length"] = value.Length, ["revision"] = Revision(value) };
                }
                if ((string?)request["revision"] != Revision(value)) throw new InvalidOperationException();
            }
            else value = ((ValuePattern)pattern).Current.Value;
            var moved = caret.Move(value, key);
            return new JsonObject { ["offset"] = moved.Offset, ["anchor"] = moved.Anchor, ["column"] = moved.Column };
        }

        // EM_REPLACESEL preserves surrounding formatting and undo without clipboard access.
        bool Append(nint edit, Pixel point, string text, JsonObject request)
        {
            bool Ready() => Active() && WindowPointer.PrivateField(handle, edit) && WindowFromPoint(point) == edit &&
                GetAncestor(edit, 2) == handle && GetWindowThreadProcessId(edit, out int pid) != 0 && pid == owner &&
                IsWindowEnabled(edit) && (Win32.GetWindowStyle(edit, -16) & 0x820) == 0;
            bool Query(uint message, out nint result) =>
                SendNumber(edit, message, 0, 0, 0x22, 200, out result) != 0;
            bool Select(int from, int to) => Ready() &&
                SendNumber(edit, 0xB1, from, to, 0x22, 200, out _) != 0;
            if (text.Length > 5000 || !Ready() ||
                (Win32.GetWindowStyle(edit, -16) & 4) == 0 && text.IndexOfAny(['\r', '\n']) >= 0 ||
                !Query(0xE, out var length) || length < 0 || length > 65534 ||
                !Query(0xB0, out var selection) || (uint)selection == uint.MaxValue) return false;
            var nativeLength = length;
            string? original = null;
            if (WindowPointer.RichEdit(edit))
            {
                // RichEdit also interprets RTF during EM_REPLACESEL. Never pass a control
                // header to a formatted editor through a plain-text action.
                if (text.AsSpan().TrimStart().StartsWith(@"{\", StringComparison.Ordinal)) return false;
                original = RichValue(target!, out _);
                if (request["editHandle"] != null && (string?)request["revision"] != Revision(original)) return false;
                if (original.ReplaceLineEndings("\r\n").Length != nativeLength) return false;
                text = text.ReplaceLineEndings("\r");
                length = original.Length;
            }
            int end = (int)length;
            int start = (bool?)request["append"] == true ? end : 0;
            if (request["editHandle"] != null)
            {
                if ((long)request["editHandle"]! != edit || (int)request["editLength"]! != length) return false;
                start = (int)request["editOffset"]!;
                end = (int)request["editEnd"]!;
                if (start < 0 || end < start || end > length) return false;
            }
            if (text.Length == 0 && start == end) return false;
            int expected = (int)length - (end - start) + text.Length;
            if (expected > 65534 || !Query(0xD5, out var limit) || expected > limit ||
                !Select(start, end)) return false;
            try
            {
                if (!Query(0xE, out var now) || now != nativeLength || !Query(0xB0, out var caret) ||
                    (uint)caret != ((uint)end << 16 | (uint)start) || !Ready()) return false;
                if (original != null && (RichValue(target!, out _) != original || !Ready())) return false;
                if (SendMessageTimeout(edit, 0xC2, 1, text, 0x22, 400, out _) == 0) return false;
                if (original == null) return Query(0xE, out var after) && after == expected;
                var updated = original.Remove(start, end - start).Insert(start, text);
                if (RichValue(target!, out _) != updated) return false;
                WrittenRevision = Revision(updated);
                return true;
            }
            finally { Select((int)selection & 65535, (int)((uint)selection >> 16)); }
        }

        public bool Set(string text, JsonObject request)
        {
            bool append = (bool?)request["append"] == true;
            if (target == null || controls.Count != 1 || controls[0].role is not ("textbox" or "combobox" or "slider")) return false;
            if (append && fieldPoint == null) return false;
            var current = target.GetUpdatedCache(cache);
            if (!Allowed(current) || !controls[0].Same(Read(current)) || !current.Current.IsEnabled || !Active()) return false;
            if (current.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern))
            {
                var value = (ValuePattern)pattern;
                if (value.Current.IsReadOnly) return false;
                if (fieldPoint is Pixel at && (append || handle != GetForegroundWindow() ||
                    BackgroundEdit(current, at, controls[0].role, out var sibling) && WindowPointer.PrivateField(handle, sibling)))
                {
                    // UIA ValuePattern can activate a background edit. A standard Edit supports a direct,
                    // bounded WM_SETTEXT after the same UIA identity, read-only and password checks.
                    if (text.Contains('\0') || !BackgroundEdit(current, at, controls[0].role, out var edit) ||
                        !Active() || !WindowPointer.PrivateField(handle, edit)) return false;
                    // Use the same guarded range replacement for a whole RichEdit field.
                    if (append || WindowPointer.RichEdit(edit)) return Append(edit, at, text, request);
                    return SendMessageTimeout(edit, 0xC, 0, text, 0x22, 400, out var written) != 0 && written != 0;
                }
                value.SetValue(text);
                return true;
            }
            if (append || fieldPoint != null && handle != GetForegroundWindow()) return false;
            // A slider: the number must be inside its range (the text is the value).
            if (!current.TryGetCurrentPattern(RangeValuePattern.Pattern, out var range)
                || !double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture,
                    out var number)) return false;
            var slider = (RangeValuePattern)range;
            if (slider.Current.IsReadOnly || number < slider.Current.Minimum || number > slider.Current.Maximum) return false;
            slider.SetValue(number);
            return true;
        }
    }

    // Password managers whose windows are never read: their fields are often not marked as password boxes.
    static readonly HashSet<string> Managers = new(StringComparer.OrdinalIgnoreCase)
        { "1Password", "KeePass", "KeePassXC", "Keeper", "Enpass", "Bitwarden", "LastPass", "Dashlane" };
    /// <summary>Whether a process is a password manager (its text and values are never read).</summary>
    internal static bool Sensitive(string processName) => Managers.Contains(processName.Trim());

    static string Json(ActiveWindow view) => new JsonObject
    {
        ["window"] = view.window,
        ["controls"] = new JsonArray(view.controls.Select(c => (JsonNode)new JsonObject
        {
            ["id"] = c.id, ["role"] = c.role, ["name"] = c.name, ["x"] = c.x, ["y"] = c.y, ["width"] = c.width, ["height"] = c.height,
            ["loose"] = c.loose ? true : null,
        }).ToArray()),
        ["focused"] = view.focused.Length > 0 ? view.focused : null,
        ["field"] = view.field.Length > 0 ? view.field : null,
        ["selected"] = view.selected.Length > 0 ? view.selected : null,
        ["document"] = view.document.Length > 0 ? view.document : null,
    }.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    /// <summary>
    /// Entry point of the --uia mode: reads a JSON request from stdin and answers on stdout. Exit code 0 only after a complete
    /// answer. dryRun stops before the first call to the desktop.
    /// </summary>
    internal static int Run(bool dryRun = false)
    {
        Console.InputEncoding = Console.OutputEncoding = new UTF8Encoding(false);
        var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        var line = Console.ReadLine();
        if (line == null) return 0;
        try
        {
            var request = JsonNode.Parse(line)!.AsObject();
            int self = (int)request["self"]!;
            if (dryRun) { output.WriteLine("ActiveWindow:" + self); return 0; }
            bool field = (bool?)request["field"] == true, set = (bool?)request["set"] == true,
                toggle = (bool?)request["toggle"] == true, act = (string?)request["act"] == "toggle",
                read = (bool?)request["read"] == true;
            if (request["locate"] is JsonValue label)
            {
                if ((string)label! is not { Length: > 0 and <= 96 } name) return 1;
                string? found = ActiveWindow.Locate(self, new Map.Query(name, (string?)request["button"]));
                if (found == null) return 1;
                output.WriteLine(found);
                return 0;
            }
            if (request["follow"] is JsonValue follow)
            {
                nint hwnd = (nint)(long)request["root"]!;
                if (!Win32.GetWindowRect(hwnd, out var origin)) return 1;
                int x = origin.x + (int)request["x"]!, y = origin.y + (int)request["y"]!;
                var anchor = new ActiveWindow(self, targeted: true, point: (x, y));
                if (anchor.window != (string?)request["window"]) return 1;
                anchor.Probe(x, y, read: true);
                anchor.Follow((string)follow!, (string)request["name"]!, output);
                return 0;
            }
            bool match = (bool?)request["visibleMatch"] == true;
            if (match && (request["window"] == null || set || act || read || (bool?)request["press"] == true)) return 1;
            bool visible = (bool?)request["visibleField"] == true;
            if (visible && (!field || toggle || act || read || (bool?)request["press"] == true)) return 1;
            var view = new ActiveWindow(self, !visible && request["window"] == null && (bool?)request["extended"] == true,
                targeted: visible || request["window"] != null,
                point: visible || match ? ((int)request["x"]!, (int)request["y"]!) : null);
            if (request["window"] is JsonValue window)
            {
                if ((string?)window != view.window) return 1;
                view.Probe((int)request["x"]!, (int)request["y"]!, field, toggle, match || read || (bool?)request["matchOnly"] == true);
            }
            else if (visible) view.Probe((int)request["x"]!, (int)request["y"]!, field: true);
            else view.Walk();
            if (!visible && !match) view.ReadText();
            if (read) view.ReadTarget();
            if (!view.Active()) return 1;
            if (request["navigate"] is JsonValue navigation)
            {
                if (!visible || set || match) return 1;
                output.WriteLine(view.Navigate(request, (string)navigation!).ToJsonString());
                return 0;
            }
            output.WriteLine(Json(view));
            if ((bool?)request["press"] == true)
            {
                if (Console.ReadLine() == "invoke") output.WriteLine(view.Press() ? "true" : "false");
            }
            else if (act)
            {
                if (Console.ReadLine() == "toggle") output.WriteLine(view.Toggle() ? "true" : "false");
            }
            else if (set && JsonNode.Parse(Console.ReadLine() ?? "")?["set"] is JsonValue value)
            {
                bool written = view.Set((string)value!, request);
                if (written && request["revision"] != null && view.WrittenRevision != null)
                    output.WriteLine(new JsonObject { ["revision"] = view.WrittenRevision }.ToJsonString());
                else output.WriteLine(written ? "true" : "false");
            }
            return 0;
        }
        catch (Exception) { return 1; }
    }
}
