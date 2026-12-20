// The tray: the menu, the icon and the Ctrl+Space shortcut; the pointer tolerance and "Confirm actions" items.
using static Piloto.Desktop.Win32;
namespace Piloto.App;

/// <summary>The tray icon and menu of the bar window, with their global shortcuts (Ctrl+Space, Ctrl+Shift+Space).</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001",
    Justification = "The menu items belong to the tray menu, disposed with the icon when the bar window closes.")]
internal sealed class TrayMenu
{
    readonly BarWindow w;
    ToolStripMenuItem? confirmItem;
    static string Tr(string key) => PilotContext.Tr(key);

    /// <summary>The tray icon.</summary>
    internal NotifyIcon? Icon { get; private set; }

    /// <summary>The bar shortcut as Settings shows it ("Ctrl + Space", "Alt + Space" or "Tray only").</summary>
    internal string ShortcutLabel { get; private set; } = "Ctrl + Space";

    /// <summary>
    /// Builds the bar window's tray and its global shortcuts; also starts the update service,
    /// hooks the display-change tick and the conversation shortcut. Undoes everything when the window closes.
    /// </summary>
    internal TrayMenu(BarWindow w)
    {
        this.w = w;
        var menu = new ContextMenuStrip();
        menu.Items.Add(Tr("Show Piloto"), null, (_, _) => w.Reveal());
        menu.Items.Add(Tr("Stop"), null, (_, _) => w.Services.Actions.StopAll());
        menu.Items.Add(Tr("Settings"), null, (_, _) => { w.Reveal(); w.OpenSettings(); });
        AddPointerMenu(menu);
        var displays = new ToolStripMenuItem(Tr("Drawing display…"));
        displays.Click += (_, _) =>
        {
            var actions = w.Services.Actions;
            if (actions.WorkPending || Piloto.Desktop.SecureDesktop.Active()) return;
            using var picker = new DisplayPicker(actions.Driver.Displays.Preferred);
            if (picker.ShowDialog(w) == DialogResult.OK && !actions.WorkPending)
                actions.Driver.Displays.Choose(picker.Selection);
        };
        menu.Items.Add(displays);
        var resume = new ToolStripMenuItem(Tr("Resume last game"));
        resume.Click += async (_, _) => await w.Services.Actions.ResumeLastGame();
        menu.Items.Add(resume);
        menu.Opening += (_, _) =>
        {
            displays.Enabled = !w.Services.Actions.WorkPending;
            resume.Enabled = !w.Services.Actions.WorkPending && w.Services.Actions.Driver.HasRecovery;
        };
        AddConfirmMenu(menu);
        // The dictation shortcut (Ctrl+Alt+D), also here for when it is taken by another app.
        var dictate = new ToolStripMenuItem(Tr("Dictate")) { ShortcutKeyDisplayString = "Ctrl+Alt+D" };
        dictate.Click += (_, _) => w.Services.Voice.Dictate();
        menu.Items.Add(dictate);
        w.Services.Updates.Start();
        if (w.Services.Updates.Available)
            menu.Items.Add(Tr("Check for Updates…"), null, async (_, _) => await w.Services.Updates.Check());
        else menu.Items.Add(new ToolStripMenuItem(Piloto.Infrastructure.UpdateService.Unavailable) { Enabled = false });
        w.Services.Updates.ScheduleSaved();
        menu.Items.Add(Tr("Hide and stop"), null, (_, _) => w.HidePilot());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Tr("Quit Piloto"), null, (_, _) => w.Close());
        var tray = Icon = new NotifyIcon { Icon = TrayIcon(), Visible = true, Text = "Piloto", ContextMenuStrip = menu };
        // The window has its tray from here on (the conversation's shortcut below is registered only with a tray).
        w.AttachTray(this);
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) w.Reveal(); };
        // Ctrl+Space toggles the bar; Alt+Space if taken; otherwise only the tray.
        bool control = RegisterHotKey(w.Handle, 105, 0x4002, 32);
        bool registered = control || RegisterHotKey(w.Handle, 105, 0x4001, 32);
        // Ctrl+Alt+D dictates: the next phrase is typed into the app the user was in.
        bool dictation = RegisterHotKey(w.Handle, 107, 0x4003, 0x44);
        ShortcutLabel = control ? "Ctrl + Space" : registered ? "Alt + Space" : Tr("Tray only");
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += w.DisplayChanged;
        w.FormClosed += (_, _) =>
        {
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= w.DisplayChanged;
            if (registered) UnregisterHotKey(w.Handle, 105);
            if (dictation) UnregisterHotKey(w.Handle, 107);
            tray.Dispose();
            menu.Dispose();
        };
        // Ctrl+Shift+Space for the live conversation, only while the mode is on.
        w.Services.Conversation.UpdateConversationHotkey();
        w.FormClosed += (_, _) => w.Services.Conversation.ReleaseHotkey();
    }
    /// <summary>The Piloto symbol (artificial horizon) from the app icon, at the tray size for the current DPI.</summary>
    internal static Icon TrayIcon()
    {
        using var stream = typeof(TrayMenu).Assembly.GetManifestResourceStream("piloto.icon")!;
        return new Icon(stream, SystemInformation.SmallIconSize);
    }
    /// <summary>The Piloto symbol in the app icon sizes (windows and dialogs).</summary>
    internal static Icon AppIcon()
    {
        using var stream = typeof(TrayMenu).Assembly.GetManifestResourceStream("piloto.icon")!;
        return new Icon(stream);
    }

    // "Confirm actions" (click, typing, recording, keys outside the safe list). On by default; the
    // choice is kept in preferences.json.
    void AddConfirmMenu(ContextMenuStrip menu)
    {
        // The live config (loaded at start, the same object every later save writes from).
        Piloto.Actions.StepGuard.Confirm = PilotContext.Isolated
            || w.Context.Config["confirmActions"] is not System.Text.Json.Nodes.JsonValue v || !v.TryGetValue<bool>(out var on) || on;
        var item = confirmItem = new ToolStripMenuItem(Tr("Confirm actions (click, typing, keys)")) { Checked =
            Piloto.Actions.StepGuard.Confirm, CheckOnClick = true };
        item.CheckedChanged += (_, _) =>
        {
            if (item.Checked == Piloto.Actions.StepGuard.Confirm) return;
            try
            {
                w.Services.Actions.ApplyConfirmActions(item.Checked);
                w.status.Text = item.Checked ? Tr("Actions ask for confirmation.") : Tr("Actions run without confirmation.");
            }
            catch (Exception ex) { w.status.Text = ex.Message; item.Checked = Piloto.Actions.StepGuard.Confirm; }
        };
        menu.Items.Add(item);
        // The tray's item follows a change made in Settings (and the other way round).
        w.Services.Actions.ConfirmChanged += enabled =>
            { if (confirmItem is { } current && current.Checked != enabled) current.Checked = enabled; };
    }

    void AddPointerMenu(ContextMenuStrip menu)
    {
        var group = new ToolStripMenuItem(Tr("Pointer mode"));
        menu.Items.Add(group);
        foreach (var (mode, name) in new[] { ("sensitive", Tr("Sensitive · 5 px")), ("standard", Tr("Standard · 10 px")),
            ("controller", Tr("Controller · 16 px")), ("independent", Tr("Independent pointer")) })
        {
            var choice = new ToolStripMenuItem(name) { Checked = w.Services.Actions.PointerMode == mode };
            group.DropDownItems.Add(choice);
            choice.Click += (_, _) =>
            {
                if (w.Services.Actions.Source != null || w.Services.Actions.Proposal != null) return;
                try
                {
                    // ApplyPointerMode writes a copy of the config first.
                    w.Services.Actions.ApplyPointerMode(mode);
                    foreach (ToolStripMenuItem option in group.DropDownItems) option.Checked = option == choice;
                }
                catch (Exception ex) { w.status.Text = ex.Message; }
            };
        }
        menu.Opening += (_, _) => group.Enabled = w.Services.Actions.Source == null && w.Services.Actions.Proposal == null;
    }
}
