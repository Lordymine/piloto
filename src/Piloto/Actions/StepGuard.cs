using System.Diagnostics;
namespace Piloto.Actions;

/// <summary>Reading of the active window's controls: window title and controls (name, role, rectangle) from UIA.</summary>
internal sealed record Snapshot(string Window, Map.Entry[] Controls);

/// <summary>
/// Platform adapter: snapshot of the active window, identity check of a control and native activation.
/// On Windows it is implemented by UI Automation (Desktop/WindowsControls); in the tests, by doubles.
/// </summary>
internal interface IControlAdapter
{
    /// <summary>Reads the active window's controls; null when there is no reading (no window or an error).</summary>
    Task<Snapshot?> Snapshot(CancellationToken ct);
    /// <summary>Snapshot with the agent's extra roles (adapters without them return the ordinary snapshot).</summary>
    Task<Snapshot?> Snapshot(bool extended, CancellationToken ct) => Snapshot(ct);
    /// <summary>Checks whether the target control is still there, with the same name, role and position.</summary>
    Task<bool> Matches(Map.Item target, CancellationToken ct);
    /// <summary>Activates the control through accessibility (no pointer); <c>check</c> is called to keep the takeover check.</summary>
    Task<bool> Press(Map.Item target, Func<Task> check, CancellationToken ct);
    /// <summary>Releases the adapter's resources (called when the access is closed).</summary>
    void Close() { }
}

/// <summary>
/// Exclusive access to the adapter: only one operation at a time reads the active snapshot, with a time limit (310 ms for the
/// snapshot, 520 ms for the others). A timeout invalidates the following targets; uncertain input is never repeated.
/// </summary>
internal sealed class ControlAccess(IControlAdapter? adapter, int? limit = null) : IDisposable
{
    CancellationTokenSource? pending;
    /// <summary>Cancels the pending operation and closes the adapter.</summary>
    public void Close() { pending?.Cancel(); adapter?.Close(); }
    /// <summary>
    /// End of the access: <c>Close</c> and then disposes the pending source (with the CancelAfter timer). A native call
    /// still running past the limit keeps a token whose cancellation it can still read.
    /// </summary>
    public void Dispose()
    {
        var last = pending;
        Close();
        pending = null;
        last?.Dispose();
    }
    async Task<T?> Run<T>(string method, Func<IControlAdapter, CancellationToken, Task<T>> call)
    {
        if (adapter == null || (pending != null && method != "snapshot")) return default;
        pending?.Cancel();
        var controller = pending = new CancellationTokenSource();
        controller.CancelAfter(limit ?? (method == "snapshot" ? 310 : 520));
        try
        {
            // The adapter must not outlive the limit, even if a native call ignores its token.
            var result = await call(adapter, controller.Token).WaitAsync(controller.Token);
            return controller.IsCancellationRequested ? default : result;
        }
        catch { return default; }
        finally { if (pending == controller) pending = null; }
    }
    /// <summary>Snapshot of the active window (cancels the previous operation); null on timeout or failure.</summary>
    public Task<Snapshot?> Snapshot(bool extended = false) => Run("snapshot", (a, ct) => extended ? a.Snapshot(true, ct) : a.Snapshot(ct));
    /// <summary>Checks the target's identity; false if another operation is pending, on timeout or on error.</summary>
    public Task<bool> Matches(Map.Item target) => Run("matches", (a, ct) => a.Matches(target, ct));
    /// <summary>Native activation of the target; false when it could not be confirmed (the caller never repeats the click).</summary>
    public Task<bool> Press(Map.Item target, Func<Task> check) => Run("press", (a, ct) => a.Press(target, check, ct));
}

/// <summary>Agent pause: the message ("Paused · …") goes to the bar and the plan stops without running the step.</summary>
internal sealed class PausedException(string message) : InvalidOperationException(message);
/// <summary>Confirmation request to the user: the step, the target control (if any), the reference frame and the stop signal.</summary>
internal sealed record Approval(Step Step, Map.Item? Item, object Frame, CancellationToken Signal);
/// <summary>
/// Result of <c>BeforeStep</c>: <c>Pressed</c> = the button was already activated through accessibility (the handler does not click);
/// <c>Frame</c> and <c>Target</c> = reference for the <c>Recheck</c> check right before the input.
/// </summary>
internal sealed record Before(bool Pressed = false, object? Frame = null, Map.Item? Target = null);

