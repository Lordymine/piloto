// The model connection: one live client per connection, created on demand, with the same callbacks for every
// provider; the saved connection (preferences.json) and its keys; the settings handlers that change it.
using System.Text.Json.Nodes;
using Piloto.App;
using Piloto.Bar;
using Piloto.Infrastructure;
using Piloto.Models;
using Piloto.Voice;
namespace Piloto.Connection;

/// <summary>A model offered by a connection in Settings.</summary>
internal sealed record ModelChoice(string Id, bool Audio, (string Id, string? Name)[]? Tiers = null);

/// <summary>
/// The bar's model connection: which provider is active (<see cref="Provider"/>), that connection's live client
/// (<see cref="Client"/>, created on demand by <see cref="Connect()"/> and closed by <see cref="StopChat"/>),
/// whether a turn is running (<see cref="Busy"/>), the keys the connection and the cloud transcriber share, and the
/// settings handlers (save, account models, gateway models).
/// </summary>
/// <remarks>
/// The client's request callbacks (frames, guard, actions, answers, errors) belong to the request and are bound by the
/// bar's <c>BindRequest</c>; the connection only defines what depends on the provider and the saved settings.
/// </remarks>
internal sealed partial class ConnectionService : PilotService
{
    ILiveClient? client;
    ChatCallbacks? callbacks;
    string? selectedModel;
    CancellationTokenSource turn = new();
    CodexServer? auth;
    Voice.LiveSpeaker? speaker;
    readonly System.Windows.Forms.Timer idle = new() { Interval = IdleMilliseconds(DefaultIdleMinutes) };

    /// <summary>True while the Realtime voice is playing (the microphone's echo gate reads it).</summary>
    internal bool SpeakerPlaying => speaker?.Playing == true;

    /// <summary>Creates the connection service (nothing connects until a request needs it).</summary>
    internal ConnectionService(PilotServices services) : base(services)
    {
        idle.Tick += (_, _) => Actions.IdleClose();
    }

    /// <summary>Provider ids (Providers) in the order of the connection list.</summary>
    internal static readonly string[] ProviderIds =
        ["chatgpt", "openrouter", "vercel", "custom", "ollama", "studio", "minicpm", "gemini", "routerlive", "api"];

    /// <summary>The active provider: ChatGPT when nothing is configured (<c>Configured()</c> still blocks requests); empty
    /// after a failed activation, so no request reaches another provider. Tests set it directly.</summary>
    internal string Provider { get; set; } = "chatgpt";

    /// <summary>The connection's live client, or null.</summary>
    internal ILiveClient? Client => client;

    /// <summary>Tests inject a fake client with the same callbacks (it always answers on its own).</summary>
    internal Func<ChatCallbacks, ILiveClient>? LiveFactory { get; set; }

    /// <summary>A live turn is running (set by the turn's status and continuations, cleared at the end).</summary>
    internal bool Busy { get; set; }

    /// <summary>The voice handler is preparing a client (voiceReady), or the live conversation is connecting.</summary>
    internal bool Connecting { get; set; }

    /// <summary>The model a client reported, or null.</summary>
    internal string? SelectedModel => selectedModel;

    /// <summary>The control names go with every observed image (the "shareControls" setting).</summary>
    internal bool ShareHints { get; private set; }

    /// <summary>whisperServer was a preview preference that no setting writes any more: always false.</summary>
    internal bool ServerSpeech { get; private set; }

    /// <summary>The MiniCPM connection (its voice and caption handler).</summary>
    internal bool UsesMiniCpm { get; private set; }

    /// <summary>The OpenRouter catalog the settings window loaded last (for the audio flag on save).</summary>
    internal Providers.RouterModel[]? RouterList { get; set; }

    /// <summary>The token of the turn in progress; <see cref="CancelTurn"/> replaces it.</summary>
    internal CancellationToken Turn => turn.Token;

    /// <summary>Cancels the turn in progress (its batch and the guard) and starts a new one.</summary>
    internal void CancelTurn() { turn.Cancel(); turn = new(); }

    /// <summary>ChatGPT via Codex.</summary>
    internal bool CodexSelected => Provider == "chatgpt";

