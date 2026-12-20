// Gemini Live over Google's or OpenRouter's WebSocket.
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Piloto.Actions;
using Piloto.Connection;
using Piloto.Compat;
namespace Piloto.Models;

/// <summary>
/// The Gemini Live client: a WebSocket session with Google's Live API or OpenRouter's Realtime
/// (GeminiWire), continuous audio and screen video, and the "desktop" tool with NON_BLOCKING calls.
/// </summary>
/// <remarks>
/// Reconnects on 503 (once) and resumes the session with the server's handle. A turn (<c>Current</c>) starts with speech
/// or text and ends on done, interruption or 30 s without activity. With the live conversation, <c>Speak</c> plays the
/// answer's voice. The socket events arrive on the UI thread.
/// </remarks>
internal sealed partial class Gemini : LiveClientBase
{
    /// <summary>The state of a turn: rounds, answer, cancellation, pending calls and the expected click target.</summary>
    internal sealed class Turn : IDisposable
    {
        /// <summary>How many tool rounds the turn has done.</summary>
        public int Rounds;
        /// <summary>The accumulated answer text.</summary>
        public string Reply = "";
        /// <summary>The turn's cancellation; cancelled when the turn ends.</summary>
        public readonly CancellationTokenSource Controller = new();
        /// <summary>Turn states: preparing the request, capture observed, preview shown, tool turn, skipped.</summary>
        public bool Preparing, Observed, Previewed, ToolTurn, Skipped;
        /// <summary>The ids of the tool calls running; null when there are none.</summary>
        public HashSet<string>? Pending;
        /// <summary>The local command expected in the next call, when the request matches one.</summary>
        public Step? Builtin;
        /// <summary>The target label of the expected click and the accumulated heard text (speech transcription).</summary>
        public string? Target, Heard;
        /// <summary>The on-screen search for the target label in progress (OCR); null without a target.</summary>
        public Task<Point?>? Reading;
        /// <summary>The capture and the words read from it (OCR), read once per turn.</summary>
        public (string Frame, Task<Pointing.Words?> Words)? Ocr;
        /// <summary>The validated steps of the previous batch, so the same input is not applied twice.</summary>
        public JsonArray? PreviousNode;
        /// <summary>
        /// Ending a turn means cancelling its controller (a stop signal: no CancelAfter, no wait handle); the
        /// turn's own continuations still read its token afterwards.
        /// </summary>
        public void Dispose() => Controller.Cancel();
    }
    readonly ChatCallbacks cb;
    readonly Func<string, IReadOnlyDictionary<string, string>?, IGeminiSocket> socket;
    /// <summary>True on the direct connection to Google (provider "gemini"); false through OpenRouter ("routerlive").</summary>
    internal readonly bool Direct;
    /// <summary>The session's wire protocol (endpoint, setup and messages).</summary>
    internal readonly GeminiWire Wire;
    /// <inheritdoc/>
    public override int Rate { get; }
    readonly HashSet<string> seen = [];
    /// <summary>The current session's socket; null when disconnected.</summary>
    internal IGeminiSocket? Ws;
    /// <summary>The session's screen video; created when the session becomes ready, null when disconnected.</summary>
    internal ScreenStream? Screen;
    /// <summary>The current turn; null when idle.</summary>
    internal Turn? Current;
    /// <summary>Session ready; microphone streaming (continuous video on); the user is speaking.</summary>
    internal bool Ready, Streaming, Speaking;
    bool renew;
    int loud;
    string? handle;
    Task? connection;
    Action? finishConnect;
    CancellationTokenSource? timeout, timer;
    // Test seams: callbacks may replace findLabel and readWords.
    /// <summary>Replaces findLabel (the on-screen label search) in the tests; null uses OCR.</summary>
    internal Func<string, string, CancellationToken, Task<Point?>>? FindLabelOverride;
    /// <summary>Replaces readWords (OCR of the capture) in the tests; null uses OCR.</summary>
    internal Func<string, CancellationToken, Task<Pointing.Words?>>? ReadWordsOverride;
    /// <summary>The id of the chosen Live model.</summary>
    internal string Model => cb.Model;

    /// <summary>
    /// Creates the client without connecting: checks the Live model and the key format (Google, or OpenRouter's sk-or-) and throws
    /// with guidance for the user if they do not fit. The socket factory is replaced in the tests.
    /// </summary>
    internal Gemini(string key, ChatCallbacks callbacks, Func<string, IReadOnlyDictionary<string, string>?, IGeminiSocket> socket)
    {
        cb = callbacks;
        this.socket = socket;
        Direct = cb.Provider == "gemini";
        if (!Providers.LiveModels.TryGetValue(cb.Provider, out var models) || !models.Contains(cb.Model))
            throw new InvalidOperationException("Choose a Gemini Live model in Settings.");
        if (string.IsNullOrEmpty(key) || !Direct && !key.StartsWith("sk-or-", StringComparison.Ordinal) || Direct
            && key.StartsWith("sk-", StringComparison.Ordinal))
            throw new InvalidOperationException(Direct ? "Add a Google Gemini API key in Settings."
                : "Add an OpenRouter API key in Settings.");
        Wire = new GeminiWire(Direct, key, cb.Model, cb.PromptContext);
        Rate = Wire.Rate;
    }
    static bool Truthy(JsonNode? n) => LocalServices.Truthy(n);
    Task<string?> Frame(bool background) => cb.FrameWith?.Invoke(background) ?? cb.Frame();
    Task<string> Observe(string? frame, bool share = true) => cb.ObserveWith?.Invoke(frame, share) ?? cb.Observe!(frame ?? "");
    bool Observes => cb.ObserveWith != null || cb.Observe != null;

