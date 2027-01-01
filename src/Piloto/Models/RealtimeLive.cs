// The OpenAI Realtime client, one WebSocket per session.
using System.Text.Json;
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Connection;
using Piloto.Compat;
namespace Piloto.Models;

/// <summary>The WebSocket as the Realtime client uses it: readyState, open/message/error/close events and send (RealtimeSocket).</summary>
internal interface IRealtimeSocket
{
    /// <summary>ws readyState: 0 connecting, 1 open, 2 closing, 3 closed.</summary>
    int ReadyState { get; }
    /// <summary>The connection opened.</summary>
    event Action? Opened;
    /// <summary>A complete text message from the server.</summary>
    event Action<string>? Message;
    /// <summary>A connection error, with the message as ws would give it.</summary>
    event Action<string>? Errored;
    /// <summary>The connection ended.</summary>
    event Action? Closed;
    /// <summary>Sends a text message (ignored if the socket is not open).</summary>
    void Send(string json);
    /// <summary>Closes the connection with the closing handshake.</summary>
    void Close();
}

/// <summary>
/// The callbacks of the OpenAI Realtime client: a subset of ChatCallbacks (the second RealtimeLive constructor
/// converts) plus the clock and the wait, replaceable in the tests. Called on the UI thread.
/// </summary>
internal sealed class RealtimeCallbacks
{
    /// <summary>The user's preferences appended to the session instructions.</summary>
    internal string Preferences = "";
    /// <summary>The Realtime model; null or "" uses PILOTO_MODEL or "gpt-realtime-2.1".</summary>
    internal string? Model;
    /// <summary>The reasoning effort ("low", "medium" or "high").</summary>
    internal string Effort = "low";
    /// <summary>Shows a status text in the bar.</summary>
    internal Action<string> Status = _ => { };
    /// <summary>Ends the turn showing the final answer ("" when there is no capture).</summary>
    internal Action<string> Done = _ => { };
    /// <summary>Shows a client error.</summary>
    internal Action<string> Error = _ => { };
    /// <summary>The turn was interrupted: the bar clears the working state.</summary>
    internal Action Cancel = () => { };
    /// <summary>Plays the model's voice; null answers in text only.</summary>
    internal Action<byte[]>? Speak;
    /// <summary>Stops the voice playing; null with <see cref="Speak"/>.</summary>
    internal Action? Hush;
    /// <summary>Captures the screen as an image data URL; null or "" when there is no capture.</summary>
    internal Func<Task<string?>> Frame = () => Task.FromResult<string?>(null);
    /// <summary>Runs the validated steps on the desktop and returns the result text.</summary>
    internal Func<Step[], Task<string>> Act = _ => Task.FromResult("");
    /// <summary>Observes the capture and returns a text hint; null when off.</summary>
    internal Func<string, Task<string>>? Observe;
    /// <summary>Arms the bar for a new step; null if there is none.</summary>
    internal Action? Arm;
    /// <summary>setTimeout(…, 350): the wait between screen previews, replaceable in the tests.</summary>
    internal Func<int, CancellationToken, Task> Delay = (ms, ct) => Task.Delay(ms, ct);
    /// <summary>Date.now(): the clock in ms (TickCount64), replaceable in the tests.</summary>
    internal Func<long> Now = () => Environment.TickCount64;
}

/// <summary>
/// The OpenAI Realtime client: one WebSocket per session, continuous microphone audio at 24 kHz with
/// server-side voice detection, screenshots sent during speech and the "desktop" tool to act.
/// </summary>
/// <remarks>
/// Before the socket opens, messages wait in <c>Queue</c> (up to 500). <c>Generation</c> discards the work of interrupted
/// turns. The socket events arrive on the UI thread.
/// </remarks>
internal sealed partial class RealtimeLive : LiveClientBase
{
    /// <summary>
    /// The shared system prompt (the piloto.liveprompt resource adapted to Windows, without the live-vision part).
    /// Also used by ChatClient, Subscription and LocalVision.
    /// </summary>
    internal static string Instructions
    {
        get
        {
            using var resource = typeof(RealtimeLive).Assembly.GetManifestResourceStream("piloto.liveprompt")!;
            return DesktopCommands.WindowsPrompt(resource).Split("\nYou receive a live desktop view.")[0];
        }
    }
    static Step[] ToolSteps(JsonNode call)
    {
        JsonNode? parsed;
        // JSON.parse(call.arguments): a non-string value is converted first; an absent one is a SyntaxError.
        try
        {
            parsed = call is JsonObject o0 && o0.TryGetPropertyValue("arguments", out var raw) ? Js.ParseValue(true, raw)
                : Js.ParseValue(false, null);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("Invalid tool arguments from OpenAI.");
        }
        // The installed-app catalog resolves open like every other client.
        return StepRules.Validate(parsed is JsonObject o ? o["steps"] : null, StepRules.AnyInstalled);
    }

