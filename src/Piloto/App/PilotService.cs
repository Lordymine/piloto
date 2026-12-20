// The base of the bar's services. Each service keeps its own state (fields stay private) and the others reach it
// only through its internal methods, properties and events.
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Agent;
using Piloto.Connection;
using Piloto.Conversation;
using Piloto.Desktop;
using Piloto.Infrastructure;
using Piloto.Voice;
namespace Piloto.App;

/// <summary>
/// Base of the services the bar window is made of (<c>UpdateService</c>, <c>RecordingService</c>, <c>ConnectionService</c>,
/// <c>VoiceService</c>, <c>AgentService</c>, <c>ConversationService</c>, <c>ActionService</c>). Gives every service the
/// shared <see cref="PilotContext"/> (config, status, log, UI thread), the sibling services through
/// <see cref="PilotServices"/> and a common lifecycle: <see cref="Start"/> once, <see cref="Stop"/> any number of times,
/// <see cref="Dispose()"/> when the window closes.
/// </summary>
/// <remarks>
/// A derived class implements <see cref="OnStart"/> (what starts with the app, e.g. the update schedule),
/// <see cref="OnStop"/> (its part of the general stop) and <see cref="Dispose(bool)"/> (what it owns). All three are
/// optional. Services never read each other's fields: a call to a sibling goes through its internal members.
/// </remarks>
internal abstract class PilotService : IDisposable
{
    readonly PilotServices services;

    /// <summary>Creates a service from a window's set of services (called only by <c>PilotServices</c>).</summary>
    protected PilotService(PilotServices services)
    {
        this.services = services;
        Context = services.Context;
    }

    /// <summary>The shared context.</summary>
    internal PilotContext Context { get; }

    /// <summary>The live preferences (shortcut for Context.Config).</summary>
    protected JsonObject Config => Context.Config;

    /// <summary>The bar's status line (shortcut for Context.Status; the text is translated when assigned).</summary>
    protected string Status { get => Context.Status; set => Context.Status = value; }

    /// <summary>The window the services belong to (tray, dialogs, visibility).</summary>
    protected IPilotWindow Window => services.Window;

    /// <summary>The bar's state (the request, the cloud switch, the chosen microphone…).</summary>
    protected BarModel Bar => Context.Bar;

    /// <summary>The sibling service for update checks.</summary>
    protected UpdateService Updates => services.Updates;

    /// <summary>The sibling service for screen recording and copying a screen region.</summary>
    protected RecordingService Recording => services.Recording;

    /// <summary>The sibling service for the model connection.</summary>
    protected ConnectionService Connection => services.Connection;

    /// <summary>The sibling service for microphones and transcribers.</summary>
    protected VoiceService Voice => services.Voice;

    /// <summary>The sibling service for agent mode.</summary>
    protected AgentService Agent => services.Agent;

    /// <summary>The sibling service for the live conversation.</summary>
    protected ConversationService Conversation => services.Conversation;

    /// <summary>The sibling service for requests and their actions.</summary>
    protected ActionService Actions => services.Actions;

    /// <summary>True after <see cref="Start"/> has run.</summary>
    internal bool Started { get; private set; }

    /// <summary>Starts the service only once (later calls do nothing).</summary>
    internal void Start()
    {
        if (Started) return;
        Started = true;
        OnStart();
    }

    /// <summary>Stops what the service is doing (its part of stop()); the service stays usable.</summary>
    internal void Stop() => OnStop();

    /// <summary>What starts with the app; the derived class overrides it if needed (default: nothing).</summary>
    protected virtual void OnStart() { }

    /// <summary>The service's part of stop(); the derived class overrides it if needed (default: nothing).</summary>
    protected virtual void OnStop() { }

    /// <summary>Queues an action on the UI thread.</summary>
    protected void Post(Action action) => Context.Post(action);

    /// <summary>Runs an action on the UI thread (right away or queued); nothing after the window has been disposed.</summary>
    protected void OnUi(Action action) => Context.OnUi(action);

    /// <summary>Writes to the diagnostic log.</summary>
    protected static void Log(string message) => PilotContext.Log(message);

