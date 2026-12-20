// Subscription: the app-server notifications of a ChatGPT turn (tool calls, answer text, completion).
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Compat;
namespace Piloto.Models;

internal sealed partial class Subscription
{
    /// <summary>
    /// Handles a server notification for the current turn: runs item/tool/call (with a single replan, a new capture
    /// and turn/steer), accumulates the answer text and finishes on turn/completed. Throws to pause or report an error.
    /// </summary>
    internal async Task Receive(JsonObject msg)
    {
        var id = msg["id"];
        var method = Str(msg["method"]);
        var p = msg["params"] as JsonObject;
        var active = current;
        string? turnOf = LocalServices.Truthy(p?["turnId"]) ? Str(p!["turnId"]) : Str((p?["turn"] as JsonObject)?["id"]);
        if (active == null || p == null || Str(p["threadId"]) is not string thread || thread != ThreadId || turnOf != active.Id)
        {
            if (id != null) Server.Send(new JsonObject { ["id"] = id.DeepClone(),
                ["result"] = new JsonObject { ["success"] = false, ["contentItems"] = new JsonArray() } });
            return;
        }
        if (method == "item/tool/call") { await ToolCall(active, id, p); return; }
        if (method == "item/agentMessage/delta" && Str(p["delta"]) is string delta)
            cb.Status(active.Reply += delta);
        if (method == "item/completed" && p["item"] is JsonObject item && Str(item["type"]) == "agentMessage"
            && Str(item["text"]) is string full)
            active.Reply = full;
        if (method == "turn/completed") Completed(active, p);
    }
    // item/tool/call: runs the batch (one replan when it is too long), then answers with the result and a fresh screenshot.
    async Task ToolCall(Turn active, JsonNode? id, JsonObject p)
    {
        if (active.Pending || id == null || active.Seen?.Contains(Js.SetKey(id)) == true)
            throw new InvalidOperationException("Paused · Duplicate or overlapping tool request.");
        (active.Seen ??= []).Add(Js.SetKey(id));
        if (Str(p["tool"]) != "desktop" || ++active.Rounds > cb.Rounds) throw new InvalidOperationException("Paused. Ask to continue.");
        var steps = (p["arguments"] as JsonObject)?["steps"];
        // Codex can exceed the schema limit by appending a wait. Let it replan once, before any input is sent. Never replay a partial
        // batch.
        if (steps is JsonArray list && list.Count > StepRules.MaxSteps && !active.Replanned)
        {
            Replan(active, id);
            return;
        }
        // The optional plan field of agent mode (shown in the bar only; an invalid plan is ignored).
        if (cb.Agent) cb.Plan?.Invoke((p["arguments"] as JsonObject)?["plan"]);
        active.Pending = true;
        string result;
        bool ran = true;
        try
        {
            var validated = StepRules.Validate(steps, StepRules.AnyInstalled);
            active.Quiet = StepRules.Quiet(validated);
            result = await Js.Await(cb.Act(validated, false));
        }
        // Agent mode: an invalid batch (a position off 0–1000, an unknown action) is corrected by the model instead
        // of ending the request; nothing of it ran, so the id may come again in the corrected batch.
        catch (InvalidDataException e) when (current == active && cb.Agent)
        {
            active.Seen?.Remove(Js.SetKey(id));
            result = AgentInvalid(e);
            // Nothing ran: the model must see the call as failed, not as executed.
            ran = false;
        }
        catch (Exception) { if (current != active) return; throw; }
        if (current != active) return;
        await ToolResult(active, id, result, ran);
    }
    // A batch over the limit: nothing runs and the model is asked once to send a shorter one.
    void Replan(Turn active, JsonNode id)
    {
        active.Replanned = true;
        Server.Send(new JsonObject
        {
            ["id"] = id.DeepClone(),
            ["result"] = new JsonObject
            {
                ["success"] = false,
                ["contentItems"] = new JsonArray(new JsonObject { ["type"] = "inputText",
                    ["text"] = $"No actions ran. Send at most {StepRules.MaxSteps} actions including waits, then inspect the " +
                    $"screen before continuing." }),
            },
        });
    }
    // The tool result: the text (and "unchanged" when the screenshot repeats), the hint and the new screenshot, which is
    // also steered into the turn.
    async Task ToolResult(Turn active, JsonNode id, string result, bool success = true)
    {
        cb.Arm();
        // A quiet batch cannot have changed the screen: no capture and no new image to steer.
        var imageUrl = active.Quiet ? null : await cb.Frame() ?? "";
        await Task.Yield();
        if (current != active) return;
        var hint = imageUrl == null || cb.Observe == null ? null : await cb.Observe(imageUrl);
        await Task.Yield();
        if (current != active) return;
        var hash = imageUrl == null ? null : FrameHash(imageUrl);
        bool unchanged = imageUrl == null || hash != null && hash == active.LastFrame;
        // With no new capture (a quiet batch) say that, instead of pretending a screenshot was compared.
        var note = imageUrl == null ? "No new screenshot: these actions cannot change the screen."
            : unchanged ? "Fresh screenshot is unchanged. Refer to the last image in this turn." : null;
        var text = string.Join("\n", new[] { result.Length > 0 ? result : "Executed", note, hint
            }.Where(s => !string.IsNullOrEmpty(s)));
        var contentItems = new JsonArray(new JsonObject { ["type"] = "inputText", ["text"] = text });
        if (!unchanged) contentItems.Add(new JsonObject { ["type"] = "inputImage", ["imageUrl"] = imageUrl });
        // Codex CLI 0.177: models do not receive images inside dynamic tool results.
        // The fresh frame is also steered into the active turn, before the tool result releases the model.
        if (!unchanged && SteerImages)
        {
            try
            {
                await Server.Request("turn/steer",
                    new { threadId = ThreadId, expectedTurnId = active.Id, input = new[] { new { type = "image", url = imageUrl } } });
            }
            catch (Exception) { }
            if (current != active) return;
        }
        active.Pending = false;
        Server.Send(new JsonObject { ["id"] = id.DeepClone(),
            ["result"] = new JsonObject { ["success"] = success, ["contentItems"] = contentItems } });
        if (hash != null) active.LastFrame = hash;
        cb.Status("Checking…");
    }
    // turn/completed: the answer, or the error of a turn that did not complete.
    void Completed(Turn active, JsonObject p)
    {
        if (active.Pending) throw new InvalidOperationException("ChatGPT ended the turn during an action.");
        current = null;
        var turnInfo = p["turn"] as JsonObject;
        if (Str(turnInfo?["status"]) != "completed")
        {
            var error = (turnInfo?["error"] as JsonObject)?["message"];
            throw new InvalidOperationException(LocalServices.Truthy(error) ? Str(error) ?? error!.ToJsonString()
                : "ChatGPT request interrupted.");
        }
        cb.Done(active.Reply.Length > 0 ? active.Reply : "Done");
    }
}
