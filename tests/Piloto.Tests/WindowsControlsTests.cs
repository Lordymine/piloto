// Windows controls, without UI Automation calls: the test drives both sides of the helper handshake.
using System.Text.Json.Nodes;
using Piloto.Actions;
namespace Piloto.Tests;
/// <summary>Windows controls, without UI Automation: the test drives both sides of the helper handshake.</summary>
internal static partial class Scenarios
{
    static readonly string uiaWindow = new('a', 64);
    static readonly Map.Entry uiaControl = new(new string('b', 64), "Save '日本語' $(example)", "button", new Map.Box(-279.5, 50, 101, 37));
    static readonly Map.Item uiaTarget = new(uiaWindow, uiaControl, uiaControl.Name, default, 0, 0);
    static JsonObject ControlJson(Map.Entry c, object? changes = null)
    {
        var o = new JsonObject { ["id"] = c.Id, ["role"] = c.Role, ["name"] = c.Name, ["x"] = c.Area.X, ["y"] = c.Area.Y,
            ["width"] = c.Area.Width, ["height"] = c.Area.Height };
        return changes == null ? o : With(o, changes);
    }
    static JsonObject SnapshotJson(params JsonNode[] controls) => new() { ["window"] = uiaWindow, ["controls"] = new JsonArray(controls) };

