// A long step of an agent goal (record, open) watched for a takeover while it runs.
namespace Piloto.Actions;

/// <summary>
/// Runs a long step of an agent goal, checking every 100 ms whether the person took control. A takeover
/// cancels the step and is rethrown; the app picker is tolerated while the person chooses, and its final
/// pointer becomes the new reference.
/// </summary>
internal sealed class TakeoverWatch(ActionContext context)
{
    readonly int startPicks = context.Desktop.Picks;
    int seenPicks = context.Desktop.Picks;
    Exception? takeover;

    /// <summary>Runs <paramref name="run"/> under watch and checks control again when it ends.</summary>
    internal async Task<string> Run(Func<CancellationToken, Task<string>> run)
    {
        using var running = CancellationTokenSource.CreateLinkedTokenSource(context.Token);
        var watching = Watch(running);
        string value;
        try { value = await run(running.Token); }
        catch (OperationCanceledException) when (takeover != null) { throw takeover; }
        finally { running.Cancel(); await watching; }
        if (takeover != null) throw takeover;
        // A choice that finished before any tick saw it (a shortcut opens at once) is rebased here.
        if (!context.Token.IsCancellationRequested)
        {
            if (context.Desktop.Picks != seenPicks) { seenPicks = context.Desktop.Picks; context.Check(reviewed: true, ownerFocus: true); }
            else context.Check(ownerFocus: seenPicks != startPicks);
        }
        return value;
    }

    async Task Watch(CancellationTokenSource running)
    {
        try
        {
            while (!running.IsCancellationRequested)
            {
                await Task.Delay(100, running.Token);
                // While the person uses the picker, nothing counts; afterwards its final pointer is the new
                // reference.
                if (context.Desktop.Selecting) continue;
                // A choice was made: its pointer is the new reference at once, and movement and typing count again
                // right away; only the bar's focus (owner of the picker) is excused until the app comes up.
                if (context.Desktop.Picks != seenPicks)
                {
                    seenPicks = context.Desktop.Picks;
                    context.Check(reviewed: true, ownerFocus: true);
                    continue;
                }
                context.Check(ownerFocus: seenPicks != startPicks);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { takeover = e; running.Cancel(); }
    }
}
