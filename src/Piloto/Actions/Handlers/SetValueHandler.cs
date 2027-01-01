// set_value, written into a field through accessibility.
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>set_value</c>: writes the text into the text box or combo box at (x, y) through the ValuePattern (a slider
/// through the RangeValuePattern), without the pointer or the keyboard. Reviewed; the field is compared again right
/// before the write.
/// </summary>
internal sealed class SetValueHandler(bool append = false) : StepHandler
{
    /// <inheritdoc/>
    internal override string Action => append ? "append_text" : "set_value";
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
    protected override void ValidateAfter(StepInput input)
    {
        if (append && (input.Element != null || input.Text!.Contains('\0')))
            throw new InvalidDataException("Use append_text with x, y and plain text.");
    }

    /// <inheritdoc/>
    internal override string Signature(Step step, Map.Item? item) => item != null
        ? Serialize(step.action, item.Window, item.Target.Id, step.text)
        : Serialize(step.action, Math.Round(step.x!.Value / 5, MidpointRounding.AwayFromZero),
            Math.Round(step.y!.Value / 5, MidpointRounding.AwayFromZero), step.text);

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        if (!context.LocalOnly) await context.Guard.Recheck(before, step);
        if (step.Caret is { } expected) context.Desktop.UpdateCaret(expected);
        else if (before.Target?.VisiblePoint is Point point) context.Desktop.BindKeyboard(point);
        if (append)
        {
            var replacement = step.DeleteSelection ? "" : step.text!;
            await context.Guard.AppendText(before, replacement, step.Caret);
            if (step.Caret is { } caret)
            {
                context.Desktop.UpdateCaret(caret with { Offset = caret.Start + replacement.Length,
                    Length = caret.Length - (caret.End - caret.Start) + replacement.Length, Anchor = null, Column = null });
            }
        }
        else await context.Guard.SetValue(before, step.text!);
        await context.Delay(55);
        return await context.Verify(step);
    }
}
