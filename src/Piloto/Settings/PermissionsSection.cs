// The access checks of Windows: the Permissions section of the settings window.
using System.Diagnostics;
using System.Text.Json.Nodes;
using Piloto.Infrastructure;
using Piloto.Ui;
using static Piloto.App.PilotContext;
namespace Piloto.Settings;

/// <summary>
/// Permissions: what Piloto can reach — desktop control, screen capture and the microphone (whose button lives in Voice)
/// with their checks — plus sending the control names to the model and the diagnostic log. The control names apply at
/// once; the checks run here and before listening starts.
/// </summary>
internal sealed class PermissionsSection : SettingsSection
{
    readonly Label inputName = new(), inputDetail = Note(), screenDetail = Note();
    readonly PillButton inputPerm = new(PillKind.Outline) { Name = "inputPerm" },
        screenPerm = new(PillKind.Outline) { Name = "screenPerm" };
    readonly PillButton micPerm = new(PillKind.Outline) { Name = "micPerm" }, checkAll = new(PillKind.Outline) { Name = "checkAll" };
    readonly SettingsRow controlOptions = new(Tr("Send control names to the model"));
    readonly CheckBox shareControls = new ToggleSwitch { Name = "shareControls" };
    readonly PillButton openLogs = new(PillKind.Outline) { Name = "openLogs", Text = Tr("Open folder") };
    readonly StatusCard inputCard, screenCard, adminCard = new();
    readonly Label logHint = Note();
    readonly HashSet<string> tested = [];
    Permissions.Status permissions = Permissions.Of("win32");
    // The logical hidden state, kept apart from WinForms' effective visibility (a hidden tab hides its children).
    bool controlsOffered = true;

    /// <summary>Builds the Permissions page.</summary>
    internal PermissionsSection(SettingsWindow window) : base(window, "Permissions", "permissionPage")
    {
        inputCard = new StatusCard(inputPerm) { Name = "inputCard" };
        screenCard = new StatusCard(screenPerm) { Name = "screenCard" };
        controlOptions.Hint(Note("controlsNote")).AddRight(shareControls);
        controlOptions.Hints[0].Text =
            Tr(
            "Piloto checks targets locally. This also sends active window labels and positions with screen requests. Labels may include " +
            "private text you can’t see.");
        logHint.Text = Tr("Stays on this computer for 7 days, with the requests and the steps. The answers are not recorded.");
        Add(new SectionHeader(Tr("Permissions and privacy"), Tr("What Piloto can access and what leaves your computer."), checkAll),
            new CardGrid(3, inputCard, screenCard, adminCard) { Name = "permissionCards" },
            new SettingsCard(controlOptions, new SettingsRow(Tr("Diagnostic log"), openLogs).Hint(logHint)) { Name = "privacyCard" });
        adminCard.Set(Tr("Administrator windows"), Tr("Limited"),
            Tr("Windows blocks the mouse in elevated apps, such as Task Manager."), false, true);
        checkAll.Text = Tr("Check all");
        shareControls.Text = Tr("Share control names with the model");
        inputPerm.Click += async (_, _) => await CheckAccess(["input"]);
        screenPerm.Click += async (_, _) => await CheckAccess(["screen"]);
        micPerm.Click += async (_, _) => await CheckAccess(["mic"]);
        checkAll.Click += async (_, _) => await CheckAccess(["input", "screen", "mic"]);
        Immediate(shareControls, on => Pilot.ApplyPreference("shareControls", on && (Str(Config["provider"]) ?? "") != "minicpm"),
            () => True(Config["shareControls"]));
        openLogs.Click += (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(DiagnosticLog.Folder);
                Process.Start(new ProcessStartInfo(DiagnosticLog.Folder) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception e) { Warning(e.Message); }
        };
    }

    /// <inheritdoc/>
    internal override string Title => Tr("Permissions");

    /// <inheritdoc/>
    internal override string Hint => Tr("Access and privacy");

    /// <summary>The microphone's access button (shown in Voice, checked here).</summary>
    internal PillButton MicButton => micPerm;

    /// <summary>The access checks are running (the menu and the action buttons wait).</summary>
    internal bool Checking { get; private set; }

    /// <inheritdoc/>
    internal override void Load() => tested.Clear();

    /// <inheritdoc/>
    internal override void Collect(JsonObject prefs, SettingsSave save) => prefs["shareControls"] = controlsOffered
        && shareControls.Checked;

