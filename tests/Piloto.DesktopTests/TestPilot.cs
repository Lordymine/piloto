// The bar under test. The desktop tests live in this subclass, outside Piloto.exe, and reach the bar's state through
// its internal members
// (InternalsVisibleTo). Each test file adds one part: TestBar, TestPaintDrag, TestSettings…
// A TestMode (TestMode.cs) builds the TestPilot, starts its test and runs the message loop.
// The bar's state lives in its services (Services.Connection, …). The names below keep the tests' own words
// for that state, each one reading or writing the service that owns it (Hidden: test state, never designer data).
using System.ComponentModel;
using Piloto.App;
using Piloto.Actions;
using Piloto.Agent;
using Piloto.Conversation;
using Piloto.Local;
using Piloto.Models;
using Piloto.Voice;
namespace Piloto.DesktopTests;
/// <summary>
/// The bar under test: a BarWindow subclass outside Piloto.exe that reaches the bar's internal state through InternalsVisibleTo. Each
/// test file adds a part with the test of one mode (TestBar, TestPaintDrag…).
/// </summary>
/// <remarks>
/// This part exposes, with the names the tests have always used, the state that lives in the bar's services (Services.Connection,
/// Voice, Agent, Conversation, Actions) and in the capsule; each member reads or writes the owning service. The writable members are test
/// state (Hidden), never designer data.
/// </remarks>
internal sealed partial class TestPilot : BarWindow
{
    /// <summary>Turns the wake word on as the Voice setting does; used by --wake.</summary>
    internal void UseWakeWord() => Context.Config["wakeWord"] = true;

    // ---- ConnectionService ----
    /// <summary>The provider id of the active connection (ConnectionService.Provider); the tests change it to pick the route.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string liveProvider { get => Services.Connection.Provider; set => Services.Connection.Provider = value; }
    /// <summary>The live client connected now (ConnectionService.Client), or null.</summary>
    internal ILiveClient? liveClient => Services.Connection.Client;
    /// <summary>
    /// The live client factory (ConnectionService.LiveFactory): the tests install fake clients or the real client; null goes back to the
    /// default factory.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<ChatCallbacks, ILiveClient>? LiveFactory
    {
        get => Services.Connection.LiveFactory;
        set => Services.Connection.LiveFactory = value;
    }
    /// <summary>True while a request occupies the live client (ConnectionService.Busy).</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool chatBusy { get => Services.Connection.Busy; set => Services.Connection.Busy = value; }
    /// <summary>True while the connection opens (ConnectionService.Connecting); ShowBarState uses it for the Listening state.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool connecting { get => Services.Connection.Connecting; set => Services.Connection.Connecting = value; }
    /// <summary>The cancellation token of the live client's current turn (ConnectionService.Turn).</summary>
    internal CancellationToken liveTurn => Services.Connection.Turn;
    /// <summary>Connects (or reuses) the live client of the active connection (ConnectionService.Connect); throws without a key.</summary>
    internal ILiveClient Connect() => Services.Connection.Connect();
    /// <summary>Sends a text request to the live client through the bar's path (ConnectionService.AskLive).</summary>
    internal Task AskLive(string text) => Services.Connection.AskLive(text);
    /// <summary>Activates a connection from the given preferences, without connecting (ConnectionService.Activate).</summary>
    internal void Activate(System.Text.Json.Nodes.JsonObject saved) => Services.Connection.Activate(saved);
    /// <summary>
    /// Saves the settings as the Settings window does and returns what was written (ConnectionService.SaveSettings).
    /// </summary>
    internal System.Text.Json.Nodes.JsonObject SaveSettings(System.Text.Json.Nodes.JsonObject prefs) =>
        Services.Connection.SaveSettings(prefs);
    /// <summary>
    /// True if the cloud transcriber key of the given provider looks usable (ConnectionService.CloudKeyUsable).
    /// </summary>
    internal bool CloudKeyUsable(string provider) => Services.Connection.CloudKeyUsable(provider);

