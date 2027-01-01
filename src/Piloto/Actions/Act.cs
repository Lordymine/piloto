// One path that runs every validated batch, local or from a model.
using Piloto.Desktop;
using Piloto.Local;
namespace Piloto.Actions;

/// <summary>The Windows desktop as the executor uses it through the driver, the screen and the bar.</summary>
/// <remarks>Implemented by <c>Desktop/DesktopDriver</c>; the tests use fakes. Called by the executor and the handlers.</remarks>
internal interface IDesktop
{
    /// <summary>
    /// Converts a physical point to a logical one. The pointer tolerances are measured in DIPs, so they compare logical points
    /// (identity in the tests).
    /// </summary>
    Point Logical(Point physical) => physical;
    /// <summary>Primary monitor, in physical pixels (the reference of the 0–1000 positions).</summary>
    Rectangle Bounds { get; }
    /// <summary>Pointer tolerance mode (<c>controller</c>, <c>standard</c>, <c>sensitive</c>) of the takeover.</summary>
    string PointerMode { get; }
    /// <summary>Slow pointer turned on in the preferences: moves in 16 frames and longer waits after each input.</summary>
    bool Slow { get; }
    /// <summary>Current pointer position, in physical pixels.</summary>
    Point Cursor();
    /// <summary>Moves the pointer to the physical point (no button pressed).</summary>
    void Move(Point physical);
    /// <summary>Finish visual travel before sending the gesture at its destination.</summary>
    Task Arrive(CancellationToken token) => Task.CompletedTask;
    /// <summary>Bind a private pointer gesture to the original window and client point during approach.</summary>
    IDisposable? PinPointer(Point point) => null;
    /// <summary>Deliver an explicit virtual hover without clicking.</summary>
    void Hover() { }
    /// <summary>Clicks at the physical point with the button (<c>left</c>/<c>right</c>) the requested number of times.</summary>
    void Click(Point physical, string button, int count);
    /// <summary>Scrolls the mouse wheel by <c>dy</c> (the value of the <c>scroll</c> step).</summary>
    void Scroll(int dy);
    /// <summary>
    /// Presses a key shortcut (<c>press</c>). It must keep the stop shortcut from catching an Escape sent by the
    /// action itself.
    /// </summary>
    void Press(string chord);
    /// <summary>Verify global keyboard routing before preparing clipboard input.</summary>
    void CheckKeyboard() { }
    /// <summary>
    /// Pin the recipient across review and every chunk of a global keyboard step. <paramref name="paste"/>: the step
    /// has no screen comparison, so its window is pinned in every pointer mode.
    /// </summary>
    IDisposable? BeginKeyboard(bool paste = false) => null;
    /// <summary>Keep subsequent global input tied to a reviewed field.</summary>
    void BindKeyboard(Point point) { }
    /// <summary>Private insertion point in a background Edit control.</summary>
    WindowPointer.Caret? VirtualCaret => null;
    /// <summary>Revalidate the clicked field if the user changed focus between steps.</summary>
    WindowPointer.Caret? ResolveEdit() => VirtualCaret;
    /// <summary>Remember the native selection once the click or keystrokes have settled.</summary>
    void RememberSelection() { }
    /// <summary>Changes only the agent's selection.</summary>
    void UpdateCaret(WindowPointer.Caret caret) { }
    /// <summary>Types the text (a chunk of the <c>type</c> step).</summary>
    void Type(string text);
    /// <summary>The person is holding a key down (typing): counts as a takeover.</summary>
    bool Typing();
    /// <summary>The Piloto bar has focus: counts as a takeover.</summary>
    bool BarFocused();
    /// <summary>The app picker is open: the person is choosing, which is never a takeover.</summary>
    bool Selecting => false;
    /// <summary>
    /// How many times the picker closed: a choice made after a reference was taken always rebases it.
    /// </summary>
    int Picks => 0;
    /// <summary>
    /// Moves (hides) the bar out of the way if the physical point falls on it, before a click or scroll; true when it had to
    /// hide it.
    /// </summary>
    bool Park(Point physical);
    /// <summary>Makes sure the pointer is on the target, correcting it from the observed position; pauses if it can't.</summary>
    void Align(Point target, Point observed);
    /// <summary>Draws the step's annotation (<c>label</c>, <c>box</c>, <c>line</c>) on the overlay.</summary>
    void Mark(Step step);
    Task Annotate(Step step, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Mark(step);
        return Task.CompletedTask;
    }
    Task Draw(Step step, InkMark[] marks, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Mark(step);
        return Task.CompletedTask;
    }
    /// <summary>Wait for one explicit selection without delivering a click to the underlying app.</summary>
    Task<string> Interact(Interaction[] states, CancellationToken token) => throw new NotSupportedException();
    Task<int> Choose(ChoicePrompt prompt, CancellationToken token) => throw new NotSupportedException();
    /// <summary>Shows the text in the bar's status line.</summary>
    void Status(string text);
    /// <summary>Captures the step's region (x, y, w, h) as PNG (<c>copy_region</c>).</summary>
    Task<byte[]> CropPng(Step step, CancellationToken ct);
    /// <summary>Copies the PNG to the clipboard.</summary>
    void CopyPng(byte[] png);
    /// <summary>Records the screen for the requested seconds and returns the path of the saved file.</summary>
    Task<string> Record(int seconds, CancellationToken ct);
    /// <summary>
    /// Opens a program, folder or installed app (<c>open</c>). <c>open</c>: what this batch's validation established for its
    /// open steps; null outside a validated batch.
    /// </summary>
    Task OpenProgram(string name, OpenContext? open, int index, CancellationToken ct);
    /// <summary>
    /// The left button pressed or released during a drag.
    /// </summary>
    void Button(bool down) => throw new NotSupportedException("drag");
    /// <summary>
    /// A pointer move with the button pressed (absolute input event, so that apps
    /// that read the raw pointer input see the stroke).
    /// </summary>
    void Drag(Point physical) => Move(physical);
    /// <summary>
    /// Focuses, maximizes, minimizes, restores or closes a window (the active one when there is no target);
    /// never the bar.
    /// </summary>
    Task Window(string command, string? target, CancellationToken ct) => throw new NotSupportedException("window");
}

