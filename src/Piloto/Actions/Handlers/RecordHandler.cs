// record.
using Piloto.Infrastructure;
namespace Piloto.Actions.Handlers;

/// <summary><c>record</c>: records the primary monitor for 1–15 seconds. Reviewed; does not move the pointer.</summary>
internal sealed class RecordHandler : StepHandler
{
    /// <inheritdoc/>
    internal override string Action => "record";
    /// <inheritdoc/>
    internal override bool ChecksControlFirst => false;
    /// <inheritdoc/>
    internal override bool NeedsReview(Step step) => true;

    /// <inheritdoc/>
    protected override void ValidateBefore(StepInput input)
    {
        var seconds = input.Integer("seconds");
        if (seconds is not (>= 1 and <= 15)) throw new InvalidDataException("Record 1–15 seconds");
        input.Seconds = seconds;
    }

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        // In an agent goal, a takeover during the recording stops it (not published) and the goal; an ordinary
        // recording is not watched: the user may move the pointer to demonstrate.
        string file = context.Open?.Agent == true
            ? await context.Watched(token => context.Desktop.Record(step.seconds!.Value, token))
            : await context.Desktop.Record(step.seconds!.Value, context.Token);
        if (context.Token.IsCancellationRequested) return false;
        context.Result = context.LocalOnly ? I18n.Tr("Saved {file}", new Dictionary<string, string> { ["file"] = file })
            : "Saved " + Path.GetFileName(file);
        return true;
    }
}
