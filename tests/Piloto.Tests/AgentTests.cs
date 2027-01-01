// Agent mode; without it the clients stay unchanged.
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Piloto.Agent;
using Piloto.Models;
using Piloto.Actions;
namespace Piloto.Tests;
/// <summary>
/// Agent mode (block "agent mode"); without it, the clients don't change.
/// </summary>
internal static partial class Scenarios
{
    static async Task AgentMode()
    {
        AgentGoalRules();
        AgentReplies();
        await AgentChatClient();
        await AgentSubscription();
    }

    static void AgentGoalRules()
    {
        long clock = 0;
        var goal = new AgentGoal("abra o Gmail", 3, 5, () => clock);
        Check(goal.MaxSteps == 3 && goal.Minutes == 5 && goal.Request == "abra o Gmail", "limits kept");
        Check(new AgentGoal(null, 0, 0).MaxSteps == AgentGoal.MinSteps && new AgentGoal(null, 999, 999).Minutes == AgentGoal.MaxMinutes,
            "limits clamped");
        goal.Step(); goal.Step(); goal.Step();
        Exception? over = null;
        try { goal.Step(); } catch (AgentLimitException e) { over = e; }
        Check(over != null && goal.Steps == 3 && over.Message.Contains('3'), "step limit stops before a 4th batch: " + over?.Message);
        var timed = new AgentGoal(null, 30, 5, () => clock);
        clock = 5 * 60_000 - 1;
        Check(!timed.Expired, "not expired before 5 min");
        clock = 5 * 60_000;
        Exception? late = null;
        try { timed.Step(); } catch (AgentLimitException e) { late = e; }
        Check(timed.Expired && late != null && timed.Steps == 0, "time limit stops the next batch");

        // The plan: 1–8 items with a title and a known status; anything else is ignored, never an error.
        var plan = AgentGoal.ParsePlan(JsonNode.Parse(
            """[{"title":"Abrir o Chrome","status":"done"},{"title":"Escolher perfil\nagora","status":"active"},{"title":"Entrar no Gmail","status":"pending"}]"""));
        Check(plan is { Length: 3 } && plan[0].Status == PlanStatus.Done && plan[1].Title == "Escolher perfil agora"
            && plan[2].Status == PlanStatus.Pending, "plan parsed and cleaned");
        Check(AgentGoal.ParsePlan(JsonNode.Parse("""[{"title":"x","status":"later"}]""")) == null, "unknown status ignored");
        Check(AgentGoal.ParsePlan(JsonNode.Parse("""[]""")) == null && AgentGoal.ParsePlan(null) == null
            && AgentGoal.ParsePlan(JsonNode.Parse("\"text\"")) == null, "empty or wrong plan ignored");
        Check(AgentGoal.ParsePlan(new JsonArray(Enumerable.Range(0, 9)
            .Select(i => (JsonNode)new JsonObject { ["title"] = "s" + i, ["status"] = "pending" }).ToArray())) == null,
            "more than 8 steps ignored");
        var longTitle = AgentGoal.ParsePlan(JsonNode.Parse("[{\"title\":\"" + new string('a', 200) + "\",\"status\":\"pending\"}]"));
        Check(longTitle?[0].Title.Length == AgentGoal.MaxTitle && longTitle[0].Title.EndsWith('…'), "long title shortened");
        int changes = 0;
        var tracked = new AgentGoal("x");
        tracked.Changed += () => changes++;
        Check(!tracked.UpdatePlan(JsonNode.Parse("[{}]")) && changes == 0 && tracked.Plan.Length == 0, "invalid plan keeps the old one");
        Check(tracked.UpdatePlan(JsonNode.Parse("""[{"title":"a","status":"done"},{"title":"b","status":"active"}]""")) && changes == 1
            && tracked.Plan.Length == 2, "valid plan replaces it");

        // The tool: the plan field only in agent mode; the default tool is never modified.
        var before = DesktopCommands.DesktopTool.ToJsonString();
        var tool = AgentGoal.Tool(DesktopCommands.DesktopTool);
        Check(tool["parameters"]!["properties"]!["plan"] is JsonObject
            && DesktopCommands.DesktopTool["parameters"]!["properties"]!["plan"] == null
            && DesktopCommands.DesktopTool.ToJsonString() == before, "plan field added to a copy");
        Check(!((JsonArray)tool["parameters"]!["required"]!).Any(r => (string?)r == "plan"), "plan stays optional");
        var text = AgentGoal.Instructions(30, 5);
        Check(text.Contains("30 batches") && text.Contains("5 minutes") && text.Contains("STATUS: done") && text.Contains("irreversible"),
            "agent instructions carry the limits and the stop rules");
        Check(new AgentGoal("abra o Gmail").ContinuePrompt.Contains("\"abra o Gmail\"")
            && new AgentGoal(null).ContinuePrompt.StartsWith("Continue working toward the goal on your own", StringComparison.Ordinal),
            "continuation prompt");
    }

