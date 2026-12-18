// press.
using System.Text.RegularExpressions;
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>press</c>: a key shortcut from <see cref="StepRules.ChordPattern"/>. Reviewed, unless it is a safe
/// navigation key (<see cref="SafeKey"/>); a media key goes to whatever player Windows chooses, never to the
/// screen.
/// </summary>
internal sealed class PressHandler : StepHandler
{
    /// <summary>Note returned to the model after a media key, in place of the screen comparison.</summary>
    internal const string MediaKeySent =
        "The media key was sent to the player Windows routes it to. Do not press it again unless the user asks.";

    /// <summary>
    /// Keys that never need review: navigation, tab switching, alt+f4 (closes a window without confirmation, like
    /// primary+q/w on macOS) and the media keys.
    /// </summary>
    static readonly Regex SafeKey = new(
        @"^(?:tab|shift\+tab|escape|left|right|up|down|home|end|pageup|pagedown|primary\+[lfta=\-1-9]|ctrl\+(?:shift\+)?tab|alt\+f4|" +
        @"playpause|nexttrack|prevtrack|volumeup|volumedown|volumemute)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // A media key goes to whatever player Windows routes it to, not to the screen: no target to check, and pressing
    // it again (pause, then play) is never "no visible effect" (the player may be a background tab).
    static readonly Regex MediaKey = new(@"^(?:playpause|nexttrack|prevtrack|volumeup|volumedown|volumemute)\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The step presses a media key.</summary>
    internal static bool IsMediaKey(Step step) => step.action == "press" && MediaKey.IsMatch(Piloto.Compat.Js.Trim(step.text ?? ""));

    /// <inheritdoc/>
    internal override string Action => "press";
    /// <inheritdoc/>
    protected override bool RequiresText => true;
    /// <inheritdoc/>
    internal override bool Mutates => true;
    /// <inheritdoc/>
    internal override bool NeedsReview(Step step) => !SafeKey.IsMatch(step.text ?? "");
    /// <inheritdoc/>
    internal override bool Untargeted(Step step) => IsMediaKey(step);

    /// <inheritdoc/>
    protected override void ValidateBefore(StepInput input)
    {
        if (!StepRules.IsChord(input.Text!)) throw new InvalidDataException("Unsupported shortcut");
    }

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        context.Desktop.Press(step.text!);
        return await context.Settle(step);
    }
}
