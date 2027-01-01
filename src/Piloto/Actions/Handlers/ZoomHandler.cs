// zoom, the region of the desktop the model's images show.
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>zoom</c>: shows only the region (x, y, w, h) in the model's next images, up to the native resolution of the
/// capture; without a region, shows the whole desktop again. Takes no input and changes nothing on the screen.
/// </summary>
internal sealed class ZoomHandler : StepHandler
{
    /// <inheritdoc/>
    internal override string Action => "zoom";
    /// <inheritdoc/>
    internal override bool ChecksControlFirst => false;
    /// <inheritdoc/>
    internal override bool ChecksFrame => false;

    /// <inheritdoc/>
    protected override void ValidateAfter(StepInput input)
    {
        // A position and size together, or nothing (the whole desktop).
        if (input.X == null) return;
        input.CheckPosition(required: true);
        input.CheckRegion();
    }

    /// <inheritdoc/>
    internal override Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        if (step.x == null)
        {
            context.Zoom?.Invoke(null);
            context.Append("Showing the whole desktop.");
        }
        else
        {
            context.Zoom?.Invoke(new RectangleF((float)step.x.Value, (float)step.y!.Value, (float)step.w!.Value, (float)step.h!.Value));
            context.Append($"Showing the region {step.x},{step.y} {step.w}x{step.h} (0-1000 of the desktop).");
        }
        return Task.FromResult(true);
    }
}