    static void AgentReplies()
    {
        Check(AgentGoal.ParseReply("Pronto, o Gmail está aberto.\nSTATUS: done") == (Outcome.Done, "Pronto, o Gmail está aberto."),
            "done line stripped");
        Check(AgentGoal.ParseReply("Qual conta?\n**STATUS:** ask") == (Outcome.Ask, "Qual conta?"), "bold ask line");
        Check(AgentGoal.ParseReply("Não consigo.\r\nstatus: blocked.") == (Outcome.Blocked, "Não consigo."), "blocked, any case");
        Check(AgentGoal.ParseReply("STATUS: continue") == (Outcome.Continue, ""), "continue alone");
        Check(AgentGoal.ParseReply("O STATUS: done do pedido") == (Outcome.Unknown, "O STATUS: done do pedido"), "only a last line counts");
        Check(AgentGoal.Streaming("Abrindo o Chrome\nSTAT") == "Abrindo o Chrome" && AgentGoal.Streaming("Abrindo") == "Abrindo",
            "partial status hidden while streaming");

        // Continuation: only with work left, never after done/ask/blocked, and at most 2 times in a row without an action.
        var goal = new AgentGoal("x");
        Check(!goal.Continues(Outcome.Unknown), "no plan, no continuation");
        goal.UpdatePlan(JsonNode.Parse("""[{"title":"a","status":"done"},{"title":"b","status":"pending"}]"""));
        Check(!goal.Continues(Outcome.Done) && !goal.Continues(Outcome.Ask) && !goal.Continues(Outcome.Blocked), "explicit stop wins");
        Check(!goal.Continues(Outcome.Continue, waitingForGame: true) && !goal.Continues(Outcome.Unknown, waitingForGame: true),
            "a launched game waits for the player even when the model requests continuation");
        Check(!goal.Continues(Outcome.Unknown), "a pending plan does not restart a finished turn");
        Check(goal.Continues(Outcome.Continue) && goal.Continues(Outcome.Continue) && !goal.Continues(Outcome.Continue),
            "two explicit idle continuations at most");
        goal.Step();
        Check(goal.Continuations == 0 && goal.Continues(Outcome.Continue), "an action resets the idle count");
        goal.Complete();
        Check(goal.Plan.All(p => p.Status == PlanStatus.Done) && !goal.Continues(Outcome.Unknown), "done closes the plan");
        var full = new AgentGoal("x", 1);
        full.UpdatePlan(JsonNode.Parse("""[{"title":"a","status":"active"}]"""));
        full.Step();
        Check(!full.Continues(Outcome.Continue), "no continuation at the step limit");
    }

