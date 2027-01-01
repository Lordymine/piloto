// Subagent: a delegated turn reads only and answers with text.
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Models;
using Xunit;
namespace Piloto.Tests;
/// <summary>The read-only tool and rules of a sub-agent, and one delegated turn.</summary>
public sealed class SubagentTests
{
    /// <summary>A fake live client that plays the sub-agent's part when it is asked.</summary>
    sealed class Fake(ChatCallbacks cb, Func<ChatCallbacks, Task> ask) : LiveClientBase
    {
        internal bool IsClosed => Closed;
        public override int Rate => 16000;
        public override Task Ask(string? text) => ask(cb);
        public override void Audio(byte[] data) { }
        public override void Interrupt() { }
        public override Task VoiceReady() => Task.CompletedTask;
        protected override void Release() { }
        protected override void Report(string message) => cb.Error(message);
    }

    static SubagentRunner Runner(Func<ChatCallbacks, Task> ask, out Func<bool> closed,
        Func<Step[], CancellationToken, Task<string>>? act = null, TimeSpan? timeout = null, bool parallel = false)
    {
        Fake? fake = null;
        var runner = new SubagentRunner(cb => fake = new Fake(cb, ask), () => Task.FromResult<string?>(null),
            act ?? ((_, _) => Task.FromResult("")), DesktopCommands.DesktopTool, "m", "", timeout, parallel);
        closed = () => fake!.IsClosed;
        return runner;
    }

    static Step[] Steps(string json) => StepRules.Validate(JsonNode.Parse(json), _ => false);

    /// <summary>Plain text is a research task; a JSON object may choose the review role, and an unknown role fails.</summary>
    [Fact]
    public void ParsesTheDelegation()
    {
        Assert.Equal(new Subagent.Delegation("leia x"), Subagent.Parse("leia x"));
        Assert.Equal(new Subagent.Delegation("revise", "review"), Subagent.Parse("{\"task\":\"revise\",\"role\":\"review\"}"));
        Assert.Equal("research", Subagent.Parse("{\"task\":\"x\"}").Role);
        Assert.Equal("t", Subagent.Parse("{\"task\":\"x\",\"name\":\" t \"}").Name);
        Assert.Null(Subagent.Parse("leia x").Name);
        Assert.True(Subagent.Parse("{\"task\":\"x\",\"act\":true}").CanAct);
        Assert.False(Subagent.Parse("{\"task\":\"x\"}").CanAct);
        Assert.Throws<InvalidDataException>(() => Subagent.Parse("{\"task\":\"x\",\"role\":\"review\",\"act\":true}"));
        Assert.Equal("{\"other\":1}", Subagent.Parse("{\"other\":1}").Task);
        Assert.Throws<InvalidDataException>(() => Subagent.Parse("{\"task\":\"x\",\"role\":\"hacker\"}"));
        Assert.Contains("review sub-agent", Subagent.Instructions("review"));
        Assert.Contains("research sub-agent", Subagent.Instructions("research"));
    }

    /// <summary>The answer of the sub-agent is returned and its client is closed.</summary>
    [Fact]
    public async Task ReturnsTheAnswerAndClosesTheClient()
    {
        var runner = Runner(cb => { cb.Done("42"); return Task.CompletedTask; }, out var closed);
        Assert.Equal("42", await runner.Run("pergunta", TestContext.Current.CancellationToken));
        runner.Dispose();
        Assert.True(closed());
    }

    /// <summary>The sub-agent sees the desktop tool without any action that changes the computer.</summary>
    [Fact]
    public async Task TheToolIsReadOnly()
    {
        JsonObject? seen = null;
        var runner = Runner(cb => { seen = cb.Tool; cb.Done("ok"); return Task.CompletedTask; }, out _);
        await runner.Run("pergunta", TestContext.Current.CancellationToken);
        var actions = seen!["parameters"]!["properties"]!["steps"]!["items"]!["properties"]!["action"]!["enum"]!.AsArray()
            .Select(a => (string)a!).ToArray();
        Assert.Equal(Subagent.Allowed.Order(), actions.Order());
        Assert.DoesNotContain("click", actions);
        Assert.DoesNotContain("delegate", actions);
        // The base tool is untouched.
        Assert.Contains(DesktopCommands.DesktopTool["parameters"]!["properties"]!["steps"]!["items"]!["properties"]!["action"]!["enum"]!.AsArray(),
            a => a is JsonValue v && v.TryGetValue<string>(out var name) && name == "click");
    }

