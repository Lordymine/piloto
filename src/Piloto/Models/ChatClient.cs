// The OpenAI-compatible Chat Completions client.
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Local;
using Piloto.Compat;
namespace Piloto.Models;

/// <summary>
/// The OpenAI-compatible Chat Completions client: each turn it sends the screenshot,
/// the request and the history, runs the "desktop" tool and repeats until the final answer (limit <c>cb.Rounds</c>).
/// </summary>
/// <remarks>
/// Base of OpenRouterClient and WhisperGateway (VercelClient, CustomGatewayClient). The subclass sets Label,
/// StaticEndpoint, Stream, StaticRate, Headers, Options and VoiceReady; voice goes as input_audio or is transcribed first.
/// </remarks>
internal class ChatClient : LiveClientBase
{
    /// <summary>A typed request: runs the turn without audio.</summary>
    public override Task Ask(string? text) => Ask(text, null, null);
    /// <inheritdoc/>
    public override int Rate => Speech.Rate;
    /// <summary>The provider name in error and status messages.</summary>
    internal virtual string Label => "Chat Completions";
    /// <summary>The fixed chat/completions endpoint; null uses <c>Endpoint</c> (custom gateway or tests).</summary>
    internal virtual string? StaticEndpoint => null;
    /// <summary>Whether it asks for the answer as an SSE stream.</summary>
    internal virtual bool Stream => false;
    /// <summary>The microphone rate in Hz when the constructor receives none.</summary>
    internal virtual int StaticRate => 24000;
    /// <summary>Extra headers of each request (besides Authorization and Content-Type).</summary>
    internal virtual IReadOnlyDictionary<string, string> Headers => new Dictionary<string, string>();
    /// <summary>Extra fields of the request body (for example reasoning); null adds nothing.</summary>
    internal virtual JsonObject? Options() => null;
    /// <summary>Always ready: the audio goes to the model without a local service.</summary>
    public override Task VoiceReady() => Task.CompletedTask;

    /// <summary>The bar's callbacks and options, shared with the subclasses.</summary>
    protected readonly ChatCallbacks cb;
    readonly string key;
    /// <summary>The HTTP function of the requests (Fetch in production).</summary>
    internal readonly ChatRequest Request;
    /// <summary>The latest question/answer exchanges without a tool (up to 8 messages), sent as context.</summary>
    internal List<JsonObject> History = [];
    /// <summary>The microphone speech segmenter.</summary>
    internal readonly SpeechSegmenter Speech;
    /// <summary>The endpoint used when there is no <c>StaticEndpoint</c>; null until set.</summary>
    internal string? Endpoint;
    CancellationTokenSource? turn;
    /// <summary>The local commands recognized in the transcribed speech.</summary>
    internal LocalCommands Shortcuts => cb.Shortcuts ??= new LocalCommands();
    /// <summary>The id of the chosen model.</summary>
    internal string Model => cb.Model;
    /// <summary>The speech language of the callbacks (read and changed by the tests).</summary>
    internal string? Language { get => cb.Language; set => cb.Language = value; }
    /// <summary>The callbacks' screen capture (replaceable by the tests).</summary>
    internal Func<Task<string?>> Frame { get => cb.Frame; set => cb.Frame = value; }
    /// <summary>The callbacks' step execution (replaceable by the tests).</summary>
    internal Func<Step[], bool, Task<string>> Act { get => cb.Act; set => cb.Act = value; }

