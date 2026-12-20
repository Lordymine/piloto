// Realtime over a fake Realtime socket, including the Realtime core cases, one block per case.
using System.Text.Json;
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Models;
namespace Piloto.Tests;
/// <summary>
/// Realtime and its core cases, over a fake Realtime socket, one block per case.
/// </summary>
internal static partial class Scenarios
{
    /// <summary>
    /// Fake Realtime socket: keeps what the client sends and lets the test open it and emit events. Piloto.DesktopTests uses it too
    /// (RealtimeUiTests).
    /// </summary>
    internal sealed class FakeRealtimeSocket : IRealtimeSocket
    {
        /// <summary>The state as in WebSocket: 1 after Open(), 3 after Close().</summary>
        public int ReadyState { get; private set; }
        /// <summary>Raised by Open().</summary>
        public event Action? Opened;
        /// <summary>Raised by Emit() with the text of the server event.</summary>
        public event Action<string>? Message;
        /// <summary>The blocks don't raise it; it exists to satisfy the interface (see Unused).</summary>
        public event Action<string>? Errored;
        /// <summary>The blocks don't raise it; it exists to satisfy the interface (see Unused).</summary>
        public event Action? Closed;
        /// <summary>The JSON messages the client sent, in order.</summary>
        internal readonly List<JsonObject> Sent = [];
        /// <summary>Opens the socket and raises Opened.</summary>
        internal void Open() { ReadyState = 1; Opened?.Invoke(); }
        /// <summary>Delivers a server event to the client.</summary>
        internal void Emit(string data) => Message?.Invoke(data);
        /// <summary>Keeps the sent JSON in Sent.</summary>
        public void Send(string json) => Sent.Add(JsonNode.Parse(json)!.AsObject());
        /// <summary>Marks the socket as closed, without raising Closed.</summary>
        public void Close() => ReadyState = 3;
        /// <summary>Only references Errored and Closed, so the compiler doesn't flag events that are never used.</summary>
        internal void Unused() { Errored?.Invoke(""); Closed?.Invoke(); }
    }
    const string liveFrame = "data:image/jpeg;base64,AA==";
    sealed class LiveSetup
    {
        internal RealtimeLive Client = null!;
        internal FakeRealtimeSocket Ws = null!;
        internal readonly List<string> Errors = [], Done = [];
        internal readonly List<Step[]> Acted = [];
        internal readonly List<object> Events = [];
    }
    static LiveSetup LiveClient(Action<RealtimeCallbacks>? overrides = null)
    {
        var s = new LiveSetup();
        var cb = new RealtimeCallbacks
        {
            Status = t => s.Events.Add(t),
            Done = t => { s.Done.Add(t); s.Events.Add(t); },
            Error = t => { s.Errors.Add(t); s.Events.Add(t); },
            Frame = () => Task.FromResult<string?>(liveFrame),
            Act = steps => { s.Acted.Add(steps); s.Events.Add(steps); return Task.FromResult(""); },
            // Timers only fire when a test asks; it calls Prefetch directly.
            Delay = (_, ct) => Task.Delay(Timeout.Infinite, ct),
        };
        overrides?.Invoke(cb);
        s.Client = new RealtimeLive("fake", cb, (_, _) => s.Ws = new FakeRealtimeSocket());
        return s;
    }
    static JsonObject DoneEvent(int turn, Step[]? steps = null) => new()
    {
        ["type"] = "response.done",
        ["response"] = new JsonObject
        {
            ["metadata"] = new JsonObject { ["turn"] = turn.ToString(System.Globalization.CultureInfo.InvariantCulture) },
                ["status"] = "completed",
            ["output"] = steps == null ? new JsonArray() : new JsonArray(new JsonObject
            {
                ["type"] = "function_call", ["name"] = "desktop", ["call_id"] = "call1",
                ["arguments"] = JsonSerializer.Serialize(new { steps }, ActionService.StepJson),
            }),
        },
    };
    static JsonObject Ev(object value) => JsonSerializer.SerializeToNode(value)!.AsObject();
    static async Task LiveRejects(Func<Task> body, string pattern, string name)
    {
        try { await body(); Check(false, name + " did not reject"); }
        catch (Exception e) { Check(System.Text.RegularExpressions.Regex.IsMatch(e.Message, pattern), name + ": " + e.Message); }
    }

