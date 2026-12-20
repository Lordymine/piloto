// A delegated sub-agent turn (the `delegate` step): a second client of the same provider with a read-only tool.
using Piloto.Actions;
namespace Piloto.Connection;

internal sealed partial class ConnectionService
{
    // The named sub-agents of the turn (a teammate keeps its context between tasks).
    readonly Dictionary<string, SubagentRunner> subagents = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Runs one read-only sub-agent turn: a second client of the same provider, with the read-only tool, the same
    /// prompt context plus what the sub-agent is, answering the task. A named delegation keeps the client for the
    /// next task of the turn. The frame and the nested step run come from ActionService.
    /// </summary>
    internal async Task<string> Delegate(Subagent.Delegation delegation, Func<Task<string?>> frame,
        Func<Step[], CancellationToken, Task<string>> act, CancellationToken ct)
    {
        if (!Configured() || Provider.Length == 0) throw new InvalidOperationException(
            Tr("Choose a connection in Settings and save before sharing your screen."));
        var mode = Provider;
        var key = Providers.ReadKey(mode, Config, Context.KeyStore, Providers.ProcessEnv()) ?? "";
        if (delegation.Name is { } name)
        {
            if (!subagents.TryGetValue(name, out var kept))
                subagents[name] = kept = NewSubagent(mode, key, delegation, frame, act);
            return await kept.Run(delegation.Task, ct);
        }
        using var once = NewSubagent(mode, key, delegation, frame, act);
        return await once.Run(delegation.Task, ct);
    }

    SubagentRunner NewSubagent(string mode, string key, Subagent.Delegation delegation, Func<Task<string?>> frame,
        Func<Step[], CancellationToken, Task<string>> act) =>
        new(cb => NewClient(mode, key, cb), frame, act, DesktopCommands.DesktopTool,
            callbacks?.Model ?? "", callbacks?.PromptContext ?? "", parallel: delegation.Parallel, role: delegation.Role,
            canAct: delegation.CanAct);

    /// <summary>Closes every sub-agent kept during the turn (the named teammates).</summary>
    internal void CloseSubagents()
    {
        foreach (var runner in subagents.Values) runner.Dispose();
        subagents.Clear();
    }
}