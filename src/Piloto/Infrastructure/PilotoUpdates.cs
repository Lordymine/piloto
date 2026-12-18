// The installed app updates from the Piloto releases on GitHub through Velopack, with a user-driven lifecycle:
// check, ask, download with progress, wait for the session to stop and restart only when the user asks.
using Velopack;
namespace Piloto.Infrastructure;

/// <summary>
/// The options of an update dialog: type, title, message, detail, buttons and the default and cancel indexes.
/// </summary>
internal sealed record DialogOptions(string Type, string Title, string Message, string Detail, string[] Buttons, int DefaultId,
    int CancelId);

/// <summary>
/// The update check that <see cref="UpdateService"/> drives when the app is installed: <see cref="PilotoUpdates"/>
/// (Velopack, Piloto releases).
/// </summary>
internal interface IUpdateCheck : IDisposable
{
    /// <summary>Download and install are available (packaged release); only then can the daily check be turned on.</summary>
    bool IsPackaged { get; }
    /// <summary>Checks and drives the update; <paramref name="manual"/> shows progress and dialogs.</summary>
    Task Check(bool manual = true);
    /// <summary>Turns the automatic check on or off (30 s after turning it on, then every 24 h).</summary>
    void Schedule(bool enabled);
}

/// <summary>
/// The release feed of the installed app: the current version, the search for a newer version, the download and the swap with a restart.
/// <see cref="VelopackFeed"/> in the app; a fake feed in the tests.
/// </summary>
internal interface IReleaseFeed
{
    /// <summary>The installed version (SemVer, e.g. "0.0.1-alpha").</summary>
    string Current { get; }
    /// <summary>Queries the releases; returns the newest available version, or null when the installed one is the newest.</summary>
    Task<string?> Find();
    /// <summary>Downloads the version found by <see cref="Find"/>; <paramref name="progress"/> receives 0–100.</summary>
    Task Download(Action<int> progress);
    /// <summary>Closes the app, applies the downloaded version and opens the new one (does not return).</summary>
    void ApplyAndRestart();
}

/// <summary>The Velopack <see cref="IReleaseFeed"/>: the <see cref="UpdateManager"/> with the Piloto GitHub releases.</summary>
internal sealed class VelopackFeed(UpdateManager manager) : IReleaseFeed
{
    UpdateInfo? found;

    /// <inheritdoc/>
    public string Current => manager.CurrentVersion?.ToString() ?? AppVersion.Current;

    /// <inheritdoc/>
    public async Task<string?> Find()
    {
        found = await manager.CheckForUpdatesAsync().ConfigureAwait(true);
        return found?.TargetFullRelease.Version.ToString();
    }

    /// <inheritdoc/>
    public Task Download(Action<int> progress) =>
        manager.DownloadUpdatesAsync(found ?? throw new InvalidOperationException("No update found."), progress);

    /// <inheritdoc/>
    public void ApplyAndRestart() =>
        manager.ApplyUpdatesAndRestart(found?.TargetFullRelease ?? throw new InvalidOperationException("No update found."));
}

/// <summary>
/// The update cycle of the installed app (check, ask, download with progress, wait for the session to stop, restart when the
/// user asks), over the Piloto releases through Velopack.
/// Accepts pre-releases (0.0.1-alpha is one). Created by <see cref="UpdateService"/> only when <see cref="Installation"/>
/// says the app is installed.
/// </summary>
internal sealed class PilotoUpdates : IUpdateCheck
{
    static readonly TimeSpan Day = TimeSpan.FromDays(1);

    /// <summary>The release feed (Velopack in the app).</summary>
    internal required IReleaseFeed Feed { get; init; }
    /// <summary>The translation of the texts (default: English).</summary>
    internal Func<string, IReadOnlyDictionary<string, string>?, string> Tr
    {
        get;
        init;
    } = (text, values) => I18n.Translate("en", text, values);
    /// <summary>Shows a dialog and returns the index of the chosen button.</summary>
    internal Func<DialogOptions, Task<int>> ShowMessageBox { get; init; } = _ => Task.FromResult(1);
    /// <summary>Opens a URL in the default browser.</summary>
    internal Func<string, Task> OpenExternal { get; init; } = _ => Task.CompletedTask;
    /// <summary>There is somewhere to notify (the tray).</summary>
    internal Func<bool> NotificationSupported { get; init; } = () => false;
    /// <summary>Shows a notification (title, body, action on click).</summary>
    internal Action<string, string, Action> Notify { get; init; } = (_, _, _) => { };
    /// <summary>A session is active: do not restart to install.</summary>
    internal Func<bool> Busy { get; init; } = () => true;
    /// <summary>Called before closing the app to install (stops the session).</summary>
    internal Action BeforeRestart { get; init; } = () => { };
    /// <summary>Receives the progress text ("" clears it).</summary>
    internal Action<string> Progress { get; init; } = _ => { };

