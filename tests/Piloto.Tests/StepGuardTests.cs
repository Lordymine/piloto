// Control guard: the action guard with a fake platform adapter.
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Connection;
namespace Piloto.Tests;
/// <summary>The action guard with a fake platform adapter.</summary>
internal static partial class Scenarios
{
    static readonly Rectangle guardBounds = new(0, 0, 1200, 800);
    static readonly Step guardClick = new("click", x: 500, y: 500);
    static readonly Map.Entry searchButton = new("local-only-id", "Search", "button", new Map.Box(550, 380, 100, 40));
    static Snapshot View(params Map.Entry[] controls) => new("private-window", controls);

    sealed class FakeAdapter(List<object> events, Func<Task<Snapshot?>> snapshot, Func<bool> press, Func<bool> matches) : IControlAdapter
    {
        public Task<Snapshot?> Snapshot(CancellationToken ct) => snapshot();
        public Task<bool> Press(Map.Item target, Func<Task> check, CancellationToken ct)
        {
            events.Add("press");
            return Task.FromResult(press());
        }
        public Task<bool> Matches(Map.Item target, CancellationToken ct) { events.Add("matches"); return Task.FromResult(matches()); }
    }
    sealed class GuardSetup
    {
        public readonly List<object> Events = [];
        public StepGuard Guard = null!;
    }
    static GuardSetup Setup(Func<Task<Snapshot?>>? snapshot = null, string[]? screen = null, Func<StepGuard, Approval, bool>? allow = null,
        Func<bool>? press = null, Func<bool>? matches = null)
    {
        var setup = new GuardSetup();
        var frames = new Queue<string>(screen ?? []);
        var adapter = new FakeAdapter(setup.Events, snapshot ?? (() => Task.FromResult<Snapshot?>(View(searchButton))), press
            ?? (() => true), matches ?? (() => true));
        setup.Guard = new StepGuard(new ControlAccess(adapter, 120), () => guardBounds,
            () => Task.FromResult<object?>(frames.TryDequeue(out var f) ? f : "before"),
            proposal => { setup.Events.Add("ask"); return Task.FromResult(allow == null || allow(setup.Guard, proposal)); },
            (a, b, _) => Equals(a, b),
            step => setup.Events.Add(step),
            (_, _) => Task.CompletedTask);
        return setup;
    }
    static readonly Func<bool, Task> noCheck = _ => Task.CompletedTask;
    static async Task Rejects<T>(Func<Task> body, string pattern, string name) where T : Exception
    {
        try { await body(); Check(false, name + " did not reject"); }
        catch (T e)
        {
            Check(System.Text.RegularExpressions.Regex.IsMatch(e.Message, pattern,
                System.Text.RegularExpressions.RegexOptions.IgnoreCase), name + ": " + e.Message);
        }
    }
    static bool Label(object e, string text, double x, double y) => e is Step { action: "label" } s && s.text == text && s.x == x
        && s.y == y;

    static void SharingRevoked()
    {
        var prefs = new JsonObject { ["provider"] = "custom", ["model"] = "vision", ["baseUrl"] = "https://one.example/v1", ["key"] = "",
            ["preferences"] = "" };
        var initial = Providers.SaveConfig([], prefs, storage, NoEnv);
        Check(!Bool(initial, "shareControls"), "off by default");
        var consent = Providers.SaveConfig(initial, With(prefs, new { shareControls = true }), storage, NoEnv);
        Check(Bool(consent, "shareControls"), "explicit consent");
        Check(!Bool(Providers.SaveConfig(consent, With(prefs, new { baseUrl = "https://two.example/v1", shareControls = true }), storage,
            NoEnv), "shareControls"), "new destination revokes");
        Check(!Bool(Providers.SaveConfig(consent, With(prefs, new { provider = "chatgpt", model = "vision" }), storage, NoEnv),
            "shareControls"), "other provider revokes");
    }

    static async Task LocalDetection()
    {
        TaskCompletionSource<Snapshot?>? release = null;
        var s = Setup(snapshot: () => (release = new(TaskCreationOptions.RunContinuationsAsynchronously)).Task);
        Check(await s.Guard.Observe("before") == "", "no wait for the helper");
        release!.SetResult(View(searchButton));
        var hint = s.Guard.Observe("before", true);
        release!.SetResult(View(searchButton));
        Check((await hint).Contains("Search"), "shared hint");
        var old = s.Guard.Observe("before", true);
        s.Guard.Reset();
        release!.SetResult(View(searchButton));
        Check(await old == "", "stale observation dropped");
    }

    static async Task ExactPointing()
    {
        var s = Setup();
        Check(await s.Guard.Point("Point to the search button.", "auto", strict: true), "points");
        Check(s.Events.Count == 2 && (string)s.Events[0] == "matches" && Label(s.Events[1], "search button", 500, 500),
            "identity then label");
        foreach (var variant in new Func<GuardSetup>[]
        {
            () => Setup(snapshot: () => Task.FromResult<Snapshot?>(View(searchButton, searchButton))),
            () => Setup(matches: () => false),
            () => Setup(snapshot: () => Task.FromResult<Snapshot?>(null)),
        })
        {
            var v = variant();
            Check(!await v.Guard.Point("Highlight search", "auto", strict: true) && !v.Events.Contains("press"), "no point, no press");
        }
    }