/// <summary>Step refused by the test sandbox. It never ran; the message goes back to the model.</summary>
internal sealed class SandboxRefusedException(string message) : InvalidOperationException(message);

/// <summary>
/// The open steps of a batch: the choice made in the bar itself, the catalog entries each name was accepted with
/// and the batch's catalog budget. A name accepted by the catalog stays pinned to those entries until it runs.
/// <c>Agent</c>: the batch belongs to an agent goal, whose long steps (record, open) also watch for a
/// takeover.
/// </summary>
internal sealed record OpenContext(WindowsApp? Picked, IReadOnlyList<WindowsApp[]?> Validated, WindowsApps.Budget Budget,
    bool Agent = false);

/// <summary>
/// Executor of the validated batches, local or from the model: one batch at a time, each step
/// handed to the handler of its action via <c>ActionDispatcher.RunAsync</c>.
/// </summary>
/// <remarks>
/// Created by <c>ActionService.Executor</c>. <c>reviewing</c> says whether an approval is pending (the batch is refused);
/// <c>disarm</c> disarms the stop shortcut when the batch starts.
/// </remarks>
internal sealed class Executor(IDesktop desktop, StepGuard guard, LocalCommands shortcuts, Func<bool>? reviewing = null,
    Action? disarm = null, Func<Subagent.Delegation, CancellationToken, Task<string>>? delegating = null,
    Action<RectangleF?>? zoom = null)
{
    CancellationTokenSource? executing;
    /// <summary>A batch is running.</summary>
    internal bool Busy => executing != null;
    /// <summary>
    /// Admission of each step by the test sandbox, right before it runs (null: no sandbox). A refusal
    /// message stops the batch at that step with SandboxRefusedException.
    /// </summary>
    internal Func<Step, string?>? Admit;
    /// <summary>Pause, in ms, between the interpolated points of a drag (the tests use 0).</summary>
    internal int DragPause = 6;
    /// <summary>The volume mixer (the tests use a fake one; null: the Windows mixer, opened at each step).</summary>
    internal IAudioMixer? Mixer;
    /// <summary>Runs a delegated sub-agent turn (set by ActionService; null: delegate is unsupported).</summary>
    internal Func<Subagent.Delegation, CancellationToken, Task<string>>? Delegate => delegating;

    /// <summary>
    /// Runs a batch of 1–MaxSteps steps and returns the result text for the model or the bar. Refuses ("Paused ·
    /// Another action is pending.") if another batch is running or an approval is pending; the batch is cancelled by
    /// <c>ct</c> or by a takeover.
    /// </summary>
    internal async Task<string> Act(Step[] steps, bool localOnly, CancellationToken ct, OpenContext? open = null)
    {
        if (steps is not { Length: > 0 and <= StepRules.MaxSteps
            }) throw new InvalidDataException($"Expected 1–{StepRules.MaxSteps} actions");
        ct.ThrowIfCancellationRequested();
        if (executing is { IsCancellationRequested: false }
            || reviewing?.Invoke() == true) throw new PausedException("Paused · Another action is pending.");
        using var token = executing = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try { return await Execute(steps, localOnly, open, token.Token); }
        finally { if (executing == token) executing = null; }
    }

    // disarm() once the batch is valid, admitted and still current; then each step goes to the
    // handler of its action (ActionDispatcher) until one of them stops the batch.
    async Task<string> Execute(Step[] steps, bool localOnly, OpenContext? open, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        disarm?.Invoke();
        if (!localOnly) shortcuts.Reset();
        var context = new ActionContext(this, desktop, guard, localOnly, open, steps.Length, ct, zoom: zoom);
        for (int index = 0; index < steps.Length; index++)
        {
            // Consecutive delegate steps of one model batch run together (the sub-agents always read only).
            int end = index;
            while (end < steps.Length && Together(steps[end])) end++;
            if (!localOnly && end - index > 1)
            {
                var parts = new List<ActionContext>();
                for (int i = index; i < end; i++)
                    parts.Add(new ActionContext(this, desktop, guard, localOnly, open, 1, ct, parallel: true) { Index = i });
                var outcomes = await Task.WhenAll(parts.Select(part => ActionDispatcher.RunAsync(steps[part.Index], part, Admit)));
                // The answers are appended in the order of the steps, whatever order they finished in.
                foreach (var part in parts) if (part.Result.Length > 0) context.Append(part.Result);
                index = end - 1;
                if (outcomes.Any(ok => !ok)) break;
                continue;
            }
            context.Index = index;
            if (!await ActionDispatcher.RunAsync(steps[index], context, Admit)) break;
        }
        return context.Result;
    }

    // A delegate step that can run beside others: unnamed (a named one keeps a session, one task at a time) and read-only.
    static bool Together(Step step)
    {
        if (step.action != "delegate") return false;
        try { var delegation = Subagent.Parse(step.text ?? ""); return delegation.Name == null && !delegation.CanAct; }
        catch (InvalidDataException) { return false; }
    }

    /// <summary>text.match(/.{1,60}/gsu): splits by Unicode code points, never in the middle of a surrogate pair.</summary>
    internal static IEnumerable<string> Chunks(string text, int size) => Handlers.TypeHandler.Chunks(text, size);
}
