// The bar window: it builds the controls, creates the services (PilotServices: Connection, Voice, Agent, Conversation,
// Actions, Updates, Recording) and the capsule (CapsuleBar), wires the window events to them and updates the controls.
// The bar as the visibility controller sees it and its UI Automation pass-through are in BarWindow.Visibility.cs.
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Bar;
using Piloto.Settings;
using Piloto.Voice;
using static Piloto.Desktop.Win32;
namespace Piloto.App;

/// <summary>
/// The Piloto bar: a window with the full panel (BarControls) and the capsule (CapsuleBar), the tray (TrayMenu) and the
/// services that do the work (<see cref="Services"/>). The window only creates the services, subscribes to their events and
/// updates its controls; it implements <see cref="IPilotWindow"/> for what the services ask of it.
/// </summary>
internal partial class BarWindow : Form, IPilotWindow
{
    /// <summary>The state the bar's services share.</summary>
    internal PilotContext Context { get; }
    /// <summary>The services the bar is made of.</summary>
    internal PilotServices Services { get; }
    readonly System.Windows.Forms.Timer timer = new() { Interval = 40 };
    /// <summary>The bar controls that hold state.</summary>
    internal BarControls Widgets { get; } = new();
    /// <summary>Shortcut for the panel's request field (Widgets.Input); lowercase name inherited from the Pilot class.</summary>
    internal TextBox input => Widgets.Input;
    /// <summary>Shortcut for the vision switch (Widgets.Screen): when on, the screen goes to the model and the preview is updated.</summary>
    internal CheckBox screen => Widgets.Screen;
    /// <summary>Shortcut for the Send request button (Widgets.Ask); the click calls ActionService.Work(false).</summary>
    internal Button ask => Widgets.Ask;
    /// <summary>Shortcut for the Run button (Widgets.Run): confirms the proposal with ActionService.Work(true).</summary>
    internal Button run => Widgets.Run;
    /// <summary>Shortcut for the Cancel button (Widgets.Cancel): ActionService.StopAll.</summary>
    internal Button cancel => Widgets.Cancel;
    /// <summary>Shortcut for the microphone button (Widgets.Mic); the click calls VoiceService.Listen.</summary>
    internal Button mic => Widgets.Mic;
    /// <summary>Shortcut for the text of what the microphone heard (Widgets.Heard).</summary>
    internal Label heard => Widgets.Heard;
    /// <summary>Shortcut for the vision screen preview (Widgets.Preview).</summary>
    internal PictureBox preview => Widgets.Preview;
    /// <summary>Shortcut for the status line (Widgets.Status); the capsule shows it as the answer.</summary>
    internal TextBox status => Widgets.Status;
    readonly System.Windows.Forms.Timer live = new() { Interval = 250 };
    VoiceService Voice => Services.Voice;
    Piloto.Agent.AgentService Agent => Services.Agent;
    Piloto.Conversation.ConversationService Conversation => Services.Conversation;
    ActionService Actions => Services.Actions;
    Piloto.Connection.ConnectionService Connection => Services.Connection;
    /// <summary>The UI text in the user's language.</summary>
    internal static string Tr(string key) => PilotContext.Tr(key);
    /// <summary>True when the bar was excluded from screen capture (WDA_EXCLUDEFROMCAPTURE, set in Shown); without it
    /// vision does not turn on.</summary>
    internal bool excluded;
    /// <summary>Updates the vision screen preview (250 ms timer while vision is on; UI thread). On error,
    /// turns vision off and shows the message in the status.</summary>
    internal void Preview()
    {
        try
        {
            using var frame = Piloto.Desktop.Capture.Screen();
            var old = preview.Image;
            preview.Image = new Bitmap(frame, 440, Math.Max(1, 440 * frame.Height / frame.Width)); old?.Dispose();
        }
        catch (Exception ex) { screen.Checked = false; status.Text = ex.Message; }
    }
    /// <summary>Shortcut for the microphone level meter (Widgets.Meter).</summary>
    internal ProgressBar meter => Widgets.Meter;
    /// <summary>Shortcut for the cloud transcriber switch (Widgets.Cloud).</summary>
    internal CheckBox cloud => Widgets.Cloud;
    /// <summary>Shortcut for the microphone list (Widgets.Devices).</summary>
    internal ComboBox devices => Widgets.Devices;
    /// <summary>The bar appears without taking focus from the active app.</summary>
    protected override bool ShowWithoutActivation => true;

    /// <summary>The bar's capsule.</summary>
    internal CapsuleBar Capsule { get; private set; } = null!;
    TrayMenu? trayMenu;
    NotifyIcon? tray => trayMenu?.Icon;

    /// <summary>The tray icon, once the tray has been built (null in tests).</summary>
    internal NotifyIcon? Tray => tray;

