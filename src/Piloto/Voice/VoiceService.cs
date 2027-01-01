// The voice input: the transcribing microphone of the wake word, the client's own microphone (connect, voiceReady, then
// blocks at the client's rate to live.audio() while no review is pending) and the cloud transcriber choice (Groq or
// Gemini).
using NAudio.Wave;
using Piloto.Actions;
using Piloto.App;
using Piloto.Connection;
using Piloto.Infrastructure;
using Piloto.Models;
using Piloto.Settings;
namespace Piloto.Voice;

/// <summary>
/// The bar's voice: the microphone button (<see cref="Listen"/>), the wake-word path
/// (<see cref="OnSpeech(string, int)"/>), the live client's microphone and the cloud transcriber (Groq or Gemini,
/// chosen in Voice and remembered as "cloudVoice"). <see cref="Listening"/> says whether any microphone (or the live conversation)
/// is on.
/// </summary>
internal sealed partial class VoiceService : PilotService
{
    VoiceInput? voice;
    long waiting;
    bool approximate;
    object? clientMic;
    Audio? clientBlocks;
    // Keeps the speaker's own sound out of the client's microphone while the Realtime voice plays.
    readonly EchoGate echo = new();
    // One dictated phrase typed at a time.
    readonly SemaphoreSlim dictating = new(1, 1);
    bool restoringCloud;
    volatile int liveLevel;

    /// <summary>Creates the voice service (the microphones stay off).</summary>
    internal VoiceService(PilotServices services) : base(services) { }

    // ---- state ----

    /// <summary>The transcribing microphone (wake-word path) is on.</summary>
    internal bool Transcribing => voice != null;

    /// <summary>The live client's microphone is on.</summary>
    internal bool ClientMicOn => clientMic != null;

    /// <summary>The live client's recorder (a test puts an object in its place).</summary>
    internal object? ClientMic { get => clientMic; set => clientMic = value; }

    /// <summary>Until when the wake word waits for the request (Environment.TickCount64, in ms; a test sets it).</summary>
    internal long WaitingUntil { get => waiting; set => waiting = value; }

    /// <summary>A microphone, a client being prepared or the live conversation is on.</summary>
    internal bool Listening => voice != null || clientMic != null || Connection.Connecting || Conversation.Conversing;

    /// <summary>The level of the live microphones (0–100), shared by the client's voice and the live conversation.</summary>
    internal int LiveLevel { get => liveLevel; set => liveLevel = value; }

    /// <summary>The wake word was heard and the request is awaited (10 s).</summary>
    internal bool Waiting => waiting > Environment.TickCount64;

    /// <summary>Ends the wait for a request after the wake word.</summary>
    internal void StopWaiting() => waiting = 0;

    /// <summary>Each voiceReady() attempt; Stop and a newer attempt make the old one stale.</summary>
    internal int Attempt { get; private set; }

    /// <summary>Makes a pending voiceReady() stale (Stop, a closed connection).</summary>
    internal void InvalidateAttempt() => Attempt++;

    /// <summary>The chosen cloud transcriber, "groq" or "gemini"; the cloud switch says whether it is on.</summary>
    internal string CloudChoice { get; private set; } = "groq";

    /// <summary>The bar's discreet line when a fallback transcribes ("Groq no limite · usando Gemini").</summary>
    internal string CloudNote { get; private set; } = "";

    /// <summary>The name of the chosen cloud transcriber.</summary>
    internal string CloudName => CloudSpeech.Name(CloudChoice);

    /// <summary>Connections whose voice is transcribed by Whisper before the model.</summary>
    bool WhisperVoice => Connection.Provider is "studio" or "ollama" or "vercel" or "custom" || Connection.CodexSelected
        && True(Config["localVoice"]);

    // The optional wake word keeps the transcribing path (Whisper, or Groq as its transcriber) on Whisper
    // connections; otherwise the voice follows the selected client's own rules (local commands, Navigation, review).
    // The effective recognition route, one rule for saving, restoring, manual start and review.
    bool LocalWhisperReady => (Connection.ServerSpeech || File.Exists(SetupGuide.WhisperPath)) && Languages.Token(Context.Language) != null;

