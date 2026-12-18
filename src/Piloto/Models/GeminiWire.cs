// Never forward provider credentials between hosts.
using System.Text.Json.Nodes;
using Piloto.Agent;
using Piloto.Compat;
using Piloto.Actions;
namespace Piloto.Models;

/// <summary>
/// The live Gemini wire protocol: builds the endpoint, the session setup and the messages of
/// audio, image, text and tool results, and reads the server events into a common shape. Two variants:
/// direct (Google's Live API, <c>Direct</c> = true) or through OpenRouter's Realtime.
/// </summary>
/// <remarks>Used by Gemini and by the live conversation (LiveConversation); it opens no socket, it only builds and reads JSON.</remarks>
internal sealed class GeminiWire
{
    // The output modalities of the two session setups: OpenRouter's Realtime and Google's Live API.
    static readonly string[] RealtimeModalities = ["audio"];
    static readonly string[] LiveModalities = ["AUDIO"];
    /// <summary>The Live models offered for the direct Google connection.</summary>
    internal static readonly string[] GoogleModels = ["gemini-4-live", "gemini-3.8-live"];
    /// <summary>The Live models offered by the connection through OpenRouter.</summary>
    internal static readonly string[] RouterModels = ["google/gemini-3.8-live"];
    /// <summary>True on the direct connection to Google's Live API; false on OpenRouter's Realtime.</summary>
    internal bool Direct { get; }
    /// <summary>The input audio rate in Hz: 16000 on direct Google, 24000 on OpenRouter.</summary>
    internal int Rate => Direct ? 16000 : 24000;
    /// <summary>The session's wss address (on Google the key goes in the query; on OpenRouter, the model).</summary>
    public Uri Endpoint { get; }
    /// <summary>The upgrade headers: Authorization and X-Title on OpenRouter; null on the direct connection.</summary>
    public Dictionary<string, string>? Headers { get; }
    readonly string model, prompt;
    /// <summary>O id do modelo escolhido.</summary>
    internal string Model => model;
    /// <summary>
    /// Builds the wire: endpoint and headers from the key, and the system prompt (the piloto.liveprompt resource adapted
    /// to Windows) followed by the user's preferences. The key checks live in Gemini.
    /// </summary>
    internal GeminiWire(bool direct, string key, string model, string preferences)
    {
        // The key checks live in Gemini; the wire only builds endpoints.
        Direct = direct; this.model = model;
        using var stream = typeof(GeminiWire).Assembly.GetManifestResourceStream("piloto.liveprompt")!;
        prompt = DesktopCommands.WindowsPrompt(stream) + preferences;
        Endpoint =
            new Uri(direct
            ? "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent?key="
            + Uri.EscapeDataString(key) :
            "wss://openrouter.ai/api/alpha/realtime?model=" + Uri.EscapeDataString(model));
        if (!direct) Headers = new() { ["Authorization"] = "Bearer " + key, ["X-Title"] = "Piloto" };
    }
    static string? Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var t) ? t : null;
    // Js.Json carries a depth of 512, not the serializer default of 64.
    // Built in memory, so received arguments and ids keep their UTF-16 units up to the final writer.
    static JsonObject Obj(object value) => Js.ToNode(value)!.AsObject();
    /// <summary>
    /// In the spoken mode of the Google connection, Gemini receives the agent's extra actions (drag, window) so it can
    /// draw, move sliders and manage windows; otherwise the default tool stays unchanged.
    /// </summary>
    internal bool Extended { get; set; }
    /// <summary>
    /// The first message of the session: <c>session.update</c> (OpenRouter) or <c>setup</c> (Google, resuming the session
    /// of <c>handle</c> when not empty), with the prompt, the desktop command tool and 260 ms voice detection.
    /// </summary>
    internal JsonObject Setup(string? handle = null)
    {
        var tool = DesktopCommands.DesktopTool;
        if (Extended)
        {
            tool = tool.DeepClone().AsObject();
            AgentGoal.Extend(tool["parameters"]!["properties"]!["steps"]!["items"]!.AsObject());
        }
        if (!Direct) return Obj(new
        {
            type = "session.update",
            session = new
            {
                type = "realtime",
                output_modalities = RealtimeModalities,
                instructions = prompt,
                tools = new[] { tool },
                audio = new { input = new { format = new { type = "audio/pcm", rate = 24000 },
                    turn_detection = new { type = "server_vad", silence_duration_ms = 260 } } }
            }
        });
        return Obj(new
        {
            setup = new
            {
                model = "models/" + model,
                generationConfig = new { responseModalities = LiveModalities },
                systemInstruction = new { parts = new[] { new { text = prompt } } },
                inputAudioTranscription = new { },
                outputAudioTranscription = new { },
                realtimeInputConfig = new { automaticActivityDetection = new { silenceDurationMs = 260 } },
                contextWindowCompression = new { slidingWindow = new { } },
                sessionResumption = string.IsNullOrEmpty(handle) ? new JsonObject() : Obj(new { handle }),
                tools = new[] { new { functionDeclarations = new[] {
                    new { name = tool["name"], description = tool["description"], parametersJsonSchema = tool["parameters"],
                    behavior = "NON_BLOCKING" } } } }
            }
        });
    }
    static JsonObject Item(object item) => Obj(new { type = "conversation.item.create", item });
    static JsonObject Message(object part) => Item(new { type = "message", role = "user", content = new[] { part } });
    static JsonObject Respond() => Obj(new { type = "response.create" });
    static object Inline(string data) => new { inlineData = new { mimeType = "image/jpeg", data } };
    /// <summary>A block of microphone audio (base64 PCM16, at the <c>Rate</c> rate) as a protocol message.</summary>
    internal JsonObject Audio(string data) => Direct
        ? Obj(new { realtimeInput = new { audio = new { mimeType = "audio/pcm;rate=16000", data } } })
        : Obj(new { type = "input_audio_buffer.append", audio = data });
    /// <summary>A JPEG screenshot (base64) as a protocol message: a video frame on Google, an image on OpenRouter.</summary>
    internal JsonObject Image(string data) => Direct ? Obj(new { realtimeInput = new { video = new { mimeType = "image/jpeg", data } } })
        : Message(new { type = "input_image", image_url = "data:image/jpeg;base64," + data });
    /// <summary>A typed request with the screenshot attached; on OpenRouter it includes the <c>response.create</c>.</summary>
    internal JsonObject[] Text(string text, string data) => Direct ?
        [Obj(new { clientContent = new { turns = new[] { new { role = "user", parts = new object[] { Inline(data), new { text } } } },
            turnComplete = true } })] :
        [Message(new { type = "input_text", text }), Respond()];
    /// <summary>
    /// The responses to the tool calls, with the new capture attached to the last one (Google) or followed by
    /// <c>response.create</c> (OpenRouter). With <c>finished</c> it does not ask for a new answer (Google: scheduling SILENT).
    /// </summary>
    /// <remarks>Throws InvalidDataException if <c>calls</c> is empty or the image is missing when it is required.</remarks>
    internal JsonObject[] Results(JsonArray calls, string? data, bool finished = false)
    {
        if (calls.Count == 0) throw new InvalidDataException();
        if (Direct)
        {
            var copy = calls.DeepClone().AsArray();
            if (finished) foreach (var c in copy) c!["scheduling"] = "SILENT";
            else copy[^1]!["parts"] = Js.ToNode(new[] { Inline(data ?? throw new InvalidDataException()) });
            return [Obj(new { toolResponse = new { functionResponses = copy } })];
        }
        var output = calls.Select(c => Item(new { type = "function_call_output", call_id = c!["id"], output = c["response"]!["output"] }))
            .ToList();
        if (!finished) output.Add(Respond());
        return output.ToArray();
    }
    /// <summary>
    /// Reads a server event into a common object: ready, renew, started, spoken, transcript, delta, calls, cancelled,
    /// interrupted, done, error, resume, cost. Throws InvalidDataException when the event is invalid, as in JavaScript.
    /// </summary>
    internal JsonObject Read(JsonObject e)
    {
        if (Direct)
        {
            // Property reads on a primitive give undefined in JavaScript.
            var content = Get(e, "serverContent");
            var transcript = Get(Get(content, "inputTranscription"), "text");
            var activity = Text(Get(Get(e, "voiceActivity"), "type"));
            var result = Obj(new
            {
                ready = LocalServices.Truthy(e["setupComplete"]),
                renew = LocalServices.Truthy(e["goAway"]),
                started = activity == "ACTIVITY_START",
                spoken = activity == "ACTIVITY_END" || JsTrimmed(transcript),
                error = LocalServices.Truthy(e["error"])
            });
            void Set(string key, JsonNode? node) { if (node != null) result[key] = node.DeepClone(); }
            Set("resume", e["sessionResumptionUpdate"]); Set("transcript", transcript); Set("interrupted", Get(content, "interrupted"));
            Set("cancelled", Get(Get(e, "toolCallCancellation"), "ids")); Set("delta", Get(Get(content, "outputTranscription"), "text"));
            Set("calls", Get(Get(e, "toolCall"), "functionCalls"));
            if (Get(content, "turnComplete") is JsonNode done) result["done"] = LocalServices.Truthy(done)
                && Text(Get(content, "interactionStatus")) != "IN_PROGRESS";
            return result;
        }
        // A non-string type matches no case.
        switch (e["type"] is JsonValue tv && tv.TryGetValue<string>(out var type) ? type : null)
        {
            case "session.created": return Obj(new { setup = true });
            case "session.updated": return Obj(new { ready = true });
            case "input_audio_buffer.speech_started": return Obj(new { started = true });
            case "input_audio_buffer.speech_stopped": return Obj(new { spoken = true });
            case "conversation.item.input_audio_transcription.completed":
                return Obj(new { spoken = JsTrimmed(e["transcript"]), transcript = e["transcript"] });
            case "response.output_audio_transcript.delta":
            case "response.output_text.delta": return Obj(new { delta = e["delta"] });
            case "response.done":
                var response = e["response"] as JsonObject
                    ?? throw new InvalidDataException("Cannot read properties of undefined (reading 'status')");
                if (Text(response?["status"]) == "cancelled") return Obj(new { interrupted = true });
                if (Text(response?["status"]) != "completed") return Obj(new { error = true });
                var calls = new JsonArray();
                // e.response.output?.filter(...): anything but an array or undefined throws.
                if (response?["output"] is JsonNode output
                    && output is not JsonArray) throw new InvalidDataException("output.filter is not a function");
                // i.type on a null item throws in JavaScript: the whole response is invalid.
                if (response?["output"] is JsonArray items
                    && items.Any(i => i is null)) throw new InvalidDataException("Cannot read properties of null (reading 'type')");
                foreach (var c in response?["output"] as JsonArray ?? [])
                    if (Text(Get(c, "type")) == "function_call")
                        calls.Add(Obj(new { id = Get(c, "call_id"), name = Get(c, "name"), args = Text(Get(c, "status")) == "completed"
                            ? Js.ParseValue(c is JsonObject co && co.ContainsKey("arguments"), Get(c, "arguments")) : null }));
                return calls.Count == 0 ? Obj(new { done = true }) : Obj(new { calls });
            case "error": return Obj(new { error = true });
            case "openrouter.session.cost": return Obj(new { cost = e["cost_dollars"] });
            default: return new();
        }
    }
    /// <summary>
    /// The spoken answer of a Google Live message, chunk by chunk (24 kHz 16-bit mono PCM
    /// in serverContent.modelTurn.parts[].inlineData). Read() above does not read it: only the live conversation plays it.
    /// </summary>
    internal static List<byte[]> AudioChunks(JsonObject e)
    {
        var chunks = new List<byte[]>();
        if (Get(Get(Get(e, "serverContent"), "modelTurn"), "parts") is not JsonArray parts) return chunks;
        foreach (var part in parts)
        {
            var inline = Get(part, "inlineData");
            if (Text(Get(inline, "mimeType")) is not string mime || !mime.StartsWith("audio/pcm", StringComparison.OrdinalIgnoreCase)
                || Text(Get(inline, "data")) is not string data) continue;
            try { chunks.Add(Convert.FromBase64String(data)); } catch (FormatException) { }
        }
        return chunks;
    }
    static JsonNode? Get(JsonNode? node, string key) => (node as JsonObject)?[key];
    // !!value?.trim(): absent is false, a string is trimmed, anything else has no trim() and the message is invalid.
    static bool JsTrimmed(JsonNode? value) => value switch
    {
        null => false,
        JsonValue v when v.TryGetValue<string>(out var t) => Js.Trim(t).Length > 0,
        _ => throw new InvalidDataException("value.trim is not a function"),
    };
}