    sealed class Bridge : IHelperChild
    {
        public event Action<byte[]>? Data;
        public event Action<int>? Closed;
        internal readonly List<string> Lines = [];
        internal HelperCommand? Command;
        internal bool Killed;
        internal readonly WindowsControls Adapter;
        internal Bridge() => Adapter = new WindowsControls(command => { Command = command; return this; });
        public void Write(string text) => Lines.Add(text.Trim());
        public void End(string text) => Write(text);
        public void Kill() => Killed = true;
        internal void Close(int code = 0) => Closed?.Invoke(code);
        internal void Raw(string text) => Data?.Invoke(System.Text.Encoding.UTF8.GetBytes(text));
        // Split the reply inside the bytes of a multi-byte character.
        internal void Send(JsonNode? value)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(
                (value?.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder =
                System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) ?? "null") + "\r\n");
            int split = Math.Max(1, bytes.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes("日")) + 1);
            Data?.Invoke(bytes[..split]);
            Data?.Invoke(bytes[split..]);
        }
    }
    static async Task Settle() { for (int i = 0; i < 5; i++) await Task.Yield(); await Task.Delay(20); }

    static async Task UiaVisibleMetadata()
    {
        var child = new Bridge();
        var result = child.Adapter.Snapshot(CancellationToken.None);
        var command = child.Command!;
        Check(command.WindowsHide && !command.Shell, "hidden helper without a shell");
        Check(command.File == Environment.ProcessPath, "this executable as the helper");
        Check(command.Args.Contains("--uia") && !string.Join(" ", command.Args).Contains(uiaControl.Name), "fixed helper command");
        Check(!command.Env.ContainsKey("OPENAI_API_KEY") && !command.Env.ContainsKey("PILOTO_CUSTOM_API_KEY")
            && !command.Env.ContainsKey("GROQ_API_KEY"), "no provider keys");
        Check(child.Lines.SequenceEqual([new JsonObject { ["self"] = Environment.ProcessId }.ToJsonString()]), "snapshot request");
        child.Send(new JsonObject
        {
            ["window"] = uiaWindow, ["title"] = "Window title", ["field"] = "typed",
            ["controls"] = new JsonArray(
                ControlJson(uiaControl, new { value = "private", help = "unneeded" }), ControlJson(uiaControl, new { role = "edit" }),
                ControlJson(uiaControl, new { name = "Password" }), ControlJson(uiaControl, new { name = "token: 123456" }),
                ControlJson(uiaControl, new { name = "person@example.com" }), ControlJson(uiaControl, new { name = new string('A', 80) }),
                ControlJson(uiaControl, new { width = 0 }), ControlJson(uiaControl, new { x = "0" }),
                    ControlJson(uiaControl, new { id = "" })),
        });
        await Settle();
        child.Close();
        var snapshot = await result;
        Check(snapshot != null && snapshot.Window == uiaWindow && snapshot.Controls.SequenceEqual([uiaControl])
            && snapshot.Field == "typed", "only visible metadata");
    }

    static async Task UiaComparesEntireControl()
    {
        var probe = new Bridge();
        var at = new Point(-260, 59);
        var query = probe.Adapter.FieldAt(at, CancellationToken.None);
        var request = JsonNode.Parse(probe.Lines.Single())!;
        Check((bool)request["visibleField"]! && (int)request["x"]! == at.X && (int)request["y"]! == at.Y &&
            request["set"] == null, "probe only requested point");
        var field = uiaControl with { Role = "textbox" };
        probe.Send(SnapshotJson(ControlJson(field)));
        await Settle();
        probe.Close();
        Check((await query)?.Controls.Single() == field, "visible field found");
        var moved = new Bridge();
        var write = moved.Adapter.SetValue(uiaTarget with { Target = field, VisiblePoint = at }, "private text", CancellationToken.None);
        var approval = JsonNode.Parse(moved.Lines.Single())!;
        Check((int)approval["x"]! == at.X && (int)approval["y"]! == at.Y &&
            !moved.Lines.Single().Contains("private text"), "same point before value");
        moved.Send(SnapshotJson(ControlJson(field, new { x = -240 })));
        await Settle();
        moved.Close();
        Check(!await write && moved.Lines.Count == 1, "changed field gets no value");

        foreach (var method in new[] { "matches", "press" })
        {
            var child = new Bridge();
            // The check may run on another thread as soon as the reply is read: an invoke already
            // written is only valid if the check ran first.
            bool checkedTarget = false;
            var result = method == "press" ? child.Adapter.Press(uiaTarget, () => { checkedTarget = true; return Task.CompletedTask; }, CancellationToken.None)
                : child.Adapter.Matches(uiaTarget, CancellationToken.None);
            Check(JsonNode.DeepEquals(JsonNode.Parse(child.Lines.Single()),
                new JsonObject { ["self"] = Environment.ProcessId, ["window"] = uiaWindow, ["x"] = -229, ["y"] = 68,
                ["press"] = method == "press" }), "exact probe request " + method);
            Check(!string.Join(" ", child.Command!.Args).Contains(uiaControl.Name), "name never on the command line");
            child.Send(SnapshotJson(ControlJson(uiaControl)));
            if (method == "press") Check(child.Lines.Count == 1 || checkedTarget, "no invoke before the check");
            await Settle();
            if (method == "press")
            {
                Check(child.Lines.Skip(1).SequenceEqual(["invoke"]), "invoke after the check");
                child.Send(JsonValue.Create(true));
            }
            else Check(child.Lines.Count == 1, "matches never invokes");
            await Settle();
            child.Close();
            Check(await result, "acknowledged " + method);
        }
    }

    static readonly Map.Entry uiaField = new(new string('c', 64), "Campo", "textbox", new Map.Box(100, 200, 200, 30));
    static readonly Map.Item uiaFieldTarget = new(uiaWindow, uiaField, uiaField.Name, default, 200, 215);
    static readonly Map.Entry uiaCheck = new(new string('d', 64), "Marcar", "checkbox", new Map.Box(10, 20, 120, 24));
    static readonly Map.Item uiaCheckTarget = new(uiaWindow, uiaCheck, uiaCheck.Name, default, 70, 32);

    // A value write: the target is read first, then the value is sent only after the check.
    static async Task UiaWritesAValue()
    {
        var child = new Bridge();
        var result = child.Adapter.SetValue(uiaFieldTarget, "olá", CancellationToken.None);
        Check(JsonNode.DeepEquals(JsonNode.Parse(child.Lines.Single()),
            new JsonObject { ["self"] = Environment.ProcessId, ["window"] = uiaWindow, ["x"] = 200, ["y"] = 215,
                ["press"] = false, ["field"] = true, ["set"] = true }), "set value request");
        child.Send(SnapshotJson(ControlJson(uiaField)));
        await Settle();
        Check(child.Lines.Skip(1).SequenceEqual([new JsonObject { ["set"] = "olá" }.ToJsonString()]), "value after the check");
        child.Send(JsonValue.Create(true));
        await Settle();
        child.Close();
        Check(await result, "value acknowledged");
    }

    // A toggle: the same read first, then the toggle line.
    static async Task UiaTogglesAControl()
    {
        var child = new Bridge();
        var result = child.Adapter.Toggle(uiaCheckTarget, () => Task.CompletedTask, CancellationToken.None);
        Check(JsonNode.DeepEquals(JsonNode.Parse(child.Lines.Single()),
            new JsonObject { ["self"] = Environment.ProcessId, ["window"] = uiaWindow, ["x"] = 70, ["y"] = 32,
                ["press"] = false, ["toggle"] = true, ["act"] = "toggle" }), "toggle request");
        child.Send(SnapshotJson(ControlJson(uiaCheck)));
        await Settle();
        Check(child.Lines.Skip(1).SequenceEqual(["toggle"]), "toggle after the check");
        child.Send(JsonValue.Create(true));
        await Settle();
        child.Close();
        Check(await result, "toggle acknowledged");
    }

    // A control read: one reply, no second phase.
    static async Task UiaReadsAControl()
    {
        var child = new Bridge();
        var result = child.Adapter.Element(uiaFieldTarget, CancellationToken.None);
        Check(JsonNode.DeepEquals(JsonNode.Parse(child.Lines.Single()),
            new JsonObject { ["self"] = Environment.ProcessId, ["window"] = uiaWindow, ["x"] = 200, ["y"] = 215,
                ["press"] = false, ["field"] = true, ["read"] = true }), "read request");
        child.Send(new JsonObject { ["window"] = uiaWindow, ["controls"] = new JsonArray(ControlJson(uiaField)),
            ["field"] = "conteúdo", ["document"] = "texto longo" });
        await Settle();
        child.Close();
        var info = await result;
        Check(info is { Role: "textbox", Name: "Campo", Value: "conteúdo", Text: "texto longo" }, "element read");
    }

    static async Task UiaRejectsStale()
    {
        var responses = new List<JsonObject>
        {
            new() { ["window"] = new string('f', 64), ["controls"] = new JsonArray(ControlJson(uiaControl)) },
            SnapshotJson(), SnapshotJson(ControlJson(uiaControl), ControlJson(uiaControl)),
        };
        foreach (var change in new object[] { new { id = new string('c', 64) }, new { role = "link" }, new { name = "Save" }, new { x = 0 },
            new { y = 0 }, new { width = 2 }, new { height = 2 } })
            responses.Add(SnapshotJson(ControlJson(uiaControl, change)));
        foreach (var response in responses)
        {
            var child = new Bridge();
            var result = child.Adapter.Press(uiaTarget, () => Task.CompletedTask, CancellationToken.None);
            child.Send(response);
            await Settle();
            child.Close();
            Check(!await result && child.Lines.Count == 1, "stale hit rejected");
        }
    }

    static async Task UiaNeverPressesNonButtons()
    {
        foreach (var role in new[] { "link", "tab", "menuitem", "radio", "switch", "checkbox", "edit" })
        {
            var child = new Bridge();
            Check(!await child.Adapter.Press(uiaTarget with { Target = uiaControl with { Role = role } }, () => Task.CompletedTask,
                CancellationToken.None) && child.Command == null, "no helper for " + role);
        }
        foreach (var (reply, code) in new (JsonNode?, int)[] { (JsonValue.Create(false), 0), (JsonValue.Create("true"), 0),
            (JsonValue.Create(true), 1), (null, 0) })
        {
            var child = new Bridge();
            var result = child.Adapter.Press(uiaTarget, () => Task.CompletedTask, CancellationToken.None);
            child.Send(SnapshotJson(ControlJson(uiaControl)));
            await Settle();
            if (reply != null) { child.Send(reply); await Settle(); }
            child.Close(code);
            Check(!await result && child.Lines.Skip(1).SequenceEqual(["invoke"]), "uncertain invocation " + reply + " " + code);
        }
    }

    static async Task UiaMalformed()
    {
        foreach (var payload in new[] { "no JSON", new string('x', 98_305),
            SnapshotJson(ControlJson(uiaControl), ControlJson(uiaControl)).ToJsonString(),
            new JsonObject { ["window"] = uiaWindow, ["controls"] = new JsonArray(Enumerable.Repeat<JsonNode?>(null, 97).ToArray())
                }.ToJsonString() })
        {
            var child = new Bridge();
            var result = child.Adapter.Snapshot(CancellationToken.None);
            child.Raw(payload + "\n");
            await Settle();
            child.Close();
            Check(await result == null, "malformed snapshot suppressed");
        }
    }

    static async Task UiaKillsCancelled()
    {
        var child = new Bridge();
        using var controller = new CancellationTokenSource();
        var result = child.Adapter.Press(uiaTarget, () => Task.CompletedTask, controller.Token);
        controller.Cancel();
        child.Send(SnapshotJson(ControlJson(uiaControl)));
        Check(!await result && child.Killed && child.Lines.Count == 1, "cancelled probe killed");
        var fresh = new Bridge();
        Check(await fresh.Adapter.Snapshot(controller.Token) == null && fresh.Command == null, "no helper after cancellation");
    }

    static async Task UiaBounded()
    {
        var child = new Bridge();
        var result = child.Adapter.Matches(uiaTarget, CancellationToken.None);
        await Task.Delay(1999);
        Check(child.Killed && !await result, "unresponsive helper killed");
    }

    // The fixed UIA script works offline: the real helper reads a request and answers
    // through both pipes, stopping before the first desktop call.
    static async Task UiaHelperOffline()
    {
        // The test runs outside the app: the helper is the app's own executable, copied next to the tests.
        var command = new HelperCommand(Path.Combine(AppContext.BaseDirectory, "Piloto.exe"), ["--uia", "--dry-run"],
            WindowsControls.ProcessChild.HelperEnvironment(), true, false);
        var child = WindowsControls.ProcessChild.Start(command);
        var output = new System.Text.StringBuilder();
        var closed = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        child.Data += chunk => { lock (output) output.Append(System.Text.Encoding.UTF8.GetString(chunk)); };
        child.Closed += code => closed.TrySetResult(code);
        child.End(new JsonObject { ["self"] = Environment.ProcessId }.ToJsonString() + "\n");
        int exit = await closed.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Check(exit == 0 && output.ToString().Trim() == "ActiveWindow:" + Environment.ProcessId, "helper round trip: " + output);
    }

    static async Task UiaTakeoverBeforeInvoke()
    {
        var child = new Bridge();
        int checks = 0;
        var result = child.Adapter.Press(uiaTarget, () => { checks++; throw new InvalidOperationException("User moved the pointer"); },
            CancellationToken.None);
        Check(checks == 0, "no check before the helper answers");
        child.Send(SnapshotJson(ControlJson(uiaControl)));
        Check(!await result && checks == 1 && child.Lines.Count == 1, "takeover stops the invoke");
    }

    static async Task UiaCancelDuringCheck()
    {
        var child = new Bridge();
        using var controller = new CancellationTokenSource();
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var result = child.Adapter.Press(uiaTarget, () => pending.Task, controller.Token);
        child.Send(SnapshotJson(ControlJson(uiaControl)));
        await Settle();
        Check(child.Lines.Count == 1, "waiting for the check");
        controller.Cancel();
        pending.SetResult();
        Check(!await result && child.Lines.Count == 1, "no invoke after cancellation");
    }
}