    /// <summary>The UI text in the user's language.</summary>
    protected static string Tr(string key) => PilotContext.Tr(key);

    /// <summary>A preference as text, or null.</summary>
    protected static string? Str(JsonNode? node) => PilotContext.Str(node);

    /// <summary>A preference that is the JSON value true.</summary>
    protected static bool True(JsonNode? node) => PilotContext.True(node);

    /// <inheritdoc/>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases what the service owns; the derived class overrides it (default: nothing).</summary>
    protected virtual void Dispose(bool disposing) { }
}

/// <summary>
/// The services of a bar window, created together by the window (in this order: Updates, Recording, Connection, Voice,
/// Agent, Conversation, Actions) and disposed together when it closes. A service reaches a sibling only through this registry and
/// the sibling's internal members (never its fields).
/// </summary>
internal sealed class PilotServices : IDisposable
{
    /// <summary>Creates the services of a bar window (called by the <c>BarWindow</c> constructor).</summary>
    internal PilotServices(PilotContext context, IPilotWindow window)
    {
        Context = context;
        Window = window;
        Updates = new UpdateService(this);
        Recording = new RecordingService(this);
        Connection = new ConnectionService(this);
        Voice = new VoiceService(this);
        Agent = new AgentService(this);
        Conversation = new ConversationService(this);
        Actions = new ActionService(this);
    }

    /// <summary>The shared context.</summary>
    internal PilotContext Context { get; }

    /// <summary>The window the services belong to.</summary>
    internal IPilotWindow Window { get; }

    /// <summary>The update check; lives in Infrastructure.</summary>
    internal UpdateService Updates { get; }

    /// <summary>Screen recording and copying a screen region; lives in Desktop.</summary>
    internal RecordingService Recording { get; }

    /// <summary>The model connection; lives in Connection.</summary>
    internal ConnectionService Connection { get; }

    /// <summary>The microphones and transcribers; lives in Voice.</summary>
    internal VoiceService Voice { get; }

    /// <summary>Agent mode: goal, limits, plan and continuation; lives in Agent.</summary>
    internal AgentService Agent { get; }

    /// <summary>The live conversation (Gemini in front, the agent behind) and the Gemini Live voice; lives in Conversation.</summary>
    internal ConversationService Conversation { get; }

    /// <summary>Requests, their review, the executor and its Windows driver; lives in Actions.</summary>
    internal ActionService Actions { get; }

    /// <inheritdoc/>
    public void Dispose()
    {
        Updates.Dispose();
        Recording.Dispose();
        Connection.Dispose();
        Voice.Dispose();
        Agent.Dispose();
        Conversation.Dispose();
        Actions.Dispose();
    }
}

/// <summary>What the services ask of the bar window: the tray, dialogs and its own visibility (implemented by BarWindow).</summary>
internal interface IPilotWindow : IWin32Window
{
    /// <summary>True when the app has a tray icon (the real app, not most tests).</summary>
    bool HasTray { get; }

    /// <summary>A tray balloon; clicking it runs <paramref name="click"/> once.</summary>
    void Notify(string title, string body, Action click);

    /// <summary>The tray tooltip (limited to 127 characters).</summary>
    void TrayTip(string text);

    /// <summary>The bar's visibility during actions.</summary>
    Piloto.Bar.Visibility BarVisibility { get; }

    /// <summary>Shows the bar and gives it the focus (dictation, settings needs).</summary>
    void Reveal();

    /// <summary>The second Esc: the bar hides.</summary>
    void HideBar();

    /// <summary>A request ended with an answer: the bar shows the Done header (steps and time).</summary>
    void MarkDone();

    /// <summary>A request started: the bar's 40 ms tick runs (it already does, except after the window closed).</summary>
    void KeepTicking();

    /// <summary>The settings window is open.</summary>
    bool SettingsOpen { get; }

    /// <summary>Opens Settings (reconnect: goes back to the connection page after a failed sign-in).</summary>
    void OpenSettings(bool reconnect = false);
}