    /// <summary>Creates the client with the key (may be ""), the callbacks, the HTTP function and the rate (null uses StaticRate).</summary>
    internal ChatClient(string key, ChatCallbacks callbacks, ChatRequest request, int? rate = null)
    {
        cb = callbacks;
        this.key = key;
        Request = request;
        Speech = new SpeechSegmenter(() => { Interrupt(); cb.Status("Listening…"); }, (audio, pending) => _ = Ask(null, audio, pending),
            cb.Prepare, rate ?? StaticRate);
    }
    /// <summary>Hands the audio block to the speech segmenter.</summary>
    public override void Audio(byte[] data) => Speech.Push(data);
    /// <summary>JavaScript's message.tool_calls?.length.</summary>
    internal static int JsLength(JsonNode? node) =>
        node switch { JsonArray a => a.Count, JsonValue v when v.TryGetValue<string>(out var s) => s.Length,
        JsonObject o => LocalServices.Truthy(o["length"]) ? 1 : 0, _ => 0 };

    /// <summary>
    /// The full turn: transcribes the speech when there is local transcription (trying local commands and pointing), then rounds of
    /// capture → request (90 s limit each) → steps. A new turn cancels the previous one; errors end through Fail.
    /// </summary>
    internal async Task Ask(string? text, string? audio = null, SpeechSegmenter.Pending? pending = null)
    {
        if (Closed) return;
        turn?.Cancel();
        var endpoint = StaticEndpoint ?? Endpoint!;
        var current = turn = pending?.Controller ?? new CancellationTokenSource();
        var signal = current.Token;
        CancellationToken expired = default;
        try
        {
            if (audio != null && Speech.Recognize != null)
            {
                text = await SpokenText(audio, pending, signal);
                if (text == null) return;
                audio = null;
            }
            var messages = Opening();
            JsonObject prompt = Prompt(text, audio);
            var seen = new HashSet<string>();
            // 20 rounds by default; agent mode raises the per-turn limit and the goal enforces its own step limit.
            for (int i = 0; i < cb.Rounds; i++)
            {
                cb.Arm();
                cb.Status("Looking…");
                var url = await Js.Await(cb.Frame());
                if (signal.IsCancellationRequested) return;
                var hint = cb.Observe == null ? null : await Js.Await(cb.Observe(url!));
                if (signal.IsCancellationRequested) return;
                var content = UserContent(i, prompt, hint, url);
                messages.Add(new JsonObject { ["role"] = "user", ["content"] = content });
                cb.Status("Thinking…");
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(signal);
                limit.CancelAfter(90000);
                expired = limit.Token;
                var tool = cb.Tool;
                using var res = await Js.Await(Send(endpoint, RequestBody(messages, tool), limit.Token));
                if (!res.IsSuccessStatusCode) throw new InvalidDataException(StatusMessage((int)res.StatusCode));
                var message = await Js.Await(ChatStream.Read(res, limit.Token,
                    partial => { if (!signal.IsCancellationRequested) cb.Status(partial); }, Label));
                if (signal.IsCancellationRequested) return;
                if (!LocalServices.Truthy(message)) throw new InvalidDataException("No response from " + Label + ".");
                var reply = message as JsonObject;
                int calls = JsLength(reply?["tool_calls"]);
                if (calls == 0) { Answer(reply, text); return; }
                var (id, parsed) = ToolCall(reply!, calls, tool, seen);
                if (cb.Agent) cb.Plan?.Invoke(parsed is JsonObject withPlan ? withPlan["plan"] : null);
                string actResult = await RunTool(parsed, signal);
                if (signal.IsCancellationRequested) return;
                Keep(messages, content, reply!, id, actResult);
            }
            throw new InvalidDataException("Paused after " + cb.Rounds + " steps.");
        }
        // AbortSignal.timeout(90000) rejects with a TimeoutError; Stop stays quiet.
        catch (OperationCanceledException) when (!signal.IsCancellationRequested
            && expired.IsCancellationRequested) { Fail("The operation was aborted due to timeout"); }
        catch (Exception e) when (!signal.IsCancellationRequested) { Fail(e.Message); }
        catch (Exception) { }
    }