    // ---- VoiceService ----
    /// <summary>True while the bar listens to the microphone (VoiceService.Listening).</summary>
    internal bool Listening => Services.Voice.Listening;
    /// <summary>True while the bar is armed by the wake word (VoiceService.Waiting).</summary>
    internal bool Waiting => Services.Voice.Waiting;
    /// <summary>The instant (TickCount64) until which the bar stays armed (VoiceService.WaitingUntil).</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal long waiting { get => Services.Voice.WaitingUntil; set => Services.Voice.WaitingUntil = value; }
    /// <summary>The current owner of the client's microphone (VoiceService.ClientMic); --realtime-test uses it in the audio blocks.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal object? clientMic { get => Services.Voice.ClientMic; set => Services.Voice.ClientMic = value; }
    /// <summary>The chosen cloud transcriber, such as "gemini" or "groq" (VoiceService.CloudChoice).</summary>
    internal string cloudVoice => Services.Voice.CloudChoice;
    /// <summary>True if the cloud transcriber is on and in use (VoiceService.CloudVoice).</summary>
    internal bool CloudVoice => Services.Voice.CloudVoice;
    /// <summary>
    /// True if voice goes through the transcription path: the wake word on a connection with Whisper (VoiceService.TranscribedVoice).
    /// </summary>
    internal bool TranscribedVoice => Services.Voice.TranscribedVoice;
    /// <summary>Simulated answer of the cloud key dialog (VoiceService.KeyAnswer); null goes back to the real dialog.</summary>
    internal static Func<string, string?>? KeyAnswer
    {
        get => Piloto.Voice.VoiceService.KeyAnswer;
        set => Piloto.Voice.VoiceService.KeyAnswer = value;
    }
    /// <summary>The microphone button (VoiceService.Listen): with Live conversation on, it opens the conversation.</summary>
    internal void Listen() => Services.Voice.Listen();
    /// <summary>Delivers a recognized phrase to the bar as if it had been spoken (VoiceService.OnSpeech).</summary>
    internal void OnSpeech(string phrase) => Services.Voice.OnSpeech(phrase);
    /// <summary>
    /// Delivers a spoken phrase attributed to an earlier review (the ReviewToken number), for the stale confirmation test.
    /// </summary>
    internal void OnSpeech(string phrase, int review) => Services.Voice.OnSpeech(phrase, review);
    /// <summary>Turns the cloud transcriber on or off with the given provider (VoiceService.SetCloud).</summary>
    internal void SetCloud(bool on, string provider) => Services.Voice.SetCloud(on, provider);
    /// <summary>
    /// Passes a microphone block through the rule that blocks audio during a review (VoiceService.CaptureBlock): returns the delivery of
    /// the block to the client, or null if the block is dropped.
    /// </summary>
    internal Action? CaptureBlock(object recorder, ILiveClient client, byte[] block, int generation) =>
        Services.Voice.CaptureBlock(recorder, client, block, generation);
    /// <summary>
    /// The cloud transcriber of the given provider and language, with the CloudGate filter before any upload (VoiceService.CloudTranscriber).
    /// </summary>
    internal Func<byte[], string, CancellationToken,
        Task<string>> CloudTranscriber(string provider, string lang) => Services.Voice.CloudTranscriber(provider, lang);

    // ---- AgentService ----
    /// <summary>The agent mode goal in progress, or null (AgentService.Goal).</summary>
    internal Piloto.Agent.AgentGoal? agentGoal => Services.Agent.Goal;
    /// <summary>
    /// The clock of the agent's time limit (AgentService.Clock); --agent-test replaces it and null goes back to the real clock.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<long>? AgentClock { get => Services.Agent.Clock; set => Services.Agent.Clock = value; }
    /// <summary>The agent's plan shown on the bar (AgentService.ShownPlan).</summary>
    internal PlanItem[] shownPlan => Services.Agent.ShownPlan;
    /// <summary>Raised when the bar shows a new plan (AgentService.PlanShown).</summary>
    internal event Action? PlanShown { add => Services.Agent.PlanShown += value; remove => Services.Agent.PlanShown -= value; }
    /// <summary>Shows a plan on the bar (AgentService.ShowPlan); an empty plan hides the panel.</summary>
    internal void ShowPlan(PlanItem[] plan) => Services.Agent.ShowPlan(plan);
    /// <summary>Starts an agent goal with the given request (AgentService.BeginGoal).</summary>
    internal void BeginGoal(string? request) => Services.Agent.BeginGoal(request);
    /// <summary>Ends the agent goal (AgentService.EndGoal).</summary>
    internal void EndGoal() => Services.Agent.EndGoal();
    /// <summary>Applies a JSON plan as the model sends it (AgentService.AgentPlan).</summary>
    internal void AgentPlan(System.Text.Json.Nodes.JsonNode? node) => Services.Agent.AgentPlan(node);