    /// <summary>A Chat Completions gateway (OpenRouter, Vercel, custom).</summary>
    internal bool GatewaySelected => Provider is "openrouter" or "vercel" or "custom";

    /// <summary>Gemini Live (Google or OpenRouter).</summary>
    internal bool GeminiSelected => Provider is "gemini" or "routerlive";

    /// <summary>A connection is configured: a saved provider or an available key.</summary>
    internal bool Configured() => Str(Config["provider"]) != null || Providers.AvailableKey(Config, Providers.ProcessEnv()) != null;

    /// <summary>The default minutes a connection stays warm after its last request.</summary>
    internal const int DefaultIdleMinutes = 5;
    /// <summary>The idle timeout of some minutes (clamped to 1–60), in milliseconds.</summary>
    internal static int IdleMilliseconds(int minutes) => Math.Clamp(minutes, 1, 60) * 60_000;
    /// <summary>The minutes chosen in the settings (the default when absent or invalid).</summary>
    internal int IdleMinutes => Config["idleMinutes"] is System.Text.Json.Nodes.JsonValue v
        && v.TryGetValue<int>(out var n) ? Math.Clamp(n, 1, 60) : DefaultIdleMinutes;
    /// <summary>Starts (or restarts) the idle timer with the chosen timeout: an idle connection closes after it, so a
    /// longer one keeps the conversation thread warm between requests.</summary>
    internal void StartIdle() { idle.Interval = IdleMilliseconds(IdleMinutes); idle.Stop(); idle.Start(); }
    /// <summary>A new timeout applies at once while the timer is running.</summary>
    internal void RestartIdle() { if (idle.Enabled) StartIdle(); }

    /// <summary>Stops the idle timer.</summary>
    internal void StopIdle() => idle.Stop();

    /// <summary>The tray tooltip while listening.</summary>
    internal string ListeningTip() => GeminiSelected || Provider == "minicpm" ? Tr("Piloto · Sharing screen and microphone")
        : Tr("Piloto · Listening");

