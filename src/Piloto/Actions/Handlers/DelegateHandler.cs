// delegate: the main agent hands a read-only research task to a sub-agent.
namespace Piloto.Actions.Handlers;

/// <summary>
/// The <c>delegate</c> action: a read-only sub-agent (its own live client, its own short turn) researches the task
/// and its answer is appended to the result the main model reads. It never changes the desktop.
/// </summary>
internal sealed class DelegateHandler : StepHandler
{
    internal override string Action => "delegate";
    protected override bool RequiresText => true;
    internal override bool ChecksControlFirst => false;
    internal override bool Untargeted(Step step) => true;

    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        if (context.Delegate == null) throw new NotSupportedException("delegate");
        context.Append(await context.Delegate(Subagent.Parse(step.text!) with { Parallel = context.Parallel }, context.Token));
        return true;
    }
}