    // A tool call with its own id (the client refuses a repeated id).
    static HttpResponseMessage AgentToolReply(string args, int id) =>
        new() { Content = new StringContent(
            JsonSerializer.Serialize(new { choices = new[] {
            new { message = new { role = "assistant",
            tool_calls = new[] { new { id = "call-" + id, type = "function", function = new { name = "desktop", arguments = args } } } } } }
            }), Encoding.UTF8, "application/json") };
    // Chat Completions with agent mode: the prompt, the plan field and more than the default 20 rounds per turn.
    static async Task AgentChatClient()
    {
        int requests = 0;
        JsonObject? firstBody = null;
        var plans = new List<JsonNode?>();
        var errors = new List<string>();
        string? done = null;
        var args = JsonSerializer.Serialize(
            new { steps = new[] { new { action = "wait" } }, plan = new[] { new { title = "Esperar", status = "active" } } });
        var cb = new ChatCallbacks
        {
            BaseUrl = "http://127.0.0.1:8081/v1", Model = "vision/model", Preferences = "",
            Frame = () => Task.FromResult<string?>("data:image/jpeg;base64,AA=="),
            Act = (_, _) => Task.FromResult(""),
            Done = text => done = text,
            Error = errors.Add,
            AgentPrompt = AgentGoal.Instructions(30, 5),
            Rounds = 30,
            Plan = plans.Add,
        };
        var client = new CustomGatewayClient("sample", cb, async (_, _, _, body, _, _) =>
        {
            requests++;
            if (requests == 1) firstBody = JsonNode.Parse(await body!.ReadAsStringAsync(CancellationToken.None))!.AsObject();
            return requests <= 25 ? AgentToolReply(args, requests)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content =
                new StringContent("""{"choices":[{"message":{"content":"Pronto.\nSTATUS: done"}}]}""", Encoding.UTF8, "application/json") };
        });
        await client.Ask("Espere bastante");
        Check(errors.Count == 0 && done == "Pronto.\nSTATUS: done"
            && requests == 26, $"26 rounds in one agent turn: requests={requests} errors={string.Join(" | ", errors)}");
        Check(plans.Count == 25 && plans[0] is JsonArray, "plan of every call reaches the bar");
        Check(((string?)firstBody!["messages"]![0]!["content"])!.Contains("Agent mode:"), "agent instructions in the system prompt");
        Check(firstBody["tools"]![0]!["function"]!["parameters"]!["properties"]!["plan"] is JsonObject, "plan field offered");

        // Without agent mode the client is the default one: no plan field, 20 rounds.
        int plain = 0;
        JsonObject? plainBody = null;
        var plainErrors = new List<string>();
        var standard = new ChatCallbacks
        {
            BaseUrl = "http://127.0.0.1:8081/v1", Model = "vision/model", Preferences = "",
            Frame = () => Task.FromResult<string?>("data:image/jpeg;base64,AA=="),
            Act = (_, _) => Task.FromResult(""),
            Error = plainErrors.Add,
        };
        await new CustomGatewayClient("sample", standard, async (_, _, _, body, _, _) =>
        {
            if (++plain == 1) plainBody = JsonNode.Parse(await body!.ReadAsStringAsync(CancellationToken.None))!.AsObject();
            return AgentToolReply(args, plain);
        }).Ask("Espere");
        Check(plain == 20 && plainErrors.SequenceEqual(["Paused after 20 steps."]),
            "default limit unchanged: " + string.Join(" | ", plainErrors));
        Check(plainBody!["tools"]![0]!["function"]!["parameters"]!["properties"]!["plan"] == null
            && !((string?)plainBody["messages"]![0]!["content"])!.Contains("Agent mode"), "default prompt and tool unchanged");
    }

    // ChatGPT/Codex with agent mode: the thread carries the agent instructions and the plan field; each call's plan is read.
    static Task AgentSubscription() => Serial(async () =>
    {
        var plans = new List<JsonNode?>();
        var (bot, server, events, _) = SubClient(null,
            cb => { cb.AgentPrompt = AgentGoal.Instructions(30, 5); cb.Rounds = 30; cb.Plan = plans.Add; });
        await bot.Ask("abra o Gmail");
        var start = server.Messages.First(m => (string?)m["method"] == "thread/start")["p"]!;
        Check(((string?)start["baseInstructions"])!.Contains("Agent mode:")
            && start["dynamicTools"]![0]!["inputSchema"]!["properties"]!["plan"] is JsonObject, "agent thread");
        var call = ToolCall();
        call["params"]!["arguments"]!["plan"] = JsonNode.Parse("""[{"title":"Abrir","status":"active"}]""");
        await bot.Receive(call);
        Check(plans.Count == 1 && plans[0] is JsonArray && events.Any(e => StepsEqual(e, LabelSteps)), "plan read, steps run");
        // More than 20 calls in one turn are allowed up to Rounds.
        for (int id = 2; id <= 25; id++) await bot.Receive(ToolCall(id));
        Check(!events.OfType<string>().Any(e => e.StartsWith("Paused", StringComparison.Ordinal)) && !bot.Closed,
            "25 calls in one agent turn");

        var (plain, plainServer, _, _) = SubClient();
        await plain.Ask("hello");
        var plainStart = plainServer.Messages.First(m => (string?)m["method"] == "thread/start")["p"]!;
        Check(!((string?)plainStart["baseInstructions"])!.Contains("Agent mode")
            && plainStart["dynamicTools"]![0]!["inputSchema"]!["properties"]!["plan"] == null, "default thread unchanged");
    });
}
