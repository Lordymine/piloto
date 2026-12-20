// wait.
using Piloto.Desktop;
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>wait</c>: with text, waits until an open window's title contains it (the seconds limit, 10 by default); without
/// text, waits 400 ms (for the screen to settle) or the given seconds (1–30). Not reviewed; nothing is compared.
/// </summary>
internal sealed class WaitHandler : StepHandler
{
    /// <summary>The longest wait, in seconds, and the default when waiting for a window.</summary>
    internal const int MaxSeconds = 30, DefaultWindowSeconds = 10;
    /// <summary>The longest window title looked for.</summary>
    internal const int MaxTitle = 200;

    /// <inheritdoc/>
    internal override string Action => "wait";

    /// <inheritdoc/>
    protected override void ValidateBefore(StepInput input)
    {
        if (input.Text is { Length: > 0 } text && (text.Length > MaxTitle || text.Any(char.IsControl)))
            throw new InvalidDataException("Invalid text");
        if (!input.Present("seconds")) return;
        if (input.Integer("seconds") is not int seconds || seconds is < 1 or > MaxSeconds)
            throw new InvalidDataException("Wait 1–" + MaxSeconds + " seconds");
        input.Seconds = seconds;
    }

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        if (!string.IsNullOrWhiteSpace(step.text))
        {
            var seconds = step.seconds ?? DefaultWindowSeconds;
            var found = await WaitForWindow(step.text, seconds,
                () => DesktopWindows.TopWindows().Where(w => !DesktopWindows.OwnWindow(w.Window)).Select(w => (w.Title, w.App)),
                ms => context.Delay(ms), context.Token);
            context.Append(found != null ? "Window found: " + found
                : "Timed out after " + seconds + " s. Open: " + FocusWindowHandler.Format(
                    DesktopWindows.TopWindows().Where(w => !DesktopWindows.OwnWindow(w.Window)).Select(w => (w.Title, w.App))));
            return true;
        }
        await context.Delay(step.seconds is int seconds2 ? seconds2 * 1000 : 400);
        return true;
    }

    /// <summary>
    /// Polls the windows every 100 ms (at most seconds × 10 times) until one title contains the text; returns that
    /// title, or null. The delay and the window source are parameters so the tests run without waiting.
    /// </summary>
    internal static async Task<string?> WaitForWindow(string text, int seconds,
        Func<IEnumerable<(string Title, string App)>> windows, Func<int, Task> delay, CancellationToken ct)
    {
        int tries = Math.Max(1, seconds) * 10;
        for (int i = 0; i < tries; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (FocusWindowHandler.Match(windows().Select(w => w.Title), text) is string found) return found;
            if (i + 1 < tries) await delay(100);
        }
        return null;
    }
}