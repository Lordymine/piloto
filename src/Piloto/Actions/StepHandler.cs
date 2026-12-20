// One action of the desktop tool: what it accepts, how the
// guard treats it and how it runs. Each action is a StepHandler in Actions/Handlers, registered in ActionDispatcher.
using System.Text.Json;
namespace Piloto.Actions;

/// <summary>
/// Base of every action handler: one derived class per action name of the desktop tool (<c>click</c>, <c>drag</c>,
/// <c>volume</c>…), registered once in <see cref="ActionDispatcher"/>.
/// </summary>
/// <remarks>
/// <para>The base holds what every action shares, so that the handler declares only what differs:</para>
/// <list type="bullet">
/// <item><b>Validation</b> (<see cref="Validate"/>): the text check (<see cref="RequiresText"/>), the position check
/// (<see cref="RequiresPosition"/>) and the order between them, which decides the error the model sees when a step has several
/// errors. The handler adds its own checks in <see cref="ValidateBefore"/> (before the position) and
/// <see cref="ValidateAfter"/> (after it).</item>
/// <item><b>Guard policy</b> read by <see cref="StepGuard"/>: <see cref="NeedsReview"/> (approval and reference
/// frame), <see cref="Mutates"/> (before/after comparison and "no visible effect"), <see cref="Untargeted"/>
/// (inputs routed by Windows, never by the screen) and <see cref="Signature"/> (what counts as "the same input").</item>
/// <item><b>Execution</b>: the dispatcher does the takeover check, the status line, the sandbox admission and
/// the guard's <c>BeforeStep</c>; then the handler runs the input in <see cref="ExecuteAsync"/> with the batch's
/// <see cref="ActionContext"/> (pointer, takeover checks, after-step comparison and result for the
/// model).</item>
/// </list>
/// <para>A new action is a new derived class registered in <see cref="ActionDispatcher"/>.</para>
/// </remarks>
internal abstract class StepHandler
{
    /// <summary>Name of the action in the tool (<c>step.action</c>), unique in the dispatcher.</summary>
    internal abstract string Action { get; }

    /// <summary>The step requires nonempty text within the size limit for its action.</summary>
    protected virtual bool RequiresText => false;
    protected virtual int TextLimit(string? text) => 5000;

    /// <summary>
    /// The step must carry a position (x, y in 0–1000); otherwise, "Invalid position". A position sent to any other
    /// action is checked too.
    /// </summary>
    protected virtual bool RequiresPosition => false;

    /// <summary>
    /// The executor checks for a takeover (pointer, focus on the bar, typing) at the start of the step. Steps that draw on the
    /// overlay, open an app or record do not move the pointer and skip this check.
    /// </summary>
    internal virtual bool ChecksControlFirst => true;

    /// <summary>
    /// The step acts on the control under its (x, y): the guard identifies that control in the accessibility map, a model
    /// step without a position uses the pointer's, and the target is compared again before the pointer reaches it. Only the
    /// click family.
    /// </summary>
    internal virtual bool HasScreenTarget => false;

    /// <summary>
    /// The step changes the desktop: the guard keeps the reference frame, compares the screen after it and refuses the identical
    /// repetition of an input that had no visible effect.
    /// </summary>
    internal virtual bool Mutates => false;

    /// <summary>
    /// Review classification: the step waits for approval (with confirmations on) and is compared with the reference
    /// frame before running. It also decides whether a local batch skips the guard.
    /// </summary>
    internal virtual bool NeedsReview(Step step) => false;

    /// <summary>
    /// The guard compares the target's crop with the reference frame before acting. A step that re-reads the target
    /// through accessibility right before its input (set_value) does not need the pixel comparison.
    /// </summary>
    internal virtual bool ChecksFrame => true;

    /// <summary>
    /// The input goes wherever Windows routes it, not to the screen (media keys): no repetition refusal, and an unchanged
    /// screen afterwards is not a failed input.
    /// </summary>
    internal virtual bool Untargeted(Step step) => false;

    /// <summary>What identifies "the same input" for the guard's repetition refusal (default: action and original text).</summary>
    internal virtual string Signature(Step step, Map.Item? item) =>
        // The original text, compared ordinally: no UTF-8 writer between two different lone surrogates.
        step.action + "\u0000" + (step.text == null ? "\u0001" : "\u0002" + step.text);

    /// <summary>
    /// Validates a step's fields in a fixed order (text, the action's own fields, position, the rest) and
    /// fills in <paramref name="input"/>; throws <see cref="InvalidDataException"/> with the message the model sees.
    /// </summary>
    internal void Validate(StepInput input)
    {
        input.CheckElement();
        if (RequiresText && (string.IsNullOrEmpty(input.Text) || input.Text.Length > TextLimit(input.Text))) throw new InvalidDataException("Invalid text");
        ValidateBefore(input);
        // An element index of the hints replaces the position.
        input.CheckPosition(RequiresPosition && input.Element == null);
        ValidateAfter(input);
    }

    /// <summary>The action's own checks that come before the position check (app name, shortcut, scroll, seconds).</summary>
    protected virtual void ValidateBefore(StepInput input) { }

    /// <summary>The action's own checks that come after the position check (region, drag, window, volume).</summary>
    protected virtual void ValidateAfter(StepInput input) { }

    /// <summary>
    /// The step as it will run, decided right before the sandbox admission (a click without a position uses the pointer's).
    /// Default: unchanged.
    /// </summary>
    internal virtual Step Prepare(Step step, ActionContext context) => step;

    /// <summary>
    /// Runs the step after the guard's <c>BeforeStep</c> and says whether the batch continues (false: the screen did not change, or the batch
    /// was cancelled during the step).
    /// </summary>
    internal abstract Task<bool> ExecuteAsync(Step step, Before before, ActionContext context);

    /// <summary>JSON signature of the action and its rounded fields (the guard's repetition comparison).</summary>
    protected static string Serialize(params object?[] fields) => JsonSerializer.Serialize(fields);
}
