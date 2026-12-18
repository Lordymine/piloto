// volume, on the Windows mixer.
using System.Text.Json;
using System.Text.Json.Nodes;
using Piloto.Desktop;
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>volume</c>: sets, changes or mutes the master volume or an app's volume in the Windows mixer, or only reports it. Never on
/// screen: no review, no frame comparison; the result is the mixer state for the model or for the bar.
/// </summary>
internal sealed class VolumeHandler : StepHandler
{
    /// <inheritdoc/>
    internal override string Action => "volume";

    // Volume is reversible and has no target on screen (the executor runs it on the mixer and returns the mixer
    // state; it never reaches the frame comparison or After): not reviewed, not a mutation.

    /// <summary>
    /// Target (master or an app name) and at most one of level (0–100) and change (±1–100), plus an optional mute; with
    /// none of them, the step only reports the mixer.
    /// </summary>
    protected override void ValidateAfter(StepInput input)
    {
        if (input.Present("target"))
        {
            input.Target = input.TrimmedString("target");
            if (input.Target is not { Length: > 0 and <= StepRules.MaxVolumeTarget } target
                || target.Any(char.IsControl)) throw new InvalidDataException("Invalid volume target");
        }
        if (input.Present("level")) input.Level = input.Number("level") is double l && double.IsFinite(l) && l is >= 0 and <= 100
            ? (int)Math.Round(l, MidpointRounding.AwayFromZero) : throw new InvalidDataException("Invalid volume level");
        if (input.Present("change")) input.Change = input.Integer("change") is int c && c != 0 && Math.Abs(c) <= 100 ? c
            : throw new InvalidDataException("Invalid volume change");
        if (input.Level != null && input.Change != null) throw new InvalidDataException("Use level or change, not both");
        if (input.Present("mute")) input.Mute = input["mute"] is JsonValue mv
            && mv.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? mv.GetValue<bool>()
            : throw new InvalidDataException("Invalid volume mute");
        input.Text = null;
    }

    /// <summary>The 80% cap on the master volume only applies to a model batch (local: the person's own words).</summary>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        var mixer = context.Mixer ?? VolumeControl.Create();
        var state = await Task.Run(() => VolumeControl.Apply(mixer, step, fromModel: !context.LocalOnly), context.Token);
        context.Append(state);
        return true;
    }
}