    /// <summary>The route that will run has a transcriber (built-in Whisper, or the cloud for the wake word).</summary>
    internal bool TranscriberReady => !TranscribedVoice || CloudVoice || LocalWhisperReady;

    /// <summary>During a review the clip is transcribed locally (it never goes to Groq): spoken confirmation needs local Whisper.</summary>
    internal bool SpokenReviewReady => voice == null || LocalWhisperReady;

    /// <summary>The wake word keeps the transcribing path (Whisper connections with "wakeWord" on).</summary>
    internal bool TranscribedVoice => WhisperVoice && True(Config["wakeWord"]);

    /// <summary>The transcriber of that path: the cloud (Groq or Gemini) only where it is eligible, whatever an old
    /// preferences file says, and only with a usable key for the chosen provider.</summary>
    internal bool CloudVoice => Bar.CloudOn && Connection.CloudKeyUsable(CloudChoice)
        && ConnectionService.CloudVoiceEligible(Connection.Provider, True(Config["localVoice"]), Context.Language);

    // ---- start ----

    /// <summary>Lists the microphones and ties the cloud switch to its consent.</summary>
    protected override void OnStart()
    {
        Bar.ListMicrophones(Enumerable.Range(0, WaveIn.DeviceCount).Select(i => WaveIn.GetCapabilities(i).ProductName));
        // Choosing Groq asks for consent and the key first; the key is stored only once that write succeeds.
        Bar.CloudChanged += (_, _) =>
        {
            if (!Bar.CloudOn) { Bar.Heard = Tr("Local Whisper selected."); return; }
            if (restoringCloud) return;
            // The chosen cloud provider asks for its own key (Gemini: the key of the Gemini Live connection).
            if (AskCloudKey(CloudChoice) is not string chosen) { Bar.CloudOn = false; return; }
            try
            {
                if (CloudChoice == "gemini") { if (GeminiEnvironmentKey == null) Connection.SaveGeminiKey(chosen); }
                else { if (GroqEnvironmentKey == null) Connection.SaveGroqKey(chosen); CloudSpeech.Key = chosen; }
                Bar.Heard = I18n.Tr("{name} selected. Turn on the microphone to test the transcription.",
                    new Dictionary<string, string> { ["name"] = CloudName });
            }
            catch (Exception e) { Bar.CloudOn = false; Bar.Heard = e.Message; }
        };
    }

    /// <summary>The bar's 40 ms tick: the microphone level and the end of the wait for a request.</summary>
    internal void Tick()
    {
        Bar.Level = Connection.UsesMiniCpm || clientMic != null || Conversation.ConversationMic ? liveLevel : voice?.Level ?? 0;
        if (waiting != 0 && !Waiting && voice?.Busy != true) { waiting = 0; Bar.Heard = Tr("Time's up. Say Piloto again."); }
    }

    // ---- the microphone button ----

    /// <summary>The microphone button: the live conversation, the client's voice or the transcribing microphone.</summary>
    internal void Listen()
    {
        // With Live conversation on and the ChatGPT connection, the microphone button is the live conversation
        // (Gemini talks in real time, GPT acts); the turn-by-turn voice comes back by turning the mode off in Voice.
        if (Conversation.LiveConversationOn && Connection.CodexSelected && voice == null
            && clientMic == null) { Conversation.ToggleConversation(); return; }
        // The live client receives the microphone unless the wake word or Groq is on.
        if (voice == null && (clientMic != null || !TranscribedVoice)) { ToggleClientVoice(); return; }
        // The voice button while listening is "stop": the whole stop(), not just the microphone.
        if (voice != null) { Actions.StopAll(); return; }
        if (!TranscriberReady) { Status = Tr("Voice needs a transcriber. Download Whisper in Settings or turn on Groq."); return; }
        StartTranscriber();
    }

    /// <summary>The dictation microphone is on: the next phrase is typed into the app the user was in.</summary>
    internal bool Dictating { get; private set; }

