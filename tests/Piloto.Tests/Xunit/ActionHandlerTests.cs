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
    // The tool's 17 actions, the same as StepRules.Actions before the handlers.
    static readonly string[] Expected =
        ["open", "move", "click", "double_click", "right_click", "scroll", "press", "type", "label", "box", "line", "copy_region", "record",
            "wait", "drag", "window", "volume"];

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
        ["scroll"] = """{"action":"scroll","dy":300}""",
        ["press"] = """{"action":"press","text":"enter"}""",
        ["type"] = """{"action":"type","text":"olá"}""",
        ["label"] = """{"action":"label","text":"aqui","x":10,"y":10}""",
        ["box"] = """{"action":"box","x":10,"y":10,"w":20,"h":20}""",
        ["line"] = """{"action":"line","x":10,"y":10,"w":20,"h":20}""",
        ["copy_region"] = """{"action":"copy_region","x":10,"y":10,"w":20,"h":20}""",
        ["record"] = """{"action":"record","seconds":3}""",
        ["wait"] = """{"action":"wait"}""",
        ["drag"] = """{"action":"drag","x":10,"y":10,"x2":50,"y2":50}""",
        ["window"] = """{"action":"window","text":"maximize"}""",
        ["volume"] = """{"action":"volume","target":"master","level":30}""",
    };

    static bool Accepted(string action)
    {
        var batch = new JsonArray(new JsonObject { ["action"] = action });
        try { StepRules.Validate(batch, _ => false); return true; }
        catch (InvalidDataException e) when (e.Message != "Unsupported action") { return true; }
        catch (InvalidDataException) { return false; }
    }

    /// <summary>The handler registry and StepRules accept exactly the same 17 actions, with one handler per action.</summary>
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
        string[] reviewed = ["click", "double_click", "right_click", "drag", "record", "copy_region", "type"];
        string[] mutating = ["click", "double_click", "right_click", "type", "press", "scroll", "open", "drag", "window"];
        string[] noCheckFirst = ["label", "line", "box", "open", "record"];
        foreach (var handler in ActionDispatcher.Handlers)
        {
            var step = new Step(handler.Action, handler.Action == "press" ? "alt+f5" : "x");
            bool review = reviewed.Contains(handler.Action) || handler.Action == "press";
            Assert.True(StepGuard.NeedsReview(step) == review, "review " + handler.Action);
            Assert.True(StepGuard.Mutates(step) == mutating.Contains(handler.Action), "mutates " + handler.Action);
            Assert.True(handler.ChecksControlFirst == !noCheckFirst.Contains(handler.Action), "check first " + handler.Action);
            Assert.True(handler.HasScreenTarget == handler.Action.Contains("click", StringComparison.Ordinal),
                "screen target " + handler.Action);
        }
        Assert.False(StepGuard.NeedsReview(new Step("window", "maximize")));
        Assert.True(StepGuard.NeedsReview(new Step("window", "close")));
        Assert.False(StepGuard.NeedsReview(new Step("press", "alt+f4")));
        Assert.False(StepGuard.NeedsReview(new Step("press", "playpause")));
        Assert.False(StepGuard.NeedsReview(new Step("answer", "x")) || StepGuard.Mutates(new Step("answer", "x")));
    }
}