    /// <summary>
    /// Sends the audio block when the session is ready and turns on the continuous video on the first one; fails if the upload
    /// piles up more than 1 MiB. On OpenRouter, loud speech during a turn interrupts it locally.
    /// </summary>
    public override void Audio(byte[] bytes)
    {
        if (Closed || !Ready) return;
        var data = bytes.ToArray();
        if (data.Length != Rate / 25) return;
        if (!Streaming)
        {
            Streaming = true;
            StartVideo();
        }
        // Bound the backlog on a slow uplink. Acting on seconds-old input is unsafe.
        if (Ws!.BufferedAmount > 1024 * 1024) { Fail("Gemini Live upload stalled. Check your connection."); return; }
        Send(Wire.Audio(Convert.ToBase64String(data)));
        // OpenRouter can deliver speech_stopped without a speech_started event. Cancel a running batch locally while the provider detects
        // the new turn.
        if (!Direct && Current != null)
        {
            loud = SpeechSegmenter.IsLoud(data) ? loud + 1 : 0;
            if (loud >= 4) Barge();
        }
    }
    Turn Begin()
    {
        Current?.Controller.Cancel();
        var turn = Current = new Turn();
        loud = 0;
        cb.Arm();
        cb.Prepare?.Invoke();
        cb.Status("Thinking…");
        Deadline(turn);
        return turn;
    }
    void Deadline(Turn turn)
    {
        timer?.Cancel();
        var next = timer = new CancellationTokenSource();
        _ = After(30000, () => { if (Current == turn) Fail("Gemini Live timed out. Start again to retry."); }, next.Token);
    }
    /// <summary>A typed request: starts a turn, connects, captures the screen (inline on Google) and sends text, hint and image.</summary>
    public override async Task Ask(string? text)
    {
        var turn = Begin();
        turn.Preparing = true;
        await Js.Await(Connect());
        if (Current != turn) return;
        var data = await Screen!.Update(Direct);
        if (Current != turn) return;
        if (Screen.Previous?.StartsWith(ScreenStream.Jpeg, StringComparison.Ordinal) != true) throw new InvalidDataException(
            "Gemini Live needs a JPEG screen frame.");
        Expect(turn, text);
        var hint = Observes ? await Js.Await(Observe(Screen.Previous)) : null;
        if (Current != turn) return;
        turn.Observed = true;
        turn.Preparing = false;
        foreach (var message in Wire.Text(!string.IsNullOrEmpty(hint) ? hint + "\n" + text : text ?? "", data ?? "")) Send(message);
    }
    // Only constrain the next tool call. A transcript never triggers input by itself.
    void Expect(Turn turn, string? raw)
    {
        if (turn.Rounds > 0 || raw == null) return;
        var text = Js.Trim(Regex.Replace(Js.Trim(raw), @"[.!?]+\z", ""));
        var step = StepRules.Local(text, cb.Language ?? "auto");
        turn.Builtin = step?.action == "scroll" || Regex.IsMatch(text, @"\Apress space\z", RegexOptions.IgnoreCase) ? step : null;
        var target = Regex.Match(text, @"\A(?:point (?:at|to)|highlight) (?:the )?([^\n\r\u2028\u2029]{1,120})\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        turn.Target = target.Success ? target.Groups[1].Value : null;
        if (turn.Target != null && Screen?.Previous != null)
            turn.Reading = FindLabel(Screen.Previous, turn.Target, turn, turn.Controller.Token);
    }
    // Transcript fragments refine the target on one frame. Read its words once per turn, so the cache ends with the turn.
    Task<Point?> FindLabel(string frame, string text, Turn turn, CancellationToken signal)
    {
        if (FindLabelOverride != null) return FindLabelOverride(frame, text, signal);
        if (turn.Ocr?.Frame != frame) turn.Ocr = (frame, ReadWords(frame, signal));
        var words = turn.Ocr!.Value.Words;
        return Then();
        async Task<Point?> Then() => await words is { } r ? Pointing.Match(r.List, text, r.Width, r.Height) : null;
    }
    Task<Pointing.Words?> ReadWords(string frame, CancellationToken signal) => ReadWordsOverride?.Invoke(frame, signal)
        ?? Pointing.ReadWords(frame, signal);

    /// <summary>
    /// Handles an event already read by GeminiWire: resumption, renewal, cost, speech and interruption, transcription (click target),
    /// answer text, tool calls and end of turn. Throws to end through Fail.
    /// </summary>
    internal async Task Receive(JsonObject e)
    {
        if (e["resume"] is JsonObject resume) handle = Truthy(resume["resumable"]) ? Str(resume["newHandle"]) : null;
        if (Truthy(e["renew"])) { renew = true; RenewIfIdle(); return; }
        if (e["cost"] is JsonValue cost && cost.TryGetValue<double>(out var dollars)) cb.Cost?.Invoke(dollars);
        if (Truthy(e["started"])) Speaking = true;
        // e.started || e.interrupted || e.cancelled?.some(...): cancelled is read only when both are false, and then a
        // value that is neither absent nor an array has no some() and fails the message.
        if (!Truthy(e["started"]) && !Truthy(e["interrupted"]) && e["cancelled"] is JsonNode listed
            && listed is not JsonArray) throw new InvalidDataException("e.cancelled?.some is not a function");
        if (Truthy(e["started"]) || Truthy(e["interrupted"]) || e["cancelled"] is JsonArray cancelled
            && cancelled.Any(id => Str(id) is string s && Current?.Pending?.Contains(s) == true))
        {
            Barge();
            return;
        }
        if (Truthy(e["spoken"]) && Streaming)
        {
            Speaking = false;
            if (Current == null) Begin();
        }
        var turn = Current;
        // Never let a frame, a greeting or a late response initiate desktop input.
        if (turn == null || turn.Preparing) return;
        if (Truthy(e["transcript"]) && Streaming)
        {
            // Google streams input transcription in fragments; OpenRouter sends it whole.
            // turn.heard = (turn.heard || "") + e.transcript: JavaScript concatenation of any value.
            turn.Heard = Direct ? (turn.Heard ?? "") + (e.ContainsKey("transcript") ? Js.ToText(e["transcript"]) : "undefined")
                : Str(e["transcript"]);
            Expect(turn, turn.Heard);
        }
        if (Truthy(e["delta"])) Delta(turn, e["delta"]);
        if (e["calls"] is JsonArray { Count: > 0 } calls) { await Execute(turn, calls); return; }
        // if (e.calls?.length): a non-array with a truthy length (a string, an object with length) reaches execute(),
        // whose calls.every() does not exist there: the message fails with that JavaScript error text.
        if (e["calls"] is JsonValue sv && sv.TryGetValue<string>(out var sc) && sc.Length > 0 || e["calls"] is JsonObject co
            && LocalServices.Truthy(co["length"])) throw new InvalidDataException("calls.every is not a function");
        if (Truthy(e["done"])) Done(turn);
    }
    // A piece of the answer text: shown, previewed once (the voice can outlast the transcript) and the deadline renewed.
    void Delta(Turn turn, JsonNode? delta)
    {
        turn.Reply += Js.ToText(delta);
        cb.Status(turn.Reply);
        // Audio playback can outlast the transcript by more than a second.
        if (!turn.Previewed && turn.Rounds == 0 && Js.Trim(turn.Reply).Length > 0)
        {
            turn.Previewed = true;
            cb.Preview?.Invoke(turn.Reply);
        }
        Deadline(turn);
    }
    // The model turn ended: the request ends too, unless tool calls are still running or a follow-up is coming.
    void Done(Turn turn)
    {
        // Native NON_BLOCKING tools close the originating model turn before generating a follow-up. The router folds the calls into
        // response.done.
        if (turn.ToolTurn) { turn.ToolTurn = false; return; }
        if (turn.Pending != null) return;
        turn.Controller.Cancel();
        Current = null;
        timer?.Cancel();
        cb.Done(Js.Trim(turn.Reply) is { Length: > 0 } reply ? reply : "Done");
        RenewIfIdle();
    }
    /// <summary>The answer's voice, when the live conversation is on (null otherwise).</summary>
    internal Action<byte[]>? Speak;
    /// <summary>Stops the voice that is playing (interruption or closing); null without the live conversation.</summary>
    internal Action? Hush;
    void Barge()
    {
        Hush?.Invoke();
        if (Current == null) return;
        Current.Controller.Cancel();
        Current = null;
        timer?.Cancel();
        cb.Cancel();
        cb.Done("Listening…");
    }
    /// <summary>Stops the turn and tells the bar; if there was a turn or speech, drops the session and reconnects if the microphone is on.</summary>
    public override void Interrupt()
    {
        Current?.Controller.Cancel();
        cb.Cancel();
        if (Current != null || Speaking)
        {
            Current = null;
            Speaking = false;
            handle = null;
            Disconnect();
            if (Streaming) _ = Catch(Connect(), Fail);
        }
    }
    /// <summary>Closing: the voice and the turn stop before the client counts as closed.</summary>
    protected override void Closing()
    {
        Hush?.Invoke();
        Current?.Controller.Cancel();
    }
    /// <summary>Forgets the turn, disconnects the session and discards the resumption handle.</summary>
    protected override void Release()
    {
        Current = null;
        Disconnect();
        handle = null;
    }
    /// <inheritdoc/>
    protected override void Report(string message) => cb.Error(message);
}
