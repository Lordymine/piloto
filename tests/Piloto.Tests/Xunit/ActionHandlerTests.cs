// Every action of the desktop tool is one StepHandler registered in ActionDispatcher. These tests tie the
// registry to what StepRules accepts, and the handlers' guard policy to the rules StepGuard had before the handlers.
using System.Text.Json.Nodes;
using Piloto.Actions;
using Xunit;
namespace Piloto.Tests;
/// <summary>
/// Every action of the desktop tool is a StepHandler of the ActionDispatcher, tied to what StepRules accepts and to the
/// earlier guard policy.
/// </summary>
public sealed class ActionHandlerTests
{
    // The tool's actions: the 17 original ones plus the added tools.
    static readonly string[] Expected =
        ["open", "move", "click", "double_click", "right_click", "set_value", "toggle", "read_control", "zoom", "scroll", "press", "type", "paste", "label", "box", "line", "copy_region", "record",
            "wait", "drag", "window", "volume", "fetch", "read_file", "write_file", "remember", "forget", "web_search", "clipboard", "focus_window", "open_url", "edit_file", "find_files", "search_text", "render", "browser", "open_path", "download", "mcp", "delegate", "board", "append_text"];

    // Names StepRules must refuse: other producers' steps (answer, explicar), legacy plans, near misses.
    static readonly string[] Unknown = ["answer", "explicar", "clicar", "Click", "CLICK", "click ", "drag_drop", "doubleclick", "",
        "volume_up"];

    // One valid step of each action, as a model would send it.
    static readonly Dictionary<string, string> Minimal = new()
    {
        ["open"] = """{"action":"open","text":"calculator"}""",
        ["move"] = """{"action":"move","x":10,"y":10}""",
        ["click"] = """{"action":"click","x":10,"y":10}""",
        ["double_click"] = """{"action":"double_click","x":10,"y":10}""",
        ["right_click"] = """{"action":"right_click","x":10,"y":10}""",
        ["append_text"] = """{"action":"append_text","x":10,"y":10,"text":" ok"}""",
        ["set_value"] = """{"action":"set_value","x":10,"y":10,"text":"olá"}""",
        ["toggle"] = """{"action":"toggle","x":10,"y":10}""",
        ["read_control"] = """{"action":"read_control","x":10,"y":10}""",
        ["zoom"] = """{"action":"zoom","x":10,"y":10,"w":20,"h":20}""",
        ["scroll"] = """{"action":"scroll","dy":300}""",
        ["press"] = """{"action":"press","text":"enter"}""",
        ["type"] = """{"action":"type","text":"olá"}""",
        ["paste"] = """{"action":"paste","text":"olá"}""",
        ["label"] = """{"action":"label","text":"aqui","x":10,"y":10}""",
        ["box"] = """{"action":"box","x":10,"y":10,"w":20,"h":20}""",
        ["line"] = """{"action":"line","x":10,"y":10,"w":20,"h":20}""",
        ["copy_region"] = """{"action":"copy_region","x":10,"y":10,"w":20,"h":20}""",
        ["record"] = """{"action":"record","seconds":3}""",
        ["wait"] = """{"action":"wait"}""",
        ["drag"] = """{"action":"drag","x":10,"y":10,"x2":50,"y2":50}""",
        ["window"] = """{"action":"window","text":"maximize"}""",
        ["volume"] = """{"action":"volume","target":"master","level":30}""",
        ["fetch"] = """{"action":"fetch","text":"https://example.com"}""",
        ["read_file"] = """{"action":"read_file","text":"C:\\Windows\\win.ini"}""",
        ["write_file"] = """{"action":"write_file","text":"{\"path\":\"C:\\\\temp\\\\a.txt\",\"content\":\"hi\"}"}""",
        ["remember"] = """{"action":"remember","text":"prefiro respostas curtas"}""",
        ["forget"] = """{"action":"forget","text":"prefiro respostas curtas"}""",
        ["web_search"] = """{"action":"web_search","text":"clima em são paulo"}""",
        ["clipboard"] = """{"action":"clipboard","text":"olá"}""",
        ["focus_window"] = """{"action":"focus_window","text":"Chrome"}""",
        ["open_url"] = """{"action":"open_url","text":"https://example.com"}""",
        ["edit_file"] = """{"action":"edit_file","text":"{\"path\":\"C:\\\\temp\\\\a.txt\",\"old\":\"a\",\"new\":\"b\"}"}""",
        ["find_files"] = """{"action":"find_files","text":"{\"path\":\"C:\\\\temp\",\"pattern\":\"*.cs\"}"}""",
        ["search_text"] = """{"action":"search_text","text":"{\"path\":\"C:\\\\temp\",\"query\":\"TODO\"}"}""",
        ["render"] = """{"action":"render","text":"https://example.com"}""",
        ["browser"] = """{"action":"browser","text":"{\"url\":\"https://example.com\"}"}""",
        ["open_path"] = """{"action":"open_path","text":"C:\\Windows\\win.ini"}""",
        ["download"] = """{"action":"download","text":"{\"url\":\"https://example.com/a\",\"path\":\"C:\\\\temp\\\\a.bin\"}"}""",
        ["mcp"] = """{"action":"mcp","text":"{\"list\":true}"}""",
        ["board"] = """{"action":"board","text":"tic_tac_toe"}""",
        ["delegate"] = """{"action":"delegate","text":"resuma https://example.com"}""",
    };