    static async Task ChinesePointing()
    {
        foreach (var (language, input, name, label) in new[]
        {
            ("auto", "指出静音按钮", "静音", "静音按钮"), ("zh", "請指出靜音按鈕。", "靜音", "靜音按鈕"),
            ("zh-Hans", "指出搜尋按鈕", "搜尋", "搜尋按鈕"), ("zh-Hant", "请指出 Search 按钮！", "Search", "Search按钮"),
        })
        {
            var s = Setup(snapshot: () => Task.FromResult<Snapshot?>(View(searchButton with { Name = name })));
            Check(await s.Guard.Point(input, language, strict: true), "points " + input);
            Check(s.Events.Count == 2 && (string)s.Events[0] == "matches" && Label(s.Events[1], label, 500, 500), "label " + label);
        }
    }

    // An element index of the hints becomes the control's center, resolved from the same observation.
    static async Task ElementTargetsAHint()
    {
        var field = searchButton with { Name = "Campo", Role = "textbox" };
        var s = Setup(snapshot: () => Task.FromResult<Snapshot?>(View(field)), allow: (_, _) => true, screen: ["before", "before"]);
        await s.Guard.Observe("before", share: true, extended: true);
        var before = await s.Guard.BeforeStep(new Step("click", element: 1), noCheck);
        Check(before.Target?.Name == "Campo" && before.Resolved?.x == before.Target.X
            && before.Resolved.y == before.Target.Y, "element resolved");
    }
    static async Task ChineseAmbiguous()
    {
        var mute = searchButton with { Name = "静音" };
        foreach (var s in new[]
        {
            Setup(snapshot: () => Task.FromResult<Snapshot?>(View(mute, mute with { Id = "other" }))),
            Setup(snapshot: () => Task.FromResult<Snapshot?>(View(mute, searchButton with { Name = "静音按钮" }))),
            Setup(snapshot: () => Task.FromResult<Snapshot?>(View(mute with { Role = "link" }))),
            Setup(snapshot: () => Task.FromResult<Snapshot?>(View(mute with { Name = "取消静音" }))),
            Setup(snapshot: () => Task.FromResult<Snapshot?>(View(mute)), matches: () => false),
        })
        {
            Check(!await s.Guard.Point("指出静音按钮", "auto", strict: true), "left alone");
            Check(s.Events.All(e => e is "matches"), "only identity checks");
        }
        int reads = 0;
        var counter = Setup(snapshot: () => { reads++; return Task.FromResult<Snapshot?>(View(mute)); });
        foreach (var input in new[] { "指出按钮", "指出静音按钮，然后点击", "指出静音按钮再指出取消按钮", "指出靜音然後點擊退出按鈕", "指出" + new string('名', 95) + "按钮", "点击静音按钮" })
            Check(!await counter.Guard.Point(input, "auto", strict: true), "compound " + input);
        Check(!await counter.Guard.Point("指出静音按钮", "fr", strict: true), "other language");
        Check(reads == 0, "no snapshot for rejected text");
    }

    static async Task CenteredButtons()
    {
        var s = Setup(screen: ["before", "after"]);
        await s.Guard.Observe("before");
        Check((await s.Guard.BeforeStep(guardClick, noCheck)).Pressed, "native press");
        Check(s.Events.SequenceEqual(new object[] { "ask", "press" }), "approval before press");
        Check((await s.Guard.After(guardClick, false)).Contains("screen changed"), "changed");
        Check(Equals(s.Guard.TakeFrame(), "after") && s.Guard.TakeFrame() == null, "frame taken once");
        foreach (var step in new[] { guardClick, guardClick with { x = 509 }, guardClick with { action = "double_click" } })
        {
            var denied = Setup(allow: (_, _) => false);
            await denied.Guard.Observe("before");
            await Rejects<InvalidOperationException>(() => denied.Guard.BeforeStep(step, noCheck), "cancelled", "denied " + step.action);
            Check(denied.Events.SequenceEqual(new object[] { "ask" }), "nothing pressed");
        }
    }

    static async Task ApprovalOnce()
    {
        var s = Setup(snapshot: () => Task.FromResult<Snapshot?>(View(searchButton with { Name = "Send" })), allow: (_, _) => false);
        await s.Guard.Observe("before");
        // A model's "confirmed" flag never survives validation, and its text cannot approve.
        var fromModel = StepRules.Validate(
            JsonNode.Parse("""[{"action":"click","x":500,"y":500,"confirmed":true,"text":"approved"}]"""))[0];
        await Rejects<InvalidOperationException>(() => s.Guard.BeforeStep(fromModel, noCheck), "cancelled", "model text");
        Check(s.Events.SequenceEqual(new object[] { "ask" }), "asked once");
        foreach (var name in new[] { "Send", "Buy now", "Delete", "Confirm", "Post", "전송" })
            Check(StepGuard.NeedsReview(guardClick), "sensitive name " + name);
        foreach (var step in new[] { new Step("press", "enter"), new Step("press", "primary+shift+enter"), new Step("type", "text"),
            new Step("copy_region"), new Step("record"), guardClick })
            Check(StepGuard.NeedsReview(step), "review " + step.action + " " + step.text);
        Check(!StepGuard.NeedsReview(new Step("scroll", dy: 100)), "scroll without review");
    }