    /// <summary>
    /// The dictation shortcut: starts the transcribing microphone (the phrase is typed where the user was, not sent)
    /// or stops it. Needs a transcriber (Whisper or the cloud).
    /// </summary>
    internal void Dictate()
    {
        if (Dictating || voice != null) { Actions.StopAll(); return; }
        // Typing while the agent acts (or a confirmation is open) would fight it for the focus and the input.
        if (Actions.Source != null || Actions.Approval != null) { Status = Tr("Wait for the current action to finish."); return; }
        if (!TranscriberReady) { Status = Tr("Voice needs a transcriber. Download Whisper in Settings or turn on Groq."); return; }
        Dictating = true;
        Window.Reveal();
        StartTranscriber();
        Bar.Heard = Tr("Dictating • speak and the text is typed where you were (Ctrl+Alt+D stops)");
    }

    // The transcribing microphone (Whisper or the cloud), shared by the microphone button and dictation.
    void StartTranscriber()
    {
        try
        {
            VoiceInput? session = null;
            session = new VoiceInput((text, review) => Post(() => { if (voice == session) OnSpeech(text, review); }),
             error => Post(() => { if (voice == session) Actions.StopAll(error); }), Bar.Microphone, CloudVoice, Context.Language,
                 Connection.ServerSpeech ? Context.LocalServices : null, CloudChoice);
            SpeechRouter.Shared.Notice = CloudNotice; CloudNote = "";
            session.Review = () => Actions.ReviewToken;
            session.ClipError = (message, review) =>
                Post(() => { if (voice == session && review == Actions.ReviewToken) Actions.StopAll(message); });
            voice = session; voice.Start();
            // Spoken-review readiness re-evaluated when the microphone starts with a review already open.
            if (Actions.Approval != null && !SpokenReviewReady) Status =
                Tr("Confirm with the buttons: spoken confirmation needs the built-in Whisper.");
            // The same listening transition as the client voice: tray tip and the Esc shortcut at once.
            Window.TrayTip(Connection.ListeningTip()); Actions.WatchEscape(); Bar.MicrophoneChoosable = false; Bar.CloudAvailable = false;
            Bar.ShowMicrophone(true);
            Bar.Heard = Tr("Listening on this PC • Say “Olá, Piloto”, “Computador” or use F8. Wait for the tone.");
        }
        // beginVoice(): a failed start runs stop(), then shows the error.
        catch (Exception ex) { Actions.StopAll(); Status = ex.Message; }
    }

    /// <summary>Releases only the transcribing microphone; stop() calls it.</summary>
    internal void StopVoice()
    {
        Dictating = false;
        var previous = voice;
        if (previous == null) return;
        voice = null; previous.Dispose(); CloudNote = ""; Bar.CloudAvailable = !Connection.ServerSpeech; Bar.MicrophoneChoosable = true;
        waiting = 0; Bar.ShowMicrophone(false);
        Bar.Heard = Tr("Microphone off");
    }

    /// <summary>The window closes: the transcribing microphone is released (without stop()).</summary>
    internal void ReleaseTranscriber() => voice?.Dispose();

    /// <summary>A review opened or closed: clips and blocks captured before it never reach anyone.</summary>
    internal void ReviewChanged() { voice?.Advance(); clientBlocks?.Reset(); ResetBoardAudio(); }

    // ---- the wake word ----

    static bool ApproximateWake(string text)
    {
        var word = VoiceInput.Normalize(text).Replace(" ", "");
        return word is "eooutro" or "eoutro" or "peeroto" or "peroto" or "piroto" or "pilotu" or "pilotto" or "peloto" or "pilouto"
            or "piloto";
    }

    void Arm(bool uncertain)
    {
        approximate = uncertain;
        waiting = Environment.TickCount64 + 10000;
        Bar.Heard = uncertain ? Tr("Listening • say the request. Confirm with the Run button.")
            : Tr("Listening • say your request now (10 s)");
        if (voice != null) System.Media.SystemSounds.Asterisk.Play();
    }

