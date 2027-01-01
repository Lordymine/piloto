// One delegated sub-agent: its own live client, kept for the turn when it is named, answering read-only tasks.
using System.Text.Json.Nodes;
using Piloto.Models;
namespace Piloto.Actions;

/// <summary>
/// A sub-agent for a delegate step: it builds its callbacks (the filtered tool, the screen capture, the nested step
/// run and the answer), asks its client one task at a time and can be kept (a named teammate) so a later task keeps
/// the context. The pieces are injected so the whole exchange can be tested without a bar or a real provider.
/// </summary>
internal sealed class SubagentRunner : IDisposable
{
    /// <summary>The tool rounds of a sub-agent turn (less than a full agent turn: a sub-agent answers briefly).</summary>
    internal const int Rounds = 8;
    /// <summary>How long a sub-agent turn has before it is stopped (2 minutes).</summary>
    internal static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    readonly Func<Step[], CancellationToken, Task<string>> act;
    readonly TimeSpan timeout;
    readonly ILiveClient live;
    CancellationToken turn;
    bool busy;
    TaskCompletionSource<string> done = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal SubagentRunner(Func<ChatCallbacks, ILiveClient> client, Func<Task<string?>> frame,
        Func<Step[], CancellationToken, Task<string>> act, JsonObject tool, string model, string preferences,
        TimeSpan? timeout = null, bool parallel = false, string role = "research", bool canAct = false)
    {
        (this.act, this.timeout) = (act, timeout ?? Timeout);
        var callbacks = new ChatCallbacks
        {
            Model = model,
            Preferences = preferences.Length > 0 ? preferences + "\n" + Subagent.Instructions(role, canAct)
                : Subagent.Instructions(role, canAct),
            ToolOverride = Subagent.Tool(tool, parallel, canAct),
            Frame = frame,
            Act = async (steps, _) =>
            {
                Subagent.Check(steps, parallel, canAct);
                return await this.act(steps, turn);
            },
            Done = text => done.TrySetResult(text),
            Error = message => done.TrySetException(new InvalidOperationException(message)),
            Cancel = () => done.TrySetCanceled(turn),
            Rounds = Rounds,
        };
        live = client(callbacks);
    }

    /// <summary>Asks the sub-agent one task and returns its answer; the same client keeps the context between tasks.</summary>
    internal async Task<string> Run(string task, CancellationToken ct)
    {
        if (busy) throw new InvalidDataException("The sub-agent is already working.");
        busy = true;
        done = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        turn = limit.Token;
        try
        {
            await live.Ask(task).WaitAsync(limit.Token);
            return await done.Task.WaitAsync(limit.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("The sub-agent took too long.");
        }
        finally { busy = false; }
    }

    /// <summary>Ends the sub-agent's client.</summary>
    public void Dispose() => live.Close();
}