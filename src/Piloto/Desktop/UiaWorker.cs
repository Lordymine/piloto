// The fixed UI Automation helper of WindowsControls, run as "Piloto --uia".
// It lives in its own process: a single provider call can block indefinitely, and the app kills it.
// Only a PID, window token, point and a fixed acknowledgement ever travel over stdin.
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Automation;
namespace Piloto.Desktop;

/// <summary>The UI Automation helper of WindowsControls, run in a process of its own as "Piloto --uia".</summary>
/// <remarks>
/// Reads the controls of the active window (never password boxes, texts or values) and, when asked, invokes a button through the
/// InvokePattern. Only a PID, the window token, a point and a fixed acknowledgement travel over stdin.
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
        struct Pixel { public int x, y; }

        public string window = "";
        public List<ControlInfo> controls = [];
        readonly nint handle;
        readonly int owner, self;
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
        public ActiveWindow(int self, bool extended = false)
        {
            this.self = self;
            this.extended = extended;
            if (extended) remaining = 768;
            // PER_MONITOR_AWARE_V2 keeps the native hit test in UIA physical pixels.
            if (SetThreadDpiAwarenessContext(-4) == 0) throw new InvalidOperationException();
            handle = GetForegroundWindow();
            if (GetWindowThreadProcessId(handle, out owner) == 0) owner = 0;
            if (self <= 0 || owner == self || owner <= 0 || !Active()) throw new InvalidOperationException();
            root = AutomationElement.FromHandle(handle);
            if (root.Current.ProcessId == self || root.Current.IsPassword
                || root.Current.IsOffscreen) throw new InvalidOperationException();
            using (var app = Process.GetProcessById(owner)) window = Identity(root, owner + ":" + app.StartTime.Ticks + ":" + handle);
            foreach (var property in new[] { AutomationElement.ControlTypeProperty, AutomationElement.ProcessIdProperty,
                AutomationElement.IsPasswordProperty,
                AutomationElement.IsOffscreenProperty, AutomationElement.IsEnabledProperty, AutomationElement.BoundingRectangleProperty })
                cache.Add(property);
        }

        public bool Active() => handle != 0 && GetForegroundWindow() == handle && GetWindowThreadProcessId(handle, out var pid) != 0
            && pid == owner &&
            IsWindowVisible(handle) && IsWindowEnabled(handle) && !IsIconic(handle);

        bool Allowed(AutomationElement element)
        {
            var info = element.Cached;
            var type = info.ControlType;
            return info.ProcessId > 0 && info.ProcessId != self && info.IsEnabled && !info.IsPassword && !info.IsOffscreen &&
                (extended || type != ControlType.Edit && type != ControlType.ComboBox) && type != ControlType.Spinner
                    && type != ControlType.Window;
        }

        string? Role(ControlType type) =>
            type == ControlType.Button ? "button" : type == ControlType.Hyperlink ? "link" : type == ControlType.CheckBox ? "checkbox" :
            type == ControlType.TabItem ? "tab" : type == ControlType.RadioButton ? "radio" : type == ControlType.MenuItem ? "menuitem" :
            !extended ? null :
            type == ControlType.Edit ? "textbox" : type == ControlType.ComboBox ? "combobox" : type == ControlType.ListItem ? "listitem" :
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
            var role = Role(info.ControlType);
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

        public void Probe(int x, int y)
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
                    if (row != null && (row.role != "button" || node.TryGetCurrentPattern(InvokePattern.Pattern, out _)))
                    {
                        target = node;
                        controls.Add(row);
                    }
                    return;
                }
            }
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
    }

    static string Json(ActiveWindow view) => new JsonObject
    {
        ["window"] = view.window,
        ["controls"] = new JsonArray(view.controls.Select(c => (JsonNode)new JsonObject
        {
            ["id"] = c.id, ["role"] = c.role, ["name"] = c.name, ["x"] = c.x, ["y"] = c.y, ["width"] = c.width, ["height"] = c.height,
            ["loose"] = c.loose ? true : null,
        }).ToArray()),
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
            var view = new ActiveWindow(self, request["window"] == null && (bool?)request["extended"] == true);
            if (request["window"] is JsonValue window)
            {
                if ((string?)window != view.window) return 1;
                view.Probe((int)request["x"]!, (int)request["y"]!);
            }
            else view.Walk();
            if (!view.Active()) return 1;
            output.WriteLine(Json(view));
            if ((bool?)request["press"] == true && Console.ReadLine() == "invoke") output.WriteLine(view.Press() ? "true" : "false");
            return 0;
        }
        catch (Exception) { return 1; }
    }
}