    static bool Accepted(string action)
    {
        var batch = new JsonArray(new JsonObject { ["action"] = action });
        try { StepRules.Validate(batch, _ => false); return true; }
        catch (InvalidDataException e) when (e.Message != "Unsupported action") { return true; }
        catch (InvalidDataException) { return false; }
    }

    /// <summary>Background append needs an explicit point and never accepts a hidden terminator.</summary>
    [Fact]
    public void AppendRequiresVisiblePoint()
    {
        foreach (var sample in new[]
        {
            new JsonObject { ["action"] = "append_text", ["element"] = 1, ["text"] = "ok" },
            new JsonObject { ["action"] = "append_text", ["x"] = 50, ["text"] = "ok" },
            new JsonObject { ["action"] = "append_text", ["x"] = 50, ["y"] = 50, ["text"] = "a\0b" }
        })
            Assert.Throws<InvalidDataException>(() => StepRules.Validate(new JsonArray(sample)));
        var step = StepRules.Validate(JsonNode.Parse("""[{"action":"append_text","x":20,"y":90,"text":" + café"}]""")).Single();
        Assert.Equal(" + café", step.text);
        Assert.Equal("acrescentar", StepRules.ToPlan(step).action);
    }

    /// <summary>The handler registry and StepRules accept exactly the same actions, with one handler per action.</summary>
    [Fact]
    public void EveryAcceptedActionHasOneHandlerAndViceVersa()
    {
        Assert.Equal(Expected, ActionDispatcher.Actions);
        Assert.Equal(ActionDispatcher.Actions, StepRules.Actions);
        Assert.Equal(ActionDispatcher.Handlers.Count,
            ActionDispatcher.Handlers.Select(h => h.Action).Distinct(StringComparer.Ordinal).Count());
        foreach (var name in Expected.Concat(Unknown))
        {
            var handler = ActionDispatcher.Find(name);
            Assert.True(
                Accepted(
                name) == (handler != null), $"{name}: accepted by StepRules = {Accepted(name)}, handler = " +
                $"{handler?.GetType().Name ?? "none"}");
            if (handler != null) Assert.Equal(name, handler.Action);
        }
    }

    /// <summary>Every handler validates the minimal step of its action and the dispatcher returns it; answer has no handler.</summary>
    [Fact]
    public void EveryHandlerValidatesAndDispatchesItsOwnAction()
    {
        foreach (var handler in ActionDispatcher.Handlers)
        {
            Assert.True(Minimal.ContainsKey(handler.Action), "no minimal step for " + handler.Action);
            var steps = StepRules.Validate(JsonNode.Parse("[" + Minimal[handler.Action] + "]"), _ => false);
            Assert.Equal(handler.Action, Assert.Single(steps).action);
            Assert.Same(handler, ActionDispatcher.For(steps[0]));
        }
        Assert.Throws<InvalidDataException>(() => ActionDispatcher.For(new Step("answer", "texto")));
    }

