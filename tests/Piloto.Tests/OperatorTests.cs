// The operator actions (drag, window), the agent's hints and
// the test sandbox, with a simulated desktop.
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Agent;
using Piloto.Local;
using Piloto.Models;
namespace Piloto.Tests;
/// <summary>
/// The operator actions (drag, window), the agent's hints and the test sandbox, with a simulated
/// desktop.
/// </summary>
internal static partial class Scenarios
{
    // A desktop that records every pointer, button and window event. Takeover and Failure act after that many drag moves.
    sealed class OperatorDesktop : IDesktop
    {
        internal readonly List<string> Events = [];
        internal Point Pointer = new(10, 10);
        internal int TakeoverAfter = -1, FailAfter = -1, drags;
        internal bool Down;
        internal string? WindowFailure;
        public Rectangle Bounds => new(0, 0, 1000, 1000);
        public string PointerMode => "standard";
        public bool Slow => false;
        public Point Cursor() => Pointer;
        public void Move(Point physical) { Pointer = physical; Events.Add($"move {physical.X},{physical.Y}"); }
        public void Drag(Point physical)
        {
            drags++;
            if (FailAfter >= 0 && drags > FailAfter) throw new InvalidOperationException("drag failed");
            Pointer = physical;
            Events.Add($"drag {physical.X},{physical.Y}");
            // The person grabs the mouse: the pointer ends somewhere else.
            if (TakeoverAfter >= 0 && drags >= TakeoverAfter) Pointer = new Point(physical.X + 200, physical.Y + 200);
        }
        public void Button(bool down) { Down = down; Events.Add(down ? "down" : "up"); }
        public Task Window(string command, string? target, CancellationToken ct)
        {
            if (WindowFailure != null) throw new InvalidOperationException(WindowFailure);
            Events.Add("window " + command + (target != null ? " " + target : ""));
            return Task.CompletedTask;
        }
        public void Click(Point physical, string button, int count) => Events.Add("click");
        public void Scroll(int dy) => Events.Add("scroll");
        public void Press(string chord) => Events.Add("press " + chord);
        public void Type(string text) => Events.Add("type");
        public bool Typing() => false;
        public bool BarFocused() => false;
        public bool Park(Point physical) => false;
        public void Align(Point target, Point observed) { }
        public void Mark(Step step) => Events.Add("mark");
        public void Status(string text) { }
        public Task<byte[]> CropPng(Step step, CancellationToken ct) => Task.FromResult(Array.Empty<byte>());
        public void CopyPng(byte[] png) { }
        public Task<string> Record(int seconds, CancellationToken ct) => Task.FromResult("");
        public Task OpenProgram(string name, OpenContext? open, int index, CancellationToken ct)
        {
            Events.Add("open " + name);
            return Task.CompletedTask;
        }
    }
    // The executor over the simulated desktop. Each frame read is new (the screen changed); approve answers the review.
    static (Executor Executor, OperatorDesktop Desktop, List<string> Reviews) OperatorSetup(bool approve = true, Func<object, object?, Step,
        bool>? patch = null)
    {
        var desktop = new OperatorDesktop();
        var reviews = new List<string>();
        int frame = 0;
        var guard = new StepGuard(new ControlAccess(null), () => new Rectangle(0, 0, 1000, 1000),
            () => Task.FromResult<object?>("frame" + frame++),
            proposal => { reviews.Add(proposal.Step.action); desktop.Events.Add("ask"); return Task.FromResult(approve); },
            patch ?? ((_, _, _) => true), _ => { }, (_, _) => Task.CompletedTask);
        return (new Executor(desktop, guard, new LocalCommands()) { DragPause = 0 }, desktop, reviews);
    }
    static Step[] Steps(string json) => StepRules.Validate(JsonNode.Parse(json));
    static string? Rejected(string json)
    {
        try { StepRules.Validate(JsonNode.Parse(json)); return null; }
        catch (InvalidDataException e) { return e.Message; }
    }

    static async Task Operator()
    {
        await DragRules();
        await DragExecutor();
        await WindowRules();
        await AgentHintRules();
        AgentClientTools();
        await SandboxRulesChecks();
    }

