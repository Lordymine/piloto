// The callbacks a chat client receives and its request function.
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Agent;
using Piloto.Local;
namespace Piloto.Models;

/// <summary>
/// The object of callbacks and options the connection passes to a chat client (ChatClient, gateways,
/// Subscription, LocalVision, MiniCPM): what to show in the bar, how to capture the screen, run steps and observe.
/// </summary>
/// <remarks>Built by ConnectionService and ActionService; the clients call the callbacks on the UI thread.</remarks>
/// <summary>
/// A ChatGPT thread kept between requests: the model it belongs to, its id and the app version that created it (a
/// resumed thread keeps the tools of that version, so another version starts a new one).
/// </summary>
internal sealed record KeptThread(string Model, string Id, string Version);

internal sealed class ChatCallbacks
{
    /// <summary>The id of the chosen model ("" when the client picks the first available one).</summary>
    internal string Model = "";
    internal Func<LiveWriting>? StartWriting;
    internal Func<LiveDrawing>? StartDrawing, StartInteraction;
    internal Func<string, Task<bool>>? InteractionResult;
    /// <summary>The reasoning effort of the model ("low", "medium" or "high"), chosen in the Agent settings.</summary>
    internal string Effort = "low";
    /// <summary>The effort name accepted: low, medium or high (anything else is low).</summary>
    internal static string NormalizeEffort(string? value) => value is "medium" or "high" ? value : "low";
    /// <summary>The user's preferences appended to the system prompt.</summary>
    internal string Preferences = "";
    /// <summary>The memory of earlier sessions appended to the system prompt (see <see cref="Piloto.Infrastructure.Memory"/>).</summary>
    internal string Memory = "";
    /// <summary>The user's skills (markdown instructions from the skills folder).</summary>
    internal string Skills = "";
    /// <summary>The recap of the last exchanges of the app (see <see cref="Piloto.Infrastructure.ConversationLog"/>).</summary>
    internal string Recap = "";
    /// <summary>Whether the ChatGPT thread is kept between requests and app restarts (the "persistentThread" preference).</summary>
    internal bool PersistentThread;
    /// <summary>
    /// The kept thread (the model it was started with, its id and the app version that created it), read when a client
    /// connects; null when nothing is kept.
    /// </summary>
    internal Func<KeptThread?>? LoadThread;
    /// <summary>Saves the kept thread (null clears it, for example when a resume is refused).</summary>
    internal Action<KeptThread?>? SaveThread;
    /// <summary>
    /// The date and time line of the prompt: local time with the zone id, unambiguous in any language (the model
    /// has no clock of its own).
    /// </summary>
    internal static string Clock(DateTimeOffset now, string zone) => $"Current date and time: {now:yyyy-MM-dd HH:mm} ({zone}).";
    /// <summary>Preferences, memory, skills and the conversation recap together, as the clients append them to their instructions.</summary>
    internal string PromptContext => string.Join("\n", new[] { Preferences, Memory, Skills, Recap }.Where(s => s.Length > 0));
    /// <summary>The speech language (code or "auto"); null is the same as "auto".</summary>
    internal string? Language;
    /// <summary>The base URL of the custom gateway (CustomGatewayClient); null in the others.</summary>
    internal string? BaseUrl;
    /// <summary>Whether the OpenRouter model accepts audio (without it, the OpenRouter VoiceReady fails).</summary>
    internal bool AudioEnabled;
    /// <summary>The local speech commands; created on demand by the clients that use them.</summary>
    internal LocalCommands? Shortcuts;
    /// <summary>Arms the bar for a new step (called before capturing and thinking).</summary>
    internal Action Arm = () => { };
    /// <summary>Shows a status text in the bar (also the partial text of the answer).</summary>
    internal Action<string> Status = _ => { };
    /// <summary>Ends the turn showing the final answer.</summary>
    internal Action<string> Done = _ => { };
    /// <summary>Shows a client error (the Report of LiveClientBase).</summary>
    internal Action<string> Error = _ => { };
    /// <summary>The turn was interrupted: the bar clears the working state.</summary>
    internal Action Cancel = () => { };
    /// <summary>Plays a chunk of the model's voice (24 kHz 16-bit mono PCM); null when the connection answers in text only.</summary>
    internal Action<byte[]>? Speak;
    /// <summary>Stops the voice playing (interruption, close); null with <see cref="Speak"/>.</summary>
    internal Action? Hush;
    /// <summary>Called near the end of speech so the bar hides before the capture; null if there is none.</summary>
    internal Action? Prepare;
    /// <summary>Captures the screen as an image data URL; null when there is no capture.</summary>
    internal Func<Task<string?>> Frame = () => Task.FromResult<string?>(null);
    /// <summary>Runs the validated steps on the desktop (the bool marks a local command) and returns the result text.</summary>
    internal Func<Step[], bool, Task<string>> Act = (_, _) => Task.FromResult("");
    /// <summary>Observes the capture (the data URL) and returns a text hint for the model; null when off.</summary>
    internal Func<string, Task<string>>? Observe;
    /// <summary>Tries voice pointing (an on-screen label) for the text; true when handled; null if there is none.</summary>
    internal Func<string, Task<bool>>? Point;
    // The connection also passes these: the provider id, frame(background), observe(frame, share), preview and cost.
    /// <summary>The connection's provider id (for example "studio" or "ollama" in local vision).</summary>
    internal string Provider = "";
    /// <summary>frame(background): the capture that can be taken in the background (Gemini, MiniCPM); null uses Frame.</summary>
    internal Func<bool, Task<string?>>? FrameWith;
    /// <summary>observe(frame, share): the observation with a sharing option (Gemini); null uses Observe.</summary>
    internal Func<string?, bool, Task<string>>? ObserveWith;
    /// <summary>preview: receives the partial text of the spoken answer (Gemini); null if there is none.</summary>
    internal Action<string>? Preview;
    /// <summary>cost: receives the session cost in dollars; null if there is none.</summary>
    internal Action<double>? Cost;
    // Subscription only: ChatGPT model selection, Fast tier, local Whisper and its request function.
    /// <summary>The requested speed tier (ChatGPT fast mode); null without it.</summary>
    internal string? Speed;
    /// <summary>Whether voice is transcribed locally (Whisper) instead of going to the model as audio.</summary>
    internal bool LocalVoice;
    /// <summary>The app's built-in Whisper (PCM16 mono 16 kHz, language) when no whisper-server responds.</summary>
    internal Func<byte[], string, CancellationToken, Task<string>>? BuiltInWhisper;
    /// <summary>Cloud transcription (Groq or Gemini, PCM16 mono 16 kHz) when the user chooses it; it wins over local Whisper.</summary>
    internal Func<byte[], string, CancellationToken, Task<string>>? CloudTranscribe;
    /// <summary>The name of the cloud transcriber for the status line ("Google Gemini" or "Groq"); null with local Whisper.</summary>
    internal string? CloudName;
    /// <summary>The status while speech becomes text: says it is local; with a cloud transcriber, the transcriber is named.</summary>
    internal string TranscribingStatus => CloudTranscribe != null && CloudName != null
        ? Piloto.Infrastructure.I18n.Tr("Transcribing with {name}…", new Dictionary<string, string> { ["name"] = CloudName })
        : "Transcribing locally…";
    /// <summary>Receives the id of the model actually chosen (Subscription, after the catalog); null if there is none.</summary>
    internal Action<string>? Selected;
    /// <summary>The HTTP function to use (tests and isolated runs); null uses ChatRequests.Fetch.</summary>
    internal ChatRequest? Request;
    // Agent mode. Empty instructions keep the default client unchanged (tests, Gemini, Realtime). Rounds is the
    // per-turn tool limit (20 by default); Plan receives the optional plan field of each call.
    /// <summary>The agent-mode instructions appended to the prompt; "" leaves the client in the default mode.</summary>
    internal string AgentPrompt = "";
    /// <summary>The limit of tool rounds per turn (20 by default; higher in agent mode).</summary>
    internal int Rounds = 20;
    /// <summary>Receives the optional <c>plan</c> field of each call in agent mode; null if there is none.</summary>
    internal Action<JsonNode?>? Plan;
    /// <summary>Whether agent mode is on (there is an <c>AgentPrompt</c>).</summary>
    internal bool Agent => AgentPrompt.Length > 0;
    /// <summary>The system prompt suffix: "\n" + AgentPrompt in agent mode, otherwise "".</summary>
    internal string AgentSuffix => Agent ? "\n" + AgentPrompt : "";
    /// <summary>The "desktop" tool offered to the model: extended by AgentGoal in agent mode; a sub-agent replaces it.</summary>
    internal JsonObject? ToolOverride;
    /// <summary>The "desktop" tool offered to the model: extended by AgentGoal in agent mode.</summary>
    internal JsonObject Tool => ToolOverride ?? (Agent ? AgentGoal.Tool(DesktopCommands.DesktopTool) : DesktopCommands.DesktopTool);
}

