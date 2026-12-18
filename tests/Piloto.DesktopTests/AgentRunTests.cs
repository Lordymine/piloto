// --agent-run "<goal>" runs a goal in agent mode through the real app path with the
// user's own ChatGPT/Codex connection (the Codex sign-in; the model is read from the user's preferences, read-only) and
// logs every status, plan, batch and result.
//  - Without --sandbox, every review is DECLINED: a diagnostic never approves a model action (only a person does).
//  - With --sandbox paint (tests only), the sandbox covers the screen with a blank backdrop (so screenshots never show
//    the person's windows) until the model opens Paint itself, and admits each step before it runs: anything outside
//    the Paint window is refused and goes back to the model. Inside it no confirmation is asked (it is contained);
//    the takeover by mouse or keyboard still stops everything. Paint always closes WITHOUT saving at the end.
//  - --front calc opens the Calculator first (so the screen shows it instead of the person's windows) and closes it at
//    the end (only the processes this run started).
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Text.Json;
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Infrastructure;
using Piloto.Models;
using Piloto.Voice;
using Piloto.Tests;
namespace Piloto.DesktopTests;
/// <summary>The --agent-run part: TestAgentRun and the Paint view for the sandbox (PaintView).</summary>
partial class TestPilot
{
    sealed class PaintView(TestPilot pilot, PaintSession session) : ISandboxView
    {
        public Rectangle Screen => System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        public Rectangle? Window
        {
            get
            {
                foreach (var pid in PaintPids()) session.Pids.Add(pid);
                // The topmost Paint window (a new one, if the model opened Paint again).
                var top = TopWindows().FirstOrDefault(w => session.Owns(w.Window) && !IsIconic(w.Window)).Window;
                if (top != 0) session.Window = top;
                return top == 0 ? null : session.Bounds;
            }
        }
        public bool OwnsPoint(Point physical) => GetAncestor(WindowFromPoint(physical), 2) == session.Window;
        public bool ActiveIsTarget => GetForegroundWindow() == session.Window;
        public bool OwnsWindow(string? target) => pilot.TargetWindow(target) == session.Window;
        public Point Cursor => System.Windows.Forms.Cursor.Position;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetWindowPos(nint window, nint after, int x, int y, int cx,
        int cy, uint flags);
    /// <summary>
    /// Runs the goal in agent mode through the app's real path (--agent-run), with the Paint sandbox, Calculator in front and sending
    /// through the bar as options (see AgentRunMode). Exit code 0 if it passed, 3 if the model didn't draw in Paint, 1 on error; Paint closes
    /// without saving and only the processes opened by the test are ended.
    /// </summary>
    public void TestAgentRun(string goal, string? sandboxApp, string? front, bool viaBar = false)
    {
        // The user's own connection, read-only: ChatGPT/Codex and the model chosen in their preferences.
        var saved = new Preferences().Load();
        string model = (saved["models"] as JsonObject)?["chatgpt"] is JsonValue m && m.TryGetValue<string>(out var chosen) ? chosen : "";
        Context.Config["provider"] = "chatgpt";
        Context.Config["models"] = new JsonObject { ["chatgpt"] = model.Length > 0 ? model : "default" };
        // A drawing takes more batches than the defaults allow (in memory only; nothing is saved).
        Context.Config["agentSteps"] = 60;
        Context.Config["agentMinutes"] = 12;
        liveProvider = "chatgpt";
        // PILOTO_RUN_PROVIDER=gemini: the Google Gemini Live connection in its spoken mode (drag, continuation), the key
        // only from GEMINI_API_KEY, its voice into a silent sink.
        bool gemini = Environment.GetEnvironmentVariable("PILOTO_RUN_PROVIDER") == "gemini";
        if (gemini)
        {
            Context.Config["provider"] = "gemini";
            Context.Config["models"] = new JsonObject { ["gemini"] = "gemini-4-live" };
            Context.Config["liveConversation"] = true;
            liveProvider = "gemini";
            SpeakerFactory = () => new MemorySpeaker();
            model = "gemini-4-live";
        }
        bool sandbox = sandboxApp != null;
        if (sandbox && sandboxApp != SandboxRules.App) throw new InvalidOperationException("Available sandbox: paint.");
        var actions = new List<string>();
        var refusals = new List<string>();
        var started = DateTime.Now;
        PaintSession? paint = null;
        void Log(string text) => Console.WriteLine($"{(DateTime.Now - started).TotalSeconds,6:0.00}s {text}");
        LiveFactory = cb =>
        {
            var act = cb.Act;
            cb.Act = async (steps, local) =>
            {
                var json = JsonSerializer.Serialize(steps, StepJson);
                actions.Add(json);
                Log("batch: " + json);
                var result = await act(steps, local);
                Log("result: " + (result.Length > 0 ? result : "Executed"));
                // Sandbox only: the Paint window after each batch, in obj/ (diagnosing strokes that do not appear).
                if (paint is { Window: not 0 } ps && Environment.GetEnvironmentVariable("PILOTO_BATCH_SHOTS") == "1")
                    try
                    {
                        using var shot = CaptureScreen(ps.Bounds);
                        shot.Save($"obj/batch-{actions.Count:00}.png", ImageFormat.Png);
                    }
                    catch { }
                return result;
            };
            if (gemini)
            {
                var key = Environment.GetEnvironmentVariable("GEMINI_API_KEY")
                    ?? Environment.GetEnvironmentVariable("GEMINI_API_KEY", EnvironmentVariableTarget.User) ?? "";
                if (key.Length == 0) throw new InvalidOperationException("GEMINI_API_KEY missing.");
                return new Gemini(key, cb, (url, headers) => new GeminiSocket(url, headers));
            }
            return new Subscription(cb, () => new CodexServer());
        };
        Shown += async (_, _) =>
        {
            status.TextChanged += (_, _) => Log("status: " + status.Text);
            PlanShown += () => Log("plan: " + string.Join(" | ", shownPlan.Select(p => p.Status + " " + p.Title)));
            Rectangle canvas = Rectangle.Empty;
            Bitmap? before = null;
            Form? backdrop = null;
            System.Windows.Forms.Timer? watch = null;
            var opened = new List<int>();
            bool confirm = Piloto.Actions.StepGuard.Confirm;
            int[] Calculators()
            {
                var all = Process.GetProcessesByName("CalculatorApp");
                try { return all.Select(p => p.Id).ToArray(); } finally { foreach (var p in all) p.Dispose(); }
            }
            try
            {
                Log($"model: {(model.Length > 0 ? model : "account default")} · sandbox: {(sandbox ? sandboxApp : "no (reviews " +
                    "declined)")}");
                if (front == "calc")
                {
                    if (Calculators().Length > 0) throw new InvalidOperationException("Calculator is already open; close it first.");
                    Process.Start(new ProcessStartInfo("calc.exe") { UseShellExecute = true })?.Dispose();
                    await Task.Delay(2500);
                    opened.AddRange(Calculators());
                    var calc = TopWindows().FirstOrDefault(w => w.App.Equals("CalculatorApp", StringComparison.OrdinalIgnoreCase)).Window;
                    if (calc != 0) ForceForeground(calc);
                    await Task.Delay(400);
                }
                if (sandbox)
                {
                    if (PaintPids().Length > 0) throw new InvalidOperationException(
                        "Paint is already open; close it before the test (the test never touches a user's Paint).");
                    paint = new PaintSession();
                    var session = paint;
                    // A blank backdrop over the person's windows until Paint is open: the model sees only it, the bar and
                    // the taskbar, and must open Paint itself. It is not Paint, so any step on it is refused.
                    backdrop = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
                        Bounds = Screen.PrimaryScreen!.Bounds,
                        BackColor = Color.FromArgb(32, 36, 44), TopMost = true, ShowInTaskbar = false, Text = "Sandbox" };
                    backdrop.Show();
                    var view = new PaintView(this, session);
                    Directory.CreateDirectory("obj");
                    watch = new System.Windows.Forms.Timer { Interval = 150 };
                    watch.Tick += (_, _) =>
                    {
                        if (backdrop == null || view.Window == null) return;
                        bool first = backdrop.TopMost;
                        // Paint is open: the backdrop leaves the top and stays right behind Paint on every tick, so a restore
                        // or any z-order change never puts it in front of Paint (strokes would land on it).
                        backdrop.TopMost = false;
                        SetWindowPos(backdrop.Handle, session.Window, 0, 0, 0, 0,
                            0x0001 | 0x0002 | 0x0010 /* NOSIZE | NOMOVE | NOACTIVATE */);
                        if (first) Log("sandbox: the model opened Paint " + session.Bounds);
                    };
                    watch.Start();
                    Executor.Admit = step =>
                    {
                        var refused = SandboxRules.Admit(step, view);
                        if (refused != null)
                        {
                            refusals.Add(step.action + ": " + refused);
                            Log("REFUSED by the sandbox: " + JsonSerializer.Serialize(step, StepJson) + " · " + refused);
                            return refused;
                        }
                        // The blank canvas, captured before the first step that can draw.
                        if (before == null && step.action is not ("open" or "wait" or "window") && view.Window != null
                            && Canvas(session) is { IsEmpty: false } found)
                        {
                            canvas = found;
                            before = CaptureScreen(canvas);
                            before.Save("obj/paint-agent-before.png", ImageFormat.Png);
                            Log($"sandbox: canvas {canvas}, capture obj/paint-agent-before.png");
                        }
                        return null;
                    };
                    // Contained: no confirmation is asked inside the sandbox; the guard's frame comparison,
                    // recheck and takeover checks stay.
                    Piloto.Actions.StepGuard.Confirm = false;
                }
                await Task.Delay(300);
                if (viaBar)
                {
                    // --via-bar: the goal is typed into the focused bar and sent with Work(), like a person does (the bar
                    // still has the focus when the request starts).
                    Reveal(); await Task.Delay(300);
                    Log("bar in the foreground: " + (GetForegroundWindow() == Handle));
                    input.Text = goal;
                    _ = Work(false);
                    await Task.Delay(200);
                }
                else { Track(); Freeze(); await Release(CancellationToken.None); await AskLive(goal); }
                for (int i = 0; i < 12 * 600 + 300 && (chatBusy || source != null || plan != null || approval != null); i++)
                {
                    await Task.Delay(100);
                    if (approval is { } pending)
                    {
                        Log($"review: {plan}");
                        await Task.Delay(400);
                        pending.TrySetResult(false);
                        Log("declined (outside the sandbox the diagnostic never approves)");
                    }
                }
                await Task.Delay(1000);
                Log("RESULT status=" + status.Text);
                Console.WriteLine($"RESULT batches={actions.Count} refusals={refusals.Count} " +
                    $"time={(DateTime.Now - started).TotalSeconds:0}s");
                foreach (var r in refusals) Console.WriteLine("  refusal: " + r);
                if (sandbox && paint != null && before == null)
                {
                    Console.WriteLine("RESULT the model didn't draw in Paint");
                    Environment.ExitCode = 3;
                }
                if (sandbox && paint != null && before != null)
                {
                    if (paint.Window != 0 && IsWindow(paint.Window)) { ForceForeground(paint.Window); await Task.Delay(500); }
                    using var after = CaptureScreen(canvas);
                    after.Save("obj/paint-agent-after.png", ImageFormat.Png);
                    using (var whole = CaptureScreen(paint.Bounds)) whole.Save("obj/paint-agent-window.png", ImageFormat.Png);
                    int diff = PixelDiff(before, after);
                    bool drew = actions.Any(a => a.Contains("\"drag\"") || a.Contains("click"));
                    bool openedPaint = actions.Any(a =>
                        System.Text.RegularExpressions.Regex.IsMatch(a, "\"action\":\"open\",\"text\":\"(?i:(?:microsoft |ms)?paint)"));
                    Console.WriteLine($"RESULT changed pixels={diff} limit=2000 drew={drew} opened Paint " +
                        $"itself={openedPaint} captures=obj/paint-agent-before.png obj/paint-agent-after.png " +
                            $"obj/paint-agent-window.png");
                    Environment.ExitCode = diff > 2000 && drew && openedPaint ? 0 : 3;
                }
            }
            catch (Exception e) { Console.WriteLine("FAIL " + e); Environment.ExitCode = 1; }
            finally
            {
                Piloto.Actions.StepGuard.Confirm = confirm;
                if (executor != null) executor.Admit = null;
                LiveFactory = null; StopAll();
                watch?.Dispose();
                backdrop?.Close();
                ClosePaint(paint);
                if (paint != null) Log("Paint closed without saving");
                foreach (var pid in opened) try { using var p = Process.GetProcessById(pid); p.Kill(); } catch (Exception) { }
                before?.Dispose();
                Close();
            }
        };
    }
}