    /// <summary>Loads the saved connection at startup (or an empty, isolated one in tests) and restores the cloud transcriber.</summary>
    internal void Load()
    {
        if (PilotContext.Isolated)
        {
            // Nothing real: an empty temporary preferences file, no saved keys, no Groq, no automatic listening.
            Context.PreferencesFile = new Preferences(
                Path.Combine(Path.GetTempPath(), "piloto-test-" + Guid.NewGuid().ToString("N") + ".json"));
            Providers.IsolatedEnv = [];
            // No real account, local service or remote catalog: discovery sees nothing running.
            Context.LocalServices = new LocalServices((_, _) =>
                Task.FromException<HttpResponseMessage>(new HttpRequestException("fetch failed")));
            ChatRequests.LoopbackOnly = true;
            CloudSpeech.Key = "";
            CloudSpeech.GeminiKey = GeminiKey;
            Context.Config = new JsonObject { ["onboarded"] = true };
            return;
        }
        Context.Config = Context.PreferencesFile.Load();
        // The theme preference (light, dark or system) applies before any window is drawn.
        BarStyle.SetPreference(Str(Config["theme"]));
        // The optional Groq key restores on its own: its failure never changes the connection.
        try
        {
            if (Str(Config["groqSecret"]) is { Length: > 0 } groq
                && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GROQ_API_KEY")))
                CloudSpeech.Key = Context.KeyStore.Decrypt(Convert.FromBase64String(groq));
        }
        catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or FormatException) { CloudSpeech.Key = ""; }
        // The Gemini transcriber reads the key of the Gemini Live connection on use (environment, then geminiSecret).
        CloudSpeech.GeminiKey = GeminiKey;
        try
        {
            if (Configured()) Activate(Config);
            var choice = CloudVoiceChoice(Config);
            if (choice.Length > 0 && CloudVoiceEligible(Provider, True(Config["localVoice"]), Context.Language) && CloudKeyUsable(choice)
                && Bar.CloudAvailable) Voice.SetCloud(true, choice);
        }
        catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or FormatException or InvalidOperationException
            or ArgumentException)
        {
            // No request may reach a provider other than the saved one.
            StopChat(); Provider = "";
            Status = Tr("Choose a connection in Settings and save before sharing your screen.");
        }
    }

    /// <summary>The cloudVoice preference: "groq", "gemini" or "" (local). Files in the old format only had groq: true.</summary>
    internal static string CloudVoiceChoice(JsonObject saved) => Str(saved["cloudVoice"]) switch
    {
        "groq" => "groq",
        "gemini" => "gemini",
        null when True(saved["groq"]) => "groq",
        _ => "",
    };

    /// <summary>The Gemini Live connection's key, shared by the transcriber: GEMINI_API_KEY first, then geminiSecret.</summary>
    internal string GeminiKey()
    {
        try { return Providers.ReadKey("gemini", Config, Context.KeyStore, Providers.ProcessEnv()) ?? ""; }
        catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or FormatException) { return ""; }
    }

    /// <summary>The chosen cloud transcriber has a usable key.</summary>
    internal bool CloudKeyUsable(string provider) => provider == "gemini" ? CloudSpeech.Usable(GeminiKey())
        : CloudSpeech.Usable(CloudSpeech.Key);

    /// <summary>The connection of a preferences file: the saved one; only a file without any falls back to a provider with a key.</summary>
    internal static string ChosenProvider(JsonObject saved, IReadOnlyDictionary<string, string?> env) =>
        Str(saved["provider"]) ?? Providers.AvailableKey(saved, env) ?? "chatgpt";

    /// <summary>Cloud transcription (Groq or Gemini) only on remote Whisper connections; local models
    /// keep voice here. The whole route: the language also needs a Whisper model, since the wake-word path
    /// transcribes.</summary>
    internal static bool CloudVoiceEligible(string provider, bool localVoice, string language) =>
        CloudVoiceEligible(provider, localVoice) && Languages.Token(Languages.Code(language)) != null;

    /// <summary>The cloud also transcribes direct voice (without the wake word) on connections that already
    /// send data to the cloud; local-only routes (Ollama, Studio) never send audio out.</summary>
    internal static bool CloudVoiceEligible(string provider, bool localVoice) =>
        provider is "vercel" or "custom" || provider == "chatgpt" && localVoice;

    /// <summary>Saves the Groq key in the same DPAPI store as the provider keys.</summary>
    internal void SaveGroqKey(string key)
    {
        if (!Context.KeyStore.IsEncryptionAvailable()) throw new InvalidOperationException(
            Tr("Windows key store unavailable. Set GROQ_API_KEY."));
        var next = (JsonObject)Config.DeepClone();
        next["groqSecret"] = Convert.ToBase64String(Context.KeyStore.Encrypt(key));
        Context.PreferencesFile.Save(next);
        Context.Config = next;
    }

    /// <summary>A Gemini key typed in Voice goes to the same slot as the Gemini Live connection (geminiSecret, DPAPI),
    /// so both stay the same; the selected connection does not change.</summary>
    internal void SaveGeminiKey(string key)
    {
        if (GeminiKeyProblem(key) is string problem) throw new InvalidOperationException(problem);
        if (!Context.KeyStore.IsEncryptionAvailable()) throw new InvalidOperationException(
            Tr("Windows key store unavailable. Set GEMINI_API_KEY."));
        var next = (JsonObject)Config.DeepClone();
        next["geminiSecret"] = Convert.ToBase64String(Context.KeyStore.Encrypt(key));
        Context.PreferencesFile.Save(next);
        Context.Config = next;
    }

    /// <summary>The key mix-ups the Gemini connection refuses (Providers.SaveConfig), in Voice's words (interface language).</summary>
    internal static string? GeminiKeyProblem(string key) =>
        key.StartsWith("sk-", StringComparison.Ordinal) || System.Text.RegularExpressions.Regex.IsMatch(key, "^vck[_-]")
            ? Tr("Use a Gemini key created in Google AI Studio.") : null;

    /// <summary>Builds the live connection from the saved settings. The local services check comes before saving.</summary>
    internal void Activate(JsonObject saved)
    {
        // No remote request may use another provider while this one is not active.
        StopChat(); Provider = "";
        var env = Providers.ProcessEnv();
        // The provider: the saved choice, else a provider with a key, else ChatGPT.
        string id = ChosenProvider(saved, env);
        int index = Array.IndexOf(ProviderIds, id);
        if (index < 0) throw new InvalidOperationException(Tr("Unknown connection."));
        string model = Providers.ModelSettings(saved, env).GetValueOrDefault(id, "");
        // The key is read by Connect() on use: an unreadable key fails the request, never the save.
        string lang = Languages.Code(Str(saved["language"]) ?? Context.Language);
        string root = index switch { 1 => OpenRouter.Root, 2 => Vercel.Root, 3 => GatewayUrl.Normalize(Str(saved["customBaseUrl"])),
            _ => "" };
        bool rt = index == 9;
        bool vision = index is 4 or 5;
        StopChat(); Context.Language = lang;
        Provider = id; UsesMiniCpm = index == 6;
        // whisperServer was a preview preference no setting writes any more: the transcriber is the built-in Whisper or the cloud alone.
        ServerSpeech = false;
        ShareHints = index != 6 && True(saved["shareControls"]);
        if (vision || ServerSpeech || UsesMiniCpm || rt) Bar.CloudOn = false;
        Bar.CloudAvailable = !ServerSpeech && !UsesMiniCpm && !rt;
        Bar.VisionLabel = Tr(rt ? "Vision • send the screen to the OpenAI API"
            : GeminiSelected ? "Vision • screen per turn to Gemini Live"
            : UsesMiniCpm ? "MiniCPM • one image per second" : vision ? "Vision • process the screen in the local model"
            : !GatewaySelected ? "Vision • send the screen to GPT before and after actions"
            : "Vision • send the screen to the provider every turn");
        Status = rt ? model + " • OpenAI Realtime" : GeminiSelected ? model + " • Gemini Live"
            : UsesMiniCpm ? Tr("MiniCPM • local captions")
            : vision ? model + " • local" : !GatewaySelected ? "ChatGPT via Codex" : model + " • " + root;
    }

    /// <summary>The page where a provider's key is created, by its index in <see cref="ProviderIds"/>.</summary>
    internal static string? KeyPage(int index) => index switch
    {
        1 or 8 => "https://openrouter.ai/settings/keys",
        2 => "https://vercel.com/d?to=%2F%5Bteam%5D%2F%7E%2Fai-gateway%2Fapi-keys&title=AI+Gateway+API+Keys",
        7 => "https://aistudio.google.com/apikey",
        9 => "https://platform.openai.com/api-keys",
        _ => null
    };

    /// <summary>Closes and discards the live client — Stop, idleness and a new connection end the session.</summary>
    internal void StopChat()
    {
        // The microphone feeding this client stops with it.
        Voice.StopClientVoice();
        // An agent goal ends with its connection (also on a spoken "cancelar"): its time limit never reaches a later
        // request.
        Agent.EndGoal();
        // Stop also ends the batch the client is running.
        CancelTurn();
        CloseSubagents();
        var old = client;
        client = null; callbacks = null; Busy = false; selectedModel = null; Connecting = false; Voice.InvalidateAttempt();
        Actions.DisarmWatch();
        Actions.ClearModelFrames();
        speaker?.Dispose();
        speaker = null;
        old?.Close();
        Conversation.DetachGeminiVoice();
    }

    /// <summary>
    /// Forgets the kept ChatGPT thread (a new conversation): the next connection starts a new one. True when a
    /// thread was kept.
    /// </summary>
    internal bool ClearThread()
    {
        if (Str(Config["threadId"]) == null && Str(Config["threadModel"]) == null) return false;
        var next = (JsonObject)Config.DeepClone();
        next.Remove("threadId"); next.Remove("threadModel"); next.Remove("threadVersion");
        Context.PreferencesFile.Save(next);
        Context.Config = next;
        return true;
    }

    /// <summary>The kept ChatGPT thread (its model, id and app version), or null.</summary>
    internal KeptThread? CurrentThread() =>
        Str(Config["threadModel"]) is string model && Str(Config["threadId"]) is string id
            ? new KeptThread(model, id, Str(Config["threadVersion"]) ?? "") : null;

    /// <summary>The ChatGPT threads left behind, newest first (the preferences' threadHistory).</summary>
    internal JsonArray Threads() => Config["threadHistory"] as JsonArray ?? [];

    /// <summary>Keeps the current thread in the history and forgets it: the next connection starts a new one.</summary>
    internal void NewThread()
    {
        var history = CurrentThread() is { } kept ? ThreadHistory.Add(Threads(), kept, DateTimeOffset.Now) : Threads();
        SaveThreads(null, history);
        StopChat();
    }

    /// <summary>Resumes the thread at the position of the history (the current one takes its place), or does nothing.</summary>
    internal void ResumeThread(int index)
    {
        if (ThreadHistory.Get(Threads(), index) is not { } chosen) return;
        var history = ThreadHistory.Remove(Threads(), chosen.Id);
        if (CurrentThread() is { } current && current.Id != chosen.Id)
            history = ThreadHistory.Add(history, current, DateTimeOffset.Now);
        SaveThreads(chosen, history);
        StopChat();
    }

    // The current thread and the history together, saved: null starts a new thread.
    void SaveThreads(KeptThread? current, JsonArray history)
    {
        var next = (JsonObject)Config.DeepClone();
        if (current is { } kept)
        { next["threadModel"] = kept.Model; next["threadId"] = kept.Id; next["threadVersion"] = kept.Version; }
        else { next.Remove("threadModel"); next.Remove("threadId"); next.Remove("threadVersion"); }
        next["threadHistory"] = history;
        Context.PreferencesFile.Save(next);
        Context.Config = next;
    }

    /// <summary>case "reconnect": if ($("settings").hidden) openSettings(null, true)</summary>
    internal void Reconnect() { if (!Window.SettingsOpen && !Context.Disposed) Window.OpenSettings(reconnect: true); }

    /// <summary>Warms up the local CLI while typing. No microphone, frame or prompt is sent.</summary>
    internal void Warm()
    {
        if (Window.SettingsOpen) return;
        if (!Configured() || Provider != "chatgpt" || client != null || Busy || Actions.Source != null || Voice.Listening) return;
        try
        {
            var candidate = Connect(out var cb);
            var report = cb.Error;
            cb.Error = message =>
            {
                if (Busy || Actions.Source != null || Voice.Listening) report(message);
                else if (client == candidate)
                {
                    client = null; callbacks = null;
                    if (System.Text.RegularExpressions.Regex.IsMatch(message,
                        "Sign in with ChatGPT|available ChatGPT vision model|Codex CLI")) Post(Reconnect);
                }
            };
            idle.Stop(); idle.Start();
        }
        catch (Exception e) { if (e.Message.Contains("Codex CLI")) Post(Reconnect); }
    }

    /// <summary>Sends a request to a live client: errors make the client fail, and it stops with its message.</summary>
    internal async Task AskLive(string text, Piloto.Agent.PausedTask? resume = null)
    {
        var live = Connect();
        // A fact remembered since this client was created still reaches the next request.
        if (callbacks != null)
        {
            callbacks.Memory = Piloto.Infrastructure.Memory.Shared.Prompt(request: text);
            callbacks.Skills = Piloto.Infrastructure.Skills.Shared.Prompt();
            callbacks.Recap = Piloto.Infrastructure.ConversationLog.Shared.Prompt();
        }
        int mine = Actions.Commands;
        // A typed request is a goal (agent mode); it ends with Finish, Stop or a newer request.
        Agent.BeginGoal(text, resume);
        // An agent goal watches for a takeover from its start, also while the connection is being set up;
        // the client's own Arm() replaces this monitor later. Without agent mode, only the client arms it.
        if (Agent.Goal != null) Actions.ArmWatch(followSource: false, barCounts: false, Turn);
        try { await live.Ask(resume?.Prompt ?? text); }
        // A rejection of a request that a newer command already replaced stays quiet.
        catch (Exception e) { if (mine == Actions.Commands && live == client) live.Fail(e.Message); }
    }

    /// <summary>Closes a sign-in in progress (the window closes).</summary>
    protected override void OnStop() => auth?.Close("Sign-in cancelled.");

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing) idle.Dispose();
        base.Dispose(disposing);
    }
}