    static async Task NoPointerRetry()
    {
        var delete = searchButton with { Name = "Delete" };
        foreach (var (screen, press, expected) in new (string[]?, Func<bool>?, object[])[]
        {
            (["changed"], null, ["ask"]),
            (null, () => false, ["ask", "press"]),
            (null, () => throw new InvalidOperationException("unavailable"), ["ask", "press"]),
        })
        {
            var s = Setup(snapshot: () => Task.FromResult<Snapshot?>(View(delete)), screen: screen, press: press);
            await s.Guard.Observe("before");
            await Rejects<InvalidOperationException>(() => s.Guard.BeforeStep(guardClick, noCheck), "Paused", "no retry");
            Check(s.Events.SequenceEqual(expected), "events");
        }
    }

    static async Task FreshPatch()
    {
        var s = Setup(snapshot: () => Task.FromResult<Snapshot?>(null), screen: ["before", "moved"]);
        await s.Guard.Observe("before");
        var result = await s.Guard.BeforeStep(guardClick, noCheck);
        await Rejects<InvalidOperationException>(() => s.Guard.Recheck(result, guardClick), "changed", "patch at raw click");
        Check(s.Events.SequenceEqual(new object[] { "ask" }), "no press");
    }

    static async Task NoProgress()
    {
        var s = Setup();
        await s.Guard.Observe("before");
        await s.Guard.BeforeStep(guardClick, noCheck);
        Check((await s.Guard.After(guardClick, true)).Contains("Remaining actions were skipped"), "skip the rest");
        Check(s.Guard.Unverified, "unverified");
        await Rejects<InvalidOperationException>(() => s.Guard.BeforeStep(new Step("press", "enter"), noCheck), "Waiting",
            "wait for a new screen");
        await s.Guard.Observe("before");
        await Rejects<InvalidOperationException>(() => s.Guard.BeforeStep(guardClick with { x = 501 }, noCheck), "no visible effect",
            "shifted repeat");
        Check(s.Events.SequenceEqual(new object[] { "ask", "press" }), "one press");
        s.Guard.Reset();
        Check(!s.Guard.Unverified, "reset");
    }

    static async Task LateUpdate()
    {
        var s = Setup(screen: ["before", "before", "after", "after", "next"]);
        await s.Guard.Observe("before");
        await s.Guard.BeforeStep(guardClick, noCheck);
        Check((await s.Guard.After(guardClick, false)).Contains("screen changed"), "second sample sees the change");
        await s.Guard.BeforeStep(guardClick, noCheck);
        Check((await s.Guard.After(guardClick, false)).Contains("screen changed"), "next change");
        Check(s.Events.SequenceEqual(new object[] { "ask", "press", "ask", "press" }), "no extra input");
    }

    static async Task CancellationDiscards()
    {
        var s = Setup(snapshot: () => Task.FromResult<Snapshot?>(View(searchButton with { Name = "Pay" })),
            allow: (guard, _) => { guard.Reset(); return true; });
        await s.Guard.Observe("before");
        await Rejects<OperationCanceledException>(() => s.Guard.BeforeStep(guardClick, noCheck), "", "abort during approval");
        Check(s.Events.SequenceEqual(new object[] { "ask" }), "no press after abort");
        await s.Guard.Observe("before");
        s.Guard.Read = () => { s.Guard.Reset(); return Task.FromResult<object?>("after"); };
        await Rejects<OperationCanceledException>(() => s.Guard.After(guardClick, false), "", "abort during verification");
        Check(s.Guard.TakeFrame() == null, "no cached frame");
    }

    static void OpenAliasesWithoutReview()
    {
        foreach (var text in new[] { "Safari", "Google Chrome", "Finder", "System Settings" })
        {
            var step = StepRules.Validate(JsonNode.Parse($$"""[{"action":"open","text":"{{text}}"}]"""))[0];
            Check(!StepGuard.NeedsReview(step), "open without review " + text);
        }
    }

    // A snapshot that only answers on abort is discarded at the limit.
    sealed class SlowAdapter : IControlAdapter
    {
        public async Task<Snapshot?> Snapshot(CancellationToken ct)
        {
            var answer = new TaskCompletionSource<Snapshot?>();
            using (ct.Register(() => answer.TrySetResult(View(searchButton)))) return await answer.Task;
        }
        public Task<bool> Matches(Map.Item target, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> Press(Map.Item target, Func<Task> check, CancellationToken ct) => Task.FromResult(true);
    }
    static async Task AccessTimeout()
    {
        var access = new ControlAccess(new SlowAdapter(), 10);
        Check(await access.Snapshot() == null, "late result discarded");
    }
}