    /// <summary>
    /// Each handler's review, mutation, control check first and on-screen target are the StepGuard rules from before the handlers.
    /// </summary>
    [Fact]
    public void GuardPolicyIsTheOneBeforeHandlers()
    {
        // The StepGuard rules before the handlers, action by action (NeedsReview, Mutates) and the executor's lists (the
        // takeover check first; the click family's screen target).
        string[] reviewed = ["click", "double_click", "right_click", "set_value", "append_text", "toggle", "drag", "record", "copy_region", "type", "paste", "read_file", "find_files", "search_text", "write_file", "edit_file",
            "remember", "forget", "open_path", "download", "mcp"];
        string[] mutating = ["click", "double_click", "right_click", "set_value", "append_text", "toggle", "type", "paste", "press", "scroll", "open", "drag", "window"];
        string[] noCheckFirst = ["label", "line", "box", "zoom", "open", "record", "fetch", "read_file", "write_file", "remember", "forget", "web_search", "clipboard", "focus_window", "open_url", "edit_file", "find_files", "search_text", "render", "browser", "open_path", "download", "mcp", "delegate", "board"];
        foreach (var handler in ActionDispatcher.Handlers)
        {
            var step = new Step(handler.Action, handler.Action == "press" ? "alt+f5" : "x");
            bool review = reviewed.Contains(handler.Action) || handler.Action == "press";
            Assert.True(StepGuard.NeedsReview(step) == review, "review " + handler.Action);
            Assert.True(StepGuard.Mutates(step) == mutating.Contains(handler.Action), "mutates " + handler.Action);
            Assert.True(handler.ChecksControlFirst == !noCheckFirst.Contains(handler.Action), "check first " + handler.Action);
            Assert.True(handler.HasScreenTarget == (handler.Action.Contains("click", StringComparison.Ordinal)
                || handler.Action is "set_value" or "append_text" or "toggle" or "read_control"), "screen target " + handler.Action);
        }
        Assert.False(StepGuard.NeedsReview(new Step("window", "maximize")));
        Assert.True(StepGuard.NeedsReview(new Step("window", "close")));
        Assert.False(StepGuard.NeedsReview(new Step("press", "alt+f4")));
        Assert.False(StepGuard.NeedsReview(new Step("press", "playpause")));
        Assert.False(StepGuard.NeedsReview(new Step("answer", "x")) || StepGuard.Mutates(new Step("answer", "x")));
    }

    /// <summary>An element index of the hints replaces the position; an index outside 1–80 is refused.</summary>
    [Fact]
    public void AnElementReplacesThePosition()
    {
        var step = Assert.Single(StepRules.Validate(JsonNode.Parse("""[{"action":"click","element":3}]"""), _ => false));
        Assert.Equal(3, step.element);
        Assert.Null(step.x);
        Assert.Throws<InvalidDataException>(() => StepRules.Validate(JsonNode.Parse("""[{"action":"click","element":0}]"""), _ => false));
        Assert.Throws<InvalidDataException>(() => StepRules.Validate(JsonNode.Parse("""[{"action":"click","element":"um"}]"""), _ => false));
        // A step with an element keeps it when it goes back to JSON.
        Assert.Equal("3", StepRules.Nodes([step])[0]!["element"]!.ToJsonString());
    }

    /// <summary>The typing check accepts masks and upper-cased input, and never an empty field.</summary>
    [Fact]
    public void TypedTextIsCheckedAgainstTheField()
    {
        Assert.True(Piloto.Actions.Handlers.TypeHandler.Landed("(11) 99999-9999", "11999999999"));
        Assert.True(Piloto.Actions.Handlers.TypeHandler.Landed("ABC", "abc"));
        Assert.True(Piloto.Actions.Handlers.TypeHandler.Landed("qualquer", ""));
        Assert.False(Piloto.Actions.Handlers.TypeHandler.Landed("", "abc"));
        Assert.False(Piloto.Actions.Handlers.TypeHandler.Landed("outra coisa", "abc"));
    }
}
