// Connect: one live client per connection, created on demand, with the same callbacks for every provider (part of
// ConnectionService).
using System.Text.Json.Nodes;
using Piloto.Agent;
using Piloto.App;
using Piloto.Conversation;
using Piloto.Infrastructure;
using Piloto.Models;
using Piloto.Settings;
using Piloto.Voice;
namespace Piloto.Connection;

internal sealed partial class ConnectionService
{
    /// <summary>The connection's live client, created on demand.</summary>
    internal ILiveClient Connect() => Connect(out _);

    /// <summary>The connection's live client, with the callbacks the client was created with.</summary>
    internal ILiveClient Connect(out ChatCallbacks callbacks)
    {
        if (!Configured() || Provider.Length == 0) throw new InvalidOperationException(
            Tr("Choose a connection in Settings and save before sharing your screen."));
        idle.Stop();
        if (client is { } existing) { callbacks = this.callbacks!; return existing; }
        // Isolated tests never reach a real provider: they must install a fake client.
        if (PilotContext.Isolated && LiveFactory == null) throw new InvalidOperationException(
            "Isolated launch without a fake live client.");
        var env = Providers.ProcessEnv();
        var mode = Provider;
        var key = Providers.ReadKey(mode, Config, Context.KeyStore, env) ?? "";
        if (mode == "vercel" && key.Length == 0) throw new InvalidOperationException(Tr("Add your Vercel AI Gateway API key in Settings."));
        if (mode == "openrouter" && key.Length == 0) throw new InvalidOperationException(Tr("Add your OpenRouter API key in Settings."));
        if (mode == "api" && key.Length == 0) throw new InvalidOperationException(
            Tr("Add an OpenAI API key in Settings for voice and screen requests."));
        ILiveClient? created = null;
        // Agent mode on the clients that replan after every tool result.
        bool agent = Agent.AgentMode && AgentService.AgentClient(mode);
        // In agent mode the control hints go with every image by default (Preferences "agentControls"), with the
        // agent's extra roles and up to 80 items; private names are still kept out.
        // The spoken mode of the Gemini Live connection gets them too, so it hits the right toolbar button.
        bool agentHints = (agent || mode == "gemini" && Conversation.LiveConversationOn) && Agent.AgentControls;
        // Every callback belongs to this connection: once it is closed or replaced, it does nothing.
        bool Live() => created is not null && ReferenceEquals(created, client);
        var cb = NewCallbacks(mode, env, Live, agent);
        // The Realtime connection speaks through the speaker (and is heard while it plays); isolated runs never open audio.
        if (mode == "api" && !PilotContext.Isolated)
        {
            speaker?.Dispose();
            speaker = new Voice.LiveSpeaker();
            var output = speaker;
            cb.Speak = pcm => { if (ReferenceEquals(speaker, output)) output.Play(pcm); };
            cb.Hush = () => { if (ReferenceEquals(speaker, output)) output.Flush(); };
        }
        // The request's own callbacks: frames, guard, actions, answers, errors (a closed client never acts).
        Actions.BindRequest(cb, Live, () => created!, mode, agent, agentHints);
        created = NewClient(mode, key, cb);
        this.callbacks = callbacks = cb;
        Conversation.AttachGeminiVoice(created, mode);
        return client = created;
    }