/// <summary>
/// Guard of each model step: before, checks the target, asks for confirmation when the action
/// requires it and verifies that the screen did not change; after, compares the screen to tell the model whether there was an effect and blocks the
/// repetition of an input without effect. Used by the executor (Actions/Executor) and by the <c>StepHandler</c>s; one per bar.
/// </summary>
internal sealed class StepGuard : IDisposable
{
    /// <summary>Result for the model when the screen did not change after the action (English text).</summary>
    internal const string Uncertain = "No visible change. Inspect the next image. Do not repeat this input or assume it worked.";
    /// <summary>Result for the model when the screen changed after the action.</summary>
    internal const string Changed = "The screen changed. Check the result in the new image before continuing.";
    // The policy of each action (review, mutation, media keys, retry signature) is its StepHandler's (Actions/Handlers);
    // these keep the names the guard and its callers use. An unknown action is never reviewed and changes nothing.
    static StepHandler? Handler(Step step) => ActionDispatcher.Find(step.action);
    /// <summary>Media key; it goes to whatever player Windows chooses (PressHandler).</summary>
    internal static bool IsMediaKey(Step step) => Handlers.PressHandler.IsMediaKey(step);

    /// <summary>
    /// Click at the center (±1 px) of a known button: it is activated through accessibility instead of the pointer.
    /// The model cannot grant itself permission with a "confirmed" mark or an answer.
    /// </summary>
    internal static bool CenterButton(Step step, Map.Item? item) =>
        step.action == "click" && item?.Target.Role == "button" && Math.Abs(step.x!.Value - item.X) <= 1
            && Math.Abs(step.y!.Value - item.Y) <= 1;
    // A control's name comes from the active app and cannot establish intent.
    /// <summary>
    /// Confirmations on (default); the user turns them off in the tray menu ("confirmActions"
    /// preference). <c>NeedsReview</c> keeps the classification; only the confirmation request honors this.
    /// </summary>
    internal static bool Confirm = true;
    /// <summary>The step will ask the user for confirmation: confirmations are on and the action requires review.</summary>
    internal static bool RequiresApproval(Step step) => Confirm && NeedsReview(step);
    /// <summary>
    /// The action requires review (decided by the handler's <c>NeedsReview</c>): drag presses like a click; only
    /// closing a window asks; safe and media keys never ask; volume never asks.
    /// </summary>
    internal static bool NeedsReview(Step step) => Handler(step)?.NeedsReview(step) == true;
    /// <summary>The action changes something on screen (click, typing…); unknown actions change nothing.</summary>
    internal static bool Mutates(Step s) => Handler(s)?.Mutates == true;
    static string Signature(Step s, Map.Item? item) =>
        Handler(s) is { } handler ? handler.Signature(s, item) : s.action + "\u0000" + (s.text == null ? "\u0001" : "\u0002" + s.text);
    static void Stale([System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        if (Environment.GetEnvironmentVariable("PILOTO_TRACE") == "1") Console.WriteLine("stale at StepGuard.cs:" + line);
        throw new PausedException("Paused · The target changed. Ask again.");
    }

    sealed class Observation(object? frame) { public object? Frame = frame; public Task<List<Map.Item>>? Map; }

    readonly ControlAccess access;
    readonly Func<Rectangle?> bounds;
    readonly Func<Approval, Task<bool>> approve;
    readonly Func<object, object?, Step, bool> patchMatches;
    readonly Action<Step> showLabel;
    readonly Func<int, CancellationToken, Task> delay;
    /// <summary>Reads the current screen frame; replaceable, so the tests can interleave a reset.</summary>
    internal Func<Task<object?>> Read;
    CancellationTokenSource controller = new();
    Observation? observation;
    string? retry, attempt;
    (object Frame, long At)? cached;
    /// <summary>The last action had no visible effect; the next action that changes the screen pauses until a new screen arrives.</summary>
    internal bool Unverified { get; private set; }

    /// <summary>
    /// Creates the bar's guard: access to the controls, bounds of the target window, frame reading, confirmation request,
    /// crop comparison, on-screen marking and delay (replaceable in the tests).
    /// </summary>
    internal StepGuard(ControlAccess access, Func<Rectangle?> bounds, Func<Task<object?>> read, Func<Approval, Task<bool>> approve,
        Func<object, object?, Step, bool> patchMatches, Action<Step> showLabel, Func<int, CancellationToken, Task>? delay = null)
    {
        (this.access, this.bounds, Read, this.approve, this.patchMatches, this.showLabel) =
            (access, bounds, read, approve, patchMatches, showLabel);
        this.delay = delay ?? ((ms, ct) => Task.Delay(ms, ct));
        Reset();
    }
    /// <summary>New request: cancels the previous signal, closes the access and forgets the observation, repetition and stored frame.</summary>
    internal void Reset()
    {
        controller.Cancel();
        controller = new();
        access.Close();
        observation = null; retry = attempt = null; cached = null;
        Unverified = false;
    }
    /// <summary>Stop signal of the current request; cancelled by <c>Reset</c> (new request, Esc or takeover).</summary>
    internal CancellationToken Signal => controller.Token;
    /// <summary>
    /// End of the guard (the bar closing): cancels the signal and disposes the access (its pending source holds the
    /// CancelAfter timer). The signal is only a stop mark that late continuations and <c>Reset</c> still touch: cancelling releases it.
    /// </summary>
    public void Dispose()
    {
        controller.Cancel();
        access.Dispose();
    }

    async Task<List<Map.Item>> ReadMap(bool extended = false)
    {
        if (bounds() is not Rectangle area) return [];
        var snapshot = await access.Snapshot(extended);
        return snapshot == null ? [] : Map.Build(snapshot.Window, snapshot.Controls, area, extended);
    }

    /// <summary>"Point to X": finds the control by name (<c>Map.PointTarget</c> grammar) and shows the mark; false if not found.</summary>
    internal async Task<bool> Point(string text, string language, bool strict)
    {
        // strict: the English grammar only; the bar alone also accepts its Portuguese forms.
        if (Map.PointTarget(text, language, strict) is not Map.Query target) return false;
        var signal = Signal;
        var item = Map.Find(await ReadMap(), target);
        if (item == null || signal.IsCancellationRequested || !await access.Matches(item) || signal.IsCancellationRequested) return false;
        showLabel(new Step("label", target.Label, item.X, item.Y));
        return true;
    }

    /// <summary>
    /// Starts reading the controls for a new frame (only for a command, never for idle live video) and returns
    /// the control hints for the model when <c>share</c>; without permission to share, the model does not wait for the reading.
    /// <c>extended</c> (agent mode with hints) reads the extra roles and shares up to 80 hints; a click's identity
    /// still uses only the control roles (Map.Hit).
    /// </summary>
    internal async Task<string> Observe(object? frame, bool share = false, bool extended = false)
    {
        if (frame == null) { observation = null; access.Close(); return ""; }
        var current = observation = new Observation(frame) { Map = ReadMap(extended) };
        if (!share) return "";
        var controls = await current.Map;
        return observation != current ? "" : extended ? Map.Hints(Map.Distinct(controls), Map.AgentHintLimit) : Map.Hints(controls);
    }

    /// <summary>Frame read by <c>After</c> less than 180 ms ago (avoids another capture); null if there is none or it is old.</summary>
    internal object? TakeFrame()
    {
        var value = cached;
        cached = null;
        return value is { } c && Stopwatch.GetElapsedTime(c.At).TotalMilliseconds < 180 ? c.Frame : null;
    }

    /// <summary>
    /// Guard before the step: pauses if the screen was not checked or if it repeats an action without effect; finds the control
    /// under the click; asks for confirmation when needed; checks that the target's crop did not change; activates centered buttons
    /// through accessibility. Throws <c>PausedException</c> when the target changed.
    /// </summary>
    internal async Task<Before> BeforeStep(Step step, Func<bool, Task> check)
    {
        var signal = Signal;
        var current = observation;
        cached = null;
        signal.ThrowIfCancellationRequested();
        if (Unverified && current?.Map == null && Mutates(step)) throw new PausedException("Paused · Waiting for a new screen.");
        var handler = Handler(step);
        bool click = handler?.HasScreenTarget == true;
        Map.Item? item = null;
        if (click && step.x != null && current != null) item = Map.Hit(await (current.Map ??= ReadMap()), step.x.Value, step.y!.Value);
        signal.ThrowIfCancellationRequested();
        if (handler?.Mutates == true && !handler.Untargeted(step))
        {
            attempt = Signature(step, item);
            if (attempt == retry) throw new PausedException("Paused · That action had no visible effect.");
        }
        bool review = NeedsReview(step);
        if (!click && !review) return new Before();
        await check(false);
        var frame = current?.Frame ?? await Read();
        if (current == null) observation = new Observation(frame);
        signal.ThrowIfCancellationRequested();
        if (frame == null) Stale();
        // With confirmations off the review prompt is skipped; the reference frame, the patch comparison and the
        // after-action check stay exactly as with a review.
        if (review && Confirm)
        {
            if (!await approve(new Approval(step, item, frame!, signal))) throw new InvalidOperationException("Action cancelled");
            signal.ThrowIfCancellationRequested();
            await delay(85, signal);
            signal.ThrowIfCancellationRequested();
            await check(true);
        }
        // A target must still look as it did in the proposal after confirmation.
        // This also protects unlabelled controls and apps with no accessibility API.
        var now = await Read();
        signal.ThrowIfCancellationRequested();
        if (!patchMatches(frame!, now, step)) Stale();
        await check(false);
        if (item == null) return new Before(Frame: frame);
        if (CenterButton(step, item)) return await PressNatively(item, check, signal);
        return new Before(Frame: frame, Target: item);
    }

    // The centred button of a click is activated through accessibility instead of the pointer.
    async Task<Before> PressNatively(Map.Item item, Func<bool, Task> check, CancellationToken signal)
    {
        // Native activation can await a slow app. Preserve takeover while it runs.
        Exception? paused = null;
        using var stop = new CancellationTokenSource();
        var poll = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                try { await Task.Delay(35, stop.Token); } catch (OperationCanceledException) { return; }
                try { await check(false); }
                catch (Exception e) { if (!signal.IsCancellationRequested && paused == null) { paused = e; access.Close(); } }
            }
        }, CancellationToken.None); // The poll ends with the press (stop), never with the step's signal.
        bool ok;
        try { ok = await access.Press(item, () => check(false)); }
        finally { stop.Cancel(); await poll; }
        if (paused != null) throw paused;
        signal.ThrowIfCancellationRequested();
        // A timed-out activation may have succeeded. Never send a second click.
        if (!ok) throw new PausedException("Paused · Couldn’t confirm this button. No second click was sent.");
        return new Before(Pressed: true);
    }

    /// <summary>Check right before the input: the target and the crop still match <c>BeforeStep</c>, or it pauses.</summary>
    internal async Task Recheck(Before before, Step step)
    {
        var signal = Signal;
        if (before.Target != null && !await access.Matches(before.Target)) Stale();
        signal.ThrowIfCancellationRequested();
        var now = await Read();
        signal.ThrowIfCancellationRequested();
        if (!patchMatches(before.Frame!, now, step)) Stale();
    }

    /// <summary>
    /// Guard after the step: reads the screen (a second sample if it looks the same) and returns <c>Changed</c> or
    /// <c>Uncertain</c> to the model; a media key returns its own text. Actions that do not change the screen return "".
    /// </summary>
    internal async Task<string> After(Step step, bool more)
    {
        if (Handler(step) is not { Mutates: true } handler) return "";
        var signal = Signal;
        var current = observation;
        if (current == null) return "";
        async Task<object> Next()
        {
            signal.ThrowIfCancellationRequested();
            var frame = await Read();
            signal.ThrowIfCancellationRequested();
            return frame ?? throw new InvalidOperationException("No current screen. Paused.");
        }
        var frame = await Next();
        // A media key may change nothing on screen (a player in a background tab); that is not a failed input.
        if (handler.Untargeted(step))
        {
            Unverified = false; retry = null;
            cached = (frame, Stopwatch.GetTimestamp());
            observation = new Observation(frame);
            return Handlers.PressHandler.MediaKeySent;
        }
        // Pay for another sample only if the first frame looks unchanged.
        if (Equals(frame, current.Frame)) { await delay(120, signal); frame = await Next(); }
        Unverified = Equals(frame, current.Frame);
        retry = Unverified ? attempt : null;
        cached = (frame, Stopwatch.GetTimestamp());
        // Another complete call can arrive in this same model response.
        // Keep its baseline, but never reuse the previous control identities.
        observation = new Observation(frame);
        return Unverified ? Uncertain + (more ? " Remaining actions were skipped." : "") : Changed;
    }
}