    // Every agent client (Chat Completions, ChatGPT/Codex dynamic tool, local vision) gets drag and window;
    // without agent mode the default tool is used.
    static void AgentClientTools()
    {
        var agent = new ChatCallbacks { AgentPrompt = AgentGoal.Instructions(30, 5) };
        var standard = new ChatCallbacks();
        string Enum(JsonObject tool) =>
            tool["parameters"]!["properties"]!["steps"]!["items"]!["properties"]!["action"]!["enum"]!.ToJsonString();
        Check(Enum(agent.Tool).Contains("\"drag\"") && Enum(agent.Tool).Contains("\"window\"") && agent.AgentPrompt.Contains("drag")
            && agent.AgentPrompt.Contains("window with text"), "agent connection: tool and prompt with drag and window");
        Check(!Enum(standard.Tool).Contains("drag") && ReferenceEquals(standard.Tool, DesktopCommands.DesktopTool),
            "default connection unchanged");
        // Every step the agent tool describes passes validation (the schema and the rules agree).
        var steps =
            Steps(
            """[{"action":"drag","x":10,"y":10,"x2":20,"y2":20,"path":[[15,12]]},{"action":"window","text":"maximize","target":"Paint"},{"action":"window","text":"focus"}]""");
        Check(steps.Length == 3, "agent steps validate");
    }

    sealed class FakeSandbox : ISandboxView
    {
        internal Rectangle? Paint = new(100, 100, 600, 500);
        internal bool Covered, Active = true;
        internal Point Pointer = new(300, 300);
        internal string? Owned = "Paint";
        public Rectangle Screen => new(0, 0, 1000, 1000);
        public Rectangle? Window => Paint;
        public bool OwnsPoint(Point physical) => !Covered;
        public bool ActiveIsTarget => Active;
        public bool OwnsWindow(string? target) => target == null ? Active : target == Owned;
        public Point Cursor => Pointer;
    }

    // The sandbox's containment, step by step, and the executor never runs a refused step.
    static async Task SandboxRulesChecks()
    {
        var view = new FakeSandbox();
        string? A(string json) => SandboxRules.Admit(Steps(json)[0], view);
        Check(A("""[{"action":"click","x":300,"y":300}]""") == null
            && A("""[{"action":"drag","x":200,"y":200,"x2":600,"y2":500,"path":[[300,150]]}]""") == null, "inside Paint: allowed");
        Check(A("""[{"action":"click","x":50,"y":300}]""")!.Contains("outside the Paint window"), "click outside refused");
        Check(A("""[{"action":"drag","x":200,"y":200,"x2":900,"y2":500}]""")!.Contains("outside"), "drag ending outside refused");
        Check(A("""[{"action":"drag","x":200,"y":200,"x2":300,"y2":300,"path":[[650,950]]}]""")!.Contains("outside"),
            "drag path leaving the window refused");
        Check(A("""[{"action":"move","x":999,"y":999}]""") != null && A("""[{"action":"scroll","dy":100}]""") == null,
            "move outside refused; scroll at the pointer inside allowed");
        view.Pointer = new Point(5, 5);
        Check(A("""[{"action":"scroll","dy":100}]""") != null && A("""[{"action":"click"}]""") != null,
            "pointer outside: scroll and click without a point refused");
        view.Pointer = new Point(300, 300);
        Check(SandboxRules.Admit(new Step("open", "Paint"), view) == null && SandboxRules.Admit(new Step("open", "mspaint"), view) == null,
            "opening Paint allowed");
        Check(SandboxRules.Admit(new Step("open", "notepad"), view) != null
            && SandboxRules.Admit(new Step("open", "calculator"), view) != null
            && SandboxRules.Admit(new Step("open", "paint.net"), view) != null, "opening another app refused");
        Check(A("""[{"action":"type","text":"oi"}]""") == null && A("""[{"action":"press","text":"primary+z"}]""") == null,
            "type and press with Paint active allowed");
        foreach (var chord in new[] { "primary+s", "ctrl+shift+s", "meta", "meta+r", "alt+tab", "alt+f4", "ctrl+escape",
            "ctrl+shift+escape", "primary+w", "primary+o", "primary+p" })
            Check(SandboxRules.Admit(new Step("press", chord), view) != null, "shortcut refused: " + chord);
        Check(A("""[{"action":"window","text":"maximize"}]""") == null
            && A("""[{"action":"window","text":"minimize","target":"Paint"}]""") == null, "window on Paint allowed");
        Check(A("""[{"action":"window","text":"maximize","target":"Chrome"}]""") != null
            && A("""[{"action":"window","text":"close","target":"Paint"}]""") != null, "window on another app, or close, refused");
        Check(A("""[{"action":"record","seconds":3}]""") != null && A("""[{"action":"copy_region","x":0,"y":0,"w":10,"h":10}]""") != null
            && A("""[{"action":"wait"}]""") == null, "record and clipboard refused, wait allowed");
        view.Active = false;
        Check(A("""[{"action":"type","text":"oi"}]""")!.Contains("not Paint") && A("""[{"action":"press","text":"enter"}]""") != null
            && A("""[{"action":"window","text":"maximize"}]""") != null, "type, press and window refused when Paint is not active");
        view.Active = true; view.Covered = true;
        Check(A("""[{"action":"click","x":300,"y":300}]""")!.Contains("covers"), "a covered point refused");
        view.Covered = false; view.Paint = null;
        Check(A("""[{"action":"click","x":300,"y":300}]""")!.Contains("not open")
            && SandboxRules.Admit(new Step("open", "Paint"), view) == null, "before Paint opens: only opening it");
        view.Paint = new(100, 100, 600, 500);

        // The executor: a refused step never runs (nor anything after it); earlier steps did.
        var (executor, desktop, _) = OperatorSetup();
        executor.Admit = step => SandboxRules.Admit(step, view);
        await Rejects<SandboxRefusedException>(() =>
            executor.Act(Steps("""[{"action":"press","text":"tab"},{"action":"click","x":50,"y":50},{"action":"press","text":"enter"}]"""),
            false, CancellationToken.None), "outside the Paint window", "refused mid-batch");
        Check(desktop.Events.Contains("press tab") && !desktop.Events.Contains("click") && !desktop.Events.Contains("press enter")
            && !desktop.Events.Contains("ask"), "refused step and the rest never run");
        // The refusal reaches the model as the tool result (Recover), never as a failure of the connection.
        Check(ActionService.SandboxRefusal("x").Contains("refused by the test sandbox"), "refusal goes back to the model");
    }

