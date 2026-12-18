// Gemini Live over a fake ws socket.
using System.Text.Json;
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Connection;
using Piloto.Models;
using Piloto.Voice;
namespace Piloto.Tests;
/// <summary>
/// Gemini Live over a fake socket (setup, tools, control lookup, video, Stop,
/// router).
/// </summary>
internal static partial class Scenarios
{
    /// <summary>
    /// Fake Gemini Live socket: keeps what the client sends and lets the test open, push messages, fail, refuse and close.
    /// Piloto.DesktopTests uses it too (conversation, regressions, UI captures).
    /// </summary>
    internal sealed class FakeGeminiSocket(string url, IReadOnlyDictionary<string, string>? headers) : IGeminiSocket
    {
        /// <summary>The URL the client opened the socket with.</summary>
        public readonly string Url = url;
        /// <summary>The headers the client opened the socket with.</summary>
        public readonly IReadOnlyDictionary<string, string>? Headers = headers;
        /// <summary>The JSON messages the client sent, in order.</summary>
        public readonly List<JsonObject> Sent = [];
        /// <summary>The state as in WebSocket: 0 connecting, 1 open, 3 closed.</summary>
        public int ReadyState { get; set; }
        /// <summary>Bytes waiting to be sent; the test sets it to simulate a congested socket.</summary>
        public long BufferedAmount { get; set; }
        /// <summary>Raised by Open().</summary>
        public event Action? Opened;
        /// <summary>Raised by Fail() with the transport error.</summary>
        public event Action<Exception>? Errored;
        /// <summary>Raised by Refuse() with the HTTP status of the refusal.</summary>
        public event Action<int>? Refused;
        /// <summary>Raised by Close() with code 1000.</summary>
        public event Action<int>? Closed;
        /// <summary>Raised by Push() with the JSON text of the server message.</summary>
        public event Action<string>? Message;
        /// <summary>Marks the socket as open and raises Opened.</summary>
        public void Open() { ReadyState = 1; Opened?.Invoke(); }
        /// <summary>Requires an open socket (it is a check of the block) and keeps the sent JSON in Sent.</summary>
        public void Send(string json) { Check(ReadyState == 1, "send on an open socket"); Sent.Add(JsonNode.Parse(json)!.AsObject()); }
        /// <summary>Delivers a server message to the client, serializing anything that isn't a JsonNode.</summary>
        public void Push(object e) => Message?.Invoke(e is JsonNode n ? n.ToJsonString() : JsonSerializer.Serialize(e));
        /// <summary>Simulates a transport error (an IOException when none is given).</summary>
        public void Fail(Exception? error = null) => Errored?.Invoke(error ?? new IOException("error"));
        /// <summary>Simulates the server refusing with an HTTP status.</summary>
        public void Refuse(int status) => Refused?.Invoke(status);
        /// <summary>Closes the socket and raises Closed with code 1000.</summary>
        public void Close() { ReadyState = 3; Closed?.Invoke(1000); }
    }
    const string GImage = "data:image/jpeg;base64,";
    const string GBlue = GImage + "Ymx1ZQ==", GRed = GImage + "cmVk";
    static readonly Step[] GLabel = [new("label", "Red", 500, 500)];
    static JsonObject GCall(string id = "one", JsonNode? steps = null) =>
        new() { ["id"] = id, ["name"] = "desktop",
        ["args"] = new JsonObject { ["steps"] = steps ?? JsonNode.Parse("""[{"action":"label","x":500,"y":500,"text":"Red"}]""") } };
    static JsonObject ToolCallEvent(params JsonObject[] calls) =>
        new() { ["toolCall"] = new JsonObject { ["functionCalls"] = new JsonArray(calls) } };
    sealed record GSetup(Gemini Bot, List<Step[]> Actions, List<string> Answers, List<string> Errors, List<string> Status,
        Func<int> Cancelled);
    static GSetup GeminiSetup(string provider = "gemini", Action<ChatCallbacks>? options = null, Action<Gemini>? hooks = null)
    {
        var actions = new List<Step[]>(); var answers = new List<string>(); var errors = new List<string>();
        var status = new List<string>();
        int cancelled = 0;
        var cb = new ChatCallbacks
        {
            Provider = provider,
            Model = Providers.Defaults[provider],
            Preferences = "test preferences",
            Frame = () => Task.FromResult<string?>(GBlue),
            Cancel = () => cancelled++,
            Status = status.Add,
            Done = answers.Add,
            Error = errors.Add,
            Act = (steps, _) => { actions.Add(steps); return Task.FromResult("Executed"); },
        };
        options?.Invoke(cb);
        var bot = new Gemini(provider == "gemini" ? "google-test" : "sk-or-test", cb, (url, headers) => new FakeGeminiSocket(url, headers));
        hooks?.Invoke(bot);
        return new(bot, actions, answers, errors, status, () => cancelled);
    }
    static async Task<FakeGeminiSocket> GStart(Gemini bot)
    {
        var ready = bot.VoiceReady();
        var ws = (FakeGeminiSocket)bot.Ws!;
        ws.Open();
        if (!bot.Direct) ws.Push(new { type = "session.created" });
        Check(ws.Sent.Count == 1, "one setup message");
        ws.Push(bot.Direct ? new { setupComplete = new { } } : (object)new { type = "session.updated" });
        await ready;
        return ws;
    }
    static bool Same(JsonNode? a, string json) => JsonNode.DeepEquals(a, JsonNode.Parse(json));
    static bool StepsList(List<Step[]> a, params Step[][] b) => a.Count == b.Length && a.Zip(b).All(p => p.First.SequenceEqual(p.Second));
    static Task Flush() => Ticks();

