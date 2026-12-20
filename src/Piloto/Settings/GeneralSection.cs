// The general options: the General section of the settings window.
using Piloto.Actions;
using Piloto.Bar;
using Piloto.Connection;
using Piloto.Infrastructure;
using Piloto.Ui;
using static Piloto.App.PilotContext;
namespace Piloto.Settings;

/// <summary>
/// General: the shortcut, the theme, how far the user's mouse must move to take back control, the quick suggestions, the
/// version and the update check. Everything applies at once; a failed write restores the value with a warning.
/// </summary>
internal sealed class GeneralSection : SettingsSection
{
    readonly Dropdown pointerMode = new() { Name = "pointerMode" }, idleTime = new() { Name = "idleTime" };
    // The minutes of the idle timeout, in the order of the list.
    static readonly int[] IdleChoices = [1, 5, 15, 30, 60];
    readonly Label appVersion = new TextBlock(), updateStatus = Note();
    readonly PillButton checkUpdates = new(PillKind.Outline) { Name = "checkUpdates" };
    readonly CheckBox automaticUpdates = new ToggleSwitch { Name = "automaticUpdates" };
    readonly Segmented themeChoice = new() { Name = "theme", AccessibleName = Tr("Theme") };
    readonly PillButton clearRecent = new(PillKind.Outline) { Name = "clearRecent", Text = Tr("Clear") };
    readonly KeyCap shortcut = new() { Name = "shortcut" };
    readonly SettingsRow autoRow;
    readonly Label trayNote = Note(), recentHint = Note(), shortcutHint = Note(), pointerHint = Note();

    /// <summary>Builds the General page.</summary>
    internal GeneralSection(SettingsWindow window) : base(window, "Options", "optionsPage")
    {
        pointerMode.Items.AddRange([new SpeedOption("sensitive", Tr("Sensitive · 5 px")),
            new SpeedOption("standard", Tr("Standard · 10 px")), new SpeedOption("controller", Tr("Controller · 16 px"))]);
        themeChoice.Items = [Tr("Light"), Tr("Dark"), Tr("System")];
        idleTime.Items.AddRange(IdleChoices.Select(m => m + " min").ToArray());
        shortcutHint.Text = Tr("Ctrl + Space; Alt + Space if the first one is taken");
        pointerHint.Text = Tr("How much you need to move for Piloto to stop and hand back control");
        recentHint.Text = Tr("The last 3 completed requests appear when you open the bar");
        var pointerRow = new SettingsRow(Tr("Sensitivity to your mouse"), pointerMode) { Name = "pointerRow", FieldWidth = 220 };
        pointerRow.Hint(pointerHint);
        var versionRow = new SettingsRow("", checkUpdates) { Name = "versionRow" };
        versionRow.Title.DataBindings.Add("Text", appVersion, "Text");
        versionRow.Hint(updateStatus);
        autoRow = new SettingsRow(Tr("Check GitHub daily for updates"), automaticUpdates) { Name = "automaticRow" };
        Add(new SectionHeader(Tr("General"), Tr("Shortcut, appearance and updates.")),
            new SettingsCard(
                new SettingsRow(Tr("Shortcut to open"), shortcut).Hint(shortcutHint),
                new SettingsRow(Tr("Theme"), themeChoice) { Name = "themeRow" },
                pointerRow,
                new SettingsRow(Tr("Keep the connection"), idleTime).Hint(Note()
                    .With(Tr("How long Piloto stays ready after a request, keeping the conversation context"))),
                new SettingsRow(Tr("Quick suggestions"), clearRecent).Hint(recentHint),
                versionRow, autoRow) { Name = "generalCard" },
            trayNote);
        trayNote.Text = Tr("While working, Piloto moves to the tray. Use the shortcut to bring it back, or choose Stop from the tray.");
        checkUpdates.Text = Tr("Check for Updates"); automaticUpdates.Text = Tr("Check GitHub daily for updates");
        Wire();
    }

    /// <inheritdoc/>
    internal override string Title => Tr("General");

    /// <inheritdoc/>
    internal override string Hint => Tr("Shortcut, theme, version");