    /// <summary>A read step reaches the nested run; any other action is refused before it runs.</summary>
    [Fact]
    public async Task OnlyReadStepsRun()
    {
        var ran = new List<Step>();
        var fetch = Steps("[{\"action\":\"fetch\",\"text\":\"https://example.com\"}]")[0];
        var click = Steps("[{\"action\":\"click\",\"x\":1,\"y\":2}]")[0];
        var runner = Runner(async cb =>
        {
            Assert.Equal("page", await cb.Act([fetch], false));
            await Assert.ThrowsAsync<InvalidDataException>(() => cb.Act([click], false));
            cb.Done("ok");
        }, out _, (steps, _) => { ran.AddRange(steps); return Task.FromResult("page"); });
        await runner.Run("pergunta", TestContext.Current.CancellationToken);
        Assert.Single(ran);
        Assert.Equal(fetch, ran[0]);
    }

    /// <summary>An error of the sub-agent fails the turn with its message.</summary>
    [Fact]
    public async Task AnErrorFails()
    {
        var runner = Runner(cb => { cb.Error("boom"); return Task.CompletedTask; }, out _);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runner.Run("pergunta", TestContext.Current.CancellationToken));
        Assert.Equal("boom", error.Message);
    }

    /// <summary>A sub-agent that never answers is stopped by the time limit, and its client is closed.</summary>
    [Fact]
    public async Task ATimeoutClosesTheClient()
    {
        var runner = Runner(_ => new TaskCompletionSource().Task, out var closed, timeout: TimeSpan.FromMilliseconds(30));
        await Assert.ThrowsAsync<TimeoutException>(() => runner.Run("pergunta", TestContext.Current.CancellationToken));
        runner.Dispose();
        Assert.True(closed());
    }

    /// <summary>A sub-agent beside others gets only stateless reads (no shared browser page or MCP process).</summary>
    [Fact]
    public async Task AParallelSubagentKeepsToStatelessReads()
    {
        JsonObject? seen = null;
        var runner = Runner(cb => { seen = cb.Tool; cb.Done("ok"); return Task.CompletedTask; }, out _, parallel: true);
        await runner.Run("pergunta", TestContext.Current.CancellationToken);
        var actions = seen!["parameters"]!["properties"]!["steps"]!["items"]!["properties"]!["action"]!["enum"]!.AsArray()
            .Select(a => (string)a!).ToArray();
        Assert.Equal(Subagent.ParallelAllowed.Order(), actions.Order());
        Assert.Throws<InvalidDataException>(() => Subagent.Check(
            [new Step("browser", "{\"url\":\"https://example.com\"}")], parallel: true));
    }

    /// <summary>An acting sub-agent may click, but never delegate, and never acts beside others.</summary>
    [Fact]
    public void AnActingSubagentCanChangeTheComputer()
    {
        Subagent.Check([new Step("click", x: 1, y: 1)], canAct: true);
        Assert.Throws<InvalidDataException>(() => Subagent.Check([new Step("delegate", "x")], canAct: true));
        Assert.Throws<InvalidDataException>(() =>
            Subagent.Check([new Step("click", x: 1, y: 1)], parallel: true, canAct: true));
        var actions = Subagent.Tool(DesktopCommands.DesktopTool, canAct: true)["parameters"]!["properties"]!["steps"]!["items"]!
            ["properties"]!["action"]!["enum"]!.AsArray().Select(a => (string)a!).ToArray();
        Assert.Contains("click", actions);
        Assert.Contains("write_file", actions);
        Assert.DoesNotContain("delegate", actions);
    }

    /// <summary>An MCP tool call is refused in a sub-agent; listing and reading are allowed.</summary>
    [Fact]
    public void McpToolsAreRefused()
    {
        Subagent.CheckMcp(list: true, tool: "anything");
        Subagent.CheckMcp(list: false, tool: null);
        Assert.Throws<InvalidDataException>(() => Subagent.CheckMcp(list: false, tool: "write_file"));
        Assert.Throws<InvalidDataException>(() => Subagent.CheckMcp(list: false, tool: null, authorize: true));
    }

    /// <summary>Cancelling closes the sub-agent's client.</summary>
    [Fact]
    public async Task CancellingClosesTheClient()
    {
        var runner = Runner(_ => new TaskCompletionSource().Task, out var closed);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(30));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.Run("pergunta", cts.Token));
        runner.Dispose();
        Assert.True(closed());
    }
}