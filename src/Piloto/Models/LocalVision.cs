// Local vision: Ollama or MonstarX Studio on this computer, with local Whisper.
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Piloto.Actions;
using Piloto.Agent;
using Piloto.Local;
using Piloto.Compat;
namespace Piloto.Models;

/// <summary>
/// The local vision client: Ollama or MonstarX Studio on this computer, with local Whisper for
/// voice. Each round it sends the screenshot and the request to the model and runs the desktop steps it returns.
/// </summary>
/// <remarks>
/// The model answers JSON {answer, steps} (with <c>plan</c> in agent mode). "Point" requests only become an
/// on-screen label (Marker). Local commands recognized in speech run without calling the model.
/// </remarks>
internal sealed class LocalVision : LiveClientBase
{
    static JsonObject Format(bool agent = false)
    {
        var steps = DesktopCommands.DesktopTool["parameters"]!["properties"]!["steps"]!.DeepClone().AsObject();
        steps["minItems"] = 0;
        var format = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["answer"] = new JsonObject { ["type"] = "string", ["description"] = "Brief final answer. Empty while acting." },
                ["steps"] = steps,
            },
            ["required"] = new JsonArray("answer", "steps"),
            ["additionalProperties"] = false,
        };
        // Agent mode adds the optional plan field (never required: small local models may omit it).
        if (agent) { format["properties"]!["plan"] = AgentGoal.PlanSchema(); AgentGoal.Extend(steps["items"]!.AsObject()); }
        return format;
    }
    /// <summary>
    /// A point request can only draw a label: reads the [x,y] pair (0–1000) from the answer and returns a "label" step.
    /// It never turns a guessed position into a click; throws if the answer is not a pair.
    /// </summary>
    internal static Step[] Marker(string content, string text)
    {
        var w = Js.Space;
        var match = Regex.Match(Js.Trim(content),
            @"\A\[" + w + @"*(?:\(" + w + @"*([0-9]{1,4})" + w + @"*," + w + @"*([0-9]{1,4})" + w + @"*\)|([0-9]{1,4})" + w + @"*," + w
            + @"*([0-9]{1,4}))" + w + @"*\]\z");
        if (!match.Success) throw new InvalidDataException("I couldn’t locate that control.");
        double Number(int a, int b) =>
            double.Parse(match.Groups[a].Success ? match.Groups[a].Value : match.Groups[b].Value,
                System.Globalization.CultureInfo.InvariantCulture);
        return StepRules.Validate(new JsonArray(new JsonObject { ["action"] = "label", ["text"] = text, ["x"] = Number(1, 3),
            ["y"] = Number(2, 4) }));
    }

    /// <summary>AbortSignal.timeout(120000) of each request to the model; the tests shorten it.</summary>
    internal static TimeSpan RequestTimeout = TimeSpan.FromMilliseconds(120000);
    readonly ChatCallbacks cb;
    readonly ChatRequest request;
    readonly LocalServices services;
    /// <summary>The latest question/answer exchanges without steps (up to 8 messages), sent as context in the next requests.</summary>
    internal List<JsonObject> History = [];
    /// <summary>The microphone speech segmenter: splits turns at pauses and transcribes with whisper-server.</summary>
    internal readonly SpeechSegmenter Speech;
    CancellationTokenSource? round;
    /// <inheritdoc/>
    public override int Rate => 16000;
    /// <summary>The chosen local provider: "studio" or "ollama".</summary>
    internal string Provider => cb.Provider;
    /// <summary>The id of the chosen local model.</summary>
    internal string Model => cb.Model;
    LocalCommands Shortcuts => cb.Shortcuts ??= new LocalCommands();

    /// <summary>
    /// Creates the client with the bar's callbacks; <c>request</c> replaces the HTTP function (tests). Wires the speech segmenter
    /// to local Whisper in the chosen language.
    /// </summary>
    internal LocalVision(ChatCallbacks callbacks, ChatRequest? request = null)
    {
        cb = callbacks;
        cb.Shortcuts ??= new LocalCommands();
        this.request = request ?? ChatRequests.Fetch;
        services = new LocalServices((message, ct) =>
            this.request(message.RequestUri!.AbsoluteUri, message.Method, null, message.Content, "error", ct));
        Speech = new SpeechSegmenter(() => { Interrupt(); cb.Status("Listening…"); }, (audio, pending) => _ = Ask(null, audio, pending),
            cb.Prepare, 16000);
        Speech.UseLocalTranscription((audio, signal) =>
            services.Transcribe(Convert.FromBase64String(audio.Split(',')[1]), cb.Language ?? "auto", signal));
    }
    /// <summary>Completes when the local whisper-server is ready; fails with the "Start whisper-server…" message.</summary>
    public override Task VoiceReady() => services.Ready("whisper", CancellationToken.None);
    /// <summary>Hands the audio block to the speech segmenter (ignored after closing).</summary>
    public override void Audio(byte[] bytes)
    {
        if (Closed) return;
        Speech.Push(bytes);
    }
    async Task<string> Complete(List<JsonObject> messages, bool point, CancellationToken signal)
    {
        bool studio = cb.Provider == "studio";
        var url = studio ? LocalServices.Endpoint("studio") + "/v1/chat/completions" : LocalServices.Endpoint("ollama") + "/api/chat";
        var body = new JsonObject { ["model"] = cb.Model, ["stream"] = false,
            ["messages"] = new JsonArray(messages.Select(m => (JsonNode)m.DeepClone()).ToArray()) };
        if (studio)
        {
            body["temperature"] = 0;
            body["max_tokens"] = point ? 80 : 384;
            body["chat_template_kwargs"] = new JsonObject { ["enable_thinking"] = false };
        }
        else
        {
            if (!point) body["format"] = Format(cb.Agent);
            // Thinking models (qwen3.5) would spend the token budget reasoning and return no answer. Models without thinking accept false.
            body["think"] = false;
            body["options"] = new JsonObject { ["temperature"] = 0, ["num_predict"] = point ? 80 : 384 };
        }
        // AbortSignal.any([signal, AbortSignal.timeout(120000)])
        var limit = CancellationTokenSource.CreateLinkedTokenSource(signal);
        limit.CancelAfter(RequestTimeout);
        var content = new StringContent(Js.Stringify(body), Encoding.UTF8);
        HttpResponseMessage sent;
        try
        {
            sent = await request(url, HttpMethod.Post, new Dictionary<string, string> { ["Content-Type"] = "application/json" }, content,
                "error", limit.Token);
        }
        catch (OperationCanceledException) when (!signal.IsCancellationRequested
            && limit.IsCancellationRequested) { throw new TimeoutException("The operation was aborted due to timeout"); }
        using var response = sent;
        if (!response.IsSuccessStatusCode)
            throw new InvalidDataException((studio ? "MonstarX Studio" : "Ollama") + " returned " + (int)response.StatusCode
                + ". Check your vision model and context length.");
        JsonNode? data;
        try { data = Js.Parse(await Js.Utf8(response.Content, limit.Token)); }
        catch (Exception) when (!signal.IsCancellationRequested) { throw new InvalidDataException("Invalid local model response."); }
        var message = studio ? ((data as JsonObject)?["choices"] is JsonArray { Count: > 0 } choices
            ? (choices[0] as JsonObject)?["message"] : null) : (data as JsonObject)?["message"];
        if ((message as JsonObject)?["content"] is not JsonValue v
            || !v.TryGetValue<string>(out var text)) throw new InvalidDataException("Missing local model response.");
        return text;
    }
    /// <summary>A typed request: runs the turn without audio.</summary>
    public override Task Ask(string? text) => Ask(text, null, null);
    /// <summary>
    /// The full turn: transcribes <c>audio</c> when there is some, tries local commands and pointing, then does up to
    /// <c>cb.Rounds</c> rounds of capture → model → steps. A new turn cancels the previous one; errors end the client through Fail.
    /// </summary>
    internal async Task Ask(string? text, string? audio, SpeechSegmenter.Pending? pending)
    {
        if (Closed) return;
        round?.Cancel();
        var current = round = pending?.Controller ?? new CancellationTokenSource();
        var signal = current.Token;
        try
        {
            if (audio != null)
            {
                text = await SpokenText(audio, pending, signal);
                if (text == null) return;
            }
            if (signal.IsCancellationRequested) return;
            var target = Map.PointTarget(text ?? "", cb.Language ?? "auto", strict: true, limit: 160)?.Label;
            bool studio = cb.Provider == "studio";
            var messages = new List<JsonObject>();
            if (target == null)
            {
                messages.Add(SystemMessage(studio));
                messages.AddRange(History.Select(h => (JsonObject)h.DeepClone()));
            }
            bool rejected = false;
            string? retry = null;
            // 20 rounds by default; agent mode raises the per-turn limit and the goal enforces its own.
            for (int i = 0; i < cb.Rounds; i++)
            {
                if (await Look(studio, signal) is not { } look) return;
                var (frame, hint) = look;
                var prompt = RoundPrompt(target, retry, i, text);
                retry = null;
                messages.Add(UserMessage(studio, frame, !string.IsNullOrEmpty(hint) ? hint + "\n" + prompt : prompt));
                cb.Status("Thinking locally…");
                var content = await Js.Await(Complete(messages, target != null, signal));
                if (signal.IsCancellationRequested) return;
                if (target != null)
                {
                    await Js.Await(cb.Act(Marker(content, target), false));
                    if (!signal.IsCancellationRequested) cb.Done("Marked · " + target);
                    return;
                }
                var (reply, list, answerText) = ParseReply(content);
                if (list.Count == 0) { Answer(text, answerText); return; }
                messages[^1] = new JsonObject { ["role"] = "user", ["content"] = prompt };
                messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = content });
                var checkedSteps = CheckSteps(list, ref rejected, ref retry);
                if (checkedSteps == null) continue;
                if (cb.Agent) cb.Plan?.Invoke((reply as JsonObject)?["plan"]);
                var acted = await Js.Await(cb.Act(checkedSteps, false));
                if (signal.IsCancellationRequested) return;
                if (acted.Length > 0) messages.Add(new JsonObject { ["role"] = "user", ["content"] = acted });
            }
            throw new InvalidOperationException("Paused after " + cb.Rounds + " steps. Ask to continue.");
        }
        catch (Exception e) when (!signal.IsCancellationRequested)
        {
            Fail(e.Message == "fetch failed" ? "Check your local server and try again." : e.Message);
        }
        catch (Exception) { }
    }

    // The spoken turn transcribed locally: local commands and voice pointing end the turn here (null); otherwise the text
    // goes on to the model.
    async Task<string?> SpokenText(string audio, SpeechSegmenter.Pending? pending, CancellationToken signal)
    {
        cb.Arm();
        cb.Status("Transcribing locally…");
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
        if (cb.Point != null && await Js.Await(cb.Point(text!)))
        {
            if (!signal.IsCancellationRequested) cb.Done("Marked");
            return null;
        }
        return text;
    }

    // The system prompt of a request that is not a pointing: instructions, the JSON reply format and the preferences.
    JsonObject SystemMessage(bool studio) => new()
    {
        ["role"] = "system",
        ["content"] = RealtimeLive.Instructions + (cb.Agent ? " " + cb.AgentPrompt : "")
            + " Reply with JSON only, {\"answer\":\"short final answer\",\"steps\":[]} or " +
            "{\"answer\":\"\",\"steps\":[{\"action\":\"scroll\",\"dy\":600}]}. " +
            (studio ? "Follow this schema: " + Js.Stringify(Format(cb.Agent)) : "") + " Preferences: " + cb.PromptContext,
    };

    // The start of a round: the model is still there, then the screenshot (a data URL of an image) and the hint; null
    // when the turn was cancelled meanwhile.
    async Task<(string frame, string? hint)?> Look(bool studio, CancellationToken signal)
    {
        cb.Arm();
        cb.Status("Looking…");
        await VerifyModel(studio, signal);
        if (signal.IsCancellationRequested) return null;
        var frame = await Js.Await(cb.Frame());
        if (signal.IsCancellationRequested) return null;
        if (frame == null || !frame.StartsWith("data:image/", StringComparison.Ordinal)
            || !frame.Contains(',')) throw new InvalidDataException("Missing screen image.");
        var hint = cb.Observe == null ? null : await Js.Await(cb.Observe(frame));
        if (signal.IsCancellationRequested) return null;
        return (frame, hint);
    }

    // Validates the batch. The first invalid batch is sent back to the model (null, with retry set); a second one ends
    // the turn.
    static Step[]? CheckSteps(JsonArray list, ref bool rejected, ref string? retry)
    {
        try { return StepRules.Validate(list, StepRules.AnyInstalled); }
        catch (InvalidDataException e)
        {
            // Small local models often misname an app or a key. Nothing ran yet, so say why once and let the model correct the
            // batch.
            if (rejected) throw;
            rejected = true;
            retry = "Piloto rejected those steps before running them: " + e.Message
                + ". Nothing changed on screen. Reply again for the same request and follow the schema exactly.";
            return null;
        }
    }

    // Before each round: the Studio model must still be the chosen one; Ollama must still have it.
    async Task VerifyModel(bool studio, CancellationToken signal)
    {
        if (studio)
        {
            if (await Js.Await(services.StudioModel(signal)) != cb.Model) throw new InvalidOperationException(
                "The Studio model changed. Refresh your connection in Settings.");
        }
        else await Js.Await(services.VerifyOllama(cb.Model, signal));
    }

    // The text of a round: the pointing question, the rejection to correct, "updated screen" or the request itself.
    static string RoundPrompt(string? target, string? retry, int round, string? text) => target != null
        ? "Point to the center of the " + target
            + " in this screenshot. Return only one [x,y] pair, normalized from 0 to 1000 with origin at the top left. No " +
            "explanation or markdown."
        : retry ?? (round > 0 ? "Here is the updated screen. Continue only if needed." : text!);

    // The user message with the screenshot: image_url for Studio, images (base64) for Ollama.
    static JsonObject UserMessage(bool studio, string frame, string annotated) => studio
        ? new JsonObject { ["role"] = "user",
            ["content"] = new JsonArray(new JsonObject { ["type"] = "image_url",
            ["image_url"] = new JsonObject { ["url"] = frame } }, new JsonObject { ["type"] = "text", ["text"] = annotated }) }
        : new JsonObject { ["role"] = "user", ["content"] = annotated, ["images"] = new JsonArray(frame.Split(',')[1]) };

    // The JSON reply of the model: {answer, steps}; anything else is an error.
    static (JsonNode? reply, JsonArray steps, string answer) ParseReply(string content)
    {
        JsonNode? reply;
        try { reply = Js.Parse(content); }
        catch (JsonException)
        {
            throw new InvalidDataException(
                "The local model didn’t return valid JSON. Try a shorter request or a different model.");
        }
        var steps = (reply as JsonObject)?["steps"];
        var answer = (reply as JsonObject)?["answer"];
        if (steps is not JsonArray list || answer is not JsonValue av
            || !av.TryGetValue<string>(out var answerText)) throw new InvalidDataException("Invalid model response.");
        return (reply, list, answerText);
    }

    // The final answer (no steps): kept in the history (8 messages at most) and shown.
    void Answer(string? text, string answerText)
    {
        History = [.. History, new JsonObject { ["role"] = "user", ["content"] = text },
            new JsonObject { ["role"] = "assistant", ["content"] = answerText }];
        if (History.Count > 8) History = History[^8..];
        cb.Done(answerText.Length > 0 ? answerText : "Done");
    }
    /// <summary>Cancels the current turn and the pending speech and tells the bar (Cancel callback).</summary>
    public override void Interrupt()
    {
        round?.Cancel();
        Speech.Reset();
        cb.Cancel();
    }
    /// <summary>Cancels the turn, resets the segmenter and forgets the history.</summary>
    protected override void Release()
    {
        round?.Cancel();
        Speech.Reset();
        History = [];
    }
    /// <inheritdoc/>
    protected override void Report(string message) => cb.Error(message);
}