    sealed class HintAdapter(Snapshot view) : IControlAdapter
    {
        internal readonly List<bool> Requests = [];
        public Task<Snapshot?> Snapshot(CancellationToken ct) { Requests.Add(false); return Task.FromResult<Snapshot?>(view); }
        public Task<Snapshot?> Snapshot(bool extended, CancellationToken ct)
        {
            Requests.Add(extended);
            return Task.FromResult<Snapshot?>(view);
        }
        public Task<bool> Matches(Map.Item target, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> Press(Map.Item target, Func<Task> check, CancellationToken ct) => Task.FromResult(true);
    }

    // The agent's hints: more roles, up to 80 items, private names still hidden, click identity unchanged.
    static async Task AgentHintRules()
    {
        var bounds = new Rectangle(0, 0, 1000, 1000);
        Map.Entry E(string id, string name, string role, double x = 100, double y = 100) => new(id, name, role, new Map.Box(x, y, 40, 20));
        var entries = new[] { E("1", "Lápis", "button"), E("2", "Nome do arquivo", "textbox", 300, 300),
            E("3", "Formas", "listitem", 500, 500),
            E("4", "Pastas", "treeitem", 600, 100), E("5", "Fonte", "combobox", 700, 100), E("6", "Arquivo", "menu", 800, 100),
                E("7", "Senha", "textbox", 100, 600), E("8", "x", "input", 900, 900) };
        var standard = Map.Build("w", entries, bounds);
        var extended = Map.Build("w", entries, bounds, true);
        Check(standard.Select(i => i.Name).SequenceEqual(["Lápis"]), "standard roles only by default");
        Check(extended.Select(i => i.Target.Role)
            .SequenceEqual(["button", "textbox", "listitem", "treeitem", "combobox", "menu", "textbox"]),
            "agent roles: " + string.Join(",", extended.Select(i => i.Target.Role)));
        var hints = Map.Hints(extended, Map.AgentHintLimit);
        Check(hints.Contains("""[2,"textbox","Nome do arquivo",320,310]""") && hints.Contains("\"listitem\"") && !hints.Contains("Senha"),
            "private names stay out of the agent's hints");
        Check(Map.Hit(extended, 320, 310) == null && Map.Hit(extended, 120, 110)?.Name == "Lápis",
            "a click's identity uses only the standard roles");
        var loose = Map.Build("w", [E("9", "Lápis", "button") with { Loose = true }], bounds, true);
        var pair = Map.Build("w", [E("10", "Oval", "listitem", 500, 500), E("11", "Oval", "button", 500, 500)], bounds, true);
        Check(Map.Distinct(pair) is [{ Target.Role: "button" }], "a list item and its button are one hint");
        Check(loose.Count == 1 && Map.Hit(loose, 120, 110) == null && Map.Hints(loose, 80).Contains("Lápis"),
            "a loose control is a hint, never a click's identity");
        var many = Enumerable.Range(0, 100).Select(i => E("id" + i, "Item " + i, i % 2 == 0 ? "button" : "listitem", i * 9.5, 500))
            .ToList();
        int Count(string text) => System.Text.RegularExpressions.Regex.Count(text, @"\[\d+,""(?:button|listitem)""");
        Check(Count(Map.Hints(Map.Build("w", many, bounds, true), Map.AgentHintLimit)) == 80
            && Count(Map.Hints(Map.Build("w", many, bounds))) == 48, "80 hints in agent mode, 48 by default");

        // The adapter is asked for the extended snapshot only in agent mode; its reply validation follows.
        var token = new string('a', 64);
        var reply = JsonNode.Parse("{\"window\":\"" + token + "\",\"controls\":[{\"id\":\"" + new string('b', 64)
            + "\",\"role\":\"textbox\",\"name\":\"Busca\",\"x\":1,\"y\":1,\"width\":50,\"height\":20}]}");
        Check(WindowsControls.SnapshotData(reply)!.Controls.Length == 0 && WindowsControls.SnapshotData(reply, true)!.Controls.Length == 1,
            "extra roles accepted only in an extended reply");
        var looseReply = JsonNode.Parse("{\"window\":\"" + token + "\",\"controls\":[{\"id\":\"" + new string('b', 64)
            + "\",\"role\":\"button\",\"name\":\"Busca\",\"x\":1,\"y\":1,\"width\":50,\"height\":20,\"loose\":true}]}");
        Check(!WindowsControls.SnapshotData(looseReply)!.Controls[0].Loose
            && WindowsControls.SnapshotData(looseReply, true)!.Controls[0].Loose, "loose flag read only in an extended reply");
        var textReply = JsonNode.Parse("{\"window\":\"" + token + "\",\"controls\":[],\"focused\":\"textbox: Busca\",\"selected\":\"abc\",\"document\":\"Linha 1\\nLinha 2\"}");
        var textSnapshot = WindowsControls.SnapshotData(textReply, true)!;
        Check(textSnapshot.Focused == "textbox: Busca" && textSnapshot.Selected == "abc" && textSnapshot.Document == "Linha 1\nLinha 2",
            "window text read");
        Check(Map.WindowText(textSnapshot) == "\nFocused: textbox: Busca\nSelected text: abc\nWindow text: Linha 1\nLinha 2",
            "window text formatted");
        Check(Map.WindowText(new Snapshot("w", [])) == "", "no text, no lines");
        var longReply = JsonNode.Parse("{\"window\":\"" + token + "\",\"controls\":[],\"document\":\"" + new string('x', 5000) + "\"}");
        Check(WindowsControls.SnapshotData(longReply, true)!.Document.Length == 4001, "window text bounded");
        var textAdapter = new HintAdapter(textSnapshot);
        var textGuard = new StepGuard(new ControlAccess(textAdapter, 200), () => bounds, () => Task.FromResult<object?>("f"),
            _ => Task.FromResult(false), (_, _, _) => true, _ => { });
        Check((await textGuard.Observe("frame", share: true, extended: true)).Contains("Window text: Linha 1")
            && !(await textGuard.Observe("frame", share: true)).Contains("Window text"), "window text only in agent mode");
        var adapter = new HintAdapter(View(entries));
        var guard = new StepGuard(new ControlAccess(adapter, 200), () => bounds, () => Task.FromResult<object?>("f"),
            _ => Task.FromResult(false), (_, _, _) => true, _ => { });
        var commonHints = await guard.Observe("frame", share: true);
        var agent = await guard.Observe("frame", share: true, extended: true);
        Check(adapter.Requests.SequenceEqual([false, true]) && !commonHints.Contains("textbox") && agent.Contains("textbox")
            && agent.Contains("Lápis"), "guard asks for the extended snapshot only in agent mode");
        Check(await guard.Observe("frame", share: false, extended: true) == "", "nothing shared without share");
    }

