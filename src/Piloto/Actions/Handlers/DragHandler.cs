// drag, validated and run like the other pointer inputs.
using System.Text.Json.Nodes;
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>drag</c>: presses the left button at (x, y), goes through the optional <c>path</c> (up to
/// <see cref="StepRules.MaxPath"/> points) to (x2, y2) and releases. Reviewed like a click; the start is compared again
/// before the pointer reaches it.
/// </summary>
internal sealed class DragHandler : StepHandler
{
    /// <inheritdoc/>
    internal override string Action => "drag";
    /// <inheritdoc/>
    internal override bool Mutates => true;
    /// <inheritdoc/>
    internal override bool NeedsReview(Step step) => true;

    /// <inheritdoc/>
    internal override string Signature(Step step, Map.Item? item) => Serialize(step.action,
        Math.Round(step.x!.Value / 5), Math.Round(step.y!.Value / 5), Math.Round(step.x2!.Value / 5), Math.Round(step.y2!.Value / 5),
            step.path?.Length ?? 0);

    /// <inheritdoc/>
    protected override void ValidateAfter(StepInput input)
    {
        input.CheckPosition(required: true);
        input.X2 = input.Number("x2"); input.Y2 = input.Number("y2");
        if (input.X2 is not (>= 0 and <= 1000) || input.Y2 is not (>= 0 and <= 1000)) throw new InvalidDataException("Invalid drag end");
        if (input.Present("path")) input.Path = ReadPath(input["path"]);
        input.Text = null;
    }

    static double[][] ReadPath(JsonNode? node)
    {
        if (node is not JsonArray { Count: > 0 and <= StepRules.MaxPath } points) throw new InvalidDataException("Invalid drag path");
        var path = new double[points.Count][];
        for (int k = 0; k < points.Count; k++)
        {
            if (points[k] is not JsonArray { Count: 2 } pair) throw new InvalidDataException("Invalid drag path");
            if (StepInput.Number(pair[0]) is not (>= 0 and <= 1000)
                || StepInput.Number(pair[1]) is not (>= 0 and <= 1000)) throw new InvalidDataException("Invalid drag path");
            path[k] = [StepInput.Number(pair[0])!.Value, StepInput.Number(pair[1])!.Value];
        }
        return path;
    }

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        using var pin = context.Desktop.PinPointer(context.Physical(step.x!.Value, step.y!.Value));
        // As for a click: the start is compared before the pointer reaches it.
        if (!context.LocalOnly) await context.Guard.Recheck(before, step);
        var points = new List<Point> { context.Physical(step.x!.Value, step.y!.Value) };
        foreach (var p in step.path ?? []) points.Add(context.Physical(p[0], p[1]));
        points.Add(context.Physical(step.x2!.Value, step.y2!.Value));
        // The approach to the start is made of real pointer-input moves (as the stroke), not SetCursorPos: an app that
        // tracks pointer input (Paint) still believed the pointer was over the tool just clicked, and the press went
        // there, so the first stroke after any toolbar click was lost (reproduced by --paint-drag).
        await context.Glide(points[0], context.Desktop.Slow ? 16 : 8, drag: true);
        await context.Delay(60);
        context.Observed = context.Check();
        context.Desktop.Align(context.Last, context.Observed);
        context.Check();
        await Stroke(points, context);
        if (!context.LocalOnly) await context.Delay(context.Desktop.Slow ? 250 : 55);
        return await context.Verify(step);
    }

    // The button is always released: after the stroke, and on a takeover, Stop, cancellation or failure.
    static async Task Stroke(List<Point> points, ActionContext context)
    {
        context.Desktop.Button(true);
        try
        {
            await context.Delay(25);
            for (int k = 1; k < points.Count; k++)
            {
                var to = points[k];
                var last = context.Last;
                int frames = Math.Clamp((int)Math.Ceiling(Math.Sqrt(Math.Pow(to.X - last.X, 2) + Math.Pow(to.Y - last.Y, 2)) / 10), 1, 120);
                await context.Glide(to, frames, drag: true);
            }
            await context.Delay(25);
            context.Check();
        }
        finally { context.Desktop.Button(false); }
    }
}