    // ---- ConversationService ----
    /// <summary>
    /// The live conversation factory (ConversationService.VoiceFactory): the tests install a Gemini with a fake or real socket.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<ConversationCallbacks,
        LiveConversation>? VoiceFactory { get => Services.Conversation.VoiceFactory; set => Services.Conversation.VoiceFactory = value; }
    /// <summary>
    /// The voice output factory (ConversationService.SpeakerFactory): the tests use a MemorySpeaker, never the speakers.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<IVoiceOutput>? SpeakerFactory
    {
        get => Services.Conversation.SpeakerFactory;
        set => Services.Conversation.SpeakerFactory = value;
    }
    /// <summary>True to open the live conversation without a microphone; the test feeds the audio through FeedVoice.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool VoiceWithoutMic { get => Services.Conversation.VoiceWithoutMic; set => Services.Conversation.VoiceWithoutMic = value; }
    /// <summary>The time without speech that ends the live conversation, in ms (default 120000); shortened in the tests.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int ConversationIdleMs
    {
        get => Services.Conversation.ConversationIdleMs;
        set => Services.Conversation.ConversationIdleMs = value;
    }
    /// <summary>The open live conversation, or null (ConversationService.VoiceClient).</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal LiveConversation? voiceClient { get => Services.Conversation.VoiceClient; set => Services.Conversation.VoiceClient = value; }
    /// <summary>The instant (TickCount64) of the conversation's last voice activity (ConversationService.ActiveAt).</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal long voiceActiveAt { get => Services.Conversation.ActiveAt; set => Services.Conversation.ActiveAt = value; }
    /// <summary>
    /// The live conversation's events by name, such as delegate, result:… and command:stop (ConversationService.ConversationEvent).
    /// </summary>
    internal event Action<string>? ConversationEvent
    {
        add => Services.Conversation.ConversationEvent += value;
        remove => Services.Conversation.ConversationEvent -= value;
    }
    /// <summary>The conversation's microphone echo gate (ConversationService.Echo); Headset turns on full duplex.</summary>
    internal Piloto.Voice.EchoGate echo => Services.Conversation.Echo;
    /// <summary>True while the live conversation is open.</summary>
    internal bool Conversing => Services.Conversation.Conversing;
    /// <summary>True if Live conversation is on in the preferences.</summary>
    internal bool LiveConversationOn => Services.Conversation.LiveConversationOn;
    /// <summary>True if the Live conversation headset setting is on.</summary>
    internal bool LiveHeadset => Services.Conversation.LiveHeadset;
    /// <summary>Why Live conversation can't be used now (no Google key, another connection), or null.</summary>
    internal string? ConversationProblem => Services.Conversation.ConversationProblem;
    /// <summary>The goal delegated by the live conversation that is waiting for the agent's result, or null.</summary>
    internal ConversationService.PendingGoal? pendingGoal => Services.Conversation.Pending;
    /// <summary>Delivers a microphone audio block to the live conversation (ConversationService.FeedVoice).</summary>
    internal void FeedVoice(byte[] block) => Services.Conversation.FeedVoice(block);
    /// <summary>Opens the live conversation; throws InvalidOperationException if it is off.</summary>
    internal Task StartConversation() => Services.Conversation.StartConversation();
    /// <summary>Ends the live conversation with the given status message.</summary>
    internal void EndConversation(string message = "") => Services.Conversation.EndConversation(message);

