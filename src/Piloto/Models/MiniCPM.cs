// llama.cpp-omni accepts 1 s of 16 kHz mono float32 per input, including silence.
// Its responses are captions. Never interpret generated text as desktop actions.
using System.Text.Json;
using System.Text.Json.Nodes;
using Piloto.Compat;
namespace Piloto.Models;

/// <summary>
/// The local MiniCPM-o client: a full-duplex WebSocket session with Studio's llama.cpp-omni
/// server, sending 1 s of audio (float32 16 kHz) with one screenshot at a time and showing the captions that come back.
/// </summary>
/// <remarks>The answers are captions only: the generated text never becomes a desktop action. Typed requests do not go to the model.</remarks>
internal sealed class MiniCPM : LiveClientBase
{
    readonly ChatCallbacks cb;
    readonly Func<string, IGeminiSocket> socket;
    readonly LocalServices services;
    readonly CancellationTokenSource controller = new();
    List<byte[]> parts = [];
    CancellationTokenSource? timer;
    /// <summary>The session's socket, created in VoiceReady (null before that); exposed for the tests.</summary>
    internal IGeminiSocket? Ws;
    /// <summary>True after the server confirmed the full_duplex session; false again in Release.</summary>
    internal bool Connected;
    bool capturing, emitted;
    int missed;
    string caption = "";
    // this.response: undefined at first, null after "listen", else the last response_id as read (=== semantics).
    JsonNode? response;
    bool responseDefined;
    /// <summary>MiniCPM sets maxPayload: 1 MiB per message (passed to GeminiSocket by the socket factory).</summary>
    internal const long MaxPayload = 1024 * 1024;
    /// <inheritdoc/>
    public override int Rate => 16000;