    static readonly System.Text.RegularExpressions.Regex trigger =
        new(Piloto.Compat.Js.Re(@"^\W*(?:(?:ol[aá]|ei|oi)[\s,!.]+)?(?:piloto|computador)\b[\s,:.!?–-]*"),
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>The request after the wake word ("Piloto, abra a calculadora" → "abra a calculadora"), or "".</summary>
    public static string Intent(string phrase) => trigger.IsMatch(phrase) ? VoiceInput.Normalize(trigger.Replace(phrase, "")) : "";

    /// <summary>A transcribed phrase, in the current review.</summary>
    public void OnSpeech(string phrase) => OnSpeech(phrase, Actions.ReviewToken);

    /// <summary>A transcribed phrase from the wake-word path: the wake word, then the request,
    /// confirm or cancel.</summary>
    public async void OnSpeech(string phrase, int review)
    {
        if (Window.SettingsOpen) return;
        // Dictation: each phrase is typed into the app in front (the bar stays listening until Ctrl+Alt+D or Esc),
        // never sent as a request.
        if (Dictating)
        {
            var dictated = Dictation.Punctuate(phrase);
            if (dictated.Length > 0)
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                // Phrases are typed one after the other, never interleaved (each phrase is a chunked input).
                await dictating.WaitAsync(limit.Token);
                try { await Actions.Dictate(dictated, limit.Token); }
                finally { dictating.Release(); }
            }
            return;
        }
        // A clip answers only the review it was captured in; during a review only confirm and cancel count.
        if (review != Actions.ReviewToken) return;
        var match = trigger.Match(phrase);
        if (!ActionService.ReviewOpen(review) && !Bar.CloudOn && !match.Success && ApproximateWake(phrase)) { Arm(true); return; }
        if (!match.Success && !Waiting)
        {
            Bar.Heard = string.IsNullOrWhiteSpace(phrase) ? Tr("Didn't catch that. Say Piloto.")
                : I18n.Tr("Heard “{phrase}”. Start with Piloto.", new Dictionary<string, string> { ["phrase"] = phrase });
            return;
        }
        // trim() of JavaScript: U+0085 stays, so "click\u0085" never becomes a local click.
        var raw = Piloto.Compat.Js.Trim(phrase[match.Length..]);
        string cmd = VoiceInput.Normalize(raw);
        if (match.Success && cmd == "") { if (!ActionService.ReviewOpen(review)) Arm(false); return; }
        if (cmd == "") return;
        waiting = 0;
        Bar.Heard = phrase;
        if (cmd is "cancelar" or "pare" or "parar")
        {
            Actions.StopWatch();
            Connection.StopChat(); Actions.Source?.Cancel(); Actions.ResetPlan(); Actions.Shortcuts.Reset(); Actions.SkipReview();
            voice?.Advance();
            Actions.BarVisibility.Restore(); Window.TrayTip(Listening ? Connection.ListeningTip() : "Piloto"); Status = Tr("Canceled.");
            return;
        }
        if (!ActionService.ReviewOpen(review) && cmd == "desligar microfone") { Listen(); return; }
        if (cmd is "confirmar" or "confirme" or "executar")
        {
            if (approximate && !match.Success) { Bar.Heard = Tr("Use Run or say Piloto, confirmar."); return; }
            if (Actions.Approval != null && review == Actions.ReviewToken) await Actions.Work(true);
            return;
        }
        if (ActionService.ReviewOpen(review)) return;
        // A new spoken request replaces running work through Work(), like a typed one; only the app picker
        // keeps it out.
        if (Actions.Launcher.Selecting) return;
        if (Actions.Driver.AnswerChoice(raw)) return;
        Actions.ResetPlan();
        Bar.Request = raw;
        await Actions.Work(false);
    }

    // ---- the client's microphone ----

