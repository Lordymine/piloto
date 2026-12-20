// The agent loop on the bar side. The goal starts with a request, counts every model
// batch, keeps the plan the model sends, and starts the next turn on its own when the model ends a turn before the goal
// is reached. Stop, Esc, a takeover by mouse or keyboard, a guard pause, a new request and the limits all end it.
using System.Text.Json.Nodes;
using Piloto.App;
using Piloto.Models;
namespace Piloto.Agent;

/// <summary>
/// The bar's agent mode: the goal of the request in progress (<see cref="Goal"/>), its limits (steps and
/// minutes from the preferences), the plan shown in the bar (<see cref="ShownPlan"/>, announced by
/// <see cref="PlanShown"/>) and the loop that continues a turn the model ended before reaching the goal.
/// </summary>
internal sealed class AgentService : PilotService
{
    AgentGoal? goal;
    int gameRequestsAtStart;
    internal PausedTask? Resumed { get; private set; }
    internal PausedTasks Tasks => new(Path.GetDirectoryName(Path.GetFullPath(Context.PreferencesFile.Path))!);

    /// <summary>Creates the agent service (no goal until a request starts one).</summary>
    internal AgentService(PilotServices services) : base(services) { }

    /// <summary>The goal of the request in progress, or null.</summary>
    internal AgentGoal? Goal => goal;

    /// <summary>The tests replace the clock of new goals (time limit); null is Environment.TickCount64.</summary>
    internal Func<long>? Clock { get; set; }

    /// <summary>The plan shown in the bar: it stays after the goal ends (where it stopped), until a new goal or a dismissal.</summary>
    internal PlanItem[] ShownPlan { get; private set; } = [];

    /// <summary>The shown plan changed (fired on the UI thread).</summary>
    internal event Action? PlanShown;

    /// <summary>Agent mode is on, unless the user turned it off ("agentMode" preference).</summary>
    internal bool AgentMode => Config["agentMode"] is not JsonValue v || !v.TryGetValue<bool>(out var on) || on;

    /// <summary>The agent's control hints, on unless the user turns them off ("agentControls" preference).</summary>
    internal bool AgentControls => Config["agentControls"] is not JsonValue c || !c.TryGetValue<bool>(out var share) || share;

    /// <summary>The steps (model batches) a goal may use.</summary>
    internal int AgentSteps => Setting("agentSteps", AgentGoal.DefaultSteps, AgentGoal.MinSteps, AgentGoal.MaxStepsLimit);

    /// <summary>The minutes a goal may last.</summary>
    internal int AgentMinutes => Setting("agentMinutes", AgentGoal.DefaultMinutes, AgentGoal.MinMinutes, AgentGoal.MaxMinutes);

    int Setting(string name, int fallback, int low, int high) =>
        Config[name] is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number
            && double.TryParse(v.ToJsonString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture,
                out var n) && double.IsFinite(n)
            ? Math.Clamp((int)Math.Round(n), low, high) : fallback;

    /// <summary>Only clients where every tool result is followed by a new image and a new decision run the agent loop
    /// (the same set that replans after a guard pause). Gemini, Realtime and MiniCPM stay out of the loop.</summary>
    internal static bool AgentClient(string mode) => mode is "chatgpt" or "openrouter" or "vercel" or "custom" or "ollama" or "studio";

    /// <summary>Agent mode applies to the given connection.</summary>
    internal bool AgentOn(string mode) => AgentMode && AgentClient(mode);

    /// <summary>Saved like confirmActions: a copy of the live config, then the config itself. The live client is closed so
    /// that the next request connects with the new instructions.</summary>
    internal void ApplyAgentSettings(bool enabled, int steps, int minutes, bool? controls = null)
    {
        var next = (JsonObject)Config.DeepClone();
        if (controls != null) next["agentControls"] = controls.Value;
        next["agentMode"] = enabled;
        next["agentSteps"] = Math.Clamp(steps, AgentGoal.MinSteps, AgentGoal.MaxStepsLimit);
        next["agentMinutes"] = Math.Clamp(minutes, AgentGoal.MinMinutes, AgentGoal.MaxMinutes);
        Context.PreferencesFile.Save(next);
        Context.Config = next;
        if (!Actions.WorkPending) Connection.StopChat();
    }

