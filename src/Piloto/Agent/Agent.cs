// Agent mode. A typed or spoken goal runs as a loop of model
// turns: a short plan, one step at a time, a check of the new screen after every action, and the next step, until the
// model says the goal is done, asks the user, or a step or time limit is reached. Every action still goes through the
// executor and the guard (review, takeover, visual check); this class only counts, limits and keeps the plan.
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Piloto.Actions;
using Piloto.Infrastructure;
using Piloto.Models;
using Piloto.Compat;
namespace Piloto.Agent;

/// <summary>
/// State of a plan item the model sends in the <c>plan</c> field: <c>Pending</c> (to do), <c>Active</c> (in
/// progress) or <c>Done</c> (completed). Shown in the bar (Bar/PlanView) and in the progress of a delegated goal.
/// </summary>
internal enum PlanStatus
{
    /// <summary>To do.</summary>
    Pending,
    /// <summary>In progress.</summary>
    Active,
    /// <summary>Completed.</summary>
    Done,
}
/// <summary>A step of the agent's plan already sanitized for the bar: title (up to 80 characters, no control characters) and state.</summary>
internal sealed record PlanItem(string Title, PlanStatus Status);
/// <summary>
/// How the model ended a turn: the <c>STATUS:</c> line of the agent prompt (<c>Done</c> goal reached, <c>Ask</c>
/// needs the user, <c>Blocked</c> cannot continue, <c>Continue</c> goes on alone) or <c>Unknown</c> without it.
/// </summary>
internal enum Outcome
{
    /// <summary>The reply did not carry the <c>STATUS:</c> line.</summary>
    Unknown,
    /// <summary>Goal reached.</summary>
    Done,
    /// <summary>Needs an answer from the user.</summary>
    Ask,
    /// <summary>Cannot continue (blocked).</summary>
    Blocked,
    /// <summary>Goes on alone in the next turn.</summary>
    Continue,
}

/// <summary>
/// A goal limit (steps or minutes) interrupts the request like a guard pause: the message appears and nothing
/// else runs. Thrown by <c>AgentGoal.Step</c> and returned to the client by <c>AgentService.AgentStep</c>.
/// </summary>
internal sealed class AgentLimitException(string message) : InvalidOperationException(message);

/// <summary>
/// An agent mode goal: counts the model's batches, applies the step and time limits, keeps the plan
/// sent by the model and decides whether the loop starts another turn on its own. It also holds the protocol with the model: the
/// instructions text, the <c>STATUS:</c> line and the desktop tool extension (plan, <c>drag</c>, <c>window</c>).
/// </summary>
/// <remarks>
/// It runs nothing: every action still goes through the executor and the guard. Created by <c>AgentService.BeginGoal</c>;
/// <c>Changed</c> fires on the caller's thread (the service forwards it to the UI).
/// </remarks>
internal sealed class AgentGoal
{
    /// <summary>Goal limits: default, minimum and maximum steps (model batches) and minutes.</summary>
    internal const int DefaultSteps = 30, DefaultMinutes = 5, MinSteps = 1, MaxStepsLimit = 200, MinMinutes = 1, MaxMinutes = 60;
    /// <summary>Maximum number of accepted plan items and of characters in each item's title (the rest becomes "…").</summary>
    internal const int MaxPlan = 8, MaxTitle = 80;
    /// <summary>
    /// Consecutive automatic continuations without any new action. A model that ends its turn without acting is not
    /// making progress: the goal stops and its last reply is shown.
    /// </summary>
    internal const int MaxIdleContinuations = 2;

    /// <summary>The user's text that started the goal (trimmed), or null for a spoken request that started with the first batch.</summary>
    internal readonly string? Request;
    /// <summary>Maximum number of model batches for this goal, already limited to the allowed range.</summary>
    internal readonly int MaxSteps;
    /// <summary>Maximum time of the goal, in minutes, already limited to the allowed range.</summary>
    internal readonly int Minutes;
    readonly Func<long> now;
    readonly long started;
    /// <summary>Model batches counted so far (each call to the desktop tool).</summary>
    internal int Steps { get; private set; }
    /// <summary>Consecutive automatic continuations since the last batch (reset in <c>Step</c>).</summary>
    internal int Continuations { get; private set; }
    /// <summary>The last valid plan sent by the model (empty until the first one).</summary>
    internal PlanItem[] Plan { get; private set; } = [];
    /// <summary>The plan or the step count changed; fired on the thread that changed the goal.</summary>
    internal event Action? Changed;

