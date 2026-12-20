// toggle, switched through accessibility.
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>toggle</c>: activates the control at (x, y) through accessibility, without the pointer: a check through the
/// TogglePattern, a choice (radio, tab, list or tree item, menu item) through the SelectionItemPattern, an expansion
/// (combo box, menu, tree node) through the ExpandCollapsePattern. Reviewed; the control is compared again before it acts.
/// </summary>
internal sealed class ToggleHandler : StepHandler
{
    /// <inheritdoc/>
    internal override string Action => "toggle";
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
        ? Serialize(step.action, item.Window, item.Target.Id)
        : Serialize(step.action, Math.Round(step.x!.Value / 5, MidpointRounding.AwayFromZero),
            Math.Round(step.y!.Value / 5, MidpointRounding.AwayFromZero));

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        if (!context.LocalOnly) await context.Guard.Recheck(before, step);
        await context.Guard.Toggle(before);
        await context.Delay(55);
        return await context.Verify(step);
    }
}