    // With a voice attached, the Gemini Live connection plays its spoken answer in order, a barge-in empties it, and
    // closing empties it; without one the same events only carry the transcript.
    static Task GeminiVoicePlays() => Serial(async () =>
    {
        var speaker = new MemorySpeaker();
        var (bot, _, answers, _, _, _) = GeminiSetup(hooks: g => { g.Speak = speaker.Play; g.Hush = speaker.Flush; });
        var asking = bot.Ask("Oi?");
        var ws = (FakeGeminiSocket)bot.Ws!;
        ws.Open();
        ws.Push(new { setupComplete = new { } });
        await asking;
        string Pcm(byte b) => Convert.ToBase64String(Enumerable.Repeat(b, 480).ToArray());
        ws.Push(new { serverContent = new {
            modelTurn = new { parts = new object[] { new { inlineData = new { mimeType = "audio/pcm;rate=24000", data = Pcm(1) } },
            new { inlineData = new { mimeType = "audio/pcm;rate=24000", data = Pcm(2) } } } } } });
        ws.Push(new { serverContent = new {
            modelTurn = new { parts = new object[] { new { inlineData = new { mimeType = "image/png", data = Pcm(9) } } } },
            outputTranscription = new { text = "Olá." }, turnComplete = true } });
        Check(speaker.Chunks.Count == 2 && speaker.Chunks[0][0] == 1 && speaker.Chunks[1][0] == 2 && speaker.Received == 960,
            "the spoken answer plays in order, audio only");
        Check(answers.SequenceEqual(["Olá."]), "the transcript is still the answer");
        var asking2 = bot.Ask("E agora?");
        await asking2;
        ws.Push(new { serverContent = new { interrupted = true } });
        Check(speaker.Flushes >= 1, "a barge-in empties the voice");
        int before = speaker.Flushes;
        bot.Close();
        Check(speaker.Flushes > before, "closing empties the voice");
        // No voice attached: the same audio is dropped without error.
        var (plain, _, plainAnswers, plainErrors, _, _) = GeminiSetup();
        var ask3 = plain.Ask("Oi?");
        var ws3 = (FakeGeminiSocket)plain.Ws!;
        ws3.Open(); ws3.Push(new { setupComplete = new { } }); await ask3;
        ws3.Push(new { serverContent = new {
            modelTurn = new { parts = new object[] { new { inlineData = new { mimeType = "audio/pcm;rate=24000", data = Pcm(1) } } } },
            outputTranscription = new { text = "Olá." }, turnComplete = true } });
        Check(plainErrors.Count == 0 && plainAnswers.SequenceEqual(["Olá."]), "without the mode the audio is dropped");
        plain.Close();
        // A spoken turn that ends announcing an action continues by itself; a finished one, a question or an earlier
        // announcement followed by the result does not.
        Check(Piloto.Conversation.GeminiVoice.AnnouncesAction("Claro! Vou abrir o Paint agora.")
            && Piloto.Conversation.GeminiVoice.AnnouncesAction("Ok, deixa eu pausar a música")
            && Piloto.Conversation.GeminiVoice.AnnouncesAction("Sure, I'll open Chrome."),
            "an announcement continues");
        Check(!Piloto.Conversation.GeminiVoice.AnnouncesAction("Pronto, abri o Paint.")
            && !Piloto.Conversation.GeminiVoice.AnnouncesAction("Vou abrir o Paint. Pronto, está aberto.")
            && !Piloto.Conversation.GeminiVoice.AnnouncesAction("Quer que eu vá para a próxima música?")
            && !Piloto.Conversation.GeminiVoice.AnnouncesAction(""),
            "a finished turn or a question does not continue");
        // The spoken mode can draw: its tool has drag and window; the default tool does not.
        static bool HasDrag(GeminiWire w) =>
            w.Setup()["setup"]!["tools"]![0]!["functionDeclarations"]![0]!["parametersJsonSchema"]!
                ["properties"]!["steps"]!["items"]!["properties"]!["action"]!["enum"]!.AsArray().Any(a => (string?)a == "drag");
        var standard = new GeminiWire(true, "k", "gemini-4-live", "");
        var spoken = new GeminiWire(true, "k", "gemini-4-live",
            Piloto.Conversation.ConversationService.GeminiVoicePrompt) { Extended = true };
        Check(!HasDrag(standard) && HasDrag(spoken) && !HasDrag(standard),
            "the spoken Gemini can drag; the default tool is unchanged");
        Check(Piloto.Conversation.ConversationService.GeminiVoicePrompt.Contains("drag")
            && Piloto.Conversation.ConversationService.GeminiVoicePrompt.Contains("Paint"), "the spoken Gemini is told how to draw");
    });
    static Task GeminiSetupBlocks() => Serial(async () =>
    {
        var (bot, _, answers, _, _, _) = GeminiSetup();
        var asking = bot.Ask("What color?");
        var ws = (FakeGeminiSocket)bot.Ws!;
        ws.Open();
        bot.Audio(new byte[640]);
        await Flush();
        Check(ws.Sent.Count == 1 && ws.Headers == null && new Uri(ws.Url).Host == "generativelanguage.googleapis.com", "setup only");
        var config = ws.Sent[0]["setup"]!;
        Check((string?)config["model"] == "models/gemini-4-live"
            && (string?)config["tools"]![0]!["functionDeclarations"]![0]!["behavior"] == "NON_BLOCKING", "model and tool");
        Check(((string)config["systemInstruction"]!["parts"]![0]!["text"]!).Contains("test preferences")
            && Same(config["contextWindowCompression"], """{"slidingWindow":{}}"""), "instructions and compression");
        ws.Push(new { setupComplete = new { } });
        await asking;
        Check(Same(ws.Sent[1]["clientContent"]!["turns"]![0]!["parts"],
            """[{"inlineData":{"mimeType":"image/jpeg","data":"Ymx1ZQ=="}},{"text":"What color?"}]"""), "ordered turn");
        Check(!bot.Screen!.EverScheduled, "no background capture");
        ws.Push(new { serverContent = new { outputTranscription = new { text = "Blue." }, turnComplete = true } });
        Check(answers.SequenceEqual(["Blue."]), "answer");
        bot.Close();
    });
    static Task GeminiPairsControls() => Serial(async () =>
    {
        var frames = new Queue<string>([GBlue, GRed]);
        var observed = new List<string>();
        var (bot, actions, _, errors, _, _) = GeminiSetup("gemini", cb =>
        {
            cb.Frame = () => Task.FromResult<string?>(frames.Dequeue());
            cb.Observe = frame => { observed.Add(frame); return Task.FromResult(frame == GBlue ? "blue controls" : "red controls"); };
        });
        var ws = await GStart(bot);
        await bot.Ask("show me");
        Check(Same(ws.Sent[^1]["clientContent"]!["turns"]![0]!["parts"],
            """[{"inlineData":{"mimeType":"image/jpeg","data":"Ymx1ZQ=="}},{"text":"blue controls\nshow me"}]"""), "typed turn");
        var second = JsonNode.Parse("""[{"action":"label","x":250,"y":500,"text":"Blue"}]""");
        ws.Push(ToolCallEvent(GCall(), GCall("two", second)));
        await Flush();
        Check(observed.SequenceEqual([GBlue, GRed]) && StepsList(actions, GLabel, new Step[] { new("label", "Blue", 250, 500) }),
            "both batches");
        var results = ws.Sent[^1]["toolResponse"]!["functionResponses"]!.AsArray();
        Check(results.Select(r => (string?)r!["response"]!["output"]).SequenceEqual(["Executed", "Executed\nred controls"])
            && (string?)results[^1]!["parts"]![0]!["inlineData"]!["data"] == "cmVk" && errors.Count == 0, "final image");
        bot.Close();
    });
    static Task GeminiAudioLookup() => Serial(async () =>
    {
        var observed = new List<(string?, bool)>();
        var (bot, actions, _, _, _, _) = GeminiSetup("gemini",
            cb => cb.ObserveWith = (frame, share) =>
            { observed.Add((frame, share)); return Task.FromResult(share ? "updated controls" : "private controls"); });
        var ws = await GStart(bot);
        bot.Audio(new byte[640]);
        await Flush();
        Check(observed.Count == 0, "no lookup on idle video");
        ws.Push(new { voiceActivity = new { type = "ACTIVITY_END" } });
        ws.Push(ToolCallEvent(GCall()));
        await Flush();
        Check(observed.SequenceEqual([(GBlue, false), (GBlue, true)]) && StepsList(actions, GLabel), "local first lookup");
        Check(!ws.Sent.Any(s => s.ToJsonString().Contains("private controls"))
            && (string?)ws.Sent[^1]["toolResponse"]!["functionResponses"]![0]!["response"]!["output"] == "Executed\nupdated controls",
            "shared after action");
        bot.Close();
    });
    static Task GeminiStaleCalls() => Serial(async () =>
    {
        foreach (var provider in new[] { "gemini", "routerlive" })
        {
            var late = new TaskCompletionSource<string>();
            int reads = 0;
            var (bot, actions, answers, _, _, _) =
                GeminiSetup(provider, cb => cb.Observe = _ => ++reads == 1 ? late.Task : Task.FromResult(""));
            var ws = await GStart(bot);
            var work = bot.Ask("look");
            await Flush();
            Check(reads == 1, "lookup started");
            int count = ws.Sent.Count;
            await bot.Receive(new JsonObject { ["calls"] = new JsonArray(GCall()) });
            await bot.Receive(new JsonObject { ["done"] = true });
            Check(actions.Count == 0 && answers.Count == 0 && ws.Sent.Count == count, "stale events ignored " + provider);
            late.SetResult("current controls");
            await work;
            var content = bot.Direct ? ws.Sent[^1]["clientContent"]!["turns"]![0]!["parts"]! : ws.Sent[^2]["item"]!["content"]!;
            Check((string?)content.AsArray()[^1]!["text"] == "current controls\nlook", "prompt " + provider);
            bot.Close();
        }
    });
    static Task GeminiStopLookups() => Serial(async () =>
    {
        foreach (var postAction in new[] { false, true })
        {
            var late = new TaskCompletionSource<string>();
            int reads = 0;
            var (bot, actions, _, errors, _, _) =
                GeminiSetup("gemini", cb => cb.Observe = _ => ++reads == (postAction ? 2 : 1) ? late.Task : Task.FromResult(""));
            var ws = await GStart(bot);
            var pending = bot.Ask("look");
            if (postAction)
            {
                await pending;
                ws.Push(ToolCallEvent(GCall()));
            }
            await Flush();
            Check(reads == (postAction ? 2 : 1), "reads");
            int sent = ws.Sent.Count;
            bot.Close();
            late.SetResult("late controls");
            await pending;
            await Flush();
            Check(ws.Sent.Count == sent && (postAction ? StepsList(actions, GLabel) : actions.Count == 0) && errors.Count == 0,
                "Stop discards " + postAction);
        }
    });
    static Task GeminiVideo() => Serial(async () =>
    {
        var view = GBlue;
        TaskCompletionSource<string>? release = null;
        var (bot, _, answers, errors, _, _) = GeminiSetup("gemini", cb =>
        {
            cb.Frame = () => Task.FromResult<string?>(view);
            cb.Act = (_, _) => (release = new TaskCompletionSource<string>()).Task;
        });
        var ws = await GStart(bot);
        bot.Audio(new byte[640]);
        await Flush();
        List<JsonObject> Videos() => ws.Sent.Where(s => s["realtimeInput"]?["video"] != null).ToList();
        Check(Videos().Count == 1, "first video frame");
        ws.Push(new { voiceActivity = new { type = "ACTIVITY_END" } });
        ws.Push(ToolCallEvent(GCall()));
        ws.Push(new { serverContent = new { turnComplete = true } });
        bot.Audio(new byte[640]);
        Check((string?)ws.Sent[^1]["realtimeInput"]!["audio"]!["mimeType"] == "audio/pcm;rate=16000" && answers.Count == 0,
            "audio keeps streaming");
        view = GRed;
        // Force a sample while the tool is pending, respecting the one-second limit.
        var before = bot.Screen!.LastSent;
        await bot.Screen.Update();
        Check(ScreenStream.Now() - before >= 900 && Videos().Count == 2
            && (string?)Videos()[1]["realtimeInput"]!["video"]!["data"] == "cmVk", "one frame per second");
        release!.SetResult("Applied");
        await Flush();
        if (bot.Screen?.Reading is { } reading) await reading;
        await Flush();
        var last = ws.Sent[^1]["toolResponse"]!["functionResponses"]![0]!;
        Check(Videos().Count == 2 && (string?)last["id"] == "one" && (string?)last["parts"]![0]!["inlineData"]!["data"] == "cmVk",
            "tool result image");
        ws.Push(new { serverContent = new { outputTranscription = new { text = "Applied." }, turnComplete = true } });
        Check(answers.SequenceEqual(["Applied."]) && errors.Count == 0, "answer");
        bot.Close();
    });
    static Task GeminiRouter() => Serial(async () =>
    {
        var (bot, actions, answers, errors, _, _) = GeminiSetup("routerlive");
        var ws = await GStart(bot);
        Check(new Uri(ws.Url).Host == "openrouter.ai" && !ws.Url.Contains("sk-or-") && ws.Headers?["Authorization"] == "Bearer sk-or-test",
            "bearer key");
        Check((int?)ws.Sent[0]["session"]!["audio"]!["input"]!["format"]!["rate"] == 24000, "24 kHz");
        bot.Audio(new byte[960]);
        await Flush();
        Check((string?)ws.Sent[1]["type"] == "input_audio_buffer.append"
            && (string?)ws.Sent[2]["item"]!["content"]![0]!["image_url"] == GBlue, "audio and frame");
        var item = new JsonObject { ["type"] = "function_call", ["name"] = "desktop", ["status"] = "completed", ["call_id"] = "a",
            ["arguments"] = """{"steps":[{"action":"label","x":500,"y":500,"text":"Red"}]}""" };
        var response = new JsonObject { ["type"] = "response.done",
            ["response"] = new JsonObject { ["status"] = "completed", ["output"] = new JsonArray(item.DeepClone()) } };
        ws.Push(response);
        Check(actions.Count == 0, "a frame alone must never cause input");
        ws.Push(new { type = "input_audio_buffer.speech_stopped" });
        ws.Push(new { type = "conversation.item.input_audio_transcription.completed", transcript = "Label the screen" });
        ws.Push(new JsonObject { ["type"] = "response.output_item.done", ["item"] = item.DeepClone() });
        ws.Push(response);
        ws.Push(response);
        Check(StepsList(actions, GLabel), "one action");
        await Flush();
        if (bot.Screen?.Reading is { } reading) await reading;
        await Flush();
        Check((string?)ws.Sent[^2]["item"]!["call_id"] == "a" && (string?)ws.Sent[^1]["type"] == "response.create", "one tool reply");
        Check(ws.Sent.Count(m => (string?)m["item"]?["call_id"] == "a") == 1
            && ws.Sent.Count(m => (string?)m["type"] == "response.create") == 1, "exactly one output and one continuation");
        ws.Push(new { type = "response.output_audio_transcript.delta", delta = "Done." });
        ws.Push(new { type = "response.done", response = new { status = "completed" } });
        Check(answers.SequenceEqual(["Done."]) && errors.Count == 0, "answer");
        bot.Close();
    });
    static Task GeminiInvalidGroup() => Serial(async () =>
    {
        var (bot, actions, _, errors, _, _) = GeminiSetup();
        var ws = await GStart(bot);
        await bot.Ask("test");
        ws.Push(ToolCallEvent(GCall(), GCall("two", JsonNode.Parse("""[{"action":"unknown"}]"""))));
        await Flush();
        Check(actions.Count == 0 && errors.Count > 0 && errors[0].Contains("Unsupported action") && ws.ReadyState == 3, "group rejected");
    });
    static Task GeminiCancellation() => Serial(async () =>
    {
        TaskCompletionSource<string>? release = null;
        var (bot, _, _, errors, _, cancelled) =
            GeminiSetup("gemini", cb => cb.Act = (_, _) => (release = new TaskCompletionSource<string>()).Task);
        var ws = await GStart(bot);
        await bot.Ask("test");
        ws.Push(ToolCallEvent(GCall()));
        ws.Push(new { toolCallCancellation = new { ids = new[] { "one" } } });
        release!.SetResult("Late");
        await Flush();
        Check(cancelled() == 1 && !ws.Sent.Any(e => e["toolResponse"] != null) && errors.Count == 0, "cancelled call");
        bot.Close();
    });
    static Task GeminiStopFrames() => Serial(async () =>
    {
        TaskCompletionSource<string?>? release = null;
        var (bot, actions, _, _, _, _) = GeminiSetup("gemini", cb => cb.Frame = () => (release = new TaskCompletionSource<string?>()).Task);
        var ws = await GStart(bot);
        bot.Audio(new byte[640]);
        int sent = ws.Sent.Count;
        bot.Close();
        release!.SetResult(GBlue);
        bot.Audio(new byte[640]);
        ws.Push(new { voiceActivity = new { type = "ACTIVITY_END" } });
        ws.Push(ToolCallEvent(GCall()));
        await Flush();
        Check(ws.Sent.Count == sent && actions.Count == 0, "nothing after Stop");
        var other = GeminiSetup().Bot;
        var connecting = other.VoiceReady();
        other.Close();
        await connecting;
        Check(!other.Ready, "pending setup dropped");
    });
    static Task GeminiRefresh() => Serial(async () =>
    {
        var (bot, actions, _, _, _, _) = GeminiSetup();
        var ws = await GStart(bot);
        ws.Push(new { sessionResumptionUpdate = new { resumable = true, newHandle = "resume-test" } });
        ws.Push(new { goAway = new { timeLeft = "10s" } });
        var next = (FakeGeminiSocket)bot.Ws!;
        Check(next != ws, "new socket");
        next.Open();
        Check((string?)next.Sent[0]["setup"]!["sessionResumption"]!["handle"] == "resume-test", "resumption handle");
        next.Push(new { setupComplete = new { } });
        await bot.Ask("test");
        ws.Push(ToolCallEvent(GCall()));
        Check(actions.Count == 0, "old socket ignored");
        bot.Close();
    });
    static Task GeminiErrors() => Serial(async () =>
    {
        var bot = GeminiSetup().Bot;
        var p = bot.VoiceReady();
        var ws = (FakeGeminiSocket)bot.Ws!;
        ws.Fail(new IOException(ws.Url));
        Exception? error = null;
        try { await p; } catch (Exception e) { error = e; }
        Check(error != null && error.Message.Contains("failed") && !error.Message.Contains("google-test"), "clean error");
    });
    static Task GeminiFragments() => Serial(async () =>
    {
        var scroll = JsonNode.Parse("""[{"action":"scroll","dy":600},{"action":"press","text":"space"}]""");
        var click = JsonNode.Parse("""[{"action":"click","x":500,"y":500}]""");
        foreach (var (fragments, steps, expected, error) in new (string[], JsonNode?, Step[][], string?)[]
        {
            (["Scroll", " up."], scroll, new[] { new Step[] { new("scroll", dy: -600) } }, null),
            (["Point at", " the Play", " button"], click, [], "marker"),
        })
        {
            var (bot, actions, _, errors, _, _) =
                GeminiSetup("gemini", null, g => g.FindLabelOverride = (_, _, _) => Task.FromResult<Point?>(null));
            var ws = await GStart(bot);
            bot.Audio(new byte[640]);
            await Flush();
            foreach (var text in fragments) ws.Push(new { serverContent = new { inputTranscription = new { text } } });
            ws.Push(ToolCallEvent(new JsonObject { ["id"] = "call", ["name"] = "desktop",
                ["args"] = new JsonObject { ["steps"] = steps!.DeepClone() } }));
            await Flush();
            await Flush();
            Check(StepsList(actions, expected), string.Join("", fragments));
            if (error != null) Check((ws.Sent[^1].ToJsonString() + string.Join(" ", errors)).Contains(error),
                "error " + string.Join("", fragments));
            bot.Close();
        }
    });
    static Task GeminiReadOnce() => Serial(async () =>
    {
        int reads = 0;
        var (bot, actions, _, _, _, _) = GeminiSetup("gemini", null, g => g.ReadWordsOverride = (frame, _) =>
        {
            Check(frame == GBlue, "reads the turn frame");
            reads++;
            return Task.FromResult<Pointing.Words?>(new([new("Play", 0.9, Rectangle.FromLTRB(0, 30, 30, 50), true)], 100, 200));
        });
        var ws = await GStart(bot);
        bot.Audio(new byte[640]);
        await Flush();
        await bot.Screen!.Update(true);
        foreach (var text in new[] { "Point at", " the Play", " button" }) ws.Push(
            new { serverContent = new { inputTranscription = new { text } } });
        ws.Push(ToolCallEvent(GCall()));
        await Flush();
        await Flush();
        Check(reads == 1 && StepsList(actions, new Step[] { new("label", "Play button", 150, 200) }), "one read, refined mark");
        // The words belong to the turn: Stop drops them and the next turn reads again.
        var ask = bot.Ask("Point to the Play button.");
        await Flush();
        bot.Interrupt();
        await ask;
        var again = bot.Ask("Point to the Play button.");
        await Flush();
        if (bot.Ws != ws)
        {
            var next = (FakeGeminiSocket)bot.Ws!;
            next.Open();
            next.Push(new { setupComplete = new { } });
        }
        await again;
        Check(reads == 3, "reads per turn " + reads);
        Check(!typeof(Gemini).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Public).Any(f => f.Name.Contains("ocr", StringComparison.OrdinalIgnoreCase)),
            "bot.ocr is undefined");
        bot.Close();
    });
    static async Task GeminiReadLabel()
    {
        var words = new Pointing.Word[] { new("Play", 0.9, Rectangle.FromLTRB(0, 30, 30, 50), true) };
        using var source = new CancellationTokenSource();
        var signal = source.Token;
        Task<Pointing.Words?> Read(string? frame, CancellationToken token)
        {
            Check(frame == GBlue && token == signal, "frame and signal");
            return Task.FromResult<Pointing.Words?>(new(words, 100, 200));
        }
        Check(await Pointing.ReadLabel(GBlue, "the play button", signal, Read) == new Point(150, 200), "match");
        Check(await Pointing.ReadLabel(GBlue, "pause", signal, Read) == null, "no match");
        Check(await Pointing.ReadLabel(GBlue, "play", signal, (_, _) => Task.FromResult<Pointing.Words?>(null)) == null, "no words");
        Check(await Pointing.ReadLabel("", "play", default) == null, "no frame");
    }
    static void GeminiKeys()
    {
        var prefs = new JsonObject { ["provider"] = "routerlive", ["model"] = Providers.Defaults["routerlive"], ["key"] = "sk-or-example",
            ["preferences"] = "" };
        var r = Providers.SaveConfig([], prefs, storage, NoEnv);
        var g = With(prefs, new { provider = "gemini", model = Providers.Defaults["gemini"], key = "google-secret" });
        var both = Providers.SaveConfig(r, g, storage, NoEnv);
        Check(Providers.ReadKey("openrouter", both, storage, NoEnv) == "sk-or-example"
            && Providers.ReadKey("routerlive", both, storage, NoEnv) == "sk-or-example", "shared OpenRouter key");
        Check(Providers.ReadKey("gemini", both, storage, NoEnv) == "google-secret"
            && Providers.ReadKey("gemini", both, storage, Env(("GEMINI_API_KEY", "direct"))) == "direct", "separate Google key");
        Check(!JsonSerializer.Serialize(Providers.Credentials(both, NoEnv)).Contains("google-secret"), "no secret in credentials");
        foreach (var (source, change, pattern) in new (JsonObject, object, string)[]
        {
            (g, new { key = "sk-or-example" }, "Google"),
            (prefs, new { key = "google-secret" }, "OpenRouter"),
            (g, new { model = Providers.Defaults["routerlive"] }, "model"),
        })
        {
            Exception? error = null;
            try { Providers.SaveConfig(r, With(source, change), storage, NoEnv); } catch (Exception e) { error = e; }
            Check(error != null && System.Text.RegularExpressions.Regex.IsMatch(error.Message, pattern), pattern + ": " + error?.Message);
        }
    }
    static Task GeminiPreview() => Serial(async () =>
    {
        var previews = new List<string>();
        var (bot, _, answers, _, status, _) = GeminiSetup("gemini", cb => cb.Preview = previews.Add);
        var ws = await GStart(bot);
        await bot.Ask("How much flour?");
        ws.Push(new { serverContent = new { outputTranscription = new { text = "500" } } });
        ws.Push(new { serverContent = new { outputTranscription = new { text = " grams." } } });
        Check(previews.SequenceEqual(["500"]) && status[^1] == "500 grams." && answers.Count == 0, "preview before the end");
        ws.Push(new { serverContent = new { turnComplete = true } });
        Check(answers.SequenceEqual(["500 grams."]), "answer");
        ws.Push(new { serverContent = new { outputTranscription = new { text = "late" } } });
        Check(previews.SequenceEqual(["500"]), "no late preview");
        bot.Close();
    });
    static Task GeminiRepeat() => Serial(async () =>
    {
        var (bot, actions, answers, _, _, _) = GeminiSetup();
        var ws = await GStart(bot);
        await bot.Ask("Show the next paragraph");
        async Task Scroll(string id, string step)
        {
            ws.Push(ToolCallEvent(new JsonObject { ["id"] = id, ["name"] = "desktop",
                ["args"] = new JsonObject { ["steps"] = new JsonArray(JsonNode.Parse(step)) } }));
            await Flush();
            ws.Push(new { serverContent = new { turnComplete = true } });
        }
        await Scroll("a", """{"action":"scroll","dy":600}""");
        await Scroll("b", """{"dy":600,"action":"scroll"}""");
        Check(actions.Count == 1 && ((string)ws.Sent[^1]["toolResponse"]!["functionResponses"]![0]!["response"]!["output"]!).Contains(
            "duplicate was skipped"), "duplicate skipped");
        await Scroll("c", """{"action":"scroll","dy":600}""");
        Check(actions.Count == 1 && answers[^1].Contains("Paused"), "paused");
        await bot.Ask("Scroll down again");
        await Scroll("d", """{"action":"scroll","dy":600}""");
        Check(actions.Count == 2, "next request");
        bot.Close();
    });
    static Task GeminiFinalScroll() => Serial(async () =>
    {
        var (bot, actions, answers, _, _, _) = GeminiSetup();
        var ws = await GStart(bot);
        bot.Audio(new byte[640]);
        await Flush();
        ws.Push(new { serverContent = new { inputTranscription = new { text = "Scroll up." } } });
        ws.Push(new { voiceActivity = new { type = "ACTIVITY_END" } });
        Check(actions.Count == 0, "no input from a transcript");
        var scroll = new JsonObject { ["name"] = "desktop", ["id"] = "scroll",
            ["args"] = new JsonObject { ["steps"] =
            JsonNode.Parse("""[{"action":"scroll","dy":600},{"action":"press","text":"space"}]""") } };
        ws.Push(ToolCallEvent((JsonObject)scroll.DeepClone()));
        await Flush();
        Check(StepsList(actions, new Step[] { new("scroll", dy: -600) }) && answers.SequenceEqual(["Done"])
            && (string?)ws.Sent[^1]["toolResponse"]!["functionResponses"]![0]!["scheduling"] == "SILENT", "corrected and silent");
        var later = (JsonObject)scroll.DeepClone();
        later["id"] = "later";
        ws.Push(ToolCallEvent(later));
        Check(actions.Count == 1, "turn closed");
        bot.Close();
    });
    static Task GeminiRouterExact() => Serial(async () =>
    {
        var (bot, actions, _, _, _, _) = GeminiSetup("routerlive");
        var ws = await GStart(bot);
        bot.Audio(new byte[960]);
        await Flush();
        ws.Push(new { type = "conversation.item.input_audio_transcription.completed", transcript = "Press space." });
        ws.Push(new JsonObject
        {
            ["type"] = "response.done",
            ["response"] = new JsonObject { ["status"] = "completed",
                ["output"] = new JsonArray(new JsonObject { ["type"] = "function_call", ["name"] = "desktop", ["status"] = "completed",
                ["call_id"] = "abc", ["arguments"] = """{"steps":[{"action":"press","text":"enter"}]}""" }) },
        });
        await Flush();
        Check(StepsList(actions, new Step[] { new("press", "space") }) && (string?)ws.Sent[^1]["item"]!["type"] == "function_call_output"
            && !ws.Sent.Any(e => (string?)e["type"] == "response.create"), "exact action without another response");
        bot.Close();
    });
    static Task GeminiRelocate() => Serial(async () =>
    {
        var (bot, actions, _, errors, _, _) = GeminiSetup("gemini", null, g => g.FindLabelOverride = (frame, target, _) =>
        {
            Check(frame == GBlue && target == "Play button", "label lookup");
            return Task.FromResult<Point?>(new Point(400, 700));
        });
        var ws = await GStart(bot);
        await bot.Ask("Point to the Play button.");
        ws.Push(ToolCallEvent(GCall()));
        await Flush();
        Check(StepsList(actions, new Step[] { new("label", "Play button", 400, 700) }),
            "relocated mark " + string.Join(" | ", actions.Select(a => string.Join(",", a.Select(x => x.ToString())))) + " errors="
            + string.Join(";", errors));
        await bot.Ask("Point to the Play button.");
        ws.Push(ToolCallEvent(GCall("two", JsonNode.Parse("""[{"action":"click","x":500,"y":500}]"""))));
        await Flush();
        Check(actions.Count == 1 && errors.Count > 0 && errors[0].Contains("pointing request"), "no click");
    });
    static Task GeminiStopLabel() => Serial(async () =>
    {
        TaskCompletionSource<Point?>? release = null;
        CancellationToken signal = default;
        var (bot, actions, _, _, _, _) = GeminiSetup("gemini", null,
            g => g.FindLabelOverride = (_, _, abort) => { signal = abort; return (release = new TaskCompletionSource<Point?>()).Task; });
        var ws = await GStart(bot);
        await bot.Ask("Point to the Play button.");
        ws.Push(ToolCallEvent(GCall()));
        bot.Close();
        Check(signal.IsCancellationRequested, "aborted");
        release!.SetResult(new Point(345, 123));
        await Flush();
        Check(actions.Count == 0, "no late mark");
    });
    static void GeminiMatchLabel()
    {
        var word = new Pointing.Word("Pause", 0.91, Rectangle.FromLTRB(5, 30, 25, 50), true);
        Point? Find(IEnumerable<Pointing.Word> words) => Pointing.Match(words, "the pause button", 100, 200);
        Check(Find([word]) == new Point(150, 200), "one match");
        Check(Find([word, word]) == null, "ambiguous");
        Check(Find([word with { Confidence = 0.3 }]) == null, "low confidence");
        Check(Find([word with { Last = false, Text = "Press" }, word]) == null, "partial line");
        Check(Find([word with { Text = "Paused" }]) == null, "other word");
        Pointing.Word[] Line(params string[] texts) =>
            texts.Select((t, i) => word with { Text = t, Last = i == texts.Length - 1,
            Rect = Rectangle.FromLTRB(40 * i, 30, 40 * i + 30, 50) }).ToArray();
        var copy = Line("Copy");
        var copyLink = Line("Copy", "link");
        Point? Link(IEnumerable<Pointing.Word> words) => Pointing.Match(words, "the copy link", 100, 200);
        Check(Link(copyLink) == new Point(350, 200) && Link(copy) == new Point(150, 200) && Link([.. copy, .. copyLink]) == null,
            "copy link");
    }
}