    // ---- ActionService ----
    ActionService Acts => Services.Actions;
    /// <summary>The cancellation of the request in progress (ActionService.Source); null when there is no request.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal CancellationTokenSource? source { get => Acts.Source; set => Acts.Source = value; }
    /// <summary>The text of the request in progress (ActionService.RequestText).</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string? requestText { get => Acts.RequestText; set => Acts.RequestText = value; }
    /// <summary>
    /// The deadline (TickCount64) of the open review (ActionService.Deadline); the tests expire it to simulate a timeout.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal long deadline { get => Acts.Deadline; set => Acts.Deadline = value; }
    /// <summary>The proposal under review (ActionService.Proposal), or null.</summary>
    internal Plan? plan => Acts.Proposal;
    /// <summary>The pending review answer (ActionService.Approval); the diagnostics complete it with false to decline.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal TaskCompletionSource<bool>? approval { get => Acts.Approval; set => Acts.Approval = value; }
    /// <summary>The guard of the model's steps (ActionService.Guard).</summary>
    internal StepGuard Guard => Acts.Guard;
    /// <summary>The open review card, or null (ActionService.Panel).</summary>
    internal ReviewPanel? reviewPanel => Acts.Panel;
    /// <summary>The takeover monitor armed during a turn (ActionService.Watch), or null.</summary>
    internal System.Windows.Forms.Timer? liveWatch => Acts.Watch;
    /// <summary>The global Esc hotkey registered while the bar works (ActionService.Escape), or null.</summary>
    internal Piloto.App.EscapeHook? escapeHook => Acts.Escape;
    /// <summary>The step executor (ActionService.Executor), created on demand; the sandboxed modes set Admit on it.</summary>
    internal Executor Executor => Acts.Executor;
    /// <summary>The executor if it was already created, or null (ActionService.CreatedExecutor); used to clear Admit at the end.</summary>
    internal Executor? executor => Acts.CreatedExecutor;
    /// <summary>The request generation (ActionService.Epoch): changes on every Stop or new request.</summary>
    internal int epoch => Acts.Epoch;
    /// <summary>The number of the current review (ActionService.ReviewToken).</summary>
    internal int ReviewToken => Acts.ReviewToken;
    /// <summary>True if Esc stops the work now (ActionService.EscapeStops).</summary>
    internal bool EscapeStops => Acts.EscapeStops;
    /// <summary>The target window frozen for the request (ActionService.Target).</summary>
    internal IntPtr target => Acts.Target;
    /// <summary>The last window of another app that was in the foreground (ActionService.Last).</summary>
    internal Destination last => Acts.Last;
    /// <summary>The pointer tolerance in use (ActionService.PointerMode).</summary>
    internal string pointerMode => Acts.PointerMode;
    /// <summary>Receives the reason of each detected takeover (ActionService.TakeoverProbe); --live-run records it.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Action<string>? TakeoverProbe { get => Acts.TakeoverProbe; set => Acts.TakeoverProbe = value; }
    /// <summary>The JSON options the steps are written to the logs with (ActionService.StepJson).</summary>
    internal static System.Text.Json.JsonSerializerOptions StepJson => ActionService.StepJson;
    /// <summary>The keyboard shortcuts of the local commands, by name (LocalLaunches.localKeys).</summary>
    internal static Dictionary<string, string> localKeys => LocalLaunches.localKeys;
    /// <summary>The plan of a local command recognized in the text, or null (LocalLaunches.Local).</summary>
    internal static Plan? Local(string raw) => LocalLaunches.Local(raw);
    /// <summary>True if the window is the Piloto bar (Destination.IsBar): the bar is never a target.</summary>
    internal static bool PilotWindow(nint handle) => Destination.IsBar(handle);
    /// <summary>Stops everything like the Stop button, with the given status message (ActionService.StopAll).</summary>
    internal void StopAll(string message = "") => Acts.StopAll(message);
    /// <summary>With false, sends the text of the bar's box as a request; with true, accepts the pending review (ActionService.Work).</summary>
    internal Task Work(bool execute) => Acts.Work(execute);
    /// <summary>Discards the proposal under review (ActionService.ResetPlan).</summary>
    internal void ResetPlan() => Acts.ResetPlan();
    /// <summary>Remembers the foreground window as the target (ActionService.Track).</summary>
    internal void Track() => Acts.Track();
    /// <summary>Freezes the remembered target for the request (ActionService.Freeze).</summary>
    internal void Freeze() => Acts.Freeze();
    /// <summary>Gives focus back to the target before the model acts (ActionService.Release).</summary>
    internal Task Release(CancellationToken ct) => Acts.Release(ct);
    /// <summary>Simulates an Esc (ActionService.EscapePressed): the first pauses, the second hides the bar.</summary>
    internal void EscapePressed() => Acts.EscapePressed();
    /// <summary>
    /// Runs steps through the app's path (ActionService.Execute) and returns the result as text; with localOnly false, the steps go
    /// through the guard like the model's.
    /// </summary>
    internal Task<string> Execute(Step[] steps, bool localOnly, CancellationToken ct, Piloto.Desktop.WindowsApp? picked = null,
        Piloto.Desktop.WindowsApps.Budget? budget = null) => Acts.Execute(steps, localOnly, ct, picked, budget);
    /// <summary>Runs steps as if they came from the model, with review, over the given frame (ActionService.RunModelSteps).</summary>
    internal Task RunModelSteps(Step[] steps, Bitmap? frame, CancellationToken ct) => Acts.RunModelSteps(steps, frame, ct);
    /// <summary>The window a target name resolves to, or 0 (the ActionService's driver).</summary>
    internal nint TargetWindow(string? target) => Acts.Driver.TargetWindow(target);

