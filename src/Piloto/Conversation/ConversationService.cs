// "Conversa ao vivo" on the bar side. Optional and off by default
// (preferences "liveConversation"). While it is open, Gemini Live (voiceClient) gets the microphone and the screen and
// answers in voice; the connection's own client (liveClient, ChatGPT via Codex) stays the agent and runs the goals
// Gemini delegates, with the same plan, review, takeover and limits as a typed goal. The user's voice only silences
// Gemini (never the agent); "pare", Esc, Stop and parar_agente stop the agent; the session ends with "encerrar
// conversa", the microphone button, hiding the bar or 2 minutes without speech.
using System.Text.Json.Nodes;
using NAudio.Wave;
using Piloto.Actions;
using Piloto.Agent;
using Piloto.App;
using Piloto.Connection;
using Piloto.Infrastructure;
using Piloto.Models;
using Piloto.Voice;
namespace Piloto.Conversation;

/// <summary>
/// The bar's live conversation: Gemini Live in front (voice, microphone and screen), the connection's own client
/// behind, as the agent of the goals Gemini delegates (<see cref="RunAgentGoal"/>); and, with the Gemini Live connection
/// itself, that connection's voice (<see cref="AttachGeminiVoice"/>). The session ends with "encerrar conversa", the microphone
/// button, hiding the bar or after 2 minutes without speech.
/// </summary>
internal sealed partial class ConversationService : PilotService
{
    /// <summary>Creates the conversation service (no session until one starts).</summary>
    internal ConversationService(PilotServices services) : base(services) { }

    /// <summary>The prompt of the Gemini Live connection in voice mode.</summary>
    internal const string GeminiVoicePrompt = GeminiVoice.Prompt;

    LiveConversation? voiceClient;
    IVoiceOutput? speaker;
    /// <summary>Keeps Piloto's own voice out of the microphone.</summary>
    internal EchoGate Echo { get; } = new();
    object? voiceMic;
    /// <summary>The conversation's microphone is on.</summary>
    internal bool ConversationMic => voiceMic != null;
    Audio? voiceBlocks;
    long voiceActiveAt;
    // The frames the conversation sent, by data URL, so the guard observes what Gemini saw before its own actions.
    readonly Dictionary<string, CapturedFrame> voiceFrames = [];
    string? voiceFrame;
    CancellationTokenSource voiceTurn = new();
    bool voiceActing;
    /// <summary>
    /// Test seams: a fake conversation client (this), an output in place of the speakers (SpeakerFactory), no microphone
    /// (VoiceWithoutMic; the blocks come from FeedVoice). Null uses the real LiveConversation.
    /// </summary>
    internal Func<ConversationCallbacks, LiveConversation>? VoiceFactory { get; set; }
    /// <summary>Test: the voice output in place of LiveSpeaker (for example MemorySpeaker); null plays on the speakers.</summary>
    internal Func<IVoiceOutput>? SpeakerFactory { get; set; }
    /// <summary>Test: the conversation opens without a microphone; the blocks come from FeedVoice.</summary>
    internal bool VoiceWithoutMic { get; set; }
    /// <summary>Time without speech, in ms, that ends the conversation (2 min; the tests shorten it).</summary>
    internal int ConversationIdleMs { get; set; } = 120_000;
    /// <summary>What the conversation did ("start", "end", "delegate", "command:…", "result:…"), for the tests.</summary>
    internal event Action<string>? ConversationEvent;

    /// <summary>The "Conversa ao vivo" mode is on in the preferences (liveConversation).</summary>
    internal bool LiveConversationOn => True(Config["liveConversation"]);
    /// <summary>"I'm wearing a headset" is on (liveHeadset): the echo gate lets everything through.</summary>
    internal bool LiveHeadset => True(Config["liveHeadset"]);
    /// <summary>A live conversation is open.</summary>
    internal bool Conversing => voiceClient != null;
    /// <summary>The conversation client (a test puts one in place to draw the live state).</summary>
    internal LiveConversation? VoiceClient { get => voiceClient; set => voiceClient = value; }
    /// <summary>The last moment someone spoke (a test sets it).</summary>
    internal long ActiveAt { get => voiceActiveAt; set => voiceActiveAt = value; }
    /// <summary>The voice output of the open conversation, or null.</summary>
    internal IVoiceOutput? Speaker => speaker;
    // Why the mode cannot start: it needs the ChatGPT via Codex connection (the agent) and a Google Gemini key.
    // With the Google Gemini Live connection itself, the mode makes that connection answer in voice (no agent behind).
    /// <summary>
    /// The chosen connection is Google's Gemini Live itself; the live mode becomes that connection's voice, with no agent behind.
    /// </summary>
    internal bool GeminiVoiceMode => Connection.Provider == "gemini";
    /// <summary>
    /// Why the mode cannot start, in the UI language for the bar; null when it can (Gemini Live, or ChatGPT via Codex with the Google key).
    /// </summary>
    internal string? ConversationProblem =>
        GeminiVoiceMode ? null
        : Connection.Provider == "routerlive" ? Tr("Real-time voice works with Google's Gemini Live, not through OpenRouter.")
        : !Connection.CodexSelected
            ? Tr("In Connection, choose ChatGPT via Codex (Gemini talks and GPT runs the tasks) or Gemini Live (Gemini talks and " +
            "runs them on its own).")
        : VoiceFactory == null && !CloudSpeech.Usable(Connection.GeminiKey())
            ? Tr("Requires the Google Gemini key (the same as for transcription).")
        : null;
    string ConversationModel =>
        Providers.ModelSettings(Config, Providers.ProcessEnv()).GetValueOrDefault("gemini", "") is var chosen
            && GeminiWire.GoogleModels.Contains(chosen) ? chosen : GeminiWire.GoogleModels[0];

