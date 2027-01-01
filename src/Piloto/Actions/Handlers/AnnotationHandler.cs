// label, box and line, drawn on the overlay.
namespace Piloto.Actions.Handlers;

/// <summary>
/// Base of the annotations (<see cref="LabelHandler"/>, <see cref="BoxHandler"/>, <see cref="LineHandler"/>): a mark
/// drawn on the overlay at (x, y). They never touch the desktop: no takeover check before, no review, no
/// comparison.
/// </summary>
internal abstract class AnnotationHandler : StepHandler
{
    /// <inheritdoc/>
    protected override bool RequiresPosition => true;
    /// <inheritdoc/>
    internal override bool ChecksControlFirst => false;

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        await context.Desktop.Annotate(step, context.Token);
        context.Token.ThrowIfCancellationRequested();
        return true;
    }
}

/// <summary><c>label</c>: a text label at (x, y); the text is required.</summary>
internal sealed class LabelHandler : AnnotationHandler
{
    /// <inheritdoc/>
    internal override string Action => "label";
    /// <inheritdoc/>
    protected override bool RequiresText => true;
}

/// <summary><c>box</c>: a rectangle (x, y, w, h) with an optional caption.</summary>
internal sealed class BoxHandler : AnnotationHandler
{
    /// <inheritdoc/>
    internal override string Action => "box";
    /// <inheritdoc/>
    protected override void ValidateAfter(StepInput input) => input.CheckRegion();
}

/// <summary><c>line</c>: a line across the region (x, y, w, h) with an optional caption.</summary>
internal sealed class LineHandler : AnnotationHandler
{
    /// <inheritdoc/>
    internal override string Action => "line";
    /// <inheritdoc/>
    protected override void ValidateAfter(StepInput input) => input.CheckRegion();
}