    // The window action: its commands, optional target, review only for close, and the executor call.
    static async Task WindowRules()
    {
        var max = Steps("""[{"action":"window","text":"maximize","target":" Calculadora "}]""")[0];
        Check(max is { action: "window", text: "maximize", target: "Calculadora" }, "window with a trimmed target");
        foreach (var command in StepRules.WindowCommands) Check(Steps("[{\"action\":\"window\",\"text\":\"" + command + "\"}]")[0]
            .target == null, "window " + command + " without target");
        Check(Rejected("""[{"action":"window","text":"resize"}]""") == "Invalid window command", "unknown command rejected");
        Check(Rejected("""[{"action":"window"}]""") == "Invalid window command", "command required");
        Check(Rejected("""[{"action":"window","text":"close","target":""}]""") == "Invalid window target", "empty target rejected");
        Check(Rejected("""[{"action":"window","text":"close","target":5}]""") == "Invalid window target", "target is text");
        Check(Rejected("""[{"action":"window","text":"close","target":"a\nb"}]""") == "Invalid window target",
            "control characters rejected");
        Check(Rejected("[{\"action\":\"window\",\"text\":\"close\",\"target\":\"" + new string('a', 161)
            + "\"}]") == "Invalid window target", "target up to 160 characters");
        Check(StepRules.Validate(StepRules.Nodes([max]))[0] is { text: "maximize", target: "Calculadora" }, "window survives revalidation");
        // Only close asks (the confirmation setting decides the prompt); every window command mutates the screen.
        Check(StepRules.WindowCommands.All(c => StepGuard.NeedsReview(new Step("window", c)) == (c == "close")) && StepGuard.Mutates(max),
            "only close is reviewed");
        var tool = AgentGoal.Tool(DesktopCommands.DesktopTool)["parameters"]!["properties"]!["steps"]!["items"]!["properties"]!;
        Check(tool["action"]!["enum"]!.AsArray().Any(a => (string?)a == "window") && tool["target"] != null
            && !DesktopCommands.DesktopTool.ToJsonString().Contains("\"window\""), "agent tool has window, default does not");
        Check(AgentGoal.Instructions(30, 5).Contains("window with text focus, maximize, minimize, restore or close"),
            "agent prompt describes window");

        // Executor: maximize runs without review; close runs only after the review.
        var (executor, desktop, reviews) = OperatorSetup();
        await executor.Act([max], false, CancellationToken.None);
        Check(desktop.Events.Contains("window maximize Calculadora") && reviews.Count == 0, "maximize without review");
        (executor, desktop, reviews) = OperatorSetup();
        await executor.Act(Steps("""[{"action":"window","text":"close"}]"""), false, CancellationToken.None);
        Check(desktop.Events.IndexOf("ask") >= 0 && desktop.Events.IndexOf("window close") > desktop.Events.IndexOf("ask")
            && reviews.SequenceEqual(["window"]), "close after its review");
        (executor, desktop, _) = OperatorSetup(approve: false);
        await Rejects<InvalidOperationException>(() =>
            executor.Act(Steps("""[{"action":"window","text":"close","target":"Paint"}]"""), false, CancellationToken.None), "cancelled",
            "declined close");
        Check(!desktop.Events.Any(e => e.StartsWith("window", StringComparison.Ordinal)), "declined close never runs");
        (executor, desktop, _) = OperatorSetup();
        desktop.WindowFailure = "No open window matches \"Foo\".";
        await Rejects<InvalidOperationException>(() =>
            executor.Act(Steps("""[{"action":"window","text":"focus","target":"Foo"}]"""), false, CancellationToken.None), "No open window",
            "missing window reported");
    }