    /// <summary>
    /// Creates the client with the bar's callbacks and the socket factory (the tests pass a fake); <c>request</c>
    /// replaces the HTTP function used to check the local server.
    /// </summary>
    internal MiniCPM(ChatCallbacks callbacks, Func<string, IGeminiSocket> socket, ChatRequest? request = null)
    {
        cb = callbacks;
        this.socket = socket;
        services = LocalServices.With(request ?? ChatRequests.Fetch);
    }
    /// <summary>
    /// Checks the MiniCPM server's /health, opens the /backend socket and asks for a full_duplex session without TTS; completes when the
    /// session is created and fails with the user message on error, refusal, close or after 90 s of loading.
    /// </summary>
    public override async Task VoiceReady()
    {
        var signal = controller.Token;
        await services.Ready("minicpm", signal);
        if (signal.IsCancellationRequested) return;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ws = Ws = socket(LocalServices.Endpoint("minicpm").Replace("http:", "ws:") + "/backend");
        void End(string message)
        {
            if (signal.IsCancellationRequested) return;
            if (Connected) Fail(message);
            else
            {
                done.TrySetException(new InvalidOperationException(message));
                Close();
            }
        }
        var wait = timer = new CancellationTokenSource();
        _ = After(90000, () => End("MiniCPM took too long to load."), wait.Token);
        signal.Register(() => done.TrySetResult());
        ws.Errored += _ => End("MiniCPM connection failed. Check the local server.");
        ws.Refused += _ => End("MiniCPM connection failed. Check the local server.");
        ws.Closed += _ => End("MiniCPM disconnected. Start listening again.");
        ws.Opened += () =>
        {
            if (!signal.IsCancellationRequested)
                ws.Send(Js.Stringify(new { type = "session.init", payload = new { mode = "full_duplex", use_tts = false } }));
        };
        ws.Message += raw =>
        {
            if (signal.IsCancellationRequested) return;
            OnMessage(raw, End, done);
        };
        await done.Task;
    }
    // A server message: session.created completes VoiceReady; later, the caption deltas and answers are shown. end is the
    // End of this session (fails before the session exists, Fail after).
    void OnMessage(string raw, Action<string> end, TaskCompletionSource done)
    {
        JsonNode? parsed;
        try { parsed = Js.Parse(raw); }
        catch (JsonException) { end("Unexpected MiniCPM reply."); return; }
        // typeof [] === "object": an array reads as an event without a type.
        if (parsed is JsonArray) { if (!Connected) end("This server doesn’t support MiniCPM Live."); return; }
        if (parsed is not JsonObject e) { end("Unexpected MiniCPM reply."); return; }
        var type = e["type"] is JsonValue t && t.TryGetValue<string>(out var s) ? s : null;
        if (type is "session.closed" or "error")
        {
            end("MiniCPM session ended. Check the model files and close any other session.");
            return;
        }
        if (!Connected)
        {
            if (type != "session.created" || !(e["mode"] is JsonValue m && m.TryGetValue<string>(out var mode)
                && mode == "full_duplex"))
            {
                end("This server doesn’t support MiniCPM Live.");
                return;
            }
            timer?.Cancel();
            Connected = true;
            done.TrySetResult();
            return;
        }
        if (type is not ("response.output.delta" or "response.done")) return;
        Caption(e, type);
    }
    // A caption event: "listen" starts a new caption; a final answer that repeats the streamed one is skipped.
    void Caption(JsonObject e, string type)
    {
        missed = 0;
        if (e["kind"] is JsonValue k && k.TryGetValue<string>(out var kind) && kind == "listen")
        {
            caption = "";
            emitted = false;
            response = null; responseDefined = true;
            return;
        }
        if (e["text"] is not JsonValue tv || !tv.TryGetValue<string>(out var text) || Js.Trim(text).Length == 0) return;
        bool idDefined = e.TryGetPropertyValue("response_id", out var id);
        // Some builds send only a final answer. Others split speech across chunks.
        if (type == "response.done" && emitted && Js.StrictEquals(responseDefined, response, idDefined, id))
        {
            emitted = false;
            return;
        }
        emitted = type == "response.output.delta";
        response = id?.DeepClone(); responseDefined = idDefined;
        caption = caption + text;
        if (caption.Length > 3000) caption = caption[^3000..];
        cb.Done(Js.Trim(caption));
    }
    /// <summary>
    /// Collects 20 ms blocks (640 bytes) up to 1 s and sends them with a capture; ends the client with an error if the previous send
    /// has not finished, the socket piles up more than 512 KiB or 10 seconds passed without an answer.
    /// </summary>
    public override void Audio(byte[] bytes)
    {
        if (!Connected || bytes.Length != 640) return;
        parts.Add(bytes.ToArray());
        if (parts.Count != 50) return;
        var samples = parts.SelectMany(p => p).ToArray();
        parts = [];
        if (capturing || Ws!.BufferedAmount > 512 * 1024 || missed >= 10)
        {
            Fail("MiniCPM is falling behind. Close other models and try again.");
            return;
        }
        capturing = true;
        _ = Sending(samples);
    }
    async Task Sending(byte[] samples)
    {
        try { await Send(samples); }
        catch (Exception e) { Fail(e.Message); }
        finally { capturing = false; }
    }
    async Task Send(byte[] samples)
    {
        var frame = await (cb.FrameWith?.Invoke(true) ?? cb.Frame());
        await Task.Yield();
        if (!Connected) return;
        if (frame?.StartsWith("data:image/jpeg;base64,", StringComparison.Ordinal) != true) throw new InvalidDataException(
            "MiniCPM needs a screen image.");
        var audio = new byte[Rate * 4];
        for (int i = 0; i < Rate; i++)
            BitConverter.TryWriteBytes(audio.AsSpan(4 * i), BitConverter.ToInt16(samples, 2 * i) / 32768f);
        missed++;
        Ws!.Send(Js.Stringify(new
        {
            type = "input.append",
            input = new { audio = Convert.ToBase64String(audio), video_frames = new[] { frame.Split(',')[1] }, max_slice_nums = 1 },
        }));
    }
    /// <summary>Sends no text to the model: only answers with guidance to ask by voice.</summary>
    public override Task Ask(string? text)
    {
        cb.Done("Ask MiniCPM by voice. You can still type built-in commands like “scroll down”.");
        return Task.CompletedTask;
    }
    /// <summary>Cancels the turn shown in the bar (Cancel callback); the session continues.</summary>
    public override void Interrupt() => cb.Cancel();
    /// <summary>
    /// The controller is only cancelled here, so Closed (the guard of the base's fail()) is true exactly when it is
    /// cancelled.
    /// </summary>
    protected override void Release()
    {
        controller.Cancel();
        timer?.Cancel();
        Connected = false;
        parts = [];
        Ws?.Close();
    }
    /// <inheritdoc/>
    protected override void Report(string message) => cb.Error(message);
}
