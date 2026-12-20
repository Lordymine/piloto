// set_value, written into a field through accessibility.
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>set_value</c>: writes the text into the text box or combo box at (x, y) through the ValuePattern (a slider
/// through the RangeValuePattern), without the pointer or the keyboard. Reviewed; the field is compared again right
/// before the write.
/// </summary>
internal sealed class SetValueHandler : StepHandler
{
    /// <inheritdoc/>
    internal override string Action => "set_value";
    /// <inheritdoc/>
    protected override bool RequiresText => true;
    /// <inheritdoc/>
    protected override bool RequiresPosition => true;
    /// <inheritdoc/>
    internal override bool HasScreenTarget => true;
    /// <inheritdoc/>
    internal override bool Mutates => true;
    /// <inheritdoc/>
    internal override bool NeedsReview(Step step) => true;
    /// <inheritdoc/>
    internal override bool ChecksFrame => false;

    /// <inheritdoc/>
    internal override string Signature(Step step, Map.Item? item) => item != null
        ? Serialize(step.action, item.Window, item.Target.Id, step.text)
        : Serialize(step.action, Math.Round(step.x!.Value / 5, MidpointRounding.AwayFromZero),
            Math.Round(step.y!.Value / 5, MidpointRounding.AwayFromZero), step.text);

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        if (!context.LocalOnly) await context.Guard.Recheck(before, step);
        await context.Guard.SetValue(before, step.text!);
        await context.Delay(55);
        return await context.Verify(step);
    }
}