    // Realtime
    static void LiveMalformedJson()
    {
        var s = LiveClient();
        s.Ws.Open();
        s.Ws.Emit("{bad json");
        Check(s.Errors.Count == 1 && s.Errors[0].Contains("Invalid OpenAI Realtime message") && s.Ws.ReadyState == 3,
            "malformed JSON fails cleanly");
    }
    static async Task LiveCloseBeforeOpen()
    {
        var s = LiveClient();
        await s.Client.Ask("Hello");
        Check(s.Client.Queue.Count > 0, "queued");
        s.Client.Close();
        s.Ws.Open();
        Check(s.Ws.Sent.Count == 0, "nothing sent on late open");
    }
    static async Task LiveInterruptQueued()
    {
        var s = LiveClient();
        await s.Client.Ask("first");
        s.Client.Interrupt();
        s.Ws.Open();
        Check(s.Ws.Sent.Select(e => (string?)e["type"]).SequenceEqual(["session.update"]) && s.Errors.Count == 0, "only the session");
    }
    static async Task LiveReplaceQueued()
    {
        var frames = new Queue<string>(["first", "latest"]);
        var s = LiveClient(cb =>
        {
            cb.Frame = () => Task.FromResult<string?>(frames.Dequeue());
            cb.Observe = f => Task.FromResult("controls for " + f);
        });
        s.Client.Audio([1, 2]);
        await s.Client.Ask("first request");
        s.Client.Audio([3, 4]);
        await s.Client.Ask("replacement");
        s.Ws.Open();
        Check(s.Ws.Sent.Select(e => (string?)e["type"])
            .SequenceEqual(["session.update", "input_audio_buffer.append", "input_audio_buffer.append", "conversation.item.create",
            "response.create"]), "order");
        Check(s.Ws.Sent.Skip(1).Take(2).Select(e => (string?)e["audio"]).SequenceEqual(["AQI=", "AwQ="]), "both audio blocks");
        Check(JsonNode.DeepEquals(s.Ws.Sent[3]["item"]!["content"],
            JsonNode.Parse(
            """[{"type":"input_image","image_url":"latest"},{"type":"input_text","text":"controls for latest"},{"type":"input_text","text":"replacement"}]""")), "latest content");
        Check((string?)s.Ws.Sent[4]["response"]!["metadata"]!["turn"] == "2" && s.Errors.Count == 0, "latest turn");
    }
    static async Task LiveErrorEvent()
    {
        var s = LiveClient();
        s.Ws.Open();
        await s.Client.Receive(Ev(new { type = "error" }));
        Check(s.Errors.Count == 1 && s.Errors[0].Length > 0 && s.Done.Count == 0 && s.Acted.Count == 0, "error without payload");
    }
    static async Task LiveMissingOutput()
    {
        foreach (var response in new[] { """{"metadata":{"turn":"1"},"status":"completed"}""",
            """{"metadata":{"turn":"1"},"status":"completed","output":null}""",
            """{"metadata":{"turn":"1"},"status":"completed","output":{}}""",
                """{"metadata":{"turn":"1"},"status":"completed","output":[null]}""" })
        {
            var s = LiveClient();
            s.Ws.Open();
            await s.Client.Ask("Hi");
            await LiveRejects(() => s.Client.Receive(new JsonObject { ["type"] = "response.done", ["response"] = JsonNode.Parse(response)
                }), "Invalid OpenAI Realtime response", "bad output");
            Check(s.Done.Count == 0 && s.Acted.Count == 0, "no done or act");
        }
        var socket = LiveClient();
        socket.Ws.Open();
        await socket.Client.Ask("Hi");
        socket.Ws.Emit("""{"type":"response.done","response":{"metadata":{"turn":"1"},"status":"completed"}}""");
        await Task.Delay(30);
        Check(socket.Errors.Count == 1 && socket.Errors[0].Contains("Invalid OpenAI Realtime response") && socket.Done.Count == 0
            && socket.Acted.Count == 0, "via socket");
    }
    static async Task LiveTextOnly()
    {
        var s = LiveClient();
        s.Ws.Open();
        await s.Client.Ask("Hi");
        await s.Client.Receive(Ev(new { type = "response.created", response = new { id = "r1", metadata = new { turn = "1" } } }));
        await s.Client.Receive(Ev(new { type = "response.output_text.delta", response_id = "r1", delta = "All set." }));
        await s.Client.Receive(Ev(new { type = "response.done",
            response = new { metadata = new { turn = "1" }, status = "completed",
            output = new[] { new { type = "message", role = "assistant" } } } }));
        Check(s.Done.SequenceEqual(["All set."]) && s.Errors.Count == 0 && s.Acted.Count == 0, "text only");
    }
    static async Task LiveMalformedArguments()
    {
        var s = LiveClient();
        s.Ws.Open();
        await s.Client.Ask("Hi");
        await LiveRejects(() => s.Client.Receive(
            Ev(new { type = "response.done", response = new { metadata = new { turn = "1" }, status = "completed",
            output = new[] { new { type = "function_call", name = "desktop", arguments = "null", call_id = "c1" } } } })),
                "Expected 1–8 actions", "null arguments");
    }
    static async Task LiveInvalidLater()
    {
        var s = LiveClient();
        s.Ws.Open();
        await s.Client.Ask("Go down");
        var args = JsonSerializer.Serialize(new { steps = new[] { new { action = "scroll", dy = 200 } } });
        await LiveRejects(() => s.Client.Receive(
            Ev(new { type = "response.done", response = new { metadata = new { turn = "1" }, status = "completed",
            output = new[] { new { type = "function_call", name = "desktop", call_id = "one", arguments = args },
                new { type = "function_call", name = "desktop", call_id = "two", arguments = "private, broken JSON" } } } })),
            "^Invalid tool arguments from OpenAI\\.$", "later tool");
        Check(s.Acted.Count == 0 && s.Done.Count == 0, "no partial batch");
    }