    /// <summary>Whether the connection offers sending the control names (MiniCPM does not), and the switch's value for it
    /// (null keeps the current one).</summary>
    internal void OfferControls(bool offered, bool? share)
    {
        controlOptions.Visible = controlsOffered = offered;
        if (share is bool value) shareControls.Checked = value;
    }

    /// <summary>Back in the window (Permissions or Voice visible): the states are read again and the tests forgotten.</summary>
    internal async Task RecheckOnActivate()
    {
        if (Checking) return;
        tested.Clear();
        await RefreshStates();
    }

    bool IsReady(string name, string state) => state == "ready" || (state == "test" && tested.Contains(name));
    string StateOf(string name) => name switch { "input" => Permissions.Input, "screen" => permissions.Screen, _ => permissions.Mic };

    /// <summary>Reads the access states and shows them on the buttons and the state cards.</summary>
    internal Task RefreshStates()
    {
        permissions = SettingsWindow.PermissionsAction(null);
        inputName.Text = Tr("Desktop control");
        inputDetail.Text = Tr(permissions.Detail);
        screenDetail.Text = Tr(permissions.ScreenDetail ?? "Read your screen to locate controls.");
        foreach (var (name, button) in new[] { ("input", inputPerm), ("screen", screenPerm), ("mic", micPerm) })
        {
            var state = StateOf(name);
            bool ready = IsReady(name, state);
            button.Enabled = !ready && !Checking && state != "restricted";
            button.Text = ready ? Tr("✓ Ready")
                : state switch { "settings" => Tr("Settings ↗"), "restricted" => Tr("Restricted"), "help" => Tr("Setup ↗"),
                "allow" => Tr("Allow ↗"), _ => Tr("Test") };
        }
        // The state cards of the design (badge, explanation, the button only while something can be done).
        string Badge(string name) => IsReady(name, StateOf(name)) ? Tr("Allowed")
            : StateOf(name) == "restricted" ? Tr("Limited") : Tr("Check");
        inputCard.Set(Tr("Desktop control"), Badge("input"), inputDetail.Text, IsReady("input", StateOf("input")),
            StateOf("input") == "restricted");
        screenCard.Set(Tr("Screen capture"), Badge("screen"), screenDetail.Text, IsReady("screen", StateOf("screen")),
            StateOf("screen") == "restricted");
        inputPerm.Visible = !IsReady("input", StateOf("input"));
        screenPerm.Visible = !IsReady("screen", StateOf("screen"));
        return Task.CompletedTask;
    }

    async Task CheckPermission(string name)
    {
        if (StateOf(name) == "help") { SettingsWindow.PermissionsAction("help"); return; }
        if (name == "input") { SettingsWindow.PermissionsAction("input"); return; }
        try
        {
            if (name == "screen") { using var shot = Piloto.Desktop.Capture.Screen(); }
            else await Permissions.Sample(Pilot.Context.Bar.Microphone, CancellationToken.None);
            tested.Add(name);
        }
        catch (Exception e)
        {
            if (name == "mic") SettingsWindow.PermissionsAction(name);
            throw new InvalidOperationException(Tr("{permission} access failed. {error}", new Dictionary<string,
                string> { ["permission"] = Tr(name == "mic" ? "Microphone" : "Screen"), ["error"] = e.Message }));
        }
    }

    /// <summary>Checks access (one or all), with the menu and the buttons waiting; failures show as a single warning.</summary>
    internal async Task CheckAccess(string[] names)
    {
        if (Checking) return;
        Checking = true;
        Window.Buttons();
        Warning();
        checkAll.Enabled = false;
        Window.EnableTabs(false);
        var errors = new List<string>();
        try
        {
            await RefreshStates();
            foreach (var name in names)
            {
                if (!Window.Visible) break;
                if (IsReady(name, StateOf(name))) continue;
                if (StateOf(name) == "help" && names.Length > 1)
                {
                    errors.Add(Tr(name == "input" ? permissions.Detail : permissions.ScreenDetail ?? ""));
                    continue;
                }
                try { await CheckPermission(name); }
                catch (Exception e) { errors.Add(Tr(e.Message)); }
            }
        }
        finally
        {
            Checking = false;
            checkAll.Enabled = true;
            Window.EnableTabs(true);
            Window.Buttons();
            await RefreshStates();
            if (errors.Count > 0) Warning(string.Join(" ", errors));
        }
    }
}
