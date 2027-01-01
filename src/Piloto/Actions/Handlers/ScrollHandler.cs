// scroll.
namespace Piloto.Actions.Handlers;

/// <summary><c>scroll</c>: scrolls <c>dy</c> (±3000), at (x, y) when given. Not reviewed; compared afterwards.</summary>
internal sealed class ScrollHandler : StepHandler
{
    /// <inheritdoc/>
    internal override string Action => "scroll";
    /// <inheritdoc/>
    internal override bool Mutates => true;

    /// <inheritdoc/>
    internal override string Signature(Step step, Map.Item? item) => Serialize(step.action, step.dy);

    /// <inheritdoc/>
    protected override void ValidateBefore(StepInput input)
    {
        if (input.Integer("dy") is not int d || Math.Abs(d) > 3000) throw new InvalidDataException("Invalid scroll amount");
        input.Dy = d;
    }

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        using var pin = context.Desktop.PinPointer(step.x != null ? context.Physical(step.x.Value, step.y!.Value) : context.Last);
        if (step.x != null)
        {
            await context.MoveTo(step);
            context.Observed = context.Check();
        }
        await context.Park();
        context.Check();
        context.Desktop.Scroll(step.dy!.Value);
        return await context.Settle(step);
    }
}