    void Wire()
    {
        checkUpdates.Click += async (_, _) => { try { await Pilot.CheckForUpdates(); } catch (Exception e) { Warning(e.Message); } };
        // $("pointerMode").onchange: on a failed write the control returns to the saved value with a warning.
        pointerMode.SelectedIndexChanged += (_, _) =>
        {
            if (pointerMode.SelectedItem is not SpeedOption m || !Window.Visible || Loading) return;
            try { Pilot.Services.Actions.ApplyPointerMode(m.Id); }
            catch (Exception e)
            {
                Revert(() => pointerMode.SelectedItem = pointerMode.Items.Cast<SpeedOption>()
                    .FirstOrDefault(o => o.Id == InputGuard.Mode(Str(Config["pointerMode"]))));
                Warning(Tr(e.Message));
            }
        };
        idleTime.SelectedIndexChanged += (_, _) =>
        {
            if (!Window.Visible || Loading) return;
            try { Pilot.ApplyPreference("idleMinutes", IdleChoices[idleTime.SelectedIndex]); Pilot.Services.Connection.RestartIdle(); }
            catch (Exception e) { Revert(() => idleTime.SelectedIndex = IdleIndex(Str(Config["idleMinutes"]))); Warning(Tr(e.Message)); }
        };
        automaticUpdates.CheckedChanged += (_, _) =>
        {
            if (!Window.Visible || Loading) return;
            try { Pilot.SetAutomaticUpdates(automaticUpdates.Checked); }
            catch (Exception e) { Revert(() => automaticUpdates.Checked = True(Config["automaticUpdates"])); Warning(Tr(e.Message)); }
        };
        themeChoice.SelectionChanged += () =>
        {
            if (!Window.Visible || Loading) return;
            try { Pilot.ApplyTheme(themeChoice.SelectedIndex switch { 0 => "light", 1 => "dark", _ => "system" }); }
            catch (Exception e) { Warning(Tr(e.Message)); }
        };
        clearRecent.Click += (_, _) =>
        {
            try { Pilot.ClearRecent(); clearRecent.Enabled = false; } catch (Exception e) { Warning(Tr(e.Message)); }
        };
    }

    // The chosen minutes in the list (5 by default; a value not in the list falls back to it).
    static int IdleIndex(string? value)
    {
        int minutes = int.TryParse(value, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var n) ? Math.Clamp(n, 1, 60) : ConnectionService.DefaultIdleMinutes;
        int index = Array.IndexOf(IdleChoices, minutes);
        return index >= 0 ? index : Array.IndexOf(IdleChoices, ConnectionService.DefaultIdleMinutes);
    }

    // Puts a control back to the saved value without applying it again.
    void Revert(Action restore)
    {
        Loading = true;
        try { restore(); }
        finally { Loading = false; }
    }

    /// <inheritdoc/>
    internal override void Load()
    {
        UpdateProgress(Pilot.Services.Updates.Progress);
        shortcut.Text = Pilot.shortcutLabel;
        var mode = InputGuard.Mode(Str(Config["pointerMode"]) ?? "standard");
        pointerMode.SelectedItem = pointerMode.Items.Cast<SpeedOption>().FirstOrDefault(o => o.Id == mode) ?? pointerMode.Items[1];
        appVersion.Text = "Piloto " + AppVersion.Current;
        automaticUpdates.Checked = True(Config["automaticUpdates"]);
        idleTime.SelectedIndex = IdleIndex(Str(Config["idleMinutes"]));
        themeChoice.Display(BarStyle.Preference switch { "light" => 0, "dark" => 1, _ => 2 });
        clearRecent.Enabled = Recent.Read(Config["recent"]).Length > 0;
        // Run from the repository there is nothing to check: the button goes away and the status says why.
        checkUpdates.Visible = Pilot.Services.Updates.Available;
        automaticUpdates.Visible = autoRow.Visible = Pilot.Services.Updates.IsPackaged == true;
    }

    /// <inheritdoc/>
    internal override void Dress(BarStyle theme) => DressNote(trayNote, theme);

    /// <summary>ui("updateProgress", text): the check button waits and the status shows the progress.</summary>
    internal void UpdateProgress(string text)
    {
        checkUpdates.Enabled = text.Length == 0;
        updateStatus.Text = text.Length > 0 ? text
            : Pilot.Services.Updates.Available ? Tr("Updates from GitHub") : UpdateService.Unavailable;
    }
}