    readonly RealtimeCallbacks cb;
    /// <summary>The session's socket, opened in the constructor.</summary>
    internal readonly IRealtimeSocket Ws;
    /// <summary>Generation counter: goes up on each Interrupt/Release; answers of earlier generations are ignored.</summary>
    internal int Generation;
    /// <summary>The messages (type, JSON) waiting for the socket to open; sent on open, limit of 500.</summary>
    internal readonly List<(string Type, string Json)> Queue = [];
    /// <summary>True while an answer was requested and has not finished yet.</summary>
    internal bool Pending;
    /// <summary>The last capture taken during speech and when (ms of Now); null outside speech.</summary>
    internal (string Frame, long At)? Preview;
    int? speaking;
    string? uploaded;
    // The hash of the last frame sent in a response (to say when the screen did not change).
    string? lastFrame;
    // The last capture and hint of a response, reusable while the tool batches cannot change the screen.
    string? lastUrl, lastHint;
    bool reuseFrame;
    // this.id keeps its JSON type: "7" !== 7.
    JsonNode? id;
    // this.id is undefined until the first request (then null), and undefined again if response.id is absent.
    bool idDefined;
    string reply = "";
    int rounds;
    HashSet<string> seen = [];
    // { id: call.call_id, args: call.arguments } kept as read, so the final call is compared with ===.
    (JsonNode? Id, bool IdDefined, JsonNode? Args, bool ArgsDefined, Task Work)? started;
    CancellationTokenSource? refresh;

    /// <summary>
    /// Opens the session: picks the model, creates the socket with the key and, on open, sends session.update (text, tool,
    /// server VAD without automatic response) and the queue. A socket error or close ends the client through Fail.
    /// </summary>
    internal RealtimeLive(string key, RealtimeCallbacks callbacks, Func<string, IReadOnlyDictionary<string, string>,
        IRealtimeSocket> socket)
    {
        cb = callbacks;
        var env = Providers.ProcessEnv().GetValueOrDefault("PILOTO_MODEL");
        var model = !string.IsNullOrEmpty(cb.Model) ? cb.Model : !string.IsNullOrEmpty(env) ? env : "gpt-realtime-2.1";
        Ws = socket("wss://api.openai.com/v1/realtime?model=" + Uri.EscapeDataString(model), new Dictionary<string,
            string> { ["Authorization"] = "Bearer " + key });
        Ws.Opened += () =>
        {
            if (Closed) return;
            var session = new JsonObject
            {
                ["type"] = "realtime",
                ["output_modalities"] = cb.Speak != null ? new JsonArray("audio", "text") : new JsonArray("text"),
                // The reasoning field sits right after output_modalities.
                ["reasoning"] = model is "gpt-realtime-2.1" or "gpt-realtime-2.1-mini" ? new JsonObject { ["effort"] = cb.Effort } : null,
                ["instructions"] = Instructions + "\nUser preferences: " + cb.Preferences,
                ["tools"] = new JsonArray(DesktopCommands.DesktopTool.DeepClone()),
                ["audio"] =
                    JsonNode.Parse(
                    """
                    {"input":{"format":{"type":"audio/pcm","rate":24000},
                    "turn_detection":{"type":"server_vad","silence_duration_ms":270,"prefix_padding_ms":300,
                    "create_response":false,"interrupt_response":false}}}
                    """),
            };
            if (session["reasoning"] == null) session.Remove("reasoning");
            Send("session.update", new JsonObject { ["session"] = session });
            foreach (var (_, json) in Queue) Ws.Send(json);
            Queue.Clear();
        };
        Ws.Message += data =>
        {
            if (Closed) return;
            JsonNode? e;
            try { e = Js.Parse(data); } catch (JsonException) { Fail("Invalid OpenAI Realtime message."); return; }
            // typeof [] === "object": an array is an event without a type.
            if (e is JsonArray) return;
            if (e is not JsonObject message) { Fail("Invalid OpenAI Realtime message."); return; }
            _ = Received(message);
        };
        Ws.Errored += Fail;
        Ws.Closed += () => Fail("Disconnected. Try again.");
    }

