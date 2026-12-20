// The agent as a function of the live conversation. A goal Gemini delegates runs through
// the bar's own path and comes back with how it ended.
using Piloto.Agent;
using Piloto.Infrastructure;
namespace Piloto.Conversation;

internal sealed partial class ConversationService
{
    // ---- the agent as a function ----
    /// <summary>
    /// The delegated goal in progress: the text, where the progress notes go, the outcome awaited by RunAgentGoal and the plan steps
    /// already reported.
    /// </summary>
    internal sealed class PendingGoal(string goal, IProgress<string>? progress)
    {
        /// <summary>The text asked of the agent (the goal, with the conversation context when there is one).</summary>
        internal readonly string Goal = goal;
        internal bool PointingOnly { get; init; }
        /// <summary>Receives the "Passo concluído: …" notes; null when nobody is following.</summary>
        internal readonly IProgress<string>? Progress = progress;
        /// <summary>Completes with the outcome; continuations do not run inside whoever completes it.</summary>
        internal readonly TaskCompletionSource<AgentOutcome> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>Titles of the plan steps already reported, so they are not repeated.</summary>
        internal readonly HashSet<string> Reported = [];
    }
    PendingGoal? pendingGoal;
    internal bool PointingOnly => pendingGoal?.PointingOnly == true;
    /// <summary>The goal the conversation delegated, while it runs.</summary>
    internal PendingGoal? Pending => pendingGoal;
    Outcome lastOutcome;
    /// <summary>A connection's Done callback: the STATUS line of the reply to a delegated goal is kept for its
    /// outcome.</summary>
    internal void NoteReply(string text) { if (pendingGoal != null) lastOutcome = AgentGoal.ParseReply(text).Outcome; }
    // The request text is not logged for a delegated goal (only its length, by the caller).
    bool quietRequest;
    /// <summary>The request in progress is a delegated goal: its text does not go to the log.</summary>
    internal bool QuietRequest => quietRequest;
    sealed class Reporter(Action<string> report) : IProgress<string> { public void Report(string value) => report(value); }

    /// <summary>
    /// Runs a goal through the bar's own path (Work → AskLive → BeginGoal, continuations through AgentContinues) and returns how it
    /// ended: Finish (done, a question, a takeover) or StopAll (Stop, Esc, "pare", an error, a limit). One at a time
    /// ("ocupado"); runs on the UI thread.
    /// </summary>
    internal async Task<AgentOutcome> RunAgentGoal(string goal, IProgress<string>? progress, CancellationToken ct, bool pointingOnly = false)
    {
        if (pendingGoal != null) return new(false, "ocupado", "O agente já está trabalhando em outro objetivo.");
        var mine = pendingGoal = new PendingGoal(goal, progress) { PointingOnly = pointingOnly };
        using var registration = ct.Register(() => Context.OnUi(() => { if (pendingGoal == mine) Actions.StopAll("Cancelado."); }));
        quietRequest = true;
        Bar.Request = goal;
        try { await Actions.Work(false); }
        catch (Exception e) { CompleteGoal(mine, new(false, "falhou", e.Message)); }
        finally { quietRequest = false; }
        if (Bar.Request == goal) Bar.Request = "";
        // Work returned without starting anything (no connection, a refused request): its status is the reason.
        if (pendingGoal == mine && !Connection.Busy && Actions.Source == null && Actions.Approval == null && Actions.CatalogWait == null)
            CompleteGoal(mine, new(false, "falhou", Status.Length > 0 ? Status : "O pedido não começou."));
        return await mine.Done.Task;
    }
    void CompleteGoal(PendingGoal goal, AgentOutcome outcome)
    {
        if (pendingGoal != goal) return;
        pendingGoal = null;
        lastOutcome = Outcome.Unknown;
        goal.Done.TrySetResult(outcome);
    }
    /// <summary>
    /// A request's Finish: the goal ended with an answer. The answer's STATUS line says whether it is done. Called by
    /// ActionService.Finish.
    /// </summary>
    internal void GoalFinished(string message)
    {
        if (pendingGoal is not { } goal) return;
        var outcome = message == Tr("Paused · You took control")
            ? new AgentOutcome(false, "pausado", "Pausado: o usuário assumiu o controle do mouse ou do teclado.")
            : lastOutcome == Outcome.Ask ? new AgentOutcome(false, "pergunta", message)
            : lastOutcome == Outcome.Blocked ? new AgentOutcome(false, "bloqueado", message)
            : message == Tr("No visible change. Check the result before continuing.") ? new AgentOutcome(false, "sem efeito", message)
            : new AgentOutcome(true, "concluido", message);
        CompleteGoal(goal, outcome);
    }
    /// <summary>
    /// StopAll: the goal was stopped (Stop, Esc, "pare", an error or a limit); the conversation's voice goes quiet too. Called by
    /// ActionService.StopAll.
    /// </summary>
    internal void GoalStopped(string message)
    {
        speaker?.Flush();
        voiceTurn.Cancel(); voiceTurn = new();
        if (pendingGoal is { } goal) CompleteGoal(goal, new(false, "interrompido", message.Length > 0 ? message : "Parado."));
    }
    /// <summary>
    /// A plan step that just finished becomes a short progress note (one at a time: the final "all done" is the result). Called by
    /// AgentService.ShowPlan.
    /// </summary>
    internal void GoalProgress(PlanItem[] plan)
    {
        if (pendingGoal is not { Progress: { } progress } goal) return;
        var fresh = plan.Where(p => p.Status == PlanStatus.Done && !goal.Reported.Contains(p.Title)).ToArray();
        foreach (var item in fresh) goal.Reported.Add(item.Title);
        if (fresh.Length == 1) progress.Report("Passo concluído: " + fresh[0].Title);
    }

    async Task DelegateGoal(string goal, string? context, ConversationCall call)
    {
        DiagnosticLog.Write($"live conversation: delegation ({goal.Length} characters)");
        ConversationEvent?.Invoke("delegate");
        var text = context == null ? goal : goal + "\n\nContexto da conversa: " + context;
        AgentOutcome outcome;
        try { outcome = await RunAgentGoal(text, new Reporter(call.Progress), CancellationToken.None); }
        catch (Exception e) { outcome = new(false, "falhou", e.Message); }
        DiagnosticLog.Write($"live conversation: result {outcome.Kind}");
        ConversationEvent?.Invoke("result:" + outcome.Kind);
        var result = AgentGoal.ParseReply(outcome.Text).Text;
        if (!outcome.Success) result = "Não concluído (" + outcome.Kind + "). " + result;
        else if (string.IsNullOrWhiteSpace(result)) result = "Concluído.";
        call.Finish(result, !outcome.Success);
    }
}
