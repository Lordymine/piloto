// click, double_click and right_click.
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>click</c>: a left click at (x, y), or where the pointer is. Base of <see cref="DoubleClickHandler"/> and
/// <see cref="RightClickHandler"/>, which only change the button and the count.
/// </summary>
/// <remarks>
/// Always reviewed. The target is the control under the point (<see cref="HasScreenTarget"/>): the guard identifies it, may
/// activate it natively (centered button) and compares it again before the pointer reaches it.
/// </remarks>
internal class ClickHandler : StepHandler
{
    /// <inheritdoc/>
    internal override string Action => "click";
    /// <summary>Mouse button sent to the driver.</summary>
    protected virtual string Button => "left";
    /// <summary>How many clicks the driver sends.</summary>
    protected virtual int Count => 1;
    /// <inheritdoc/>
    internal override bool HasScreenTarget => true;
    /// <inheritdoc/>
    internal override bool Mutates => true;
    /// <inheritdoc/>
    internal override bool NeedsReview(Step step) => true;

    /// <inheritdoc/>
    internal override string Signature(Step step, Map.Item? item) => item != null
        ? Serialize(step.action, item.Window, item.Target.Id)
        : Serialize(step.action, Math.Round(step.x!.Value / 5, MidpointRounding.AwayFromZero),
            Math.Round(step.y!.Value / 5, MidpointRounding.AwayFromZero));

    /// <summary>
    /// Approval may move the pointer: a model click without a position keeps the original destination. Explicit built-in
    /// commands keep their behavior.
    /// </summary>
    internal override Step Prepare(Step step, ActionContext context)
    {
        // An element index is resolved by the guard, which knows the numbered hints.
        if (context.LocalOnly || step.x != null || step.element != null) return step;
        var bounds = context.Bounds;
        double x = (context.Last.X - bounds.X) * 1000d / bounds.Width, y = (context.Last.Y - bounds.Y) * 1000d / bounds.Height;
        if (!(x >= 0 && y >= 0 && x < 1000 && y < 1000)) throw new PausedException("Pointer outside the primary display.");
        return step with { x = x, y = y };
    }

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        var desktop = context.Desktop;
        // The guard resolved an element index to the control's center.
        step = before.Resolved ?? step;
        // The after-review recheck compares the target before the pointer reaches it. With the pointer over it, a
        // hover highlight (Chrome's profile cards, buttons, menus) changes the patch and the click never happened.
        using var pin = desktop.PinPointer(step.x != null ? context.Physical(step.x.Value, step.y!.Value) : context.Last);
        bool rechecked = false;
        if (!context.LocalOnly && step.x != null)
        {
            await context.Guard.Recheck(before, step);
            rechecked = true;
        }
        if (step.x != null)
        {
            await context.MoveTo(step);
            await context.Delay(15);
            context.Observed = context.Check();
        }
        await context.Park();
        if (!context.LocalOnly)
        {
            if (!rechecked) await context.Guard.Recheck(before, step);
            desktop.Align(context.Last, context.Check());
            // A real pointer-input move onto the point first (as for a drag's start): an app that tracks pointer input
            // (Paint) otherwise delivers the click where it last saw the pointer.
            desktop.Drag(context.Last);
            await context.Delay(30);
            context.Check();
        }
        desktop.Click(context.Last, Button, Count);
        if (desktop.VirtualCaret is { } caret)
        {
            if (caret.Rich) desktop.UpdateCaret(await context.Guard.Navigate(caret, "point"));
            context.Append("Private caret positioned in an unfocused field. Type or paste inserts here. Use arrows, home/end, shift+arrows, shift+home/end, primary+home/end, primary+a, backspace or delete for private editing.");
            return true;
        }
        return await context.Settle(step);
    }
}

/// <summary><c>double_click</c>: two left clicks; otherwise a <see cref="ClickHandler"/>.</summary>
internal sealed class DoubleClickHandler : ClickHandler
{
    /// <inheritdoc/>
    internal override string Action => "double_click";
    /// <inheritdoc/>
    protected override int Count => 2;
}

/// <summary><c>right_click</c>: one right click; otherwise a <see cref="ClickHandler"/>.</summary>
internal sealed class RightClickHandler : ClickHandler
{
    /// <inheritdoc/>
    internal override string Action => "right_click";
    /// <inheritdoc/>
    protected override string Button => "right";
}