    /// <summary>
    /// Saved like the agent settings: a copy of the live config, then the config itself. Turning the mode off closes an open conversation
    /// (and the Gemini Live voice). Called by the Voice section of Settings.
    /// </summary>
    internal void ApplyLiveSettings(bool enabled, bool headset)
    {
        var next = (JsonObject)Config.DeepClone();
        next["liveConversation"] = enabled;
        next["liveHeadset"] = headset;
        Context.PreferencesFile.Save(next);
        Context.Config = next;
        Echo.Headset = headset;
        if (!enabled) EndConversation();
        // The Gemini Live connection picks its voice up on its next session (a running one keeps what it had).
        if (!enabled) DetachGeminiVoice();
        UpdateConversationHotkey();
    }
    bool liveHotkey;
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool RegisterHotKey(nint handle, int id, uint modifiers,
        uint vk);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool UnregisterHotKey(nint handle, int id);
    /// <summary>The text of the global shortcut ("Ctrl + Shift + Space", in the UI language) when registered; "" otherwise.</summary>
    internal string ConversationShortcut => liveHotkey ? Tr("Ctrl + Shift + Space") : "";
    /// <summary>
    /// Registered only in the real app (with the tray) and only while the mode is on: nothing is taken from other apps when it is off.
    /// Uses the Windows RegisterHotKey (id 106).
    /// </summary>
    internal void UpdateConversationHotkey()
    {
        if (!Window.HasTray || Context.Disposed || !Context.Window.IsHandleCreated) return;
        if (LiveConversationOn && !liveHotkey) liveHotkey = RegisterHotKey(Context.Window.Handle, 106, 0x4006, 32);
        else if (!LiveConversationOn && liveHotkey) { UnregisterHotKey(Context.Window.Handle, 106); liveHotkey = false; }
    }

    /// <summary>The window closes: the conversation shortcut goes back to Windows.</summary>
    internal void ReleaseHotkey() { if (liveHotkey) UnregisterHotKey(Context.Window.Handle, 106); }

    /// <summary>The 40 ms tick: 2 minutes without speech end the conversation; Piloto's voice, the agent or a review
    /// count as activity.</summary>
    internal void Tick()
    {
        if (voiceClient == null) return;
        long now = Environment.TickCount64;
        if (speaker?.Playing == true || AgentBusy || Actions.Approval != null) voiceActiveAt = now;
        if (now - voiceActiveAt > ConversationIdleMs) EndConversation("Conversa encerrada após 2 min sem fala.");
    }

    // A delegated goal is running (or any agent request the bar started meanwhile).
    bool AgentBusy => pendingGoal != null || Connection.Busy || Actions.Source != null && !voiceActing;

