// The server events of the OpenAI Realtime session (speech, response, tool calls).
using System.Text.Json;
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Desktop;
using Piloto.Compat;
namespace Piloto.Models;

internal sealed partial class RealtimeLive
{
    /// <summary>
    /// Handles a server event: error, speech start/end (previews and a new request), answer text and calls of the
    /// "desktop" tool (runs them and asks for the next round) until the final answer. Throws to end through Fail.
    /// </summary>
    internal async Task Receive(JsonObject e)
    {
        switch (Str(G(e, "type")))
        {
            case "error":
                if (Str(G(G(e, "error"), "code")) != "response_cancel_not_active")
                    Fail(Str(G(G(e, "error"), "message")) is { Length: > 0 } m ? m : "OpenAI Realtime request failed.");
                break;
            case "input_audio_buffer.speech_started":
                Interrupt();
                cb.Status("Listening…");
                speaking = Generation;
                await Prefetch(Generation);
                break;
            case "input_audio_buffer.committed":
                await Committed();
                break;
            case "response.output_item.done":
                ItemDone(e);
                break;
            case "response.created":
                if (Str(G(G(G(e, "response"), "metadata"), "turn")) == Generation.ToString(
                    System.Globalization.CultureInfo.InvariantCulture))
                {
                    var created = (JsonObject)e["response"]!;
                    idDefined = created.ContainsKey("id");
                    id = created["id"]?.DeepClone();
                }
                break;
            case "response.output_text.delta":
                if (Pending && Same(idDefined, id, e, "response_id")) cb.Status(reply += Concat(e, "delta"));
                break;
            case "response.output_audio.delta":
                // Only the current response speaks: a late chunk of a cancelled one is dropped. The voice comes in
                // base64 PCM16 chunks; a malformed chunk is dropped, never fatal.
                // A response_id, when present, must be the current one; some events omit it.
                if (cb.Speak != null && Pending && (!e.ContainsKey("response_id") || Same(idDefined, id, e, "response_id"))
                    && Str(G(e, "delta")) is { Length: > 0 } audio)
                {
                    try { cb.Speak(Convert.FromBase64String(audio)); } catch (FormatException) { }
                }
                break;
            case "response.done":
                await ResponseDone(e);
                break;
        }
    }
    // The end of speech: the recent preview (under 500 ms) goes with its hint and the response is requested; otherwise a
    // new screenshot is taken first.
    async Task Committed()
    {
        if (speaking != Generation) return;
        rounds = 0;
        if (Preview is { } preview && cb.Now() - preview.At < 500)
        {
            if (preview.Frame != uploaded) SendImage(preview.Frame);
            int g = Generation;
            StopPreview();
            cb.Arm?.Invoke();
            var hint = cb.Observe == null ? null : await Js.Await(cb.Observe(preview.Frame));
            if (Closed || g != Generation) return;
            // The last capture of this conversation, reusable after a quiet batch.
            lastUrl = preview.Frame; lastHint = hint;
            if (!string.IsNullOrEmpty(hint))
                Send("conversation.item.create", new JsonObject { ["item"] =
                    new JsonObject { ["type"] = "message", ["role"] = "user",
                    ["content"] = new JsonArray(new JsonObject { ["type"] = "input_text", ["text"] = hint }) } });
            RequestResponse(g);
        }
        else
        {
            StopPreview();
            await Respond(Generation);
        }
    }
    // response.output_item.done: a complete first call starts at once (the early call); later calls wait for response.done.
    void ItemDone(JsonObject e)
    {
        // Start only a complete, validated first call. Keep later calls serial
        // and wait for response.done before requesting another response.
        var call = e["item"] as JsonObject;
        if (!Pending || !LocalServices.Truthy(id) || !Same(idDefined, id, e, "response_id") || started != null
            || Str(G(call, "type")) != "function_call" ||
            Str(G(call, "status")) != "completed" || !LocalServices.Truthy(G(call, "call_id")) || rounds >= 20) return;
        int g = Generation;
        // this.started = started before perform(); the .catch() runs in a later microtask, so an immediate
        // interrupt can still change the generation before a rejection fails the session.
        var gate = new TaskCompletionSource();
        var work = Run();
        async Task Run()
        {
            await gate.Task;
            try { await Js.Await(Perform(call!, g)); }
            catch (Exception error) { if (!Closed && g == Generation) Fail(error.Message); }
        }
        // A non-string id passes this gate like !call.call_id, then perform() refuses it.
        started = (call!["call_id"]?.DeepClone(), call.ContainsKey("call_id"), call["arguments"]?.DeepClone(),
            call.ContainsKey("arguments"), work);
        gate.SetResult();
    }
    // response.done of the current turn: the answer, or the calls (the early one awaited, the others performed in order)
    // and the next round.
    async Task ResponseDone(JsonObject e)
    {
        int g = Generation;
        var response = e["response"];
        if (Str(G(G(response, "metadata"), "turn")) != g.ToString(System.Globalization.CultureInfo.InvariantCulture) || !Pending
            || (LocalServices.Truthy(id) && LocalServices.Truthy(response?["id"])
            && !Same(idDefined, id, (JsonObject)response!, "id"))) return;
        Pending = false;
        var calls = CompletedCalls(response);
        var validatedCalls = ValidateCalls(calls);
        if (calls.Length == 0) { cb.Done(reply.Length > 0 ? reply : "Done"); return; }
        if (++rounds > 20) throw new InvalidDataException("Paused after 20 steps. Ask to continue.");
        foreach (var call in calls)
        {
            if (started is { } st && Js.StrictEquals(st.IdDefined, st.Id, call.ContainsKey("call_id"),
                call["call_id"])) await Js.Await(st.Work);
            else await Perform(call, g, validatedCalls.GetValueOrDefault(call));
            if (Closed || g != Generation) return;
        }
        await Respond(g);
    }
    // The function calls of a completed response; the early call must be its first call, unchanged.
    JsonObject[] CompletedCalls(JsonNode? response)
    {
        if (response == null || Str(G(response, "status")) != "completed")
            throw new InvalidDataException(Str(G(G(G(response, "status_details"), "error"), "message")) is { Length: > 0 } m ? m
                : "Response interrupted.");
        if (response["output"] is not JsonArray output
            || output.Any(item => item is not JsonObject o || o["type"] is not JsonValue t
            || t.GetValueKind() != JsonValueKind.String))
            throw new InvalidDataException("Invalid OpenAI Realtime response.");
        var calls = output.Where(i => Str(G(i, "type")) == "function_call").Select(i => i!.AsObject()).ToArray();
        if (started is { } s && (calls.FirstOrDefault() is not JsonObject c0
            || !Js.StrictEquals(s.IdDefined, s.Id, c0.ContainsKey("call_id"), c0["call_id"])
            || !Js.StrictEquals(s.ArgsDefined, s.Args, c0.ContainsKey("arguments"), c0["arguments"])
            || Str(G(c0, "name")) != "desktop"))
            throw new InvalidDataException("Paused · The completed call changed.");
        return calls;
    }
    // Every call is checked and its steps validated once, on one catalog view; the early call already ran with its own.
    Dictionary<JsonObject, Step[]> ValidateCalls(JsonObject[] calls)
    {
        var ids = new HashSet<string>();
        // The steps validated here (one catalog view) are the ones performed: never validated a second time.
        var validatedCalls = new Dictionary<JsonObject, Step[]>(ReferenceEqualityComparer.Instance);
        using (WindowsApps.Pin())
        foreach (var call in calls)
        {
            if (Str(G(call, "name")) != "desktop" || Str(G(call, "call_id")) is not { Length: > 0 } cid || !ids.Add(cid) ||
                (LocalServices.Truthy(call["status"]) && Str(G(call, "status")) != "completed"))
                throw new InvalidDataException("Invalid Realtime tool call.");
            // The early call already ran with its validated steps (identity and arguments compared above).
            if (started is { } early && Js.StrictEquals(early.IdDefined, early.Id, call.ContainsKey("call_id"),
                call["call_id"])) continue;
            validatedCalls[call] = ToolSteps(call);
        }
        return validatedCalls;
    }
    // === for JSON primitives: same type and value.
    // a === b for this.id and a property: undefined only equals undefined, null only null, primitives by type and
    // value, and an object or array from another message never.
    static bool Same(bool aDefined, JsonNode? a, JsonObject owner, string key)
    {
        bool bDefined = owner.TryGetPropertyValue(key, out var b);
        return Js.StrictEquals(aDefined, a, bDefined, b);
    }
    // Property reads like JavaScript: a primitive has no properties; only a string is a string.
    static JsonNode? G(JsonNode? node, string key) => (node as JsonObject)?[key];
    // this.reply += e.delta: JavaScript string concatenation of any value.
    static string Concat(JsonObject owner, string key) => !owner.TryGetPropertyValue(key, out var v) ? "undefined" : Js.ToText(v);
}
