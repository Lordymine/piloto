// Real tests with Paint as the safe target. Paint opens maximized, the test acts only on its
// canvas, and Paint always closes WITHOUT saving (its own processes are ended; nothing is written to disk except the
// captures in obj/).
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Piloto.Actions;
namespace Piloto.DesktopTests;
/// <summary>
/// The Paint-as-safe-target part: the Paint session, the capture and canvas helpers, and --paint-drag.
/// </summary>
partial class TestPilot
{
    /// <summary>
    /// The Paint opened by a test: its process ids (only these are closed) and the main window. Used by --paint-drag,
    /// --hints-test, --agent-run and --live-run.
    /// </summary>
    internal sealed class PaintSession
    {
        /// <summary>The Paint processes of this test; ClosePaint ends only these.</summary>
        internal readonly HashSet<int> Pids = [];
        /// <summary>The main Paint window (0 until it is found).</summary>
        internal nint Window;
        /// <summary>The window's bounds on screen, or empty if it doesn't exist.</summary>
        internal Rectangle Bounds => GetWindowRect(Window, out var r) ? Rectangle.FromLTRB(r.x, r.y, r.right, r.bottom) : Rectangle.Empty;
        /// <summary>True if the window belongs to one of this test's Paint processes.</summary>
        internal bool Owns(nint window) => window != 0 && GetWindowThreadProcessId(window, out var pid) != 0 && Pids.Contains((int)pid);
    }
    static int[] PaintPids()
    {
        var all = Process.GetProcessesByName("mspaint");
        try { return all.Select(p => p.Id).ToArray(); } finally { foreach (var p in all) p.Dispose(); }
    }

