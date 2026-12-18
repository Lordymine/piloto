using System.Diagnostics;
using Piloto.App;
namespace Piloto.Infrastructure;

/// <summary>
/// The app's update check: created when the tray is built (<see cref="PilotService.Start"/>), triggered by the
/// tray and by Settings, scheduled daily when the "automaticUpdates" preference is on. Reports progress through
/// <see cref="ProgressChanged"/> and keeps the last progress text for a settings window opened midway.
/// </summary>
/// <remarks>
/// Only the app installed by the Velopack Setup (<see cref="Installation.IsInstalled"/>) updates itself: <see cref="PilotoUpdates"/> checks
/// the Piloto releases on GitHub (with pre-releases) and Velopack downloads and applies when the user asks. Running from the repository
/// (<c>bin/</c>) there are no updates: <see cref="Available"/> is false and the tray and Settings say so.
/// </remarks>
internal sealed class UpdateService : PilotService
{
    PilotoUpdates? updates;

    /// <summary>Creates the check (not started yet).</summary>
    internal UpdateService(PilotServices services) : base(services) { }

    /// <summary>The check in progress, shown again by a settings window opened midway.</summary>
    internal string Progress { get; private set; } = "";

    /// <summary>The progress text changed (after <see cref="Progress"/>); the window shows it in the tray and in Settings.</summary>
    internal event Action<string>? ProgressChanged;

    /// <summary>Busy or with voice active: no update is installed while this returns true.</summary>
    internal Func<bool> Busy { get; set; } = () => true;

    /// <summary>stop() before restarting.</summary>
    internal Action BeforeRestart { get; set; } = () => { };

    /// <summary>True when the app is installed by Velopack; null before the tray builds the check.</summary>
    internal bool? IsPackaged => updates?.IsPackaged;

    /// <summary>Updates are available: the app was installed by the Setup (false when running from the repository).</summary>
    internal bool Available => updates != null;

    /// <summary>The text shown when there are no updates (the app runs from the repository).</summary>
    internal static string Unavailable => I18n.Tr("Updates are only available in the installed version");

    /// <summary>Checks now (the tray item and Settings: <paramref name="manual"/> shows the progress).</summary>
    internal Task Check(bool manual = true) => updates?.Check(manual) ?? Task.CompletedTask;

    /// <summary>Turns the daily check on or off (the caller saves the preference).</summary>
    internal void Schedule(bool enabled) => updates?.Schedule(enabled);

    /// <summary>Saves the "automaticUpdates" preference (preferences.json) and applies it.</summary>
    internal void SetAutomatic(bool enabled)
    {
        Context.Save(next => next["automaticUpdates"] = enabled);
        updates?.Schedule(enabled);
    }

    /// <summary>Creates the check with the tray and the window's dialogs; the caller adds the tray item.</summary>
    protected override void OnStart()
    {
        updates = Installation.Manager is { } manager ? Installed(manager) : null;
    }

    // The installed app checks the Piloto releases through Velopack.
    PilotoUpdates Installed(Velopack.UpdateManager manager) => new()
    {
        Feed = new VelopackFeed(manager),
        Tr = (text, values) => I18n.Tr(text, values),
        ShowMessageBox = options => Task.FromResult(ShowDialog(options)),
        OpenExternal = Open,
        NotificationSupported = () => Window.HasTray,
        Notify = (title, body, click) => Window.Notify(title, body, click),
        Busy = () => Busy(),
        BeforeRestart = () => BeforeRestart(),
        Progress = text => { Progress = text; ProgressChanged?.Invoke(text); },
    };

    static Task Open(string url)
    {
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        return Task.CompletedTask;
    }

    /// <summary>Disposes of the check's timers.</summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing) updates?.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>Applies the saved "automaticUpdates" preference (once the tray item exists).</summary>
    internal void ScheduleSaved() => updates?.Schedule(True(Config["automaticUpdates"]));

    int ShowDialog(DialogOptions options)
    {
        var buttons = options.Buttons.Select(text => new TaskDialogButton(text)).ToArray();
        var page = new TaskDialogPage { Caption = options.Title, Heading = options.Message, Text = options.Detail,
            Icon = TaskDialogIcon.Information };
        foreach (var button in buttons) page.Buttons.Add(button);
        page.DefaultButton = buttons[options.DefaultId];
        var chosen = TaskDialog.ShowDialog(Window, page);
        int index = Array.IndexOf(buttons, chosen);
        return index < 0 ? options.CancelId : index;
    }
}