    /// <summary>The bar shortcut as Settings shows it.</summary>
    internal string shortcutLabel => trayMenu?.ShortcutLabel ?? "Ctrl + Space";

    /// <summary>The bar's 40 ms tick (the capsule and the services follow it; UI thread).</summary>
    internal event EventHandler? Ticks { add => timer.Tick += value; remove => timer.Tick -= value; }

    /// <summary>The settings window, while it is open (null otherwise).</summary>
    internal SettingsWindow? SettingsWindow => settingsWindow;

    /// <summary>The bar as the visibility controller (Bar/Visibility.cs) sees it.</summary>
    internal IBarWindow Adapter() => new WindowAdapter(this);

    /// <summary>Builds the tray icon, its menu and the global shortcuts (only in the real app; called by Program).</summary>
    internal void SetupTray() => trayMenu = new TrayMenu(this);

    /// <summary>The tray menu announces itself as soon as its icon exists (called by the TrayMenu constructor).</summary>
    internal void AttachTray(TrayMenu menu) => trayMenu = menu;

    /// <summary>
    /// Builds the bar: controls, services (PilotServices) and the capsule, and wires the window events to the services — the 40 ms
    /// tick to Voice/Agent/Conversation/Actions, Enter and "Send request" to ActionService.Work(false), "Run" to
    /// Work(true), the microphone to VoiceService.Listen and closing to each service's stop.
    /// </summary>
    public BarWindow()
    {
        Context = new PilotContext(this, Widgets);
        Services = new PilotServices(Context, this);
        WireUpdates();
        var box = BuildPanel();
        WirePanel();
        WireCapsule(box);
    }
    // The update service asks the window whether work is pending and reports its progress in the tray and Settings.
    void WireUpdates()
    {
        Services.Updates.Busy = () => Actions.Source != null || Actions.Approval != null || Connection.Busy || Voice.Listening;
        Services.Updates.BeforeRestart = () => Actions.StopAll();
        Services.Updates.ProgressChanged += text =>
            {
                TrayTip(text.Length > 0 ? text : Voice.Listening ? Connection.ListeningTip() : "Piloto");
                settingsWindow?.UpdateProgress(text);
            };
    }
    // The window and its full panel (the controls of BarControls, in their tab order); returns the panel.
    FlowLayoutPanel BuildPanel()
    {
        Text = Piloto.Desktop.Destination.BarTitle; StartPosition = FormStartPosition.CenterScreen;
        Font = new Font(Piloto.Bar.BarStyle.Family, 10); BackColor = Color.FromArgb(23, 30, 43); ForeColor = Color.White;
        ClientSize = new(492, 718); FormBorderStyle = FormBorderStyle.None; MaximizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi; AutoScroll = true;
        var box = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), AutoScroll = true };
        Controls.Add(box);
        run.Enabled = false; ask.BackColor = Color.Teal;
        var pin = new CheckBox { Text = Tr("Always on top"), Width = 215, Height = 38, Checked = true };
        TopMost = true; pin.CheckedChanged += (_, _) => TopMost = pin.Checked;
        box.Controls.AddRange([new Label { Text = Tr("Piloto    /    Voice control"), Font = new Font("Segoe UI", 16, FontStyle.Bold),
            Width = 440, Height = 40 }, devices, mic, pin, cloud, meter, heard, screen, preview, input, ask, run, cancel, status]);
        Shown += (_, _) =>
        {
            excluded = SetWindowDisplayAffinity(Handle, 17);
            // With the bar kept on screen, UI Automation queries see through it.
            if (excluded) Piloto.Desktop.WindowsControls.Shield = BarPassThrough;
        };
        return box;
    }
    // The vision preview, the microphone and the closing of the panel's services.
    void WirePanel()
    {
        live.Tick += (_, _) => Preview();
        screen.CheckedChanged += (_, _) =>
        {
            if (screen.Checked && !excluded)
            {
                screen.Checked = false;
                status.Text = Tr("Couldn’t hide the panel from screen capture.");
                return;
            }
            live.Enabled = screen.Checked; if (!screen.Checked) Connection.StopChat();
            if (!screen.Checked) { preview.Image?.Dispose(); preview.Image = null; }
        };
        Voice.Start();
        timer.Tick += (_, _) => Voice.Tick();
        mic.Click += (_, _) => Voice.Listen();
        FormClosed += (_, _) =>
        {
            Connection.Stop();
            Actions.Stop();
            Connection.StopChat();
            live.Dispose();
            timer.Dispose();
            Voice.ReleaseTranscriber();
            preview.Image?.Dispose();
        };
    }
    // The capsule, the 40 ms tick of each service, the request buttons and the closing that waits for the request.
    void WireCapsule(FlowLayoutPanel box)
    {
        Capsule = new CapsuleBar(this, box);
        timer.Tick += (_, _) => Agent.Tick();
        // Hiding the bar (second Esc, the close button, the tray) ends the conversation: nothing streams unseen.
        VisibleChanged += (_, _) => { if (!Visible) Conversation.EndConversation(); };
        FormClosed += (_, _) => Conversation.EndConversation();
        timer.Tick += (_, _) => Conversation.Tick();
        Connection.Load();
        Shown += (_, _) => Actions.Driver.StartSession();
        AcceptButton = ask;
        timer.Tick += (_, _) => Actions.Tick();
        timer.Start();
        ask.Click += async (_, _) => await Actions.Work(false);
        run.Click += async (_, _) => await Actions.Work(true);
        cancel.Click += (_, _) => Actions.StopAll("Cancelado.");
        screen.CheckedChanged += (_, _) => Actions.ResetPlan();
        // app.quit(): stop everything, then close once the running request has unwound.
        FormClosing += (_, e) => { if (Actions.WorkPending) { Actions.Driver.EndRecovery(); Actions.StopAll(); e.Cancel = true; _ = CloseLater(); } };
    }
    async Task CloseLater() { await Task.Delay(50); if (!IsDisposed) Close(); }
    /// <summary>The services are disposed last, after every closing handler (the capsule's, the conversation's,
    /// the tray's).</summary>
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        Services.Dispose();
    }
    // The tray tooltip; NotifyIcon text is limited to 127 characters.
    void TrayTip(string text) { if (tray != null) tray.Text = text.Length > 127 ? text[..127] : text; }
    void IPilotWindow.TrayTip(string text) => TrayTip(text);
    bool IPilotWindow.HasTray => tray != null;
    bool IPilotWindow.SettingsOpen => settingsWindow != null;
    void IPilotWindow.OpenSettings(bool reconnect) => OpenSettings(reconnect);
    Visibility IPilotWindow.BarVisibility => BarVisibility;
    void IPilotWindow.Reveal() => Reveal();
    void IPilotWindow.HideBar() => Hide();
    void IPilotWindow.MarkDone() => Capsule.MarkDone();
    void IPilotWindow.KeepTicking() => timer.Start();
    void IPilotWindow.Notify(string title, string body, Action click)
    {
        if (tray == null) return;
        void Clicked(object? s, EventArgs e) { tray.BalloonTipClicked -= Clicked; click(); }
        tray.BalloonTipClicked += Clicked;
        tray.ShowBalloonTip(8000, title, body, ToolTipIcon.Info);
    }
    /// <summary>
    /// Display or resolution change (SystemEvents.DisplaySettingsChanged, subscribed by TrayMenu): stops the running request
    /// and redoes the capsule layout. May arrive from another thread; forwards to the UI thread.
    /// </summary>
    internal void DisplayChanged(object? sender, EventArgs e)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(() => DisplayChanged(sender, e)); return; }
        if (Actions.WorkPending) Actions.StopAll(Tr("Display changed. Ask again."));
        Actions.Driver.Displays.Choose(null);
        Capsule.SwitchMode(Capsule.compact);
    }
    /// <summary>Serves a second launch through the pipe (background loop): "stop" stops and hides the bar, anything
    /// else shows it.</summary>
    internal void ListenForInstances()
    {
        _ = Task.Run(async () =>
        {
            while (!IsDisposed)
            {
                try
                {
                    using var pipe = new System.IO.Pipes.NamedPipeServerStream(SingleInstance.PipeName, System.IO.Pipes.PipeDirection.In, 1,
                        System.IO.Pipes.PipeTransmissionMode.Byte,
                            System.IO.Pipes.PipeOptions.Asynchronous | System.IO.Pipes.PipeOptions.CurrentUserOnly);
                    await pipe.WaitForConnectionAsync();
                    using var reader = new StreamReader(pipe);
                    var message = await reader.ReadLineAsync();
                    if (IsDisposed) return;
                    BeginInvoke(() =>
                    {
                        if (message == "stop") { Actions.StopAll(); Hide(); }
                        else Reveal();
                    });
                }
                catch (Exception) when (!IsDisposed) { await Task.Delay(500); }
                catch (Exception) { return; }
            }
        });
    }
    /// <summary>
    /// Shows and activates the bar (shortcut, tray, second launch): leaves parked mode, follows the target window again,
    /// offers the recent requests again and focuses the field. With Settings open, brings it to the front instead of the bar.
    /// </summary>
    internal void Reveal()
    {
        BarVisibility.Parked = false;
        Actions.Track();
        // Opening the bar offers the recent requests again.
        if (!Visible) { Show(); Capsule.ShowSuggestions(); }
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        // While the settings window exists, the shortcut brings it back in front (hidden or just behind another app),
        // never the blocked command field.
        if (settingsWindow is { IsDisposed: false } open) { if (!open.Visible) open.Show(); open.Activate(); return; }
        Activate(); if (Capsule.compact) Widgets.Prompt.Focus(); else input.Focus();
    }
    /// <summary>
    /// Handles the registered global shortcuts: 107 (Ctrl+Alt+D) starts or stops dictation; 106 (Ctrl+Shift+Space) shows the
    /// bar and toggles the live conversation; 105 (Ctrl or Alt+Space) stops everything and hides when the bar or Settings is in
    /// front, otherwise shows the bar.
    /// </summary>
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x312 && m.WParam == 107) { Voice.Dictate(); return; }
        if (m.Msg == 0x312 && m.WParam == 106) { Reveal(); Conversation.ToggleConversation(); return; }
        if (m.Msg == 0x312 && m.WParam == 105)
        {
            // With the settings in front, the shortcut stops and hides the app too.
            var front = GetForegroundWindow();
            if (front == Handle || settingsWindow is { IsDisposed: false } open && front == open.Handle)
            {
                Actions.StopAll();
                settingsWindow?.Hide();
                Hide();
            }
            else Reveal();
            return;
        }
        base.WndProc(ref m);
    }
    /// <summary>"Hide and stop" (tray and capsule): turns off voice, stops everything, turns off vision and hides the bar.</summary>
    internal void HidePilot()
    {
        Voice.StopVoice();
        Actions.StopAll();
        screen.Checked = false;
        Hide();
    }
    static bool True(JsonNode? node) => PilotContext.True(node);
    // ---- settings ----
    /// <summary>The open settings window, or null; written by OpenSettings and cleared when it closes.</summary>
    internal SettingsWindow? settingsWindow;
    /// <summary>Manual update check (button in the General section).</summary>
    internal Task CheckForUpdates() => Services.Updates.Check(true);
    // A setting that applies at once, written like pointerMode (a copy of the live config, then config).
    /// <summary>
    /// Saves a preference that applies at once: changes a copy of the live config, saves it and only then swaps the config;
    /// a save failure propagates and leaves the config as it was. Called by the settings sections.
    /// </summary>
    internal void ApplyPreference(string name, System.Text.Json.Nodes.JsonNode? value)
    {
        var next = (JsonObject)Context.Config.DeepClone();
        next[name] = value;
        Context.PreferencesFile.Save(next);
        Context.Config = next;
    }
    /// <summary>New personal instructions reach the next request: an idle live client is closed so it reconnects with them.</summary>
    internal void InstructionsChanged() { if (!Services.Actions.WorkPending) Connection.StopChat(); }
    /// <summary>Saves the theme preference ("system", "light" or "dark") and applies it to all open windows at once.</summary>
    internal void ApplyTheme(string mode)
    {
        var value = BarStyle.NormalizePreference(mode);
        var next = (JsonObject)Context.Config.DeepClone();
        next["theme"] = value;
        Context.PreferencesFile.Save(next);
        Context.Config = next;
        BarStyle.SetPreference(value);
    }
    /// <summary>Deletes the recent requests stored in preferences.json (button in the General section).</summary>
    internal void ClearRecent()
    {
        var next = (JsonObject)Context.Config.DeepClone();
        next.Remove("recent");
        Context.PreferencesFile.Save(next);
        Context.Config = next;
    }
    /// <summary>Turns automatic update checks on or off (General section).</summary>
    internal void SetAutomaticUpdates(bool enabled) => Services.Updates.SetAutomatic(enabled);
    /// <summary>True after the first setup (the "onboarded" preference); without it, Program opens Settings.</summary>
    internal bool Onboarded => True(Context.Config["onboarded"]);
    /// <summary>
    /// Opens the settings window (or activates the one already open): stops the running request, excludes the window from screen
    /// capture and loads the sections. reconnect: goes back to the connection page after a failed sign-in.
    /// </summary>
    internal void OpenSettings(bool reconnect = false)
    {
        if (settingsWindow is { IsDisposed: false }) { settingsWindow.Activate(); return; }
        Services.Actions.StopAll();
        var window = settingsWindow = new SettingsWindow(this);
        // Closing by X or Alt+F4 invalidates every pending load, like CloseSettings().
        window.FormClosed += (_, _) => { window.Abandon(); if (settingsWindow == window) settingsWindow = null; };
        // The settings never appear in a frame sent to a model.
        window.Shown += (_, _) => SetWindowDisplayAffinity(window.Handle, 17);
        window.Show(this);
        _ = settingsWindow.Open(reconnect);
    }
}
