// The desktop tool calls of Gemini Live (validation, repeated input, results with the new screen).
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Desktop;
using Piloto.Compat;
namespace Piloto.Models;

internal sealed partial class Gemini
{
    // The objects validate() returns: the model's own fields, with text normalized as the step was.
    static JsonNode? Validated(JsonNode? steps, Step[] checkedSteps)
    {
        if (steps is not JsonArray list) return steps?.DeepClone();
        var copy = new JsonArray();
        for (int i = 0; i < list.Count; i++)
        {
            var o = (list[i] as JsonObject)?.DeepClone().AsObject() ?? new JsonObject();
            if (i < checkedSteps.Length && checkedSteps[i].text is string text) o["text"] = text;
            copy.Add(o);
        }
        return copy;
    }
    async Task Execute(Turn turn, JsonArray calls)
    {
        // Property reads on a primitive call give undefined, like JavaScript.
        if (calls.All(c => Str((c as JsonObject)?["id"]) is string id && seen.Contains(id))) return;
        bool single = turn.Builtin != null || turn.Target != null;
        if (single && turn.Pending != null) return;
        if (turn.Pending != null || turn.Rounds + calls.Count > 20) throw new InvalidOperationException("Paused. Ask to continue.");
        var ids = new HashSet<string>();
        using var pin = WindowsApps.Pin();
        // In the spoken mode an invalid batch (a position outside 0–1000, an unknown action) goes back to Gemini to
        // fix, like the agent connections do, instead of ending the request.
        var invalid = new string?[calls.Count];
        var batches = Batches(calls, ids, invalid);
        if (invalid.Any(m => m != null) && turn.Builtin == null && turn.Target == null)
        {
            await Refuse(turn, calls, ids, invalid);
            return;
        }
        if (Screen?.Previous == null) throw new InvalidOperationException("Waiting for a screen image. Retry your request.");
        if (single) Narrow(turn, batches);
        // Live providers can retry an action with a new call ID before the updated screen arrives. Don't apply an identical input twice.
        // isDeepStrictEqual on the validated objects: the normalized steps and any extra fields of the call.
        var validated = new JsonArray(calls.Select((c, n) => (JsonNode?)Validated((c as JsonObject)?["args"]?["steps"], batches[n]))
            .ToArray());
        bool repeat = batches.SelectMany(b => b).Any(s => s.action != "wait") && turn.PreviousNode != null
            && Js.DeepStrictEquals(turn.PreviousNode, validated);
        if (repeat && turn.Skipped)
        {
            Current = null;
            timer?.Cancel();
            cb.Done("Paused a repeated action. Ask to continue.");
            RenewIfIdle();
            return;
        }
        turn.PreviousNode = validated;
        turn.Skipped = repeat;
        turn.Pending = ids;
        turn.ToolTurn = Direct;
        turn.Rounds += calls.Count;
        foreach (var id in ids) seen.Add(id);
        var results = new JsonArray();
        try
        {
            // Live audio has no initial text turn. Keep the first lookup local.
            if (!turn.Observed && Observes)
            {
                await Js.Await(Observe(Screen.Previous, false));
                if (Current != turn) return;
                turn.Observed = true;
            }
            if (!await RunCalls(turn, calls, batches, repeat, single, results)) return;
            // The app already knows when an exact one-step request is complete. Acknowledge it without asking the model to act or narrate
            // again.
            if (single) { Acknowledge(turn, results); return; }
            await SendResults(turn, results);
        }
        catch (Exception) when (Current != turn) { }
    }
    // The validated steps of each call. A call that is not "desktop", has no id or repeats one fails the batch; in the
    // spoken mode an invalid batch becomes its refusal text (invalid[n]) and no steps.
    Step[][] Batches(JsonArray calls, HashSet<string> ids, string?[] invalid) => calls.Select((c, n) =>
    {
        if (Str((c as JsonObject)?["name"]) != "desktop" || Str((c as JsonObject)?["id"]) is not { Length: > 0 } id || ids.Contains(id)
            || seen.Contains(id))
            throw new InvalidOperationException("Invalid Gemini Live tool call.");
        ids.Add(id);
        try { return StepRules.Validate((c!["args"] as JsonObject)?["steps"], StepRules.AnyInstalled); }
        catch (InvalidDataException e) when (Wire.Extended) { invalid[n] = Subscription.AgentInvalid(e); return Array.Empty<Step>(); }
    }).ToArray();
    // Nothing runs; every call gets back its refusal (or "not run") with a new screenshot.
    async Task Refuse(Turn turn, JsonArray calls, HashSet<string> ids, string?[] invalid)
    {
        turn.Pending = ids; turn.ToolTurn = Direct; turn.Rounds += calls.Count;
        foreach (var id in ids) seen.Add(id);
        var refused = new JsonArray(calls.Select((c, n) =>
            (JsonNode?)new JsonObject { ["id"] = Str(c!["id"]), ["name"] = "desktop",
            ["response"] = new JsonObject { ["output"] = invalid[n]
            ?? "Not run: another call of this response was invalid. Send the corrected steps again." } }).ToArray());
        var image = await Screen!.Update(Direct);
        if (Current != turn) return;
        turn.Pending = null;
        Deadline(turn);
        foreach (var message in Wire.Results(refused, image)) Send(message);
    }
    // A spoken one-step request: the call must be its local command (which replaces the model's step) or one marker.
    static void Narrow(Turn turn, Step[][] batches)
    {
        var first = batches[0][0];
        if (turn.Builtin != null)
        {
            if (first.action != turn.Builtin.action) throw new InvalidOperationException("Action did not match the spoken command.");
            batches[0] = StepRules.Validate(StepRules.Nodes(new[] { turn.Builtin }), StepRules.AnyInstalled);
        }
        else if (first.action is not ("label" or "box")) throw new InvalidOperationException(
            "A pointing request can only draw a marker.");
        else batches[0] = [first];
    }
    // Runs the batches in order (a marker goes where the label was read on screen) and collects one result per call;
    // false when the turn ended meanwhile.
    async Task<bool> RunCalls(Turn turn, JsonArray calls, Step[][] batches, bool repeat, bool single, JsonArray results)
    {
        for (int i = 0; i < batches.Length; i++)
        {
            bool skip = repeat || i > 0 && single;
            var input = batches[i];
            if (!skip && turn.Target != null && turn.Reading != null)
            {
                var point = await Js.Await(turn.Reading);
                if (Current != turn) return false;
                if (point is Point p)
                    input = StepRules.Validate(new JsonArray(new JsonObject { ["action"] = "label", ["text"] = turn.Target,
                        ["x"] = (double)p.X, ["y"] = (double)p.Y }), StepRules.AnyInstalled);
            }
            var output = skip ? "This action already ran. The duplicate was skipped. Stop and wait for a new request."
                : await Js.Await(cb.Act(input, false));
            if (Current != turn) return false;
            results.Add(new JsonObject { ["id"] = Str(calls[i]!["id"]), ["name"] = "desktop",
                ["response"] = new JsonObject { ["output"] = string.IsNullOrEmpty(output) ? "Executed" : output } });
        }
        return true;
    }
    // A one-step request is complete: the results go back marked final and the turn ends here.
    void Acknowledge(Turn turn, JsonArray results)
    {
        foreach (var message in Wire.Results(results, null, true)) Send(message);
        Current = null;
        turn.Controller.Cancel();
        timer?.Cancel();
        cb.Done(turn.Target != null ? "Marked · " + turn.Target : "Done");
        RenewIfIdle();
    }
    // The results go back with the updated screen (and its hint on the last result) for the next round.
    async Task SendResults(Turn turn, JsonArray results)
    {
        cb.Arm();
        var data = await Screen!.Update(Direct);
        if (Current != turn) return;
        var hint = Observes ? await Js.Await(Observe(Screen?.Previous)) : null;
        if (Current != turn) return;
        if (!string.IsNullOrEmpty(hint)) results[^1]!["response"]!["output"] = (string)results[^1]!["response"]!["output"]!
            + "\n" + hint;
        turn.Pending = null;
        Deadline(turn);
        foreach (var message in Wire.Results(results, data)) Send(message);
    }
}
