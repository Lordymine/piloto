// The settings window; the handlers it calls live in the services.
// The window only builds the side menu, the content area and the action bar, and runs what spans the sections
// (opening, the dirty mark, saving, closing). Each section is a SettingsSection in its own file. The theme and the
// layout of the content and the action bar are in SettingsWindow.Theme.cs.
using System.Diagnostics;
using Piloto.App;
using Piloto.Bar;
using Piloto.Ui;
namespace Piloto.Settings;

/// <summary>
/// The settings window in the Piloto design — a side menu with five sections (<see cref="ConnectionSection"/>,
/// <see cref="AgentSection"/>, <see cref="VoiceSection"/>, <see cref="PermissionsSection"/>, <see cref="GeneralSection"/>)
/// and a scrolling content area. Every control keeps its name; only placement and look change. Connection (and the voice
/// route that depends on it) is saved with "Save connection" after today's checks; the other sections apply at once.
/// Closing with an unsaved connection asks before discarding it. Opened by BarWindow.OpenSettings.
/// </summary>
internal sealed partial class SettingsWindow : Form
{
    /// <summary>The connection names as the settings show them (provider id → name).</summary>
    internal static readonly Dictionary<string, string> ProviderNames = new()
    {
        ["chatgpt"] = "ChatGPT", ["api"] = "OpenAI", ["gemini"] = "Google Gemini", ["routerlive"] = "OpenRouter",
            ["openrouter"] = "OpenRouter",
        ["vercel"] = "Vercel AI Gateway", ["custom"] = "OpenAI-compatible API", ["ollama"] = "Ollama", ["studio"] = "MonstarX Studio",
            ["minicpm"] = "Local live",
    };

    /// <summary>What each connection sends where (the notice under the connection card); English texts, translated on display.</summary>
    internal static readonly Dictionary<string, string> Descriptions = new()
    {
        ["chatgpt"] = "Uses your Codex sign-in and ChatGPT plan limits. Selected screen images and voice clips go to ChatGPT.",
        ["api"] =
            "OpenAI bills Realtime separately from ChatGPT. While listening, audio streams to OpenAI along with selected screen images.",
        ["gemini"] =
            "While listening, Google receives mic audio and your primary screen at up to 1 frame/sec, even during silence. Free-tier " +
            "data may be used to improve Google products.",
        ["routerlive"] =
            "While listening, OpenRouter and Google receive mic audio and your primary screen at up to 1 frame/sec, even during silence. " +
            "Uses your OpenRouter key and credits. Realtime is in alpha.",
        ["vercel"] =
            "Gemini 4 Neon Fast uses Vercel’s higher-priced Fast tier. Vercel and the model provider receive prompts and screenshots on " +
            "demand. Voice uses local Whisper.",
        ["custom"] =
            "Choose a model that accepts images and tool calls. Your server receives prompts and screenshots on demand. Whisper keeps " +
            "microphone audio on this computer.",
        ["openrouter"] =
            "OpenRouter bills your API account. Your prompts, screen images and voice clips may go to third-party model providers.",
        ["ollama"] = "Choose a local vision model. Turn off Ollama cloud features. Whisper runs on this computer for voice commands.",
        ["studio"] = "Load a vision model in MonstarX Studio, then refresh. Whisper handles spoken commands locally. No API key needed.",
        ["minicpm"] =
            "While listening, MiniCPM receives your mic and a screen image every second, even in silence. It writes temporary files on " +
            "this computer. Replies are read-only. Type built-in commands to act.",
    };

    /// <summary>The order of the connections in the provider list.</summary>
    internal static readonly string[] SettingsOrder =
        ["chatgpt", "gemini", "routerlive", "api", "openrouter", "vercel", "custom", "studio", "ollama", "minicpm"];

    /// <summary>The privacy notice of the live conversation (Voice); English text, translated on display.</summary>
    internal const string LiveNoticeText =
        "While the conversation is open, microphone audio and screen images go to Google. On the free tier, Google may use them " +
        "to improve its products.";

    /// <summary>The permission action on Windows: "mic" opens the microphone privacy page; returns the state.</summary>
    internal static Piloto.Infrastructure.Permissions.Status PermissionsAction(string? action)
    {
        if (action == "mic") try
        {
            Process.Start(new ProcessStartInfo("ms-settings:privacy-microphone") { UseShellExecute = true });
        }
        catch (Exception) { }
        return Piloto.Infrastructure.Permissions.Of("win32");
    }

