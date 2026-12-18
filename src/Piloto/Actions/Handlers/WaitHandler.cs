// wait.
namespace Piloto.Actions.Handlers;

/// <summary><c>wait</c>: waits 400 ms (for the screen to settle). Not reviewed; nothing is compared.</summary>
internal sealed class WaitHandler : StepHandler
{
    /// <inheritdoc/>
    internal override string Action => "wait";

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        await context.Delay(400);
        return true;
    }
}
