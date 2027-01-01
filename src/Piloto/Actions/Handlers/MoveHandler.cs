// move.
namespace Piloto.Actions.Handlers;

/// <summary><c>move</c>: moves the pointer to (x, y). Not reviewed; changes nothing the guard compares.</summary>
internal sealed class MoveHandler : StepHandler
{
    /// <inheritdoc/>
    internal override string Action => "move";
    /// <inheritdoc/>
    protected override bool RequiresPosition => true;

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        if (step.x != null)
        {
            await context.MoveTo(step);
            if (context.Mode == "independent")
            {
                context.Observed = context.Check();
                await context.Park();
                context.Check();
                context.Desktop.Hover();
            }
        }
        return await context.Settle(step);
    }
}