/// <summary>
/// The chat request function: fetch with redirect "error". Production uses ChatRequests.Fetch; the
/// tests inject a fake one.
/// </summary>
internal delegate Task<HttpResponseMessage> ChatRequest(string url, HttpMethod method, IReadOnlyDictionary<string, string>? headers,
    HttpContent? body, string redirect, CancellationToken ct);

/// <summary>fetch(url, { redirect: "error" }): a redirect fails the request instead of being followed.</summary>
internal static class ChatRequests
{
    /// <summary>The headers undici adds when the caller does not set them.</summary>
    internal static void NodeHeaders(HttpRequestMessage request)
    {
        foreach (var (k, v) in new[] { ("accept", "*/*"), ("accept-language", "*"), ("sec-fetch-mode", "cors"), ("user-agent", "node") })
            if (!request.Headers.Contains(k)) request.Headers.TryAddWithoutValidation(k, v);
    }
    /// <summary>Isolated test runs: only loopback servers are allowed; other targets fail with "fetch failed".</summary>
    internal static bool LoopbackOnly;
    // Node fetch ignores the system proxy.
    static readonly HttpClient Client =
        new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false,
        AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = Timeout.InfiniteTimeSpan };
    /// <summary>
    /// The production ChatRequest: HttpClient with no proxy, no cookies and no redirects; network failures and redirects
    /// become HttpRequestException("fetch failed"), as in Node's fetch. Returns the response as soon as the headers arrive.
    /// </summary>
    internal static async Task<HttpResponseMessage> Fetch(string url, HttpMethod method, IReadOnlyDictionary<string, string>? headers,
        HttpContent? body, string redirect, CancellationToken ct)
    {
        // Isolated test launches reach only loopback servers of their own.
        if (LoopbackOnly && !(Uri.TryCreate(url, UriKind.Absolute, out var target) && target.IsLoopback)) throw new HttpRequestException(
            "fetch failed");
        using var request = new HttpRequestMessage(method, url) { Content = body };
        foreach (var (k, v) in headers ?? new Dictionary<string, string>())
            if (!k.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)) request.Headers.TryAddWithoutValidation(k, v);
            else if (body != null) body.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(v);
        NodeHeaders(request);
        HttpResponseMessage response;
        // fetch() rejects network failures with TypeError("fetch failed").
        try { response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct); }
        // The cause is kept (the message is not): the client retries only a lost connection, never a redirect refusal.
        catch (HttpRequestException e) { ct.ThrowIfCancellationRequested(); throw new HttpRequestException("fetch failed", e); }
        // redirect: "error" fails only on redirect statuses; 304 is a normal response.
        if (redirect == "error" && (int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
        {
            response.Dispose();
            throw new HttpRequestException("fetch failed");
        }
        return response;
    }
}

/// <summary>The surface used by every live client. Every client derives from LiveClientBase.</summary>
internal interface ILiveClient
{
    /// <summary>A typed request (or the text of a spoken one).</summary>
    Task Ask(string? text);
    /// <summary>A block of microphone audio (PCM16 mono, 20 ms) at <c>Rate</c>.</summary>
    void Audio(byte[] data);
    /// <summary>Stops the current turn; the client stays open.</summary>
    void Interrupt();
    /// <summary>Closes the client and releases its resources.</summary>
    void Close();
    /// <summary>Closes the client and shows the error message (nothing if already closed).</summary>
    void Fail(string message);
    /// <summary>Completes when the client can receive voice; fails with the reason.</summary>
    Task VoiceReady();
    /// <summary>The microphone rate in Hz the client expects.</summary>
    int Rate { get; }
}