    static async Task LiveQuietReuse()
    {
        int frames = 0;
        var s = LiveClient(cb =>
        {
            cb.Frame = () => { frames++; return Task.FromResult<string?>("data:image/jpeg;base64,AAAA"); };
        });
        s.Ws.Open();
        await s.Client.Ask("Go");
        Check(frames == 1, "one capture before the request");
        await s.Client.Receive(DoneEvent(1, [new Step("fetch", "https://example.com")]));
        Check(frames == 1 && s.Acted.Count == 1, "the quiet batch reuses the capture");
        var content = s.Ws.Sent.Last(e => (string?)e["type"] == "conversation.item.create")["item"]!["content"]!.AsArray();
        Check(content.Any(p => (string?)p!["text"] == "The screen did not change since the last image."), "unchanged said");
    }

    static async Task LiveAudioOutput()
    {
        var spoken = new List<byte[]>();
        int hushed = 0;
        var s = LiveClient(cb => { cb.Speak = chunk => spoken.Add(chunk); cb.Hush = () => hushed++; });
        s.Ws.Open();
        Check(JsonNode.DeepEquals(s.Ws.Sent[0]["session"]!["output_modalities"], JsonNode.Parse("""["audio","text"]""")),
            "audio requested when there is a speaker");
        await s.Client.Ask("Hello");
        s.Ws.Emit("""{"type":"response.created","response":{"id":"r1","metadata":{"turn":"1"}}}""");
        await Task.Delay(30);
        s.Ws.Emit("""{"type":"response.output_audio.delta","response_id":"r1","delta":"AQI="}""");
        await Task.Delay(30);
        Check(spoken.Count == 1 && spoken[0].SequenceEqual(new byte[] { 1, 2 }), "voice chunk played");
        s.Ws.Emit("""{"type":"response.output_audio.delta","response_id":"r1","delta":"not base64!"}""");
        await Task.Delay(30);
        Check(spoken.Count == 1, "malformed chunk dropped");
        s.Ws.Emit("""{"type":"response.output_audio.delta","response_id":"other","delta":"AQI="}""");
        await Task.Delay(30);
        Check(spoken.Count == 1, "a late chunk of another response is dropped");
        // Ask already interrupted once; only the next one counts.
        hushed = 0;
        s.Client.Interrupt();
        Check(hushed == 1, "interrupt hushes the voice");
    }