    /// <summary>Tests answer the "discard the unsaved connection?" question; with null, the app asks the user.</summary>
    internal static Func<IWin32Window, bool>? AskDiscard;

    string page = "Connection";
    bool closing, dirty, hydrated;
    readonly Label setupError = new() { Name = "setupError", AutoSize = true, Visible = false, UseMnemonic = false };
    readonly PillButton back = new(PillKind.Outline) { Name = "back", Text = Tr("Close") };
    readonly PillButton secondary = new(PillKind.Outline) { Name = "secondary" }, save = new(PillKind.Accent) { Name = "save" };
    readonly Label navStatus = new() { Name = "navStatus", UseMnemonic = false, AutoSize = false };
    readonly Panel nav = new() { Name = "nav", Dock = DockStyle.Left }, side = new() { Dock = DockStyle.Fill };
    readonly Panel content = new() { Name = "content", Dock = DockStyle.Fill, AutoScroll = true },
        actions = new() { Name = "actions", Dock = DockStyle.Bottom };
    readonly Panel hidden = new() { Visible = false };
    readonly System.Windows.Forms.Timer watch = new() { Interval = 300 };
    readonly Action onTheme;
    BarStyle theme = BarStyle.SystemTheme();

    /// <summary>Builds the window, its five sections and the action bar (nothing is loaded until <see cref="Open"/>).</summary>
    internal SettingsWindow(BarWindow owner)
    {
        Pilot = owner;
        Frame();
        Connection = new ConnectionSection(this);
        Agent = new AgentSection(this);
        // Permissions owns the microphone's button, which Voice shows in its own card.
        Permissions = new PermissionsSection(this);
        Voice = new VoiceSection(this);
        General = new GeneralSection(this);
        BuildNav();
        BuildContent();
        Wire();
        onTheme = () => { if (IsHandleCreated && !IsDisposed) BeginInvoke(() => { theme = BarStyle.SystemTheme(); Dress(); }); };
        BarStyle.Changed += onTheme;
        HandleCreated += (_, _) => theme.FrameNow(Handle);
        Dress();
    }

    /// <summary>The bar the settings belong to.</summary>
    internal BarWindow Pilot { get; }

    /// <summary>Connection: the connection's provider, model, key, language and voice route.</summary>
    internal ConnectionSection Connection { get; }

    /// <summary>Agent: agent mode, limits, confirmations and the personal instructions.</summary>
    internal AgentSection Agent { get; }

    /// <summary>Voice: transcription, listening, wake word, microphone and the live conversation.</summary>
    internal VoiceSection Voice { get; }

    /// <summary>Permissions: desktop control, screen capture, the control names and the diagnostic log.</summary>
    internal PermissionsSection Permissions { get; }

    /// <summary>General: shortcut, theme, pointer sensitivity, suggestions and updates.</summary>
    internal GeneralSection General { get; }

    /// <summary>The five sections, in menu order.</summary>
    internal SettingsSection[] Sections => [Connection, Agent, Voice, Permissions, General];

    /// <summary>True while the window adjusts controls itself (hydration, a reverted value): change events
    /// apply nothing.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool Loading { get; set; }

    /// <summary>The first run (before onboarding): Continue leads to Permissions, and then listening starts.</summary>
    internal bool First { get; private set; }

    /// <summary>The id of the visible section.</summary>
    internal string Page => page;

    /// <summary>The current theme (follows the system theme or the preference).</summary>
    internal BarStyle Theme => theme;

    /// <summary>A length in 96-dpi units converted to the window's DPI.</summary>
    internal int Px(float n) => (int)Math.Round(n * DeviceDpi / 96d);

    static string Tr(string text, IReadOnlyDictionary<string, string>? values = null) => Piloto.Infrastructure.I18n.Tr(text, values);