    /// <summary>A request starts its goal (agent mode on an agent client); the plan is cleared.</summary>
    internal void BeginGoal(string? request, PausedTask? resume = null)
    {
        EndGoal();
        ShowPlan([]);
        if (!AgentMode || !AgentClient(Connection.Provider)) return;
        var started = new AgentGoal(request, AgentSteps, AgentMinutes, Clock);
        gameRequestsAtStart = Actions.Driver.GameRequests;
        started.Changed += () => OnUi(() => { if (goal == started) ShowPlan(started.Plan); });
        goal = started;
        Resumed = resume;
        if (resume != null) started.UpdatePlan(resume.Progress);
    }

    /// <summary>The goal ends (Finish, Stop, connection closed); the plan stays shown.</summary>
    internal void EndGoal() { goal = null; Resumed = null; }

    /// <summary>Shows a plan in the bar (and reports the progress of a delegated goal).</summary>
    internal void ShowPlan(PlanItem[] plan)
    {
        ShownPlan = plan;
        Conversation.GoalProgress(plan);
        PlanShown?.Invoke();
    }

    /// <summary>The Act callback of an agent connection: a model batch counts as one step before it runs. A local step of the
    /// client (built-in voice command) is not a model batch. Past a limit nothing runs and the request stops.</summary>
    internal Exception? AgentStep(bool localOnly)
    {
        if (localOnly) return null;
        goal ??= NewLazyGoal();
        try { goal?.Step(); return null; }
        catch (AgentLimitException e) { return e; }
    }

    // A spoken request reaches the client directly (no AskLive): its goal starts with its first batch.
    AgentGoal? NewLazyGoal()
    {
        BeginGoal(null);
        return goal;
    }

    /// <summary>The first plan of a spoken request arrives before the first batch: the goal starts here, so that this plan
    /// stays and the next batch counts only once.</summary>
    internal void AgentPlan(JsonNode? node) => OnUi(() => { goal ??= NewLazyGoal(); goal?.UpdatePlan(node); });

    /// <summary>The Done callback of an agent connection: true when the loop continues on its own with a new turn.</summary>
    internal bool AgentContinues(ILiveClient client, string text)
    {
        var current = goal;
        if (current == null) return false;
        var (outcome, shown) = AgentGoal.ParseReply(text);
        // Opening a local game hands the next move to the player. The game remains
        // interactive independently of the model turn, even if the model says continue.
        bool waitingForGame = Actions.Driver.GameOpen && Actions.Driver.GameRequests != gameRequestsAtStart;
        if (outcome == Outcome.Done || waitingForGame)
        {
            current.Complete();
            if (Resumed is { } saved)
            {
                try { Tasks.Remove(saved.Id); }
                catch (Exception e) when (PausedTasks.StorageError(e)) { Log("Could not remove completed task"); }
            }
        }
        if (!current.Continues(outcome, waitingForGame)) return false;
        int mine = Actions.Commands;
        Status = shown.Length > 0 ? shown : Tr("Continuing…");
        Connection.Busy = true;
        Actions.WatchEscape();
        Log($"agent: continues ({current.Steps}/{current.MaxSteps} steps)");
        Post(async () =>
        {
            // Stop, a new request, a takeover or a closed connection since then: nothing continues.
            if (goal != current || client != Connection.Client || mine != Actions.Commands || Context.Disposed) return;
            try { await client.Ask(current.ContinuePrompt); }
            catch (Exception e) { if (goal == current && client == Connection.Client) client.Fail(e.Message); }
        });
        return true;
    }

    /// <summary>The text a turn shows: the STATUS line is protocol and never appears.</summary>
    internal static string AgentText(string text, bool streaming) => streaming ? AgentGoal.Streaming(text)
        : AgentGoal.ParseReply(text).Text;

    /// <summary>The 40 ms tick: the time limit also ends a goal while the model is thinking (no batch arrives).</summary>
    internal void Tick()
    {
        if (goal is { Expired: true } expired && (Connection.Busy || Actions.Source != null))
        {
            goal = null;
            Actions.StopAll(expired.TimeMessage);
        }
    }

    /// <summary>The bar's state label while a goal runs: "Agente · 3/30".</summary>
    internal string AgentState => goal is { } running ? Tr("Agent") + " · " + running.Steps + "/" + running.MaxSteps : "";
}