    // ---- the capsule (CapsuleBar) and the window ----
    /// <summary>The capsule panel (CapsuleBar.ribbon), with the go, gear, stop, dismiss, plan and answer controls.</summary>
    internal Panel ribbon => Capsule.ribbon;
    /// <summary>The capsule's text box.</summary>
    internal BarStyle.Entry prompt => Capsule.prompt;
    /// <summary>The button that switches between the compact capsule and the expanded bar.</summary>
    internal Button toggle => Capsule.toggle;
    /// <summary>True with the bar in the compact layout (the capsule).</summary>
    internal bool compact => Capsule.compact;
    /// <summary>The capsule's visual state: ready, listening, working or done.</summary>
    internal BarState barState => Capsule.barState;
    /// <summary>The text of the final answer shown in the done state.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string? doneText { get => Capsule.doneText; set => Capsule.doneText = value; }
    /// <summary>The instant (TickCount64) the work started, for the time shown when done.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal long workStarted { get => Capsule.workStarted; set => Capsule.workStarted = value; }
    /// <summary>Switches the bar's layout: true compact, false expanded.</summary>
    internal Action<bool> switchMode => Capsule.SwitchMode;
    /// <summary>Puts the capsule in the done state.</summary>
    internal Action markDone => Capsule.MarkDone;
    /// <summary>Shows the recent suggestions in the ready state.</summary>
    internal Action showSuggestions => Capsule.ShowSuggestions;
    /// <summary>The bar's shapes (rectangle and radius), which SnapBar uses to clip it and draw the shadow.</summary>
    internal Func<List<BarShadow.Shape>> barShapes => Capsule.BarShapes;
    /// <summary>The tray icon after SetupTray, or null.</summary>
    internal NotifyIcon? tray => Tray;
    /// <summary>The connection ids in the order of the Settings provider list.</summary>
    internal static string[] SettingsOrder => SettingsWindow.SettingsOrder;
    /// <summary>The description of each connection in Settings, by id.</summary>
    internal static Dictionary<string, string> Descriptions => SettingsWindow.Descriptions;
    /// <summary>The text of a preferences JSON node, or null (PilotContext.Str).</summary>
    internal static string? Str(System.Text.Json.Nodes.JsonNode? node) => PilotContext.Str(node);
    /// <summary>True if the preferences JSON node is true (PilotContext.True).</summary>
    internal static bool True(System.Text.Json.Nodes.JsonNode? node) => PilotContext.True(node);
}