    async Task StartClientVoice()
    {
        // The attempt is reserved before anything can fail, so the caller recognizes its own failure.
        int attempt = ++Attempt;
        int requested = Actions.Epoch;
        if (WhisperVoice && Languages.Token(Context.Language) == null)
            throw new InvalidOperationException(
                Tr("Whisper cannot transcribe this language. Use text or change your connection or language."));
        if (Connection.Provider == "api" && (Providers.ReadKey("api", Config, Context.KeyStore, Providers.ProcessEnv()) ?? "").Length == 0)
            throw new InvalidOperationException(Tr("Add an OpenAI API key in Settings first."));
        ILiveClient client;
        try { client = Connection.Connect(); }
        catch (Exception) { if (Connection.CodexSelected) Post(Connection.Reconnect); throw; }
        if (requested != Actions.Epoch) return;
        // One attempt owns the start until its recorder runs: Stop or a newer attempt makes it stale after any wait.
        bool Current() => requested == Actions.Epoch && client == Connection.Client && attempt == Attempt;
        Connection.Connecting = true;
        try
        {
            // The Realtime client has no voiceReady(): no connecting status.
            if (client is not RealtimeLive)
            {
                // watchEscape() and busy before voiceReady().
                Actions.WatchEscape();
                Status = Connection.CodexSelected && !True(Config["localVoice"]) ? Tr("Connecting to ChatGPT…")
                    : Connection.GeminiSelected ? Tr("Connecting to Gemini Live…")
                    : Connection.Provider == "openrouter" ? Tr("Preparing OpenRouter…")
                    : Connection.Provider == "minicpm" ? Tr("Loading MiniCPM Live…")
                    : Tr("Checking local Whisper…");
                await client.VoiceReady();
            }
            if (!Current()) return;
            // release(): focus returns to the last external window the watcher saw, not an older target.
            Actions.Track(); Actions.Freeze();
            await Actions.Release(CancellationToken.None);
            if (!Current()) return;
            var blocks = clientBlocks = new Audio(client.Rate);
            var recorder = new WaveInEvent { WaveFormat = new WaveFormat(client.Rate, 16, 1), BufferMilliseconds = 20,
                DeviceNumber = Bar.Microphone };
            clientMic = recorder;
            recorder.DataAvailable += (_, e) =>
                blocks.Push(e.Buffer.AsSpan(0, e.BytesRecorded), Actions.ReviewToken, () => Actions.ReviewToken, (block, generation) =>
            {
                liveLevel = (int)Math.Min(100, Speech.Rms(block) * 1500 / 32768);
                if (CaptureBlock(recorder, client, block, generation) is Action deliver) Post(deliver);
            });
            recorder.RecordingStopped += (_, e) =>
                {
                    if (clientMic == recorder) Post(() =>
                        { if (clientMic == recorder) Actions.StopAll(e.Exception?.Message ?? "Microfone desconectado."); });
                };
            recorder.StartRecording();
            Bar.MicrophoneChoosable = false; Bar.ShowMicrophone(true);
            Window.TrayTip(Connection.ListeningTip());
            Status = Tr("Listening…");
        }
        finally { if (Attempt == attempt) Connection.Connecting = false; }
        Actions.WatchEscape();
    }

    /// <summary>Delivers the block to the live client when there is no review: a block captured during a
    /// review, or delivered after one opened or closed since the capture, never reaches the client.</summary>
    internal Action? CaptureBlock(object recorder, ILiveClient client, byte[] block, int generation)
    {
        // Started during a review (odd generation), or any transition since: never delivered.
        if (ActionService.ReviewOpen(generation) || generation != Actions.ReviewToken) return null;
        return () =>
        {
            if (!ReferenceEquals(clientMic, recorder) || client != Connection.Client || Actions.Approval != null
                || generation != Actions.ReviewToken) return;
            // Half duplex while the voice plays: a quiet block becomes silence, so the model does not hear itself.
            echo.Headset = Conversation.LiveHeadset;
            var heard = echo.Admit(block, Connection.SpeakerPlaying) ? block : new byte[block.Length];
            if (!FeedBoard(heard, client.Rate, generation))
                client.Audio(Conversation.GeminiVoiceBlock(heard));
        };
    }

    /// <summary>stop(): voice = false — the microphone that feeds the live client stops.</summary>
    internal void StopClientVoice()
    {
        var old = clientMic;
        if (old == null) return;
        ResetBoardAudio();
        clientMic = null; liveLevel = 0;
        (old as IDisposable)?.Dispose();
        Bar.MicrophoneChoosable = true; Bar.ShowMicrophone(false);
    }

    async void ToggleClientVoice()
    {
        if (clientMic != null) { Actions.StopAll(); return; }
        int requested = Actions.Epoch, attempt = Attempt + 1;
        try { await StartClientVoice(); }
        catch (Exception e)
        {
            // beginVoice(): a cancelled or superseded start stays quiet; otherwise stop, then show the error.
            if (requested != Actions.Epoch || attempt != Attempt) return;
            Actions.StopAll();
            Status = e.Message;
        }
    }
}