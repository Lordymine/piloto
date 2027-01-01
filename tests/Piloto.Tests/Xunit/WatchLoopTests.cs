using Piloto.Actions;
using Xunit;
namespace Piloto.Tests;

/// <summary>The continuous observation loop: only changed frames are turns, and every limit stops it.</summary>
public sealed class WatchLoopTests
{
    // A capture that returns the next frame and null when they run out; no real waiting.
    static Func<CancellationToken, Task<object?>> Frames(Queue<string> frames) =>
        _ => Task.FromResult<object?>(frames.Count > 0 ? frames.Dequeue() : null);
    static Func<object?, object?, bool> Changed => (a, b) => !Equals(a, b);
    static Func<int, CancellationToken, Task> NoWait => (_, _) => Task.CompletedTask;

    /// <summary>The first frame and every changed one run a turn; repeated frames do not.</summary>
    [Fact]
    public async Task OnlyChangedFramesRunATurn()
    {
        var turns = new List<string>();
        int count = await new WatchLoop(Frames(new(["a", "a", "b", "b", "c"])), Changed,
            (frame, _, _) => { turns.Add((string)frame!); return Task.FromResult(true); }, NoWait)
            .Run(3, TimeSpan.FromMinutes(1), CancellationToken.None);
        Assert.Equal(["a", "b", "c"], turns);
        Assert.Equal(3, count);
    }

    /// <summary>After a turn, the screen it left is the baseline: its own changes do not wake the loop again.</summary>
    [Fact]
    public async Task TheTurnOwnChangesDoNotWakeTheLoopAgain()
    {
        var turns = new List<string>();
        await new WatchLoop(Frames(new(["a", "b", "b", "c"])), Changed,
            (frame, _, _) => { turns.Add((string)frame!); return Task.FromResult(true); }, NoWait)
            .Run(2, TimeSpan.FromMinutes(1), CancellationToken.None);
        Assert.Equal(["a", "c"], turns);
        var shown = new List<string>();
        await new WatchLoop(Frames(new(["a", "b", "b", "c"])), Changed,
            (frame, _, _) => { shown.Add((string)frame!); return Task.FromResult(true); }, NoWait, refreshAfterTurn: false)
            .Run(2, TimeSpan.FromMinutes(1), CancellationToken.None);
        Assert.Equal(["a", "b"], shown);
    }

    /// <summary>The turn limit and a turn that asks to stop both end the loop.</summary>
    [Fact]
    public async Task LimitsStopTheLoop()
    {
        var once = new List<string>();
        Assert.Equal(1, await new WatchLoop(Frames(new(["a", "b"])), Changed,
            (frame, _, _) => { once.Add((string)frame!); return Task.FromResult(true); }, NoWait)
            .Run(1, TimeSpan.FromMinutes(1), CancellationToken.None));
        var stopped = new List<string>();
        Assert.Equal(2, await new WatchLoop(Frames(new(["a", "b", "c", "d"])), Changed,
            (frame, n, _) => { stopped.Add((string)frame!); return Task.FromResult(n < 2); }, NoWait)
            .Run(10, TimeSpan.FromMinutes(1), CancellationToken.None));
        Assert.Equal(["a", "c"], stopped);
    }

    /// <summary>Cancellation ends it, and each poll waits the fixed pause.</summary>
    [Fact]
    public async Task CancellationEndsItAndEachPollWaits()
    {
        using var stop = new CancellationTokenSource();
        var waits = new List<int>();
        int count = await new WatchLoop(Frames(new(["a", "b", "c", "d", "e"])), Changed,
            (_, n, _) => { if (n == 3) stop.Cancel(); return Task.FromResult(true); },
            (ms, _) => { waits.Add(ms); return Task.CompletedTask; }).Run(10, TimeSpan.FromMinutes(1), stop.Token);
        Assert.Equal(3, count);
        Assert.All(waits, ms => Assert.Equal(WatchLoop.PollMs, ms));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Equal(0, await new WatchLoop(Frames(new(["a"])), Changed, (_, _, _) => Task.FromResult(true), NoWait)
            .Run(10, TimeSpan.FromMinutes(1), cancelled.Token));
    }

    /// <summary>The next capture waits for the whole model turn, however long it takes; stopping the watch ends the wait.</summary>
    [Fact]
    public async Task ATurnEndsWithTheModelsTurn()
    {
        int polls = 0;
        await ActionService.TurnEnded(() => polls < 50, CancellationToken.None, (_, _) => { polls++; return Task.CompletedTask; });
        Assert.Equal(50, polls);
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAsync<OperationCanceledException>(() => ActionService.TurnEnded(() => true, stop.Token,
            (_, _) => { stop.Cancel(); return Task.CompletedTask; }));
    }

    /// <summary>A tiny change (caret, pointer) is not a new screen; a real one is.</summary>
    [Fact]
    public void SmallChangesAreNotATurnButBigOnesAre()
    {
        using var plain = new Bitmap(320, 180);
        using (var g = Graphics.FromImage(plain)) g.Clear(Color.White);
        using var tiny = new Bitmap(320, 180);
        using (var g = Graphics.FromImage(tiny)) { g.Clear(Color.White); g.FillRectangle(Brushes.Black, 10, 10, 2, 10); }
        using var whole = new Bitmap(320, 180);
        using (var g = Graphics.FromImage(whole)) g.Clear(Color.Black);
        Assert.True(ActionService.Similar(plain, tiny));
        Assert.False(ActionService.Similar(plain, whole));
    }

    /// <summary>"Em tempo real" (or "assistir:") starts a watch with the rest of the text as its task.</summary>
    [Fact]
    public void WatchCommandsCarryTheTask()
    {
        Assert.Equal("Jogue a velha comigo", ActionService.WatchCommand("Jogue a velha comigo em tempo real"));
        Assert.Equal("olhe a tela", ActionService.WatchCommand("assistir: olhe a tela"));
        Assert.Equal("play tic-tac-toe", ActionService.WatchCommand("play tic-tac-toe in real time"));
        Assert.Null(ActionService.WatchCommand("abra a calculadora"));
        Assert.Null(ActionService.WatchCommand("Crie uma animação em tempo real na tela"));
        Assert.Null(ActionService.WatchCommand("Vamos jogar em tempo real"));
        Assert.Null(ActionService.WatchCommand("Desenhe um farol em tempo real"));
        Assert.Equal("Observe os alertas", ActionService.WatchCommand("Observe os alertas em tempo real"));
        var instruction = ActionService.WatchInstruction("jogar", 2, 40);
        Assert.Contains("turn 2 of 40", instruction, StringComparison.Ordinal);
        Assert.Contains("jogar", instruction, StringComparison.Ordinal);
    }
}