    /// <summary>
    /// Opens a new Paint (with launch false, it only waits for one opened by someone else) and waits up to 20 s for the window; throws if a
    /// Paint is already open (the test never touches a user's Paint) or if it doesn't open.
    /// </summary>
    internal static async Task<PaintSession> StartPaint(bool launch = true)
    {
        if (PaintPids().Length > 0) throw new InvalidOperationException(
            "Paint is already open; close it before the test (the test never touches a user's Paint).");
        var session = new PaintSession();
        if (launch) Process.Start(new ProcessStartInfo("mspaint") { UseShellExecute = true })?.Dispose();
        await WaitPaint(session, 20000);
        if (session.Window == 0) throw new InvalidOperationException("Paint didn't open.");
        return session;
    }
    /// <summary>
    /// Waits for a Paint window (opened by the test or by the model in the sandbox) for the given time in ms; returns false if it doesn't
    /// appear.
    /// </summary>
    internal static async Task<bool> WaitPaint(PaintSession session, int ms)
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < ms)
        {
            foreach (var pid in PaintPids()) session.Pids.Add(pid);
            foreach (var (window, _, _) in TopWindows())
                if (session.Owns(window) && !IsIconic(window)) { session.Window = window; return true; }
            await Task.Delay(200);
        }
        return false;
    }
    /// <summary>
    /// Closes the test's Paint WITHOUT saving: ends its processes (and those of any Paint opened during the test), so there is no save
    /// dialog and no file. Accepts null.
    /// </summary>
    internal static void ClosePaint(PaintSession? session)
    {
        if (session == null) return;
        foreach (var pid in PaintPids()) session.Pids.Add(pid);
        foreach (var pid in session.Pids)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                if (p.ProcessName.Equals("mspaint", StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(5000); }
            }
            catch (Exception) { }
        }
    }

    /// <summary>Captures the given area of the real screen into a 32-bit bitmap (the caller disposes it).</summary>
    internal static Bitmap CaptureScreen(Rectangle area)
    {
        var bmp = new Bitmap(Math.Max(1, area.Width), Math.Max(1, area.Height), PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(area.Location, Point.Empty, area.Size);
        return bmp;
    }
    /// <summary>
    /// Counts the pixels whose color differs by more than 60 (sum of the channels) between two captures: the drawing, not compression
    /// noise. Different sizes give int.MaxValue.
    /// </summary>
    internal static int PixelDiff(Bitmap a, Bitmap b)
    {
        if (a.Size != b.Size) return int.MaxValue;
        var rect = new Rectangle(Point.Empty, a.Size);
        var da = a.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var db = b.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var pa = new byte[da.Stride * a.Height]; var pb = new byte[db.Stride * b.Height];
            Marshal.Copy(da.Scan0, pa, 0, pa.Length); Marshal.Copy(db.Scan0, pb, 0, pb.Length);
            int count = 0;
            for (int i = 0; i < pa.Length; i += 4)
                if (Math.Abs(pa[i] - pb[i]) + Math.Abs(pa[i + 1] - pb[i + 1]) + Math.Abs(pa[i + 2] - pb[i + 2]) > 60) count++;
            return count;
        }
        finally { a.UnlockBits(da); b.UnlockBits(db); }
    }
    /// <summary>
    /// The white canvas: the largest white rectangle around the center of Paint's work area, found on screen; empty if there is none.
    /// </summary>
    internal static Rectangle Canvas(PaintSession session)
    {
        var bounds = session.Bounds;
        using var shot = CaptureScreen(bounds);
        bool White(int x, int y) { var c = shot.GetPixel(x, y); return c.R > 245 && c.G > 245 && c.B > 245; }
        // Look for a white seed along the vertical center line, below the toolbar.
        int cx = shot.Width / 2;
        for (int sy = shot.Height / 4; sy < shot.Height * 9 / 10; sy += 4)
        {
            if (!White(cx, sy)) continue;
            int left = cx, right = cx, top = sy, bottom = sy;
            while (left > 0 && White(left - 1, sy)) left--;
            while (right < shot.Width - 1 && White(right + 1, sy)) right++;
            int mid = (left + right) / 2;
            while (top > 0 && White(mid, top - 1)) top--;
            while (bottom < shot.Height - 1 && White(mid, bottom + 1)) bottom++;
            if (right - left > 200 && bottom - top > 150) return new Rectangle(bounds.X + left, bounds.Y + top, right - left + 1,
                bottom - top + 1);
        }
        return Rectangle.Empty;
    }
    /// <summary>Maximizes Paint and brings it to the front.</summary>
    internal static async Task FrontPaint(PaintSession session)
    {
        ShowWindowAsync(session.Window, 3);
        await Task.Delay(500);
        ForceForeground(session.Window);
        await Task.Delay(400);
        if (GetForegroundWindow() != session.Window) { FocusWindow(session.Window); await Task.Delay(300); }
    }
    /// <summary>
    /// Waits for the canvas after Paint draws it (a new Paint may take a few seconds), bringing Paint back to the front if another
    /// window comes up; on failure it saves obj/paint-no-canvas.png and throws.
    /// </summary>
    internal static async Task<Rectangle> WaitCanvas(PaintSession session)
    {
        for (int i = 0; i < 25; i++)
        {
            // Another window (a terminal the person clicked) may have come to the front meanwhile.
            if (GetForegroundWindow() != session.Window) { ForceForeground(session.Window); await Task.Delay(300); }
            if (GetForegroundWindow() != session.Window) { FocusWindow(session.Window); await Task.Delay(300); }
            var canvas = Canvas(session);
            if (!canvas.IsEmpty) return canvas;
            await Task.Delay(400);
        }
        Directory.CreateDirectory("obj");
        using (var shot = CaptureScreen(session.Bounds)) shot.Save("obj/paint-no-canvas.png", ImageFormat.Png);
        throw new InvalidOperationException("Canvas not found (obj/paint-no-canvas.png).");
    }
    static double Norm(int value, int origin, int size) => Math.Round((value - origin) * 1000d / size, 1);

    /// <summary>
    /// --paint-drag: a diagonal drawn on Paint's canvas by the executor (drag), compared before and after; exit 0 with more than 150
    /// changed pixels and the button released, 3 otherwise, 1 on error.
    /// </summary>
    public void TestPaintDrag()
    {
        Shown += async (_, _) =>
        {
            var started = DateTime.Now;
            void Log(string text) => Console.WriteLine($"{(DateTime.Now - started).TotalSeconds,6:0.00}s {text}");
            PaintSession? paint = null;
            bool confirm = Piloto.Actions.StepGuard.Confirm;
            try
            {
                paint = await StartPaint();
                await FrontPaint(paint);
                var canvas = await WaitCanvas(paint);
                Log($"paint {paint.Bounds} canvas {canvas}");
                Directory.CreateDirectory("obj");
                // Inside the canvas, away from its edges.
                var screen = Screen.PrimaryScreen!.Bounds;
                var from = new Point(canvas.X + canvas.Width / 5, canvas.Y + canvas.Height / 5);
                var to = new Point(canvas.Right - canvas.Width / 5, canvas.Bottom - canvas.Height / 5);
                foreach (var p in new[] { from, to })
                    if (!paint.Owns(GetAncestor(WindowFromPoint(p), 2))) throw new InvalidOperationException(
                        "Another window covers the canvas at " + p);
                using var before = CaptureScreen(canvas);
                before.Save("obj/paint-drag-before.png", ImageFormat.Png);
                var step = new Step("drag", x: Norm(from.X, screen.X, screen.Width), y: Norm(from.Y, screen.Y, screen.Height),
                    x2: Norm(to.X, screen.X, screen.Width), y2: Norm(to.Y, screen.Y, screen.Height),
                    path: [[Norm((from.X + to.X) / 2 + 40, screen.X, screen.Width),
                        Norm((from.Y + to.Y) / 2 - 40, screen.Y, screen.Height)]]);
                // PILOTO_DRAG_SHAPE=1: the rectangle tool is clicked first (by its hint position), as the agent does.
                if (Environment.GetEnvironmentVariable("PILOTO_DRAG_SHAPE") == "1")
                {
                    var guard = new Piloto.Actions.StepGuard(new Piloto.Actions.ControlAccess(new Piloto.Desktop.WindowsControls(), 2000),
                        () => Screen.PrimaryScreen!.Bounds,
                        () => Task.FromResult<object?>(null), _ => Task.FromResult(false), (_, _, _) => false, _ => { });
                    string hints = await guard.Observe("frame", share: true, extended: true);
                    var m = System.Text.RegularExpressions.Regex.Match(hints,
                        "\\[\"[a-z]+\",\"(?:" + (Environment.GetEnvironmentVariable("PILOTO_DRAG_TOOL") ?? "Retângulo|Rectangle")
                        + ")\",([\\d.]+),([\\d.]+)\\]");
                    if (!m.Success) throw new InvalidOperationException("Rectangle not found in the hints");
                    Piloto.Actions.StepGuard.Confirm = false;
                    var tool = new Step("click", x: double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture),
                        y: double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
                    Log("tool: " + await Execute([tool], false, CancellationToken.None));
                    await Task.Delay(int.TryParse(Environment.GetEnvironmentVariable("PILOTO_DRAG_WAIT"), out var w) ? w : 3000);
                }
                // PILOTO_DRAG_STRAIGHT=1: a straight drag with no path, as models usually send.
                if (Environment.GetEnvironmentVariable("PILOTO_DRAG_STRAIGHT") == "1") step = step with { path = null };
                // The test's own step (not a model proposal): the confirmation prompt is off; the frame
                // comparison, the recheck of the start and the takeover checks run as for any reviewed step.
                Piloto.Actions.StepGuard.Confirm = false;
                Log("dragging " + System.Text.Json.JsonSerializer.Serialize(step, StepJson));
                var result = await Execute([step], false, CancellationToken.None);
                if (Environment.GetEnvironmentVariable("PILOTO_DRAG_TWICE") == "1")
                {
                    using (var mid = CaptureScreen(canvas)) Console.WriteLine($"after the 1st drag: {PixelDiff(before, mid)} pixels");
                    await Task.Delay(500);
                    result = await Execute([step with { x = step.x + 30, x2 = step.x2 + 30 }], false, CancellationToken.None);
                }
                Log("result: " + (result.Length > 0 ? result : "Executed"));
                await Task.Delay(500);
                using var after = CaptureScreen(canvas);
                after.Save("obj/paint-drag-after.png", ImageFormat.Png);
                int diff = PixelDiff(before, after);
                bool released = GetAsyncKeyState(1) >= 0;
                Console.WriteLine($"RESULT changed pixels={diff} limit=150 button released={released} captures=obj/paint-drag-before.png " +
                    $"obj/paint-drag-after.png");
                Environment.ExitCode = diff > 150 && released ? 0 : 3;
            }
            catch (Exception e) { Console.WriteLine("FAIL " + e.Message); Environment.ExitCode = 1; }
            finally
            {
                Piloto.Actions.StepGuard.Confirm = confirm;
                ClosePaint(paint);
                Log("Paint closed without saving");
                Close();
            }
        };
    }
}
/// <summary>The --window-test part: the window action on Calculator.</summary>
partial class TestPilot
{
    /// <summary>
    /// --window-test: the window action on Calculator through the executor (maximize, restore, minimize, focus and close), each one checked
    /// on the real window (IsZoomed, IsIconic, the window gone). Never a Calculator that is already open.
    /// </summary>
    public void TestWindow()
    {
        Shown += async (_, _) =>
        {
            var started = DateTime.Now;
            void Log(string text) => Console.WriteLine($"{(DateTime.Now - started).TotalSeconds,6:0.00}s {text}");
            bool confirm = Piloto.Actions.StepGuard.Confirm;
            nint window = 0;
            int failures = 0;
            static int[] Calculators()
            {
                var all = Process.GetProcessesByName("CalculatorApp");
                try { return all.Select(p => p.Id).ToArray(); } finally { foreach (var p in all) p.Dispose(); }
            }
            try
            {
                if (Calculators().Length > 0) throw new InvalidOperationException("Calculator is already open; close it before the test.");
                Process.Start(new ProcessStartInfo("calc.exe") { UseShellExecute = true })?.Dispose();
                for (int i = 0; i < 100 && window == 0; i++)
                {
                    await Task.Delay(200);
                    window = TopWindows().FirstOrDefault(w => w.App.Equals("CalculatorApp", StringComparison.OrdinalIgnoreCase)).Window;
                }
                if (window == 0) throw new InvalidOperationException("Calculator didn't open.");
                // A Store app can replace its first frame while it starts: the window is read again once it settles.
                await Task.Delay(1500);
                var settled = TopWindows().FirstOrDefault(w => w.App.Equals("CalculatorApp", StringComparison.OrdinalIgnoreCase));
                if (settled.Window == 0) throw new InvalidOperationException("The Calculator window disappeared.");
                window = settled.Window;
                ForceForeground(window);
                await Task.Delay(300);
                Log($"calculator open: {window} \"{settled.Title}\"");
                // The test's own steps (not model proposals): the close prompt is off; the guard still
                // compares the screen before closing.
                Piloto.Actions.StepGuard.Confirm = false;
                async Task Run(string command, string? target, Func<bool> expected, string name)
                {
                    var resolved = TargetWindow(target);
                    // Safety: a command never runs on another window than the test's Calculator.
                    if (resolved != window)
                    {
                        failures++;
                        Log($"{command}: FAILED · resolved target {resolved} ≠ calculator {window} (not executed)");
                        return;
                    }
                    string result;
                    try { result = await Execute([new Step("window", command, target: target)], false, CancellationToken.None); }
                    catch (Exception e) { result = "error: " + e.Message; }
                    await Task.Delay(400);
                    bool ok = expected();
                    if (!ok) failures++;
                    Log($"{command}{(target != null ? " (" + target + ")" : "")}: {(ok ? "OK" : "FAILED")} · " +
                        $"zoomed={IsZoomed(window)} iconic={IsIconic(window)} exists={IsWindow(window)} · {result}");
                }
                await Run("maximize", "CalculatorApp", () => IsZoomed(window), "maximize");
                await Run("restore", "CalculatorApp", () => !IsZoomed(window) && !IsIconic(window), "restore");
                await Run("minimize", "CalculatorApp", () => IsIconic(window), "minimize");
                await Run("focus", "CalculatorApp", () => !IsIconic(window) && GetForegroundWindow() == window, "focus");
                // Without a target: the active window, now the Calculator.
                await Run("maximize", null, () => IsZoomed(window), "maximize the active one");
                await Run("close", "CalculatorApp", () => !IsWindow(window) || !IsWindowVisible(window), "close");
                // The bar is never a target.
                bool barRefused = TopWindows().All(w => !PilotWindow(w.Window)) && TargetWindow(Piloto.Desktop.Destination.BarTitle) == 0;
                if (!barRefused) failures++;
                Log("the bar is never a target: " + (barRefused ? "OK" : "FAILED"));
                Console.WriteLine($"RESULT failures={failures}");
                Environment.ExitCode = failures == 0 ? 0 : 3;
            }
            catch (Exception e) { Console.WriteLine("FAIL " + e.Message); Environment.ExitCode = 1; }
            finally
            {
                Piloto.Actions.StepGuard.Confirm = confirm;
                foreach (var pid in Calculators()) try { using var p = Process.GetProcessById(pid); p.Kill(); } catch (Exception) { }
                Close();
            }
        };
    }
}
/// <summary>The --hints-test part: the agent's control hints in Paint.</summary>
partial class TestPilot
{
    /// <summary>
    /// --hints-test: the agent's control hints read from Paint by the real UI Automation helper name its tools
    /// and carry more roles than the regular hints. Paint closes without saving.
    /// </summary>
    public void TestHints()
    {
        Shown += async (_, _) =>
        {
            PaintSession? paint = null;
            try
            {
                paint = await StartPaint();
                await FrontPaint(paint);
                await WaitCanvas(paint);
                var guard = new Piloto.Actions.StepGuard(new Piloto.Actions.ControlAccess(new Piloto.Desktop.WindowsControls(), 2000),
                    () => Screen.PrimaryScreen!.Bounds,
                    () => Task.FromResult<object?>(null), _ => Task.FromResult(false), (_, _, _) => false, _ => { });
                ForceForeground(paint.Window);
                await Task.Delay(300);
                Console.WriteLine($"Paint in the foreground: {GetForegroundWindow() == paint.Window}");
                var clock = Stopwatch.StartNew();
                string common = await guard.Observe("frame", share: true);
                Console.WriteLine($"regular read: {clock.ElapsedMilliseconds} ms");
                clock.Restart();
                string agent = await guard.Observe("frame", share: true, extended: true);
                Console.WriteLine($"agent read: {clock.ElapsedMilliseconds} ms");
                int Count(string text) => System.Text.RegularExpressions.Regex.Count(text, "\\[\"[a-z]+\",");
                Console.WriteLine($"regular hints: {Count(common)} · agent hints: {Count(agent)}");
                Console.WriteLine(agent.Length > 1500 ? agent[..1500] + "…" : agent);
                string[] tools = ["Lápis", "Pincel", "Pincéis", "Borracha", "Preenchimento", "Seletor de cores", "Texto", "Formas",
                    "Pencil", "Brushes", "Eraser", "Fill", "Shapes", "Text"];
                var found = tools.Where(t => agent.Contains("\"" + t, StringComparison.OrdinalIgnoreCase)).ToArray();
                bool extra = System.Text.RegularExpressions.Regex.IsMatch(agent, "\\[\"(?:textbox|combobox|listitem|treeitem|menu)\"");
                Console.WriteLine($"RESULT tools={string.Join(", ", found)} new roles={extra}");
                Environment.ExitCode = found.Length >= 2 && Count(agent) <= Piloto.Actions.Map.AgentHintLimit ? 0 : 3;
            }
            catch (Exception e) { Console.WriteLine("FAIL " + e.Message); Environment.ExitCode = 1; }
            finally { ClosePaint(paint); Console.WriteLine("Paint closed without saving"); Close(); }
        };
    }
}