    /// <summary>
    /// Opens the live conversation: turns off the other microphones, creates the LiveConversation with the callbacks (screen, voice,
    /// actions, delegation) and the speaker, connects to Gemini Live (network) and turns on the microphone. Throws with the reason when
    /// it cannot; runs on the UI thread.
    /// </summary>
    internal async Task StartConversation()
    {
        if (voiceClient != null) return;
        if (!LiveConversationOn) throw new InvalidOperationException(Tr("Turn on Live conversation in Settings → Voice."));
        if (ConversationProblem is string problem) throw new InvalidOperationException(Tr("Live conversation unavailable: ") + problem);
        // Isolated tests never reach Google on their own: they install a client.
        if (PilotContext.Isolated && VoiceFactory == null) throw new InvalidOperationException(
            "Isolated launch without a fake conversation.");
        // The microphone belongs to the conversation.
        Voice.StopVoice(); Voice.StopClientVoice();
        LiveConversation? client = null;
        bool Mine() => client != null && ReferenceEquals(client, voiceClient);
        var cb = Callbacks(Mine);
        client = VoiceFactory?.Invoke(cb) ?? new LiveConversation(Connection.GeminiKey(), ConversationModel, cb,
            (url, headers) => new GeminiSocket(url, headers));
        voiceClient = client;
        voiceTurn = new();
        speaker = SpeakerFactory?.Invoke() ?? new LiveSpeaker();
        Echo.Headset = LiveHeadset;
        voiceActiveAt = Environment.TickCount64;
        DiagnosticLog.Write("live conversation: start");
        Connection.Connecting = true;
        Status = Tr("Connecting the live conversation…");
        Actions.WatchEscape();
        try { await client.Connect(); }
        catch (Exception) { if (Mine()) EndConversation(); throw; }
        finally { Connection.Connecting = false; }
        if (!Mine()) return;
        if (VoiceWithoutMic) voiceMic = new object();
        else StartVoiceMic(client);
        // The header says "Ao vivo"; the answer area shows what the Piloto says.
        Status = "";
        Window.TrayTip(Tr("Piloto · Live conversation (microphone and screen)"));
        Actions.WatchEscape();
        ConversationEvent?.Invoke("start");
    }
    // The conversation's callbacks; every one is ignored once mine() says the conversation that made them was replaced.
    ConversationCallbacks Callbacks(Func<bool> mine) => new()
    {
        Language = Context.Language,
        Frame = async background =>
        {
            if (!mine() || Actions.Approval != null) return null;
            var frame = await Actions.ModelFrame(background: true, park: false);
            if (frame == null || !mine()) return null;
            if (voiceFrames.Count > 8) voiceFrames.Clear();
            voiceFrames[frame.Url] = frame;
            voiceFrame = frame.Url;
            return frame.Url;
        },
        Speak = pcm => { if (mine()) speaker?.Play(pcm); },
        Hush = () => { if (mine()) speaker?.Flush(); },
        Said = text =>
        {
            if (!mine()) return;
            voiceActiveAt = Environment.TickCount64;
            // The bar shows what the Piloto says, unless the agent's own lines are on screen.
            if (!AgentBusy && Actions.Proposal == null) Status = text;
        },
        BoardInput = text => mine() && Actions.Proposal == null && Actions.Driver.BoardCommand(text),
        PointRequested = label =>
        {
            if (mine() && !AgentBusy && !Actions.WorkPending)
                _ = RunAgentGoal("Aponte para " + label, null, CancellationToken.None, pointingOnly: true);
        },
        Heard = _ => { if (mine()) voiceActiveAt = Environment.TickCount64; },
        Error = message => { if (mine()) EndConversation(message); },
        Command = command =>
        {
            if (!mine()) return;
            ConversationEvent?.Invoke("command:" + command);
            if (command == "end") EndConversation("Conversa encerrada.");
            else StopFromVoice();
        },
        Act = steps => mine() ? ConversationAct(steps) : Task.FromException<string>(new OperationCanceledException()),
        AgentBusy = () => AgentBusy,
        AgentGoal = () => pendingGoal?.Goal ?? Actions.RequestText ?? "",
        AgentState = AgentStateText,
        Delegate = (goal, context, call) =>
        {
            if (!mine() || AgentBusy) return false;
            _ = DelegateGoal(goal, context, call);
            return true;
        },
        StopAgent = () => { if (mine() && AgentBusy) Actions.StopAll("Cancelado."); },
        Log = DiagnosticLog.Write,
    };
    void StartVoiceMic(LiveConversation client)
    {
        var blocks = voiceBlocks = new Audio(client.Rate);
        var recorder = new WaveInEvent { WaveFormat = new WaveFormat(client.Rate, 16, 1), BufferMilliseconds = 20,
            DeviceNumber = Bar.Microphone };
        voiceMic = recorder;
        recorder.DataAvailable += (_, e) =>
            blocks.Push(e.Buffer.AsSpan(0, e.BytesRecorded), Actions.ReviewToken, () => Actions.ReviewToken, (block, generation) =>
        {
            Voice.LiveLevel = (int)Math.Min(100, Speech.Rms(block) * 1500 / 32768);
            if (VoiceBlock(recorder, client, block, generation) is Action deliver) Post(deliver);
        });
        recorder.RecordingStopped += (_, e) =>
            {
                if (voiceMic == recorder) Post(() =>
                    { if (voiceMic == recorder) EndConversation(e.Exception?.Message ?? "Microfone desconectado."); });
            };
        recorder.StartRecording();
    }
    /// <summary>
    /// Like CaptureBlock: a block from a review (or crossed by one) never reaches Gemini. While Piloto speaks, the echo gate replaces
    /// a quiet block with silence, so Gemini does not hear itself (the stream keeps its pace). Returns the delivery to post on the UI
    /// thread, or null.
    /// </summary>
    internal Action? VoiceBlock(object recorder, LiveConversation client, byte[] block, int generation)
    {
        if (ActionService.ReviewOpen(generation) || generation != Actions.ReviewToken) return null;
        return () =>
        {
            if (!ReferenceEquals(voiceMic, recorder) || client != voiceClient || Actions.Approval != null
                || generation != Actions.ReviewToken) return;
            client.Audio(Echo.Admit(block, speaker?.Playing == true) ? block : new byte[block.Length]);
        };
    }
    /// <summary>A review opened or closed: the conversation blocks captured before it never reach Gemini.</summary>
    internal void ReviewChanged() => voiceBlocks?.Reset();
    /// <summary>Tests: a microphone block through the same path.</summary>
    internal void FeedVoice(byte[] block)
    {
        if (voiceMic is { } owner && voiceClient is { } client) VoiceBlock(owner, client, block, Actions.ReviewToken)?.Invoke();
    }