    /// <summary>Always true: the installed app downloads and installs.</summary>
    public bool IsPackaged => true;
    /// <summary>The automatic check is on.</summary>
    internal bool Enabled { get; private set; }
    bool checking;
    string? ready, notified;
    System.Threading.Timer? launchTimer, timer;
    string T(string text, IReadOnlyDictionary<string, string>? values = null) => Tr(text, values);
    static Dictionary<string, string> Version(string version) => new() { ["version"] = version };

    /// <summary>Disposes of the two timers of the automatic check.</summary>
    public void Dispose()
    {
        launchTimer?.Dispose(); timer?.Dispose(); launchTimer = timer = null;
    }

    /// <inheritdoc/>
    public void Schedule(bool enabled)
    {
        Dispose();
        Enabled = enabled;
        if (!Enabled) return;
        launchTimer = new System.Threading.Timer(_ => _ = Check(false), null, TimeSpan.FromSeconds(30),
            System.Threading.Timeout.InfiniteTimeSpan);
        timer = new System.Threading.Timer(_ => _ = Check(false), null, Day, Day);
    }

    /// <inheritdoc/>
    public async Task Check(bool manual = true)
    {
        if (checking) return;
        checking = true;
        if (manual) Progress(T("Checking for updates…"));
        try
        {
            var update = ready ?? await Feed.Find();
            if (update == null)
            {
                if (manual) await Confirm(T("Piloto is up to date"),
                    T("You’re running {version}. No newer compatible download is available.", Version(Feed.Current)));
                return;
            }
            if (!manual) { Remind(update); return; }
            if (ready == null)
            {
                bool accept = await Confirm(T("Piloto {version} is available", Version(update)),
                    T("Current version {version}. Download the update now? You’ll choose when to restart.", Version(Feed.Current)),
                    "Download update");
                if (!accept) return;
                await Download(update);
                ready = update;
            }
            await Restart(update);
        }
        catch (Exception) { if (manual) await Failure(); }
        finally
        {
            checking = false;
            if (manual) Progress("");
        }
    }

    /// <summary>Reports that the update failed and offers to open the Piloto releases page.</summary>
    internal async Task Failure()
    {
        if (await Confirm(T("Couldn’t complete the update"), T("Check your connection or download a release from GitHub."),
            "View releases")) await OpenExternal(Installation.Releases);
    }

    // The automatic check only notifies, once per version, when there is a tray to notify on.
    void Remind(string update)
    {
        if (!Enabled || notified == update || !NotificationSupported()) return;
        Notify(T("Piloto {version} is available", Version(update)), T("Review the update or install it later from the tray."),
            () => _ = Check());
        notified = update;
    }

    async Task Download(string update)
    {
        Progress(T("Downloading Piloto {version}…", Version(update)));
        await Feed.Download(percent => Progress(T("Downloading update · {percent}%", new Dictionary<string, string>
        {
            ["percent"] = Math.Clamp(percent, 0, 100).ToString(System.Globalization.CultureInfo.CurrentCulture)
        })));
        Progress("");
    }

    async Task Restart(string update)
    {
        if (Busy())
        {
            await Confirm(T("Update downloaded"), T("Stop the current session, then choose Check for Updates again to restart."));
            return;
        }
        if (!await Confirm(T("Piloto {version} is ready", Version(update)),
            T("Restart to install the update. Your preferences will be preserved."), "Restart and install")) return;
        if (Busy()) { await Confirm(T("A session is active"), T("Stop the session before restarting.")); return; }
        BeforeRestart();
        Feed.ApplyAndRestart();
    }

    async Task<bool> Confirm(string message, string detail, string? action = null)
    {
        int response = await ShowMessageBox(new DialogOptions("info", T("Piloto updates"), message, detail,
            action != null ? [T(action), T("Later")] : [T("OK")], 0, action != null ? 1 : 0));
        return action != null && response == 0;
    }
}