    // The spoken turn transcribed locally: local commands and voice pointing end the turn here (null); otherwise the text
    // goes on to the model.
    async Task<string?> SpokenText(string audio, SpeechSegmenter.Pending? pending, CancellationToken signal)
    {
        cb.Arm();
        cb.Status(cb.TranscribingStatus);
        var text = await Speech.Transcript(audio, pending, signal);
        if (signal.IsCancellationRequested) return null;
        if (string.IsNullOrEmpty(text)) { cb.Done("Listening…"); return null; }
        // Locally transcribed speech accepts the Portuguese forms too.
        var step = Shortcuts.Match(text, cb.Language ?? "auto", extras: true);
        // A local-command explanation (for example the 1–15 s recording limit) is a local answer, never a desktop action.
        if (step?.action == "answer") { cb.Done(step.text ?? ""); return null; }
        if (step != null)
        {
            var result = await Js.Await(cb.Act(StepRules.Validate(StepRules.Nodes(new[] { step }), StepRules.AnyInstalled), true));
            if (signal.IsCancellationRequested) return null;
            Shortcuts.Completed(step);
            cb.Done(result.Length > 0 ? result : "Done · " + text);
            return null;
        }
        if (cb.Point != null && await Js.Await(cb.Point(text)))
        {
            if (!signal.IsCancellationRequested) cb.Done("Marked");
            return null;
        }
        if (signal.IsCancellationRequested) return null;
        return text;
    }

    // The system prompt and the recent history that open every turn.
    List<JsonObject> Opening()
    {
        var messages = new List<JsonObject> {
            new() { ["role"] = "system", ["content"] = RealtimeLive.Instructions + cb.AgentSuffix + "\n" + cb.Preferences } };
        messages.AddRange(History.Select(h => (JsonObject)h.DeepClone()));
        return messages;
    }

    // The request of the turn: the recorded audio (input_audio) or the text.
    static JsonObject Prompt(string? text, string? audio) => audio != null
        ? new JsonObject { ["type"] = "input_audio",
            ["input_audio"] = new JsonObject { ["format"] = "wav", ["data"] = audio.Split(',')[1] } }
        : new JsonObject { ["type"] = "text", ["text"] = text };