    // this.receive(event).catch((e) => this.fail(e.message)): continuations stay on the socket's context.
    async Task Received(JsonObject message)
    {
        try { await Receive(message); }
        catch (Exception e) { Fail(e.Message); }
    }
    /// <summary>The connect() callbacks shared by every client; perform() calls act(steps) without localOnly.</summary>
    internal RealtimeLive(string key, ChatCallbacks chat, Func<string, IReadOnlyDictionary<string, string>,
        IRealtimeSocket> socket) : this(key, new RealtimeCallbacks
    {
        Preferences = chat.PromptContext,
        Model = chat.Model,
        Effort = chat.Effort,
        Status = chat.Status,
        Done = chat.Done,
        Error = chat.Error,
        Cancel = chat.Cancel,
        Speak = chat.Speak,
        Hush = chat.Hush,
        Frame = chat.Frame,
        Act = steps => chat.Act(steps, false),
        Observe = chat.Observe,
        Arm = chat.Arm,
    }, socket) { }
    /// <inheritdoc/>
    public override int Rate => 24000;
    /// <summary>The Realtime client has no voiceReady(): voice handling skips the connecting status.</summary>
    public override Task VoiceReady() => Task.CompletedTask;
    /// <inheritdoc/>
    protected override void Report(string message) => cb.Error(message);
    /// <summary>Raises the generation, empties the queue, stops the previews and closes the socket.</summary>
    protected override void Release()
    {
        Generation++;
        Queue.Clear();
        StopPreview();
        cb.Hush?.Invoke();
        Ws.Close();
    }
    /// <summary>Sends an event {type, ...data}; before opening it queues (fails with "Connection timed out." after 500).</summary>
    internal void Send(string type, JsonObject? data = null)
    {
        if (Closed) return;
        var body = new JsonObject { ["type"] = type };
        if (data != null) foreach (var (k, v) in data) body[k] = v?.DeepClone();
        // JSON.stringify: no extra escapes ("+" stays "+" in base64).
        var json = Js.Stringify(body);
        if (Ws.ReadyState == 1) Ws.Send(json);
        else if (Queue.Count < 500) Queue.Add((type, json));
        else Fail("Connection timed out.");
    }
    /// <summary>Sends the 24 kHz PCM16 block as input_audio_buffer.append.</summary>
    public override void Audio(byte[] bytes) =>
        Send("input_audio_buffer.append", new JsonObject { ["audio"] = Convert.ToBase64String(bytes) });
    /// <summary>
    /// Stops the turn: raises the generation, stops the previews and cancels the pending answer (or removes it from the queue if the socket has
    /// not opened yet, keeping the audio in order); tells the bar.
    /// </summary>
    public override void Interrupt()
    {
        Generation++;
        StopPreview();
        if (Pending)
        {
            if (Ws.ReadyState == 1) Send("response.cancel");
            // The server hasn't seen this turn. Drop it before the socket opens
            // while keeping the continuous microphone stream in order.
            else Queue.RemoveAll(q => q.Type != "input_audio_buffer.append");
            Pending = false;
        }
        cb.Hush?.Invoke();
        cb.Cancel();
    }
    /// <summary>A typed request: interrupts the current turn and sends capture, hint and text with response.create.</summary>
    public override async Task Ask(string? text)
    {
        Interrupt();
        // A new request may follow a different screen: never reuse a capture from before it.
        reuseFrame = false;
        rounds = 0;
        await Respond(Generation, text);
    }
    async Task Respond(int g, string? text = null)
    {
        cb.Arm?.Invoke();
        cb.Status("Looking…");
        // After a batch that cannot change the screen (fetch, files, memory…), the same capture and hint are still valid.
        bool reuse = reuseFrame && lastUrl != null;
        reuseFrame = false;
        var frame = reuse ? lastUrl! : await Js.Await(cb.Frame());
        if (Closed || g != Generation) return;
        // An invalidated capture ("") never becomes an input_image; the turn ends instead of staying busy.
        if (string.IsNullOrEmpty(frame)) { Pending = false; cb.Done(""); return; }
        var hint = reuse ? lastHint : cb.Observe == null ? null : await Js.Await(cb.Observe(frame!));
        if (Closed || g != Generation) return;
        lastUrl = frame; lastHint = hint;
        // The new capture is compared with the last one sent in a response: an unchanged screen says so.
        var hash = Subscription.FrameHash(frame);
        var unchanged = hash != null && hash == lastFrame;
        lastFrame = hash;
        var content = new JsonArray(new JsonObject { ["type"] = "input_image", ["image_url"] = frame });
        if (!string.IsNullOrEmpty(hint)) content.Add(new JsonObject { ["type"] = "input_text", ["text"] = hint });
        if (unchanged) content.Add(new JsonObject { ["type"] = "input_text", ["text"] = "The screen did not change since the last image." });
        if (!string.IsNullOrEmpty(text)) content.Add(new JsonObject { ["type"] = "input_text", ["text"] = text });
        Send("conversation.item.create", new JsonObject { ["item"] =
            new JsonObject { ["type"] = "message", ["role"] = "user", ["content"] = content } });
        RequestResponse(g);
    }
    void RequestResponse(int g)
    {
        id = null; idDefined = true;
        started = null;
        if (rounds == 0) seen = [];
        Pending = true;
        reply = "";
        Send("response.create", new JsonObject { ["response"] =
            new JsonObject { ["metadata"] = new JsonObject { ["turn"] =
            g.ToString(System.Globalization.CultureInfo.InvariantCulture) } } });
        cb.Status("Thinking…");
    }
    /// <summary>Cancels the timer of the next screen preview.</summary>
    internal void ClearRefresh() { refresh?.Cancel(); refresh = null; }
    void StopPreview()
    {
        ClearRefresh();
        speaking = null;
        Preview = null;
        uploaded = null;
    }
    void SendImage(string frame) => Send("conversation.item.create", new JsonObject
    {
        ["item"] = new JsonObject { ["type"] = "message", ["role"] = "user",
            ["content"] = new JsonArray(new JsonObject { ["type"] = "input_image", ["image_url"] = frame }) },
    });
    /// <summary>
    /// Streams the audio continuously. Samples the screen locally during speech, keeping only the most recent view
    /// (every 350 ms). Sends at most the opening and the final image per utterance.
    /// </summary>
    internal async Task Prefetch(int g)
    {
        var at = cb.Now();
        string? frame;
        try { frame = await Js.Await(cb.Frame()); }
        catch (Exception) { if (speaking == g) throw; return; }
        if (speaking != g || string.IsNullOrEmpty(frame)) return;
        Preview = (frame, at);
        if (uploaded == null) { uploaded = frame; SendImage(frame); }
        var timer = refresh = new CancellationTokenSource();
        _ = Later();
        async Task Later()
        {
            try { await cb.Delay(350, timer.Token); } catch (OperationCanceledException) { return; }
            if (timer.IsCancellationRequested) return;
            try { await Prefetch(g); } catch (Exception e) { Fail(e.Message); }
        }
    }
    async Task Perform(JsonNode call, int g, Step[]? validated = null)
    {
        if (Str(G(call, "name")) != "desktop") throw new InvalidDataException("Unknown tool");
        if (Str(G(call, "call_id")) is not { Length: > 0 } callId
            || seen.Contains(callId)) throw new InvalidDataException("Paused · Duplicate or missing tool ID.");
        seen.Add(callId);
        var steps = validated ?? ToolSteps(call);
        reuseFrame = StepRules.Quiet(steps);
        try
        {
            var result = await Js.Await(cb.Act(steps));
            if (Closed || g != Generation) return;
            Send("conversation.item.create", new JsonObject { ["item"] =
                new JsonObject { ["type"] = "function_call_output", ["call_id"] = callId, ["output"] = string.IsNullOrEmpty(result)
                ? "Executed" : result } });
        }
        catch (Exception) when (Closed || g != Generation) { }
    }
}