    // The connection's part of the callbacks: provider, model, voice route, language, preferences and the agent's limits.
    ChatCallbacks NewCallbacks(string mode, IReadOnlyDictionary<string, string?> env, Func<bool> live, bool agent) => new()
    {
        Provider = mode,
        Effort = ChatCallbacks.NormalizeEffort(Str(Config["reasoningEffort"])),
        // "default" stands for the account default.
        Model = Providers.ModelSettings(Config, env).GetValueOrDefault(mode, "") is var chosen && mode == "chatgpt"
            && chosen == "default" ? "" : chosen,
        Selected = model => { if (live()) selectedModel = model; },
        BaseUrl = mode == "custom" ? Str(Config["customBaseUrl"]) : null,
        Speed = Str(Config["speed"]),
        AudioEnabled = True(Config["routerAudio"]),
        LocalVoice = mode == "chatgpt" && True(Config["localVoice"]),
        // The cloud (Groq or Gemini) transcribes the client's voice when the user turned it on (same filter
        // as local Whisper). A clip without 0.5 s of speech is not uploaded; the router falls back to the
        // other provider, then to the built-in Whisper.
        CloudTranscribe = Voice.CloudVoice ? Voice.CloudTranscriber(Voice.CloudChoice, Context.Language) : null,
        CloudName = Voice.CloudVoice ? (Voice.CloudChoice == "gemini" ? "Google Gemini" : "Groq") : null,
        // The built-in Whisper model, when present and the language has a Whisper token.
        BuiltInWhisper = File.Exists(SetupGuide.WhisperPath) && Languages.Token(Context.Language) is string token
            ? async (pcm, _, ct) => LocalServices.Cleaned(await VoiceInput.Decode(Audio.Floats(pcm), ct, token)) : null,
        Language = Context.Language,
        Preferences = string.Join("\n", new[] { Languages.Instructions(Context.Language), Str(Config["preferences"]) ?? "",
            mode == "gemini" && Conversation.LiveConversationOn ? ConversationService.GeminiVoicePrompt : "",
            ChatCallbacks.Clock(DateTimeOffset.Now, TimeZoneInfo.Local.Id)
            }.Where(t => t.Length > 0)),
        Memory = Piloto.Infrastructure.Memory.Shared.Prompt(),
        Skills = Piloto.Infrastructure.Skills.Shared.Prompt(),
        Recap = Piloto.Infrastructure.ConversationLog.Shared.Prompt(),
        // The ChatGPT thread kept between requests (and restarts): the model it belongs to and its id.
        PersistentThread = True(Config["persistentThread"]),
        LoadThread = () => Str(Config["threadModel"]) is string keptModel && Str(Config["threadId"]) is string keptId
            ? new KeptThread(keptModel, keptId, Str(Config["threadVersion"]) ?? "") : null,
        SaveThread = saved =>
        {
            var next = (JsonObject)Config.DeepClone();
            if (saved is { } kept)
            {
                next["threadModel"] = kept.Model; next["threadId"] = kept.Id; next["threadVersion"] = kept.Version;
            }
            else { next.Remove("threadModel"); next.Remove("threadId"); next.Remove("threadVersion"); }
            Context.PreferencesFile.Save(next);
            Context.Config = next;
        },
        AgentPrompt = agent ? AgentGoal.Instructions(Agent.AgentSteps, Agent.AgentMinutes) : "",
        // The per-turn tool limit never cuts a goal short: one more than the goal allows, so the goal's own limit
        // (and its message) always comes first.
        Rounds = agent ? Math.Max(20, Agent.AgentSteps + 1) : 20,
        Plan = agent ? Agent.AgentPlan : null,
    };

    // The client of the provider; tests inject a fake client with the same callbacks.
    ILiveClient NewClient(string mode, string key, ChatCallbacks cb) =>
        // A test factory always answers itself: it never falls through to a real client.
        LiveFactory != null ? LiveFactory(cb) ?? throw new InvalidOperationException("The test factory returned no client.")
            : mode switch
            {
                "chatgpt" => new Subscription(cb, () => new CodexServer()),
                "api" => new RealtimeLive(key, cb, (url, headers) => new RealtimeSocket(url, headers)),
                "openrouter" => new OpenRouterClient(key, cb, ChatRequests.Fetch),
                "vercel" => new VercelClient(key, cb, ChatRequests.Fetch),
                "custom" => new CustomGatewayClient(key, cb, ChatRequests.Fetch),
                "gemini" or "routerlive" => new Gemini(key, cb, (url, headers) => new GeminiSocket(url, headers)),
                "ollama" or "studio" => new LocalVision(cb),
                // handshakeTimeout 6000, followRedirects false
                "minicpm" => new MiniCPM(cb, url => new GeminiSocket(url, null, 6000, MiniCPM.MaxPayload)),
                _ => throw new InvalidOperationException(Tr("Choose a connection in Settings and save before sharing your screen.")),
            };
}
