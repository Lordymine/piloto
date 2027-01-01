// The continuous observation loop (watch): look at the screen, act when it changes, without a user turn.
namespace Piloto.Actions;

/// <summary>
/// The continuous observation loop: polls the screen, and every time it changes runs one model turn.
/// It stops at the turn limit, at the time limit, when cancelled, or when a turn says to stop.
/// The capture and the turn are the caller's (the app wires them to the screen and to the live client),
/// so the loop itself is testable without a desktop.
/// </summary>
internal sealed class WatchLoop(Func<CancellationToken, Task<object?>> capture, Func<object?, object?, bool> changed,
    Func<object?, int, CancellationToken, Task<bool>> turn, Func<int, CancellationToken, Task>? wait = null,
    bool refreshAfterTurn = true)
{
    /// <summary>Pause between two captures, in ms.</summary>
    internal const int PollMs = 450;

    /// <summary>
    /// Runs the loop: at most <paramref name="maxTurns"/> turns and <paramref name="maxTime"/>; returns the number of
    /// turns run. The first frame is a turn (the loop acts on what it finds), then only changed frames.
    /// </summary>
    internal async Task<int> Run(int maxTurns, TimeSpan maxTime, CancellationToken ct)
    {
        var waitFor = wait ?? ((ms, token) => Task.Delay(ms, token));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        object? last = null;
        int turns = 0;
        while (!ct.IsCancellationRequested && turns < maxTurns && clock.Elapsed < maxTime)
        {
            await waitFor(PollMs, ct);
            ct.ThrowIfCancellationRequested();
            var frame = await capture(ct);
            if (frame == null) continue;
            bool same = last != null && !changed(last, frame);
            last = frame;
            if (same) continue;
            turns++;
            if (!await turn(frame, turns, ct)) break;
            // The turn's own changes (its clicks, its drawing) are the next baseline, not a new turn: only what the
            // person does afterwards wakes the loop again.
            if (refreshAfterTurn) last = await capture(ct) ?? last;
        }
        return turns;
    }
}