    // The drag schema and its validation.
    static Task DragRules()
    {
        var drag = Steps("""[{"action":"drag","x":100,"y":200,"x2":300,"y2":400.5,"path":[[150,250],[200,300]]}]""")[0];
        Check(drag is { action: "drag", x: 100, y: 200, x2: 300, y2: 400.5, path.Length: 2 } && drag.path[1][0] == 200
            && drag.path[1][1] == 300, "drag kept with its path");
        Check(Steps("""[{"action":"drag","x":0,"y":0,"x2":1000,"y2":1000}]""")[0].path == null, "path optional");
        Check(Rejected("""[{"action":"drag","x":100,"y":200}]""") == "Invalid drag end", "end required");
        Check(Rejected("""[{"action":"drag","x2":100,"y2":200}]""") == "Invalid position", "start required");
        Check(Rejected("""[{"action":"drag","x":-1,"y":0,"x2":1,"y2":1}]""") == "Invalid position", "start inside 0–1000");
        Check(Rejected("""[{"action":"drag","x":1,"y":1,"x2":1000.5,"y2":1}]""") == "Invalid drag end", "end inside 0–1000");
        Check(Rejected("""[{"action":"drag","x":1,"y":1,"x2":"5","y2":1}]""") == "Invalid drag end", "end must be a number");
        Check(Rejected("""[{"action":"drag","x":1,"y":1,"x2":5,"y2":1,"path":[]}]""") == "Invalid drag path", "empty path rejected");
        Check(Rejected("""[{"action":"drag","x":1,"y":1,"x2":5,"y2":1,"path":[[1,2,3]]}]""") == "Invalid drag path",
            "path point is a pair");
        Check(Rejected("""[{"action":"drag","x":1,"y":1,"x2":5,"y2":1,"path":[[1,1001]]}]""") == "Invalid drag path", "path inside 0–1000");
        Check(Rejected("""[{"action":"drag","x":1,"y":1,"x2":5,"y2":1,"path":[[1,"2"]]}]""") == "Invalid drag path", "path numbers only");
        var points = string.Join(",", Enumerable.Range(0, StepRules.MaxPath).Select(i => $"[{i},{i}]"));
        Check(Steps("""[{"action":"drag","x":1,"y":1,"x2":5,"y2":1,"path":[""" + points + "]}]")[0].path!.Length == 64,
            "64 path points accepted");
        Check(Rejected("""[{"action":"drag","x":1,"y":1,"x2":5,"y2":1,"path":[""" + points + ",[1,1]]}]") == "Invalid drag path",
            "65 path points rejected");
        // Non-finite numbers in memory (never from JSON text) are rejected too.
        Check(Throws(() => StepRules.Validate(StepRules.Nodes([new Step("drag", x: 1, y: 1, x2: double.NaN, y2: 1)]))) &&
            Throws(() => StepRules.Validate(StepRules.Nodes(
                [new Step("drag", x: 1, y: 1, x2: 2, y2: 2, path: [[double.PositiveInfinity, 1]])]))), "non-finite numbers rejected");
        // The step survives the executor's own revalidation (Nodes → Validate).
        var again = StepRules.Validate(StepRules.Nodes([drag]))[0];
        Check(again is { x2: 300, y2: 400.5, path.Length: 2 }, "drag survives revalidation");
        // Guard classification: a drag is reviewed like a click (the confirmation setting decides only the prompt) and mutates the screen.
        Check(StepGuard.NeedsReview(drag) && StepGuard.Mutates(drag), "drag reviewed like a click");
        bool saved = StepGuard.Confirm;
        try
        {
            StepGuard.Confirm = false;
            Check(!StepGuard.RequiresApproval(drag) && StepGuard.NeedsReview(drag), "confirmations off skip only the prompt");
        }
        finally { StepGuard.Confirm = saved; }
        // Only the agent's tool and prompt describe drag; the default tool stays unchanged.
        var tool = AgentGoal.Tool(DesktopCommands.DesktopTool);
        var item = tool["parameters"]!["properties"]!["steps"]!["items"]!;
        Check(item["properties"]!["action"]!["enum"]!.AsArray().Any(a => (string?)a == "drag") && item["properties"]!["x2"] != null
            && item["properties"]!["path"]!["maxItems"]!.GetValue<int>() == 64, "agent tool has drag");
        Check(!DesktopCommands.DesktopTool.ToJsonString().Contains("\"drag\"") && !RealtimeLive.Instructions.Contains("drag presses the left button") && RealtimeLive.Instructions.Contains("interact:"),
            "default tool and prompt unchanged");
        Check(AgentGoal.Instructions(30, 5).Contains("drag presses the left button"), "agent prompt describes drag");
        Check(StepRules.ToPlan(drag).action == "arrastar", "review plan for a drag");
        return Task.CompletedTask;
    }
    static bool Throws(Action body) { try { body(); return false; } catch (InvalidDataException) { return true; } }