    /// <summary>
    /// Closes the conversation: microphone, voice, client and frames; a delegated goal in progress stops along with it. message, when
    /// given, goes to the bar.
    /// </summary>
    internal void EndConversation(string message = "")
    {
        var client = voiceClient;
        if (client == null) return;
        voiceClient = null;
        var mic = voiceMic; voiceMic = null; voiceBlocks = null; Voice.LiveLevel = 0;
        (mic as IDisposable)?.Dispose();
        voiceTurn.Cancel();
        var old = speaker; speaker = null;
        old?.Flush(); old?.Dispose();
        voiceFrames.Clear(); voiceFrame = null;
        client.Close();
        DiagnosticLog.Write("live conversation: end");
        ConversationEvent?.Invoke("end");
        // A delegated goal does not outlive the conversation that asked for it.
        if (pendingGoal != null) Actions.StopAll(message.Length > 0 ? message : "Conversa encerrada.");
        else if (message.Length > 0 && !Context.Disposed) Status = message;
        if (!Context.Disposed) { Window.TrayTip(Voice.Listening ? Connection.ListeningTip() : "Piloto"); Actions.WatchEscape(); }
    }
    /// <summary>
    /// Turns the conversation on or off; with Gemini Live as the connection, it is that connection's microphone. Called by the microphone
    /// button (long press or mode on) and by the global shortcut.
    /// </summary>
    internal async void ToggleConversation()
    {
        // With the Gemini Live connection, the conversation is that connection's microphone.
        if (GeminiVoiceMode) { Voice.Listen(); return; }
        if (voiceClient != null) { EndConversation("Conversa encerrada."); return; }
        try { await StartConversation(); }
        catch (Exception e) { Status = e.Message; }
    }

    // "pare" said during the conversation: the voice stops and the agent's goal ends; the conversation stays open.
    void StopFromVoice()
    {
        speaker?.Flush();
        if (AgentBusy || Actions.Approval != null) Actions.StopAll("Cancelado.");
    }

    // Gemini's own simple actions run through the same executor, guard and reviews as any model batch.
    async Task<string> ConversationAct(Step[] steps)
    {
        if (AgentBusy) throw new InvalidOperationException("O agente está trabalhando.");
        ActionService.LogBatch(steps, false);
        var token = voiceTurn.Token;
        voiceActing = true;
        try
        {
            Actions.Track(); Actions.Freeze();
            await Actions.Guard.Observe(voiceFrame != null && voiceFrames.TryGetValue(voiceFrame, out var seen) ? seen : null);
            token.ThrowIfCancellationRequested();
            return await Actions.Recover(Actions.Execute(steps, false, token), false);
        }
        finally { voiceActing = false; }
    }

    string AgentStateText()
    {
        if (!AgentBusy) return "O agente está livre; nenhum objetivo em andamento.";
        var parts = new List<string> { "O agente está trabalhando em: " + (pendingGoal?.Goal ?? Actions.RequestText ?? "um pedido da barra")
            + "." };
        var active = Array.FindIndex(Agent.ShownPlan, p => p.Status == PlanStatus.Active);
        int done = Agent.ShownPlan.Count(p => p.Status == PlanStatus.Done);
        if (Agent.ShownPlan.Length > 0)
        {
            int current = active >= 0 ? active : Math.Min(Agent.ShownPlan.Length - 1, done);
            parts.Add($"Passo {current + 1} de {Agent.ShownPlan.Length}: {Agent.ShownPlan[current].Title}.");
        }
        if (Agent.Goal is { } goal) parts.Add($"{goal.Steps} de {goal.MaxSteps} lotes de ações, {(int)goal.Elapsed.TotalSeconds} s.");
        if (Actions.Approval != null) parts.Add("Aguardando a confirmação do usuário na barra.");
        return string.Join(" ", parts);
    }
}
