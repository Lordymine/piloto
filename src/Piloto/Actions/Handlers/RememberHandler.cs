// remember: keeps a short fact for later sessions.
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>remember</c>: saves the text in the app's memory (memory.json), read back into the prompt of later sessions.
/// Reviewed (the user confirms what is kept across sessions) and not mutating: nothing on the desktop changes.
/// </summary>
internal sealed class RememberHandler : StepHandler
{
    /// <inheritdoc/>
    internal override string Action => "remember";
    /// <inheritdoc/>
    protected override bool RequiresText => true;
    /// <summary>The memory changes: the user confirms what is kept.</summary>
    internal override bool NeedsReview(Step step) => true;
    /// <summary>No pointer or keyboard input: nothing to take over.</summary>
    internal override bool ChecksControlFirst => false;

    /// <inheritdoc/>
    internal override Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        context.Append(Piloto.Infrastructure.Memory.Shared.Remember(step.text!) ? "Remembered." : "Nothing to remember.");
        return Task.FromResult(true);
    }
}