    // Realtime core
    static async Task CoreColdRequest()
    {
        var s = LiveClient();
        await s.Client.Ask("What is this?");
        s.Ws.Open();
        Check(s.Ws.Sent.Select(e => (string?)e["type"]).SequenceEqual(["session.update", "conversation.item.create", "response.create"]),
            "queued behind configuration");
        Check((string?)s.Ws.Sent[1]["item"]!["content"]![0]!["image_url"] == liveFrame, "frame");
        await s.Client.Receive(DoneEvent(1, [StepRules.Local("open calendar", "auto")!]));
        Check((string?)s.Ws.Sent[3]["item"]!["call_id"] == "call1" && (string?)s.Ws.Sent[5]["type"] == "response.create",
            "feedback on the same socket");
        await s.Client.Receive(Ev(new { type = "response.created", response = new { id = "r", metadata = new { turn = "1" } } }));
        await s.Client.Receive(Ev(new { type = "response.output_text.delta", response_id = "r", delta = "Calendar opened" }));
        await s.Client.Receive(DoneEvent(1));
        Check(s.Events.Last() is string last && last == "Calendar opened", "final reply");
    }
    static async Task CoreFreshHint()
    {
        var frames = new Queue<string>(["first", "second"]);
        var s = LiveClient(cb =>
        {
            cb.Frame = () => Task.FromResult<string?>(frames.Dequeue());
            cb.Observe = f => Task.FromResult("controls for " + f);
        });
        s.Ws.Open();
        await s.Client.Ask("look");
        await s.Client.Receive(DoneEvent(1, [StepRules.Local("scroll down", "auto")!]));
        var messages = s.Ws.Sent.Where(e => (string?)e["item"]?["type"] == "message").Select(e => e["item"]!["content"]!.ToJsonString())
            .ToArray();
        Check(messages.Length == 2
            && JsonNode.DeepEquals(JsonNode.Parse(messages[0]),
                JsonNode.Parse(
                """[{"type":"input_image","image_url":"first"},{"type":"input_text","text":"controls for first"},{"type":"input_text","text":"look"}]"""))
            && JsonNode.DeepEquals(JsonNode.Parse(messages[1]),
                JsonNode.Parse("""[{"type":"input_image","image_url":"second"},{"type":"input_text","text":"controls for second"}]""")),
                "hint with each image");
    }
    static Task CoreSupersededPrompt() => Serial(async () =>
    {
        var late = new TaskCompletionSource<string>();
        var looking = new TaskCompletionSource();
        int reads = 0;
        var s = LiveClient(cb => cb.Observe = _ =>
            { if (++reads == 1) { looking.TrySetResult(); return late.Task; } return Task.FromResult(""); });
        s.Ws.Open();
        var first = s.Client.Ask("old request");
        // A signal, not a scheduling guess: the first lookup has started.
        await looking.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Check(reads == 1, "first lookup started");
        await s.Client.Ask("replacement");
        int count = s.Ws.Sent.Count;
        late.SetResult("stale controls");
        await first;
        Check(s.Ws.Sent.Count == count, "stale prompt never sent");
        Check(JsonNode.DeepEquals(s.Ws.Sent[^2]["item"]!["content"],
            JsonNode.Parse($$"""[{"type":"input_image","image_url":"{{liveFrame}}"},{"type":"input_text","text":"replacement"}]""")),
            "replacement content");
        Check((string?)s.Ws.Sent[^1]["response"]!["metadata"]!["turn"] == "2", "turn 2");
    });
    static async Task CoreCommittedPreview()
    {
        foreach (var interrupt in new[] { false, true })
        {
            var late = new TaskCompletionSource<string>();
            var frames = new Queue<string>(["initial", "latest"]);
            var observed = new List<string>();
            var s = LiveClient(cb =>
            {
                cb.Frame = () => Task.FromResult<string?>(frames.Dequeue());
                cb.Observe = f => { observed.Add(f); return late.Task; };
            });
            s.Ws.Open();
            await s.Client.Receive(Ev(new { type = "input_audio_buffer.speech_started" }));
            s.Client.ClearRefresh();
            await s.Client.Prefetch(s.Client.Generation);
            Check(observed.Count == 0, "no lookup during speech");
            var work = s.Client.Receive(Ev(new { type = "input_audio_buffer.committed" }));
            Check(observed.SequenceEqual(["latest"]) && (string?)s.Ws.Sent[^1]["item"]!["content"]![0]!["image_url"] == "latest",
                "latest preview observed");
            int count = s.Ws.Sent.Count;
            if (interrupt) s.Client.Interrupt();
            late.SetResult("latest controls");
            await work;
            if (interrupt) Check(s.Ws.Sent.Count == count, "interrupted lookup dropped");
            else Check(JsonNode.DeepEquals(s.Ws.Sent[^2]["item"]!["content"],
                JsonNode.Parse("""[{"type":"input_text","text":"latest controls"}]"""))
                && (string?)s.Ws.Sent[^1]["type"] == "response.create", "committed lookup sent");
        }
    }
    static async Task CoreVoiceInterruption()
    {
        var s = LiveClient();
        s.Ws.Open();
        await s.Client.Ask("first");
        s.Client.Audio([0, 0]);
        await s.Client.Receive(Ev(new { type = "input_audio_buffer.speech_started" }));
        Check((string?)s.Ws.Sent[^2]["type"] == "response.cancel"
            && (string?)s.Ws.Sent[^1]["item"]!["content"]![0]!["image_url"] == liveFrame, "cancel then preview");
        await s.Client.Receive(Ev(new { type = "input_audio_buffer.committed" }));
        await s.Client.Receive(DoneEvent(1, [new Step("click")]));
        Check(!s.Events.Any(e => e is Step[]) && (string?)s.Ws.Sent[^1]["type"] == "response.create", "stale result dropped");
    }
    static async Task CoreReplacementSurvives()
    {
        TaskCompletionSource<string>? pending = null;
        var s = LiveClient(cb => cb.Act = _ => (pending = new TaskCompletionSource<string>()).Task);
        s.Ws.Open();
        await s.Client.Ask("first");
        var old = s.Client.Receive(DoneEvent(1, [new Step("click")]));
        await s.Client.Ask("second");
        pending!.SetException(new InvalidOperationException("Cancelled"));
        await old;
        Check((string?)s.Ws.Sent[^1]["response"]!["metadata"]!["turn"] == "2" && s.Client.Pending, "replacement still pending");
    }
    static async Task CoreTypedCorrection()
    {
        var s = LiveClient();
        s.Ws.Open();
        await s.Client.Receive(Ev(new { type = "input_audio_buffer.speech_started" }));
        await s.Client.Ask("instead do this");
        int count = s.Ws.Sent.Count;
        await s.Client.Receive(Ev(new { type = "input_audio_buffer.committed" }));
        Check(s.Ws.Sent.Count == count, "late commit ignored");
    }
    static async Task CoreEarlyCall()
    {
        var s = LiveClient(cb => cb.Model = "gpt-realtime-2.1-mini");
        s.Ws.Open();
        Check((string?)s.Ws.Sent[0]["session"]!["reasoning"]!["effort"] == "low", "low effort");
        await s.Client.Ask("test");
        await s.Client.Receive(Ev(new { type = "response.created", response = new { id = "r", metadata = new { turn = "1" } } }));
        var end = DoneEvent(1, [StepRules.Local("open calendar", "auto")!]);
        var item = (JsonObject)end["response"]!["output"]![0]!.DeepClone();
        item["status"] = "completed";
        JsonObject Event(string responseId, JsonObject value) =>
            new() { ["type"] = "response.output_item.done", ["response_id"] = responseId, ["item"] = value.DeepClone() };
        await s.Client.Receive(Event("old", item));
        var incomplete = (JsonObject)item.DeepClone(); incomplete["status"] = "incomplete";
        await s.Client.Receive(Event("r", incomplete));
        Check(!s.Events.Any(e => e is Step[]), "not started yet");
        await s.Client.Receive(Event("r", item));
        await Task.Delay(20);
        Check(s.Events.Count(e => e is Step[]) == 1, "started early");
        await s.Client.Receive(Event("r", item));
        await s.Client.Receive(end);
        Check(s.Events.Count(e => e is Step[]) == 1 && s.Ws.Sent.Count(e => (string?)e["item"]?["call_id"] == "call1") == 1,
            "executed once");
    }
    static async Task CorePreviewUploads()
    {
        int n = 0;
        var s = LiveClient(cb => cb.Frame = () =>
            Task.FromResult<string?>((++n).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        s.Ws.Open();
        await s.Client.Receive(Ev(new { type = "input_audio_buffer.speech_started" }));
        for (int i = 0; i < 2; i++) { s.Client.ClearRefresh(); await s.Client.Prefetch(s.Client.Generation); }
        await s.Client.Receive(Ev(new { type = "input_audio_buffer.committed" }));
        Check(s.Ws.Sent.Where(e => e["item"] != null).Select(e => (string?)e["item"]!["content"]![0]!["image_url"])
            .SequenceEqual(["1", "3"]) && s.Client.Preview == null, "first and latest views");
    }
    static async Task CoreReplayedIds()
    {
        var s = LiveClient();
        s.Ws.Open();
        await s.Client.Ask("inspect");
        var batch = DoneEvent(1, [new Step("scroll", dy: 100)]);
        batch["response"]!["output"]!.AsArray().Add(batch["response"]!["output"]![0]!.DeepClone());
        await LiveRejects(() => s.Client.Receive(batch), "Invalid Realtime", "duplicate in group");
        Check(!s.Events.Any(e => e is Step[]), "nothing ran");
        await s.Client.Ask("new request");
        var single = DoneEvent(2, [new Step("scroll", dy: 100)]);
        await s.Client.Receive((JsonObject)single.DeepClone());
        await LiveRejects(() => s.Client.Receive((JsonObject)single.DeepClone()), "Duplicate", "replayed ID");
        Check(s.Events.Count(e => e is Step[]) == 1, "ran once");
    }
}
/// <summary>
/// Ids compared as with ===, an empty frame never goes to the preview, an event in an array is ignored.
/// </summary>
internal static partial class Scenarios
{
    // Ids compare with ===, an empty frame is never previewed, an array event is ignored.
    static async Task LiveStrictIds()
    {
        var s = LiveClient();
        await s.Client.Ask("What is this?");
        s.Ws.Open();
        await s.Client.Receive(Ev(new { type = "response.created", response = new { id = "7", metadata = new { turn = "1" } } }));
        var call = new { type = "function_call", name = "desktop", call_id = "c1",
            arguments = """{"steps":[{"action":"scroll","dy":200}]}""", status = "completed" };
        await s.Client.Receive(System.Text.Json.Nodes.JsonNode.Parse("""{"type":"response.output_item.done","response_id":7,"item":"""
            + System.Text.Json.JsonSerializer.Serialize(call) + "}")!.AsObject());
        await s.Client.Receive(Ev(new { type = "response.output_text.delta", response_id = 7, delta = "x" }));
        Check(s.Acted.Count == 0 && !s.Events.Contains("x"), "a numeric id is not the string id");
        // Objects from different messages are never ===; an absent id is not null.
        var o = LiveClient();
        await o.Client.Ask("What is this?");
        o.Ws.Open();
        await o.Client.Receive(System.Text.Json.Nodes.JsonNode.Parse(
            """{"type":"response.created","response":{"id":{"n":7},"metadata":{"turn":"1"}}}""")!.AsObject());
        await o.Client.Receive(System.Text.Json.Nodes.JsonNode.Parse("""{"type":"response.output_item.done","response_id":{"n":7},"item":"""
            + System.Text.Json.JsonSerializer.Serialize(call) + "}")!.AsObject());
        await o.Client.Receive(System.Text.Json.Nodes.JsonNode.Parse(
            """{"type":"response.output_text.delta","response_id":{"n":7},"delta":"y"}""")!.AsObject());
        Check(o.Acted.Count == 0 && !o.Events.Contains("y"), "an object id never matches");
        var n = LiveClient();
        await n.Client.Ask("What is this?");
        n.Ws.Open();
        // After the request this.id is null: a delta without response_id is undefined !== null.
        await n.Client.Receive(Ev(new { type = "response.output_text.delta", delta = "z" }));
        Check(!n.Events.Contains("z"), "null id is not an absent response_id");
        var blank = LiveClient(cb => cb.Frame = () => Task.FromResult<string?>(""));
        blank.Ws.Open();
        await blank.Client.Receive(Ev(new { type = "input_audio_buffer.speech_started" }));
        Check(blank.Client.Preview == null && !blank.Ws.Sent.Any(m => (string?)m["item"]?["content"]?[0]?["type"] == "input_image"),
            "an empty frame is not previewed");
        var array = LiveClient();
        array.Ws.Open();
        array.Ws.Emit("[1,2]");
        Check(array.Errors.Count == 0 && !array.Client.Closed, "an array event is ignored");
    }
}
