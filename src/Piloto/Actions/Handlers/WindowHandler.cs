// window, validated and run like the other inputs.
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>window</c>: focuses, maximizes, minimizes, restores or closes a window (<see cref="StepRules.WindowCommands"/>), the
/// active one or the optional <c>target</c>; never the bar. Only closing is reviewed (the others are reversible).
/// </summary>
internal sealed class WindowHandler : StepHandler
{
    /// <inheritdoc/>
    internal override string Action => "window";
    /// <inheritdoc/>
    internal override bool Mutates => true;
    /// <inheritdoc/>
    internal override bool NeedsReview(Step step) => step.text == "close";

    /// <inheritdoc/>
    internal override string Signature(Step step, Map.Item? item) => Serialize(step.action, step.text, step.target);

    /// <inheritdoc/>
    protected override void ValidateAfter(StepInput input)
    {
        if (input.Text is not string command
            || !StepRules.WindowCommands.Contains(command)) throw new InvalidDataException("Invalid window command");
        if (!input.Present("target")) return;
        input.Target = input.TrimmedString("target");
        if (input.Target is not { Length: > 0 and <= 160 } target
            || target.Any(char.IsControl)) throw new InvalidDataException("Invalid window target");
    }

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        await context.Desktop.Window(step.text!, step.target, context.Token);
        await context.Delay(context.LocalOnly ? 120 : 350);
        return await context.Verify(step);
    }
}