    // The user message of a round: the request (or "Updated screen…" after the first), the hint and the screenshot.
    static JsonArray UserContent(int round, JsonObject prompt, string? hint, string? url)
    {
        var content = new JsonArray(round > 0 ? new JsonObject { ["type"] = "text", ["text"] = "Updated screen after your actions." }
            : (JsonObject)prompt.DeepClone());
        if (!string.IsNullOrEmpty(hint)) content.Add(new JsonObject { ["type"] = "text", ["text"] = hint });
        content.Add(new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = url } });
        return content;
    }

    // The chat/completions body: model, stream, the messages, the desktop tool and the provider options.
    JsonObject RequestBody(List<JsonObject> messages, JsonObject tool)
    {
        var body = new JsonObject { ["model"] = cb.Model };
        if (Stream) body["stream"] = true;
        body["messages"] = new JsonArray(messages.Select(m => (JsonNode)m.DeepClone()).ToArray());
        body["tools"] = new JsonArray(new JsonObject { ["type"] = "function",
            ["function"] = new JsonObject { ["name"] = tool["name"]!.DeepClone(),
            ["description"] = tool["description"]!.DeepClone(), ["parameters"] = tool["parameters"]!.DeepClone() } });
        if (Options() is JsonObject options) foreach (var (k, v) in options) body[k] = v?.DeepClone();
        return body;
    }

    // The POST to chat/completions with Authorization (when there is a key), Content-Type and the provider headers.
    Task<HttpResponseMessage> Send(string endpoint, JsonObject body, CancellationToken limit)
    {
        var headers = new Dictionary<string, string>();
        if (key.Length > 0) headers["Authorization"] = "Bearer " + key;
        headers["Content-Type"] = "application/json";
        foreach (var (k, v) in Headers) headers[k] = v;
        return Request(endpoint, HttpMethod.Post, headers, new StringContent(Js.Stringify(body), Encoding.UTF8), "error", limit);
    }

    // The round that ran a tool stays in the conversation: the user message without its image or hint, the call and
    // its result.
    static void Keep(List<JsonObject> messages, JsonArray content, JsonObject reply, string id, string actResult)
    {
        // content.splice(1): the previous turn keeps only its text, never its image or hint.
        while (content.Count > 1) content.RemoveAt(1);
        messages.Add(reply);
        messages.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = id, ["content"] = string.IsNullOrEmpty(actResult)
            ? "Executed" : actResult });
    }

    // The error of a refused request, by HTTP status.
    string StatusMessage(int status) => status switch
    {
        401 => "Check your " + Label + " API key.",
        402 => Label + " needs more credits.",
        429 => Label + " rate limit reached. Try again shortly.",
        _ => Label + " returned " + status + ". Check model availability.",
    };

    // The final answer of the turn: kept in the history (8 messages at most) and shown.
    void Answer(JsonObject? reply, string? text)
    {
        if (reply?["content"] is not JsonValue cv || !cv.TryGetValue<string>(out var answer)
            || Js.Trim(answer).Length == 0) throw new InvalidDataException("No answer from this model.");
        History = [.. History, new JsonObject { ["role"] = "user", ["content"] = string.IsNullOrEmpty(text)
            ? "Previous spoken request" : text }, new JsonObject { ["role"] = "assistant", ["content"] = answer }];
        if (History.Count > 8) History = History[^8..];
        cb.Done(answer);
    }

    // The single desktop tool call of the reply: its id (never repeated in the turn) and the parsed arguments.
    (string id, JsonNode? parsed) ToolCall(JsonObject reply, int calls, JsonObject tool, HashSet<string> seen)
    {
        var first = (reply["tool_calls"] as JsonArray)?[0] as JsonObject;
        if (calls != 1 || !LocalServices.Truthy(first?["id"])
            || !((first!["function"] as JsonObject)?["name"] is JsonValue fn && fn.TryGetValue<string>(out var fname)
            && fname == (string?)tool["name"]))
            throw new InvalidDataException("Unsupported tool request.");
        var call = first;
        if (!(call["id"] is JsonValue idv && idv.TryGetValue<string>(out var id))
            || !seen.Add(id)) throw new InvalidDataException("Paused · Duplicate tool request.");
        JsonNode? parsed;
        // JSON.parse(call.function.arguments): strings parse as JSON, numbers and booleans as themselves, anything else is a
        // SyntaxError.
        var function = call["function"]!.AsObject();
        bool present = function.TryGetPropertyValue("arguments", out var raw);
        try
        {
            parsed = Js.ParseValue(present, raw);
        }
        catch (JsonException) { throw new InvalidDataException("Invalid tool arguments from " + Label + "."); }
        return (id, parsed);
    }

    // Runs the steps of the call; in agent mode an invalid batch goes back to the model instead of ending the request.
    async Task<string> RunTool(JsonNode? parsed, CancellationToken signal)
    {
        try
        {
            return await Js.Await(cb.Act(StepRules.Validate(parsed is JsonObject po ? po["steps"] : null,
                StepRules.AnyInstalled), false));
        }
        // Agent mode: an invalid batch is corrected by the model instead of ending the request (nothing ran).
        catch (InvalidDataException e) when (cb.Agent
            && !signal.IsCancellationRequested) { return Subscription.AgentInvalid(e); }
    }
    /// <summary>Cancels the turn and the pending speech and tells the bar (Cancel callback).</summary>
    public override void Interrupt() { turn?.Cancel(); Speech.Reset(); cb.Cancel(); }
    /// <summary>Cancels the turn, resets the segmenter and forgets the history.</summary>
    protected override void Release() { turn?.Cancel(); Speech.Reset(); History = []; }
    /// <inheritdoc/>
    protected override void Report(string message) => cb.Error(message);
}