    // The window itself: title, size at the current screen, keys (Esc closes, Ctrl+S saves).
    void Frame()
    {
        Text = Tr("Piloto · Settings");
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ShowIcon = true;
        try { Icon = TrayMenu.AppIcon(); } catch (Exception) { }
        Font = Fonts.Body(Px(13));
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        ClientSize = new Size(Math.Min(area.Width - Px(40), Px(1024)), Math.Min(area.Height - Px(40), Px(680)));
        MinimumSize = SizeFromClientSize(new Size(Px(860) - Px(16), Px(600) - Px(39)));
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) { e.Handled = true; e.SuppressKeyPress = true; CloseSettings(); }
            // Ctrl+S saves the connection (the button's own checks apply).
            else if (e.Control && e.KeyCode == Keys.S)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                if (save.Visible && save.Enabled) _ = Save(First);
            }
        };
    }

    // The side menu: the brand, one item per section and the footer with the dirty mark.
    void BuildNav()
    {
        var brand = new Panel { Name = "brand" };
        var brandName = new Label { Text = "Piloto", UseMnemonic = false };
        var brandHint = new Label { Text = Tr("Configuration"), UseMnemonic = false };
        brand.Controls.AddRange([brandName, brandHint]);
        brand.Paint += (_, e) => BarStyle.DrawLogo(e.Graphics, new RectangleF(Px(8), Px(3), Px(26), Px(26)), theme.AccentFill);
        nav.Controls.Add(brand);
        foreach (var section in Sections)
        {
            section.Tab.Text = section.Title;
            section.Tab.Hint = section.Hint;
            nav.Controls.Add(section.Tab);
        }
        nav.Controls.Add(navStatus);
        nav.Paint += (_, e) => PaintNav(e.Graphics);
        nav.Layout += (_, _) =>
        {
            int x = Px(14), w = nav.Width - Px(28);
            brand.SetBounds(x, Px(22), w, Px(36));
            brandName.SetBounds(Px(44), 0, w - Px(44), Px(20)); brandHint.SetBounds(Px(44), Px(20), w - Px(44), Px(16));
            int y = Px(22 + 36 + 18);
            foreach (var section in Sections) { section.Tab.SetBounds(x, y, w, Px(54)); y += Px(54 + 4); }
            navStatus.SetBounds(Px(22 + 16), nav.ClientSize.Height - Px(22 + 18), nav.Width - Px(22 + 16 + 14), Px(18));
        };
    }

    // The menu's divider lines and the footer mark: a tick when everything is applied, an amber dot while the
    // connection is unsaved.
    void PaintNav(Graphics g)
    {
        using var line = new Pen(theme.T.Divider);
        g.DrawLine(line, nav.Width - 1, 0, nav.Width - 1, nav.Height);
        g.DrawLine(line, Px(22), navStatus.Top - Px(12), nav.Width - Px(22), navStatus.Top - Px(12));
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f, cy = navStatus.Top + navStatus.Height / 2f;
        if (dirty) { using var dot = new SolidBrush(theme.T.Amber); g.FillEllipse(dot, Px(22), cy - 4 * s, 8 * s, 8 * s); }
        else
        {
            using var tick = new Pen(theme.Accent, 2 * s) { StartCap = System.Drawing.Drawing2D.LineCap.Round,
                EndCap = System.Drawing.Drawing2D.LineCap.Round };
            g.DrawLines(tick, new[] { new PointF(Px(22) + 1 * s, cy), new PointF(Px(22) + 4 * s, cy + 3 * s),
                new PointF(Px(22) + 10 * s, cy - 4 * s) });
        }
    }

    // The frame: the sections in the content area, the action bar under it and the hidden value holders.
    void BuildContent()
    {
        foreach (var p in Sections) { p.Visible = false; content.Controls.Add(p); }
        actions.Controls.AddRange([setupError, secondary, back, save]);
        actions.Layout += (_, _) => LayoutActions();
        actions.Paint += (_, e) => { using var line = new Pen(theme.T.Divider); e.Graphics.DrawLine(line, 0, 0, actions.Width, 0); };
        side.Controls.Add(content); side.Controls.Add(actions);
        hidden.Controls.AddRange([.. Sections.SelectMany(s => s.HiddenControls)]);
        Controls.Add(side); Controls.Add(nav); Controls.Add(hidden);
        content.Resize += (_, _) => FitPage();
        content.Scroll += (_, _) => content.Invalidate();
    }

    // What spans the sections: the menu, the action buttons, the permission recheck and the dirty mark.
    void Wire()
    {
        foreach (var section in Sections) { var id = section.Id; section.Tab.Click += (_, _) => Tabs(id); }
        back.Click += (_, _) => CloseSettings();
        Activated += async (_, _) => { if (page is "Permissions" or "Voice") await Permissions.RecheckOnActivate(); };
        save.Click += async (_, _) => await Save(First);
        // The settings form submits on Enter like the HTML form (onsubmit → save); the multi-line instructions keep
        // their line breaks (AcceptsReturn).
        AcceptButton = save;
        secondary.Click += async (_, _) =>
        {
            if (First && page == "Permissions" && Connection.CanSpeak) await Save(false); else CloseSettings();
        };
        // The unsaved-connection mark of the menu and the question on closing.
        watch.Tick += (_, _) =>
        {
            if (!Loading && hydrated)
            {
                SetDirty(Dirty());
                if (save.Visible != (First || dirty || page is "Connection" or "Voice")) Buttons();
            }
        };
        FormClosing += (_, e) =>
        {
            if (closing || e.CloseReason != CloseReason.UserClosing || !dirty) return;
            if (!ConfirmDiscard()) e.Cancel = true;
            else { Connection.Discard(); closing = true; }
        };
        FormClosed += (_, _) => { watch.Dispose(); Agent.Close(); Voice.Close(); BarStyle.Changed -= onTheme; Agent.FlushInstructions(); };
        DpiChanged += (_, _) => BeginInvoke(() => { Dress(); FitPage(); });
    }

    bool Dirty() => Sections.Any(s => s.IsDirty);

    void SetDirty(bool value)
    {
        if (dirty == value) return;
        dirty = value;
        navStatus.Text = value ? Tr("Connection not saved") : Tr("Changes apply immediately");
        navStatus.ForeColor = value ? theme.T.AmberText : theme.T.Tertiary;
        nav.Invalidate();
    }

    bool ConfirmDiscard()
    {
        if (AskDiscard != null) return AskDiscard(this);
        return MessageBox.Show(this, Tr("Discard the unsaved connection?"), "Piloto", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    /// <summary>Opens a page in the browser (errors are ignored, like shell.openExternal).</summary>
    internal static void OpenLink(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception) { }
    }

    /// <summary>Shows a warning in the action bar (empty text hides it).</summary>
    internal void Warning(string text = "")
    {
        setupError.Visible = text.Length > 0;
        setupError.Text = text;
        LayoutActions();
    }

    /// <summary>True while a warning is visible.</summary>
    internal bool Warned => setupError.Visible;

    /// <summary>The action buttons for the current state: their text, whether they can be used and whether they show.</summary>
    internal void Buttons()
    {
        bool next = First && page != "Permissions";
        bool canSpeak = Connection.CanSpeak;
        // Outside the first run the button saves the connection (and the voice route that depends on it).
        save.Text = next ? Tr("Continue") : First && canSpeak ? Tr("Start listening") : Tr("Save connection");
        secondary.Text = next ? Tr("Skip for now") : First && canSpeak ? Tr("Use text only") : Tr("Cancel");
        save.Enabled = !Permissions.Checking
            && !(!Connection.HasModels && Connection.Selected is "chatgpt" or "openrouter" or "vercel" or "studio" or "minicpm");
        secondary.Enabled = !Permissions.Checking;
        // An unsaved connection can be saved from any section; otherwise the button lives in Connection and Voice.
        if (hydrated) SetDirty(Dirty());
        save.Visible = First || dirty || page is "Connection" or "Voice";
        secondary.Visible = First;
        LayoutActions();
    }

    /// <summary>Shows a section (by id) and marks its menu item.</summary>
    internal void Tabs(string name)
    {
        page = name;
        foreach (var section in Sections) section.Visible = section.Id == name;
        foreach (var section in Sections) section.Tab.Current = section.Id == name;
        content.AutoScrollPosition = Point.Empty;
        FitPage();
        Warning();
        Buttons();
        if (page is "Permissions" or "Voice") _ = Permissions.RefreshStates();
    }

    /// <summary>Enables or disables the menu items (while permissions are checked).</summary>
    internal void EnableTabs(bool enabled) { foreach (var section in Sections) section.Tab.Enabled = enabled; }
}
