// What every service of the bar shares: config, preferences, status, log and the interface thread.
using System.Text.Json.Nodes;
using Piloto.Connection;
using Piloto.Infrastructure;
using Piloto.Models;
namespace Piloto.App;

/// <summary>
/// The state the bar's services share and the bridge to the UI thread. One per bar window; the window
/// creates it and hands it to every <see cref="PilotService"/>. It has no rules of its own: config, preferences file, key
/// store, local services and language are the live values (preferences.json as loaded and saved), the status line is the
/// window's, and <see cref="Post"/>/<see cref="OnUi"/> carry work to the window's thread.
/// </summary>
internal sealed class PilotContext
{
    readonly Control window;

    /// <summary>Creates the context of a bar window (called by the <c>BarWindow</c> constructor).</summary>
    /// <param name="window">The bar window: owner of the dialogs, the handle and the message loop.</param>
    /// <param name="controls">The bar controls whose values are its state (<see cref="Bar"/> reads and writes them).</param>
    internal PilotContext(Control window, BarControls controls)
    {
        this.window = window;
        Bar = new BarModel(controls);
    }

    /// <summary>The bar's state (the request, the cloud switch, the chosen microphone…), separate from the controls.</summary>
    internal BarModel Bar { get; }

    /// <summary>Turned on by the test projects (TestMode, Scenarios) in every test or tool run, before the bar
    /// is built: nothing real is read or written (preferences, keys, logs, services).</summary>
    /// <remarks>The value lives in <c>Infrastructure.Isolation</c>, so <c>DiagnosticLog</c> does not depend on App.</remarks>
    internal static bool Isolated { get => Isolation.Active; set => Isolation.Active = value; }

    /// <summary>The live preferences (preferences.json): the object every later save writes from.</summary>
    internal JsonObject Config { get; set; } = [];

    /// <summary>Where <see cref="Config"/> is loaded from and saved to.</summary>
    internal Preferences PreferencesFile { get; set; } = new();

    /// <summary>The DPAPI store of the provider keys.</summary>
    internal IKeyStore KeyStore { get; } = new WindowsKeyStore();

    /// <summary>Discovery of the local services (Ollama, Studio, whisper-server).</summary>
    internal LocalServices LocalServices { get; set; } = new();

    /// <summary>The language of the active connection ("auto" until one is activated).</summary>
    internal string Language { get; set; } = "auto";

    /// <summary>
    /// The bar's status line. The known English status texts of the clients and the guard appear in the UI
    /// language (<see cref="StatusText.Localize(string)"/>); whoever reads them elsewhere (the model, the logs) keeps the English.
    /// </summary>
    internal string Status { get => Bar.Status; set => Bar.Status = StatusText.Localize(value); }

    /// <summary>The bar window, as the owner of dialogs and for its handle.</summary>
    internal Control Window => window;

    /// <summary>True after the bar window has been disposed.</summary>
    internal bool Disposed => window.IsDisposed;

    /// <summary>Queues an action on the UI thread (Control.BeginInvoke: throws without a window handle).</summary>
    internal void Post(Action action) => window.BeginInvoke(action);

    /// <summary>Runs an action on the UI thread: right away when already on it, otherwise queued; nothing after the window has been
    /// disposed. Safe to call from any thread.</summary>
    internal void OnUi(Action action)
    {
        if (window.IsDisposed) return;
        if (window.InvokeRequired) { try { window.BeginInvoke(action); } catch (InvalidOperationException) { } }
        else action();
    }

    /// <summary>Saves a preference change: a copy of the live config is changed and saved, and only then becomes the config
    /// (a failed save leaves the config as it was and propagates the exception).</summary>
    internal void Save(Action<JsonObject> change)
    {
        var next = (JsonObject)Config.DeepClone();
        change(next);
        PreferencesFile.Save(next);
        Config = next;
    }

    /// <summary>The diagnostic log (nothing sensitive: never keys, never typed text).</summary>
    internal static void Log(string message) => DiagnosticLog.Write(message);

    /// <summary>A preference as text, or null when missing or not text.</summary>
    internal static string? Str(JsonNode? node) => LocalServices.Text(node);

    /// <summary>A preference that is the JSON value true.</summary>
    internal static bool True(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    /// <summary>The UI text in the user's language (I18n.Tr).</summary>
    internal static string Tr(string key) => I18n.Tr(key);
}
