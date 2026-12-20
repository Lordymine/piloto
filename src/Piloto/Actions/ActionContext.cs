// The state one batch shares across its steps (the pointer, takeover, result).
namespace Piloto.Actions;

/// <summary>
/// A batch being run: the desktop, the guard, where the pointer was left, the takeover check and the text
/// that goes back to the model. Created by the <see cref="Executor"/> for each batch and handed to every
/// <see cref="StepHandler"/>.
/// </summary>
internal sealed class ActionContext
{
    readonly Executor executor;
    readonly int count;

    /// <summary>Reads the monitor, the pointer mode and the pointer position the batch starts from.</summary>
    internal ActionContext(Executor executor, IDesktop desktop, StepGuard guard, bool localOnly, OpenContext? open, int count,
        CancellationToken ct, bool subagent = false, bool parallel = false, Action<RectangleF?>? zoom = null)
    {
        (this.executor, Desktop, Guard, LocalOnly, Open, this.count, Token, Subagent, Parallel, Zoom) =
            (executor, desktop, guard, localOnly, open, count, ct, subagent, parallel, zoom);
        Bounds = desktop.Bounds;
        Mode = desktop.PointerMode;
        Last = desktop.Cursor();
    }

    /// <summary>The desktop driver.</summary>
    internal IDesktop Desktop { get; }
    /// <summary>The guard (review, target comparison, after-step comparison).</summary>
    internal StepGuard Guard { get; }
    /// <summary>The person's own command (no guard, no model timing): the bar's local commands.</summary>
    internal bool LocalOnly { get; }
    /// <summary>What this batch's validation established for the open steps, and whether it is an agent goal.</summary>
    internal OpenContext? Open { get; }
    /// <summary>This batch is a sub-agent's turn: it reads only (see <see cref="Subagent"/>).</summary>
    internal bool Subagent { get; }
    /// <summary>This delegate step runs beside other ones: its sub-agent keeps to stateless reads.</summary>
    internal bool Parallel { get; }
    /// <summary>Sets the region (0–1000 of the desktop) the model's next images show, or null for the whole desktop (<c>zoom</c>).</summary>
    internal Action<RectangleF?>? Zoom { get; }
    /// <summary>The batch's cancellation (Stop, a new request, a takeover).</summary>
    internal CancellationToken Token { get; }
    /// <summary>The desktop bounds (every monitor), in physical pixels.</summary>
    internal Rectangle Bounds { get; }
    /// <summary>The pointer mode used by the takeover tolerance.</summary>
    internal string Mode { get; }
    /// <summary>Where the batch last left the pointer (the reference for the takeover).</summary>
    internal Point Last { get; set; }
    /// <summary>The pointer as seen by the step's first takeover check (used to align a click).</summary>
    internal Point Observed { get; set; }
    internal bool KeyboardStep { get; set; }
    /// <summary>Index of the running step.</summary>
    internal int Index { get; set; }
    /// <summary>The text returned to the model or to the bar.</summary>
    internal string Result { get; set; } = "";
    /// <summary>Pause, in ms, between the interpolated points of a drag (the tests use 0).</summary>
    internal int DragPause => executor.DragPause;
    /// <summary>The volume mixer (the tests use a fake one; null: the Windows mixer).</summary>
    internal Piloto.Desktop.IAudioMixer? Mixer => executor.Mixer;
    /// <summary>Runs a delegated sub-agent turn (the <c>delegate</c> step); null when unsupported.</summary>
    internal Func<Subagent.Delegation, CancellationToken, Task<string>>? Delegate => executor.Delegate;

    /// <summary>Appends a sentence to the result, separated by a space.</summary>
    internal void Append(string text) => Result = string.Join(" ", new[] { Result, text }.Where(t => t.Length > 0));

