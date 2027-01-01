// The continuous watch: the screen is polled and one request runs whenever it changes (part of ActionService).
namespace Piloto.Actions;

internal sealed partial class ActionService
{
    /// <summary>Turn limit of one watch, and its time limit.</summary>
    internal const int WatchTurns = 40;
    /// <summary>Time limit of one watch.</summary>
    internal static readonly TimeSpan WatchTime = TimeSpan.FromMinutes(5);
    // The running watch: its stop source and task (both null when not watching).
    CancellationTokenSource? watchStop;
    string? watchTask;
    // The watch's own turn is running: a request made now is not the person taking over.
    bool watchingTurn;

    /// <summary>Whether the continuous watch is running.</summary>
    internal bool Watching => watchStop != null;
    /// <summary>The task of the running watch, or null.</summary>
    internal string? WatchingTask => watchTask;

    /// <summary>
    /// The task of a watch request, or null: the text carries "em tempo real"/"in real time" (which is removed),
    /// or starts with "assistir:"/"watch:" (the rest is the task).
    /// </summary>
    internal static string? WatchCommand(string? text)
    {
        var trimmed = Piloto.Compat.Js.Trim(text ?? "");
        // A live drawing has its own rendering loop. Do not turn it into repeated screen observations.
        if (trimmed.Contains("em tempo real", StringComparison.OrdinalIgnoreCase) &&
            (Piloto.Local.LocalCommands.InteractsLive(trimmed) || Piloto.Local.LocalCommands.DrawsLive(trimmed) ||
             Piloto.Local.LocalCommands.WritesOnScreen(trimmed))) return null;
        foreach (var phrase in new[] { " em tempo real", " in real time", "em tempo real", "in real time" })
        {
            int at = trimmed.IndexOf(phrase, StringComparison.OrdinalIgnoreCase);
            if (at >= 0) return Piloto.Compat.Js.Trim(trimmed.Remove(at, phrase.Length));
        }
        foreach (var prefix in new[] { "assistir:", "watch:" })
            if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return Piloto.Compat.Js.Trim(trimmed[prefix.Length..]);
        return null;
    }

    /// <summary>
    /// The instruction of one watch turn: the task, the rules (act only when needed, never repeat an action) and the
    /// turn number with the limit.
    /// </summary>
    internal static string WatchInstruction(string task, int turn, int turns) =>
        "Real-time watch, turn " + turn + " of " + turns + ". Keep doing this task by watching the screen: " + task + "\n"
        + "Look at the latest screenshot and compare it with what you did before. Act only if something must be done now "
        + "(for example it is your turn in a game); if nothing is needed, reply with one short word and no actions. "
        + "Never repeat an action that already worked. When you are done acting in this turn, finish it.";

    /// <summary>
    /// Runs the watch of a task: polls the screen and runs one request per change, until stopped, the limits end it or
    /// the screen stops changing. Turns run one at a time, on the thread that started it.
    /// </summary>
    internal async Task StartWatch(string task)
    {
        if (watchStop is { IsCancellationRequested: false }) { Status = Tr("Already watching"); return; }
        // The time limit also ends the wait for a turn that never finishes.
        var stop = new CancellationTokenSource(WatchTime);
        watchStop = stop;
        watchTask = task;
        Status = Tr("Watching…");
        try
        {
            var loop = new WatchLoop(
                capture: async ct => await ReadFrame() as CapturedFrame,
                changed: (a, b) => a is CapturedFrame x && b is CapturedFrame y && !Similar(x.Clean, y.Clean),
                turn: async (_, turn, ct) =>
                {
                    // A person's request in progress ends first: a watch turn never nests in it.
                    while (source != null) { ct.ThrowIfCancellationRequested(); await Task.Delay(100, ct); }
                    Bar.Request = WatchInstruction(task, turn, WatchTurns);
                    watchingTurn = true;
                    try { await Work(false); } finally { watchingTurn = false; }
                    // The instruction is not the person's text: the box goes back to empty.
                    if (WatchInstruction(task, turn, WatchTurns) == Bar.Request) Bar.Request = "";
                    // ChatGPT returns from Ask when the turn starts: polling before it ends would take its own changes
                    // for new ones and interrupt it.
                    await TurnEnded(() => WorkPending, ct);
                    // A goal left running by the turn never runs into the next one.
                    Agent.EndGoal();
                    return !ct.IsCancellationRequested;
                });
            await loop.Run(WatchTurns, WatchTime, stop.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Status = e.Message; }
        finally
        {
            if (watchStop == stop) { watchStop = null; watchTask = null; }
            stop.Dispose();
            if (!Context.Disposed && Status == Tr("Watching…")) Status = Tr("Ready");
        }
    }

    /// <summary>Waits until the turn has nothing pending (model, batch or review), or the watch stops.</summary>
    internal static async Task TurnEnded(Func<bool> pending, CancellationToken ct, Func<int, CancellationToken, Task>? wait = null)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (!pending()) return;
            await (wait?.Invoke(100, ct) ?? Task.Delay(100, ct));
        }
    }

    /// <summary>
    /// Whether two frames show the same screen: a small thumbnail is compared with a mean channel tolerance, so
    /// the blinking caret, the clock and a moving pointer do not count as a change (a real UI change does).
    /// </summary>
    internal static bool Similar(Bitmap a, Bitmap b)
    {
        using var first = Thumbnail(a);
        using var second = Thumbnail(b);
        long total = 0;
        for (int y = 0; y < first.Height; y++)
            for (int x = 0; x < first.Width; x++)
            {
                var p = first.GetPixel(x, y);
                var q = second.GetPixel(x, y);
                total += Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B);
            }
        return total / (double)(first.Width * first.Height * 3) < 3;
    }
    static Bitmap Thumbnail(Bitmap source)
    {
        var thumb = new Bitmap(64, 36);
        using var g = Graphics.FromImage(thumb);
        g.DrawImage(source, 0, 0, thumb.Width, thumb.Height);
        return thumb;
    }

    /// <summary>Stops the watch (Stop, Esc, a takeover or a closing app).</summary>
    internal void StopWatch() => watchStop?.Cancel();
}
