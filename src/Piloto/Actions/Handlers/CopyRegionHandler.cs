// copy_region.
using Piloto.Infrastructure;
namespace Piloto.Actions.Handlers;

/// <summary><c>copy_region</c>: copies a capture of the region (x, y, w, h) to the clipboard. Reviewed.</summary>
internal sealed class CopyRegionHandler : StepHandler
{
    /// <inheritdoc/>
    internal override string Action => "copy_region";
    /// <inheritdoc/>
    protected override bool RequiresPosition => true;
    /// <inheritdoc/>
    internal override bool NeedsReview(Step step) => true;
    /// <inheritdoc/>
    protected override void ValidateAfter(StepInput input) => input.CheckRegion();

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        var png = await context.Desktop.CropPng(step, context.Token);
        context.Check();
        context.Desktop.CopyPng(png);
        context.Result = context.LocalOnly ? I18n.Tr("Screenshot copied") : "Screenshot copied";
        return true;
    }
}