    /// <summary>
    /// The takeover check: throws "Paused · You took control" when the pointer went past the tolerance, the bar
    /// has focus (except as the picker's owner, <paramref name="ownerFocus"/>) or the person is typing.
    /// <paramref name="reviewed"/>: after a review, the current pointer becomes the reference.
    /// </summary>
    internal Point Check(bool reviewed = false, bool ownerFocus = false)
    {
        var current = Desktop.Cursor();
        if (reviewed) Last = current;
        Token.ThrowIfCancellationRequested();
        if (Mode != Desktop.PointerMode) throw new PausedException("Paused · Pointer mode changed.");
        if (InputGuard.Moved(Mode, Desktop.Logical(Last), Desktop.Logical(current)) || !ownerFocus && Desktop.BarFocused()
            || (Mode != "independent" || KeyboardStep) && Desktop.Typing())
            throw new PausedException("Paused · You took control"
                + (Environment.GetEnvironmentVariable("PILOTO_DEBUG") == "1"
                ? $" moved={InputGuard.Moved(Mode, Last, current)} bar={Desktop.BarFocused()} typing={Desktop.Typing()}" : ""));
        return current;
    }

    /// <summary>The takeover check in the guard's callback shape.</summary>
    internal Task CheckAsync(bool reviewed) { Check(reviewed); return Task.CompletedTask; }

    /// <summary>A wait cancelled together with the batch.</summary>
    internal Task Delay(int ms) => Task.Delay(ms, Token);

    /// <summary>A 0–1000 position on the desktop (every monitor), in physical pixels.</summary>
    internal Point Physical(double x, double y) => new(
        Bounds.X + Math.Min(Bounds.Width - 1, (int)Math.Round(x * Bounds.Width / 1000, MidpointRounding.AwayFromZero)),
        Bounds.Y + Math.Min(Bounds.Height - 1, (int)Math.Round(y * Bounds.Height / 1000, MidpointRounding.AwayFromZero)));

    /// <summary>
    /// The pointer goes from where it is to <paramref name="p"/> in <paramref name="frames"/> frames, checking for a takeover
    /// before each one; <paramref name="drag"/> sends real pointer-input moves.
    /// </summary>
    internal async Task Glide(Point p, int frames, bool drag)
    {
        var start = Last;
        for (int i = 1; i <= frames; i++)
        {
            Check();
            Last = new Point((int)Math.Round(start.X + (p.X - start.X) * (double)i / frames, MidpointRounding.AwayFromZero),
                (int)Math.Round(start.Y + (p.Y - start.Y) * (double)i / frames, MidpointRounding.AwayFromZero));
            if (drag) Desktop.Drag(Last); else Desktop.Move(Last);
            if (frames > 1 && (drag ? DragPause : 12) > 0) await Delay(drag ? DragPause : 12);
        }
    }

    /// <summary>Moves the pointer to the step's (x, y): one jump, or 16 frames with the slow pointer.</summary>
    internal async Task MoveTo(Step step)
    {
        await Glide(Physical(step.x!.Value, step.y!.Value), Desktop.Slow ? 16 : 1, drag: false);
        if (Mode == "independent") await Desktop.Arrive(Token);
    }

    /// <summary>Pointer input (click, scroll): moves the bar away if needed and aligns the pointer with the observed one.</summary>
    internal async Task Park()
    {
        if (Desktop.Park(Last)) { await Delay(35); Observed = Check(); }
        Desktop.Align(Last, Observed);
    }

    /// <summary>
    /// The guard's after-step comparison (model batches only): its return ("The screen changed…", "No visible
    /// change…", the media key note) is appended to the result. Says whether the batch continues.
    /// </summary>
    internal async Task<bool> Verify(Step step)
    {
        if (LocalOnly) return !Guard.Unverified;
        Token.ThrowIfCancellationRequested();
        var feedback = await Guard.After(step, Index < count - 1);
        if (feedback.Length > 0) Append(feedback);
        return !Guard.Unverified;
    }

    /// <summary>The usual end of an on-screen input: the model's settle time (55 ms, 250 with the slow pointer), then <see
    /// cref="Verify"/>.</summary>
    internal async Task<bool> Settle(Step step)
    {
        if (!LocalOnly) await Delay(Desktop.Slow ? 250 : 55);
        return await Verify(step);
    }

    /// <summary>
    /// A long step in an agent goal: <see cref="Check"/> every 100 ms while it runs; a takeover
    /// cancels it and is rethrown, and control is checked again when it ends.
    /// </summary>
    internal Task<string> Watched(Func<CancellationToken, Task<string>> run) => new TakeoverWatch(this).Run(run);
}