    // The executor presses, moves through the interpolated points and releases; the button is always released.
    static async Task DragExecutor()
    {
        var step = Steps("""[{"action":"drag","x":100,"y":100,"x2":300,"y2":100,"path":[[200,200]]}]""");
        var (executor, desktop, reviews) = OperatorSetup();
        await executor.Act(step, false, CancellationToken.None);
        var e = desktop.Events;
        int ask = e.IndexOf("ask"), start = e.IndexOf("drag 100,100"), down = e.IndexOf("down"), up = e.IndexOf("up");
        Check(ask >= 0 && start > ask && down > start && up > down && e.Count(x => x == "down") == 1 && e.Count(x => x == "up") == 1,
            "review → approach the start with input moves (Paint fix) → press → release: " + string.Join(" | ", e));
        var strokes = e.Skip(down + 1).Take(up - down - 1).ToList();
        Check(strokes.All(x => x.StartsWith("drag ", StringComparison.Ordinal)) && strokes.Contains("drag 200,200")
            && strokes[^1] == "drag 300,100" && strokes.Count > 10, "interpolated moves through the path to the end: " + strokes.Count);
        Check(!desktop.Down && reviews.SequenceEqual(["drag"]), "button up and one review");

        // Declined review: nothing pressed or moved.
        (executor, desktop, _) = OperatorSetup(approve: false);
        await Rejects<InvalidOperationException>(() => executor.Act(step, false, CancellationToken.None), "cancelled", "declined drag");
        Check(!desktop.Events.Contains("down")
            && !desktop.Events.Any(x => x.StartsWith("move", StringComparison.Ordinal) || x.StartsWith("drag", StringComparison.Ordinal)),
            "declined drag never presses");

        // The start changed after the review: nothing pressed.
        int reads = 0;
        (executor, desktop, _) = OperatorSetup(patch: (_, _, _) => ++reads < 2);
        await Rejects<PausedException>(() => executor.Act(step, false, CancellationToken.None), "target changed", "changed start");
        Check(!desktop.Events.Contains("down"), "recheck of the start before pressing");

        // A takeover in the middle of the stroke stops it and releases the button.
        (executor, desktop, _) = OperatorSetup();
        desktop.TakeoverAfter = 8 + 3; // 8 input moves approach the start before the press
        await Rejects<PausedException>(() => executor.Act(step, false, CancellationToken.None), "took control", "takeover mid-stroke");
        Check(desktop.Events.Contains("down") && desktop.Events[^1] == "up" && !desktop.Down,
            "takeover releases the button: " + string.Join(" | ", desktop.Events.TakeLast(3)));

        // A failure mid-stroke releases the button.
        (executor, desktop, _) = OperatorSetup();
        desktop.FailAfter = 8 + 2; // after the 8-move approach, inside the stroke
        await Rejects<InvalidOperationException>(() => executor.Act(step, false, CancellationToken.None), "drag failed",
            "failure mid-stroke");
        Check(desktop.Events[^1] == "up" && !desktop.Down, "failure releases the button");

        // Stop (cancellation) mid-stroke releases the button.
        (executor, desktop, _) = OperatorSetup();
        executor.DragPause = 5;
        using var stop = new CancellationTokenSource();
        var running = executor.Act(Steps("""[{"action":"drag","x":0,"y":0,"x2":1000,"y2":1000}]"""), false, stop.Token);
        for (int i = 0; i < 200 && !desktop.Down; i++) await Task.Delay(5);
        stop.Cancel();
        try { await running; } catch (OperationCanceledException) { }
        Check(desktop.Events.Contains("down") && desktop.Events[^1] == "up" && !desktop.Down, "Stop releases the button");

        // Confirmations off: no prompt, the same stroke.
        bool saved = StepGuard.Confirm;
        try
        {
            StepGuard.Confirm = false;
            (executor, desktop, reviews) = OperatorSetup();
            await executor.Act(step, false, CancellationToken.None);
            Check(reviews.Count == 0 && desktop.Events.Contains("down") && desktop.Events[^1] == "up",
                "confirmations off: no review, same stroke");
        }
        finally { StepGuard.Confirm = saved; }
    }
}