    /// <summary>
    /// Creates the goal and starts counting time. Steps and minutes are limited to the allowed ranges; the clock
    /// (milliseconds, default <c>Environment.TickCount64</c>) is replaced by the tests.
    /// </summary>
    internal AgentGoal(string? request, int maxSteps = DefaultSteps, int minutes = DefaultMinutes, Func<long>? clock = null)
    {
        now = clock ?? (() => Environment.TickCount64);
        started = now();
        Request = string.IsNullOrWhiteSpace(request) ? null : Js.Trim(request);
        MaxSteps = Math.Clamp(maxSteps, MinSteps, MaxStepsLimit);
        Minutes = Math.Clamp(minutes, MinMinutes, MaxMinutes);
    }
    /// <summary>Time elapsed since the goal was created.</summary>
    internal TimeSpan Elapsed => TimeSpan.FromMilliseconds(now() - started);
    /// <summary>The minutes limit was reached.</summary>
    internal bool Expired => Elapsed >= TimeSpan.FromMinutes(Minutes);
    /// <summary>Translated message shown when the step limit stops the goal.</summary>
    internal string StepsMessage => I18n.Tr("Paused after {steps} steps. Ask to continue.", new Dictionary<string,
        string> { ["steps"] = MaxSteps.ToString(System.Globalization.CultureInfo.CurrentCulture) });
    /// <summary>Translated message shown when the time limit stops the goal.</summary>
    internal string TimeMessage => I18n.Tr("Paused after {minutes} min. Ask to continue.", new Dictionary<string,
        string> { ["minutes"] = Minutes.ToString(System.Globalization.CultureInfo.CurrentCulture) });

    /// <summary>
    /// Counts a model batch (one call to the desktop tool) before it runs, so that the limit is never
    /// exceeded by one more batch. Throws <c>AgentLimitException</c> if the time or the steps ran out.
    /// </summary>
    internal void Step()
    {
        if (Expired) throw new AgentLimitException(TimeMessage);
        if (Steps >= MaxSteps) throw new AgentLimitException(StepsMessage);
        Steps++;
        Continuations = 0;
        Changed?.Invoke();
    }

    /// <summary>
    /// Applies the optional <c>plan</c> field. An invalid plan is ignored (it never fails the action), since it is only shown in the
    /// bar. Returns whether the plan was accepted.
    /// </summary>
    internal bool UpdatePlan(JsonNode? node)
    {
        if (ParsePlan(node) is not { } parsed) return false;
        Plan = parsed;
        Changed?.Invoke();
        return true;
    }
    /// <summary>
    /// Reads the <c>plan</c> field (1 to 8 items with <c>title</c> and <c>status</c>), removing line breaks and control characters from the
    /// titles; null when the plan is invalid.
    /// </summary>
    internal static PlanItem[]? ParsePlan(JsonNode? node)
    {
        if (node is not JsonArray { Count: >= 1 and <= MaxPlan } list) return null;
        var items = new List<PlanItem>();
        foreach (var entry in list)
        {
            if (entry is not JsonObject item || LocalServices.Text(item["title"]) is not string raw
                || LocalServices.Text(item["status"]) is not string status) return null;
            // Model text shown as a label: control characters and line breaks never reach the bar.
            var title = Js.Trim(Regex.Replace(raw, @"[\p{Cc}\p{Cf}  ]+", " "));
            if (title.Length == 0) return null;
            if (title.Length > MaxTitle) title = title[..(MaxTitle - 1)].TrimEnd() + "…";
            PlanStatus? kind = status switch { "done" => PlanStatus.Done, "active" => PlanStatus.Active, "pending" => PlanStatus.Pending,
                _ => null };
            if (kind == null) return null;
            items.Add(new PlanItem(title, kind.Value));
        }
        return [.. items];
    }

