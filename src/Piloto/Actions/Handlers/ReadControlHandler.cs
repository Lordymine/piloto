// read_control, read through accessibility.
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>read_control</c>: reads the control at (x, y) through UI Automation and gives the model its role, name, value and
/// text (never a password box). Nothing is sent to the screen, so it is not reviewed and changes nothing.
/// </summary>
internal sealed class ReadControlHandler : StepHandler
{
    /// <inheritdoc/>
    internal override string Action => "read_control";
    /// <inheritdoc/>
    protected override bool RequiresPosition => true;
    /// <inheritdoc/>
    internal override bool HasScreenTarget => true;
    /// <inheritdoc/>
    internal override bool ChecksFrame => false;

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        var info = await context.Guard.Element(before);
        context.Append(info == null ? "Couldn’t read this control." : Describe(info));
        return true;
    }

    /// <summary>The one-line description of a control: role, name, value and text (the last two only when present).</summary>
    internal static string Describe(ElementInfo info)
    {
        var parts = new List<string> { info.Role + ": " + info.Name };
        if (info.Value.Length > 0) parts.Add("value: " + info.Value);
        if (info.Text.Length > 0) parts.Add("text: " + info.Text);
        return string.Join(" · ", parts);
    }
}
