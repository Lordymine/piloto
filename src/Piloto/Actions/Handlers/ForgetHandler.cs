// forget: drops a kept fact from the app's memory.
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>forget</c>: removes from the app's memory (memory.json) every fact containing the text. Reviewed, because it
/// changes what later sessions will know. It touches nothing on the desktop.
/// </summary>
internal sealed class ForgetHandler : StepHandler
{
    /// <inheritdoc/>
    internal override string Action => "forget";
    /// <inheritdoc/>
    protected override bool RequiresText => true;
    /// <summary>The memory changes: the user confirms what is dropped.</summary>
    internal override bool NeedsReview(Step step) => true;
    /// <summary>No pointer or keyboard input: nothing to take over.</summary>
    internal override bool ChecksControlFirst => false;

    /// <inheritdoc/>
    internal override Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        var removed = Piloto.Infrastructure.Memory.Shared.Forget(step.text!);
        context.Append(removed > 0 ? $"Forgot {removed} memories." : "Nothing matched.");
        return Task.FromResult(true);
    }
}