    // The final line the agent prompt asks for: "STATUS: done", "ask", "blocked" or "continue".
    static readonly Regex StatusLine = new(@"(?:\A|\n)[ \t]*\**STATUS\**:\**[ \t]*\**(done|ask|blocked|continue)\**[ \t.]*\s*\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // While a reply streams, a trailing (possibly partial) status line is hidden too.
    static readonly Regex PartialStatus =
        new(@"\n[ \t]*\**STATUS\b.*\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
    // The first letters of that line as they stream ("S", "ST", … "STATU"), upper case only.
    static readonly Regex StatusPrefix = new(@"\n[ \t]*\**S(?:T(?:A(?:T(?:U)?)?)?)?\z", RegexOptions.CultureInvariant);
    /// <summary>
    /// Splits the final <c>STATUS:</c> line from the model's reply: returns the outcome and the text without it (the whole text and
    /// <c>Unknown</c> when there is no status line).
    /// </summary>
    internal static (Outcome Outcome, string Text) ParseReply(string reply)
    {
        var match = StatusLine.Match(reply ?? "");
        if (!match.Success) return (Outcome.Unknown, reply ?? "");
        var outcome = match.Groups[1].Value.ToLowerInvariant() switch { "done" => Outcome.Done, "ask" => Outcome.Ask,
            "blocked" => Outcome.Blocked, _ => Outcome.Continue };
        return (outcome, reply![..match.Index].TrimEnd());
    }
    /// <summary>The partial text of a streaming reply, also hiding a still incomplete status line.</summary>
    internal static string Streaming(string partial) => StatusPrefix.Replace(PartialStatus.Replace(ParseReply(partial).Text, ""), "")
        .TrimEnd();

    /// <summary>
    /// After a turn ends: true when the loop should start another turn on its own (no limit reached, not too many
    /// idle continuations, and the model explicitly requested <c>Continue</c>). A pending plan alone
    /// cannot establish that another turn is needed. Increments the continuations.
    /// </summary>
    internal bool Continues(Outcome outcome, bool waitingForGame = false)
    {
        if (waitingForGame) return false;
        if (outcome is Outcome.Done or Outcome.Ask or Outcome.Blocked) return false;
        if (Expired || Steps >= MaxSteps || Continuations >= MaxIdleContinuations) return false;
        if (outcome != Outcome.Continue) return false;
        Continuations++;
        return true;
    }
    /// <summary>"STATUS: done" closes the plan: all items now appear as completed.</summary>
    internal void Complete()
    {
        if (Plan.Length == 0 || Plan.All(p => p.Status == PlanStatus.Done)) return;
        Plan = [.. Plan.Select(p => p with { Status = PlanStatus.Done })];
        Changed?.Invoke();
    }
    /// <summary>
    /// The text of an automatic continuation turn. The quoted request is the user's own text (never screen content).
    /// </summary>
    internal string ContinuePrompt =>
        "Continue working toward the goal" + (Request != null ? " \"" + Request + "\"" : "")
            + " on your own. Check the new screenshot and the actions already performed before deciding whether any work remains. " +
        "Do not restart or repeat a completed action. If the goal is reached or the user must interact next, stop acting, " +
        "say so once and end with STATUS: done.";

    /// <summary>
    /// Text added to the base instructions in the clients that replan after each tool result
    /// (used by Connection/ConnectionService): the agent behavior, the limits and the final STATUS line.
    /// </summary>
    internal static string Instructions(int steps, int minutes) =>
        "Agent mode: the user gives you a goal. Work toward it on your own until it is done, like a coding agent does with code. " +
        "First make a short plan of 2 to 6 steps and send it in the plan field with every batch of actions, marking each step done, " +
            "active or pending. " +
        "Advance one step at a time and check the new screenshot after every action before deciding the next one. " +
        "Do not stop to report progress and do not ask for permission to continue: keep acting until the goal is reached. " +
        "Open only the apps the goal needs; never open Notepad or another editor as a scratchpad, and never open apps the user did not " +
            "ask for. " +
        "Ask the user only when information is missing (for example which account, recipient or text to use) or right before an " +
            "irreversible action (sending, purchasing, deleting, publishing); then stop and ask one short question. " +
        "If an action fails or has no effect, try a different approach instead of repeating it. " +
        "When the requested result is already visible, stop acting. For an interactive game or board, wait for the user; " +
        "never reopen it to confirm the request. " +
        $"You have at most {steps} batches of actions and {minutes} minutes for this goal. " +
        Actions +
        "Format replies with simple Markdown when it helps (**bold**, short lists, `code`). " +
        "When you stop, end your reply with one last line: STATUS: done (goal reached and visible on screen), STATUS: ask (you need the " +
            "user) or STATUS: blocked (you cannot continue).";

    /// <summary>
    /// The agent's extra actions (<c>drag</c>, <c>window</c>), described only in its prompt and its tool;
    /// also quoted by the Gemini voice prompt.
    /// </summary>
    internal const string Actions =
        "Extra actions in agent mode: drag presses the left button at x,y, moves through the optional path [[x,y],...] (up to 64 points, " +
            "for curves and shapes) and releases at x2,y2, all 0 to 1000; use it to draw, move sliders, windows or files. " +
        "window with text focus, maximize, minimize, restore or close acts on the active window, or on the window whose title or app " +
            "name is in target; prefer it to clicking small title bar buttons. ";

    /// <summary>
    /// The desktop tool with the optional <c>plan</c> field and the agent's extra actions (<c>drag</c>, <c>window</c>), only in
    /// agent mode; returns a copy, the base tool stays intact.
    /// </summary>
    internal static JsonObject Tool(JsonObject tool)
    {
        var copy = tool.DeepClone().AsObject();
        copy["parameters"]!["properties"]!["plan"] = PlanSchema();
        Extend(copy["parameters"]!["properties"]!["steps"]!["items"]!.AsObject());
        return copy;
    }
    /// <summary>
    /// Changes a step's schema in place: adds <c>drag</c> and <c>window</c> to the action enum and their fields
    /// (<c>x2</c>, <c>y2</c>, <c>path</c>, <c>target</c>). Also used by the Gemini and local vision clients.
    /// </summary>
    internal static void Extend(JsonObject item)
    {
        var properties = item["properties"]!.AsObject();
        var actions = properties["action"]!["enum"]!.AsArray();
        foreach (var name in new[] { "drag", "window" }) if (!actions.Any(a => (string?)a == name)) actions.Add(name);
        properties["x2"] = new JsonObject { ["type"] = "number", ["minimum"] = 0, ["maximum"] = 1000, ["description"] = "drag: end x." };
        properties["y2"] = new JsonObject { ["type"] = "number", ["minimum"] = 0, ["maximum"] = 1000, ["description"] = "drag: end y." };
        properties["path"] = new JsonObject
        {
            ["type"] = "array",
            ["description"] = "drag: optional points [x, y] between the start and the end, in order, for curves and shapes.",
            ["maxItems"] = StepRules.MaxPath,
            ["items"] = new JsonObject { ["type"] = "array", ["minItems"] = 2, ["maxItems"] = 2,
                ["items"] = new JsonObject { ["type"] = "number", ["minimum"] = 0, ["maximum"] = 1000 } },
        };
        // The target of volume, when the tool already has it, keeps its description.
        var targetOf = (string?)properties["target"]?["description"];
        properties["target"] = new JsonObject { ["type"] = "string",
            ["description"] = (targetOf != null ? targetOf + " " : "")
            + "window: title or app name of the window; omit for the active window." };
        properties["text"]!["description"] = (string?)properties["text"]!["description"]
            + " For window: focus, maximize, minimize, restore or close.";
    }
    /// <summary>The JSON schema of the <c>plan</c> field (1 to 8 items with a short title and a done/active/pending state).</summary>
    internal static JsonObject PlanSchema() => new()
    {
        ["type"] = "array",
        ["description"] =
            "Agent plan for the user's goal: 2 to 6 short steps in order, each done, active or pending. Send it with every call.",
        ["minItems"] = 1,
        ["maxItems"] = MaxPlan,
        ["items"] = new JsonObject
        {
            ["type"] = "object",
            ["required"] = new JsonArray("title", "status"),
            ["properties"] = new JsonObject
            {
                ["title"] = new JsonObject { ["type"] = "string", ["description"] = "Short step, at most 60 characters." },
                ["status"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("done", "active", "pending") },
            },
        },
    };
}
