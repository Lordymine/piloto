// The Connection section of the settings window. The provider loads are in ConnectionSection.Provider.cs.
using System.Text.Json.Nodes;
using Piloto.Bar;
using Piloto.Connection;
using Piloto.Infrastructure;
using Piloto.Compat;
using Piloto.Ui;
using static Piloto.App.PilotContext;
namespace Piloto.Settings;

/// <summary>
/// Connection: which model Piloto uses (the provider cards and list, sign-in, key, base URL, model, speed and
/// response language) and the voice route that depends on it. Saved with "Save connection". It also answers, for the
/// connection being edited, whether it can speak and which transcriber it can use (<see cref="CanSpeak"/>,
/// <see cref="CloudAvailable"/>…), which Voice and the action bar read.
/// </summary>
internal sealed partial class ConnectionSection : SettingsSection
{
    readonly Label title = new TextBlock { Name = "welcome" }, subtitle = new TextBlock();
    readonly Dropdown provider = new() { Name = "provider" };
    readonly PillButton chooseSetup = new(PillKind.Outline) { Name = "chooseSetup" };
    readonly Label account = Note("account");
    readonly PillButton login = new(PillKind.Accent) { Name = "login", Visible = false };
    // The on/off options are drawn as switches (same CheckBox API).
    readonly CheckBox localVoice = new ToggleSwitch { Name = "localVoice" };
    readonly Label chatVoiceDetail = Note();
    readonly Label localState = Note("localState");
    readonly PillButton rescan = new(PillKind.Outline) { Name = "rescan" }, localGuide = new(PillKind.Ghost) { Name = "localGuide" };
    readonly TextBox baseUrl = new() { Name = "baseUrl" };
    readonly Label baseHint = Note(), keyLabel = new TextBlock();
    readonly PillButton getKey = new(PillKind.Ghost) { Name = "getKey" }, removeKey = new(PillKind.Outline) { Name = "remove" };
    readonly TextBox key = new() { Name = "key", UseSystemPasswordChar = true };
    readonly Label modelLabel = new TextBlock(), capability = Note("capability");
    readonly Dropdown modelList = new() { Name = "modelList" };
    readonly TextBox model = new() { Name = "model", Visible = false };
    readonly Dropdown language = new() { Name = "language" };
    readonly Label languageHint = Note(), languageExamples = Note();
    // The speed tiers stay in a hidden list (the source of truth); the segmented control shows them.
    readonly ComboBox speed = new() { Name = "speed", DropDownStyle = ComboBoxStyle.DropDownList };
    readonly Segmented speedSegments = new() { Name = "speedSegments", AccessibleName = Tr("Speed") };
    readonly SettingsRow speedOptions = new(Tr("Speed")), plan = new(Tr("Account")), chatVoice = new(""),
        localPanel = new(Tr("Local service")), customBase = new(""), api = new("");
    readonly Label notice = Note("notice"), fallback = Note();
    readonly PillButton otherProviders = new(PillKind.Ghost) { Name = "otherProviders", Text = Tr("Other providers…") };
    readonly OptionCard cardChatgpt = new() { Name = "cardChatgpt" }, cardCustom = new() { Name = "cardCustom" },
        cardLocal = new() { Name = "cardLocal" };
    readonly SettingsRow providerRow = new(Tr("Provider"));
    int generation, speechCheck;
    ModelChoice[] choices = [];
    bool remove, localSpeech, showOthers, syncing;
    string customRoot = "";
    // The logical hidden state, kept apart from WinForms' effective visibility (a hidden tab hides its children).
    bool manualModel;

    /// <summary>Builds the Connection page.</summary>
    internal ConnectionSection(SettingsWindow window) : base(window, "Connection", "connectionPage")
    {
        foreach (var id in SettingsWindow.SettingsOrder) provider.Items.Add(Tr(SettingsWindow.ProviderNames[id])
            + (id is "gemini" or "routerlive" or "api" ? " · Live" : ""));
        BuildCards();
        BuildRows();
        chooseSetup.Text = Tr("Help me choose"); login.Text = Tr("Sign in ↗"); localVoice.Text = Tr("Use local Whisper for voice");
        chatVoiceDetail.Text =
            Tr(
            "Run simple commands like “scroll down” on this computer. Other requests send text and a screenshot to ChatGPT. Requires a " +
            "local Whisper server.");
        rescan.Text = Tr("Refresh"); localGuide.Text = Tr("Local setup guide ↗"); getKey.Text = Tr("Get a key ↗");
        removeKey.Text = Tr("Remove");
        modelLabel.Text = Tr("Model");
        Wire();
    }

    /// <inheritdoc/>
    internal override string Title => Tr("Connection");

    /// <inheritdoc/>
    internal override IEnumerable<Control> HiddenControls => [speed];

    VoiceSection Voice => Window.Voice;

    /// <summary>The connection selected in the list (not saved yet).</summary>
    internal string Selected => SettingsWindow.SettingsOrder[Math.Max(0, provider.SelectedIndex)];

    /// <summary>The chosen model (the typed id, for a custom model).</summary>
    internal string ModelId => manualModel ? Js.Trim(model.Text) : (modelList.SelectedItem as ModelOption)?.Id ?? "";

    /// <summary>A model list was loaded (with at least one model).</summary>
    internal bool HasModels => choices.Length > 0;

    /// <summary>ChatGPT with local Whisper on.</summary>
    internal bool ChatWhisper => Selected == "chatgpt" && localVoice.Checked;

    /// <summary>ChatGPT speech transcribed in the cloud (Groq or Gemini, in Voice): local Whisper is neither checked nor used.</summary>
    internal bool CloudChosen => ChatWhisper && CloudAvailable && Voice.CloudOn;

    /// <summary>The connection's speech goes through Whisper.</summary>
    internal bool UsesWhisper => ChatWhisper || Selected is "studio" or "ollama" or "vercel" or "custom";

    Languages.Language? LanguageEntry => (language.SelectedItem as LanguageOption)?.Entry;

    /// <summary>The response language has no Whisper model: the connection is text only.</summary>
    internal bool SpeechBlocked => UsesWhisper && LanguageEntry is { token: null };

    bool ProviderCanSpeak => !SpeechBlocked && (ChatWhisper
        ? (localSpeech || CloudChosen) && choices.Any(m => m.Id == ModelId)
        : choices.Any(m => m.Id == ModelId && m.Audio) || Selected == "api"
            || (Selected is "ollama" or "vercel" or "custom" && localSpeech));

    /// <summary>
    /// The connection being edited can listen. Decides the route that will run: with the wake word on a Whisper connection
    /// speech is transcribed by the built-in Whisper model or by Groq — never by the Whisper server —, so only those
    /// count.
    /// </summary>
    internal bool CanSpeak => WhisperSelected && Voice.WakeWordOn
        ? !SpeechBlocked && (CloudAvailable && Voice.CloudOn || File.Exists(SetupGuide.WhisperPath))
        : ProviderCanSpeak;

    /// <summary>For the connection being edited: the wake word requires a Whisper connection.</summary>
    internal bool WhisperSelected => Selected is "studio" or "ollama" or "vercel" or "custom" || Selected == "chatgpt"
        && localVoice.Checked;

    /// <summary>The cloud transcriber can be used: an eligible connection whose language also has a Whisper model (the
    /// wake-word path transcribes); Activate enables Groq for every eligible connection.</summary>
    internal bool CloudAvailable => ConnectionService.CloudVoiceEligible(Selected, localVoice.Checked) && !SpeechBlocked;

    /// <summary>A key is kept by this save (no pending removal, or a new key typed).</summary>
    internal bool KeepsKey => !remove || Js.Trim(key.Text).Length > 0;

    void BuildCards()
    {
        cardChatgpt.Set("ChatGPT via Codex", Tr("Uses your ChatGPT subscription. No key."));
        cardCustom.Set(Tr("Compatible API"), Tr("Any OpenAI-compatible provider, with your key."));
        cardLocal.Set(Tr("On this computer"), Tr("Local model (Ollama, Studio). Nothing leaves this computer."));
    }

    // The page: the welcome title, the header, the three provider cards, "Other providers…", the connection card
    // (provider, account, local voice, local service, base URL, key, model, speed, language) and the notices.
    void BuildRows()
    {
        var others = new FlowLayoutPanel { Name = "othersLine", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false, Margin = Padding.Empty, Padding = Padding.Empty };
        otherProviders.AutoSize = true; otherProviders.Margin = Padding.Empty;
        others.Controls.Add(otherProviders);
        providerRow.FieldWidth = 300;
        providerRow.AddRight(provider);
        plan.Hint(account).AddRight(login);
        chatVoice.Title.Text = Tr("Use local Whisper for voice");
        chatVoice.Hint(chatVoiceDetail).AddRight(localVoice);
        localPanel.Hint(localState).AddRight(rescan, localGuide);
        customBase.Title.Text = Tr("API base URL");
        customBase.Hint(baseHint).AddBelow(baseUrl);
        api.Hint().AddRight(getKey).AddBelow(key, removeKey);
        api.Title.DataBindings.Add("Text", keyLabel, "Text");
        var modelRow = new SettingsRow("") { Name = "modelRow" };
        modelRow.Title.DataBindings.Add("Text", modelLabel, "Text");
        modelRow.FieldWidth = 300;
        modelList.AccessibleName = model.AccessibleName = Tr("Model");
        key.AccessibleName = Tr("API key"); baseUrl.AccessibleName = Tr("API base URL"); provider.AccessibleName = Tr("Provider");
        modelRow.Hint(capability).AddRight(modelList).AddRight(model);
        speedOptions.Hint(Note("speedHint")).AddRight(speedSegments);
        speedOptions.Hints[0].Text =
            Tr("Faster tiers use more of your ChatGPT allowance. They also shorten the pause for direct voice input to ChatGPT.");
        var languageRow = new SettingsRow(Tr("Response language")) { Name = "languageRow", FieldWidth = 300 };
        languageRow.Hint(languageHint, languageExamples).AddRight(language);
        Add(title, subtitle,
            new SectionHeader(Tr("Connection"), Tr("Which model Piloto uses to understand the screen and decide what to do."),
                chooseSetup),
            new CardGrid(3, cardChatgpt, cardCustom, cardLocal) { Name = "providerCards" }, others,
            new SettingsCard(providerRow, plan, chatVoice, localPanel, customBase, api, modelRow, speedOptions,
                languageRow) { Name = "connectionCard" },
            notice, fallback);
    }

    void Wire()
    {
        // Hydration sets the controls without events; Open() loads the provider once.
        provider.SelectedIndexChanged += async (_, _) => { SyncCards(); if (Window.Visible && !Loading) await LoadProvider(); };
        modelList.SelectedIndexChanged += (_, _) =>
            {
                model.Visible = manualModel = (modelList.SelectedItem as ModelOption)?.Id == "custom";
                if (manualModel && !Loading) model.Focus();
                Capabilities();
            };
        model.TextChanged += (_, _) => Capabilities();
        // The language decides whether the wake-word path (and Groq) can transcribe: recompute options and notices.
        language.SelectedIndexChanged += (_, _) => { if (!Loading) Voice.VoiceOptions(); };
        localVoice.CheckedChanged += async (_, _) => { if (Loading) return; Voice.AutoListen.Checked = false; await CheckChatSpeech(); };
        baseUrl.TextChanged += (_, _) => { Warning(); UpdateCustomRoot(); RefreshVoice(); };
        rescan.Click += async (_, _) => { if (ChatWhisper) await CheckChatSpeech(); else await LoadProvider(false, false, true); };
        localGuide.Click += (_, _) => SettingsWindow.OpenLink("https://github.com/Lordymine/piloto/blob/master/docs/local-models.md");
        login.Click += async (_, _) => await LoadProvider(true);
        getKey.Click += (_, _) =>
        {
            if (ConnectionService.KeyPage(
                Array.IndexOf(ConnectionService.ProviderIds, Selected)) is string url) SettingsWindow.OpenLink(url);
        };
        removeKey.Click += (_, _) =>
        {
            remove = true;
            key.Text = "";
            key.PlaceholderText = Tr("Key will be removed on save");
            removeKey.Visible = false;
        };
        chooseSetup.Click += (_, _) => Guide();
        provider.SelectedIndexChanged += (_, _) => Voice.VoiceOptions();
        localVoice.CheckedChanged += (_, _) => Voice.VoiceOptions();
        otherProviders.Click += (_, _) => { showOthers = true; SyncCards(); provider.Focus(); };
        // The provider cards write provider (the full list stays the source of truth).
        Card(cardChatgpt, "chatgpt"); Card(cardCustom, "custom"); Card(cardLocal, "ollama");
    }

    void Card(OptionCard card, string id)
    {
        card.CheckedChanged += (_, _) =>
        {
            if (syncing || !card.Checked) return;
            var next = id == "ollama" && Selected is "ollama" or "studio" or "minicpm" ? Selected : id;
            if (Selected != next) provider.SelectedIndex = Array.IndexOf(SettingsWindow.SettingsOrder, next);
            else SyncCards();
        };
    }

    /// <inheritdoc/>
    internal override void Load()
    {
        title.Text = Window.First ? Tr("Welcome to Piloto") : Tr("Piloto settings");
        subtitle.Text = Window.First ? Tr("Choose a connection, then check access.") : Tr("Manage your connection and desktop access.");
        title.Visible = subtitle.Visible = Window.First;
        var current = Str(Config["provider"]) ?? Providers.AvailableKey(Config, Providers.ProcessEnv()) ?? "chatgpt";
        provider.SelectedIndex = Math.Max(0, Array.IndexOf(SettingsWindow.SettingsOrder, current));
        localVoice.Checked = True(Config["localVoice"]);
        LoadLanguages();
        SyncCards();
        var savedId = Str(Config["provider"]);
        Tab.Hint = savedId == null ? Tr("Choose a connection")
            : Tr(SettingsWindow.ProviderNames.GetValueOrDefault(savedId, savedId)) + " · "
            + (Providers.ModelSettings(Config, Providers.ProcessEnv()).GetValueOrDefault(savedId, "") is { Length: > 0 } m && m != "default"
                ? m : Tr("Automatic model"));
    }

    /// <inheritdoc/>
    internal override void Dress(BarStyle theme)
    {
        var t = theme.T;
        title.Font = Fonts.Title(Px(22)); title.ForeColor = t.Text; subtitle.Font = Fonts.Body(Px(14)); subtitle.ForeColor = t.Secondary;
        DressNote(notice, theme); DressNote(fallback, theme);
        title.BackColor = subtitle.BackColor = t.Window;
    }

    /// <summary>The connection as edited: what "Save connection" would write (never the key itself, only whether one was typed).</summary>
    internal override string Snapshot() => string.Join("|", Selected, ModelId, Js.Trim(baseUrl.Text), key.TextLength > 0, remove,
        (language.SelectedItem as LanguageOption)?.Id, (speed.SelectedItem as SpeedOption)?.Id, localVoice.Checked);

    /// <summary>The checks before saving (key, base URL, model); a failing one shows Connection with its warning.</summary>
    /// <param name="save">Receives the connection being saved and whether it uses a key.</param>
    internal bool ReadyToSave(SettingsSave save)
    {
        var id = Selected;
        Providers.Credentials(Config, Providers.ProcessEnv()).TryGetValue(id, out var cred);
        save.Provider = id; save.KeyField = cred != null;
        if (id != "custom" && cred != null && cred.Env == null && !cred.Saved && Js.Trim(key.Text).Length == 0)
        {
            Window.Tabs("Connection");
            Warning(Tr("Enter your {provider} API key or choose another connection.", new Dictionary<string,
                string> { ["provider"] = SettingsWindow.ProviderNames[id] }));
            key.Focus();
            return false;
        }
        if (id == "custom")
        {
            UpdateCustomRoot();
            if (customRoot.Length == 0)
            {
                Window.Tabs("Connection");
                baseUrl.Focus();
                Warning(Js.Trim(baseUrl.Text).Length > 0 ? baseHint.Text : Tr("Enter the API base URL."));
                return false;
            }
        }
        if (ModelId.Length == 0) { Window.Tabs("Connection"); Warning(Tr("Choose a model first.")); return false; }
        return true;
    }

    /// <inheritdoc/>
    internal override void Collect(JsonObject prefs, SettingsSave save)
    {
        prefs["provider"] = save.Provider;
        prefs["model"] = ModelId;
        prefs["baseUrl"] = save.Provider == "custom" ? customRoot : null;
        prefs["language"] = (language.SelectedItem as LanguageOption)?.Id ?? "auto";
        prefs["speed"] = (speed.SelectedItem as SpeedOption)?.Id ?? "";
        prefs["localVoice"] = ChatWhisper;
        prefs["key"] = save.KeyField ? Js.Trim(key.Text) : "";
        prefs["remove"] = remove;
    }

    /// <summary>Invalidates every pending load (a newer load or closing wins).</summary>
    internal void Abandon() => generation++;

    /// <summary>Closing: pending loads are discarded and a typed key is forgotten.</summary>
    internal void Discard() { generation++; key.Text = ""; }

    /// <summary>The provider cards follow the list (and "In use" marks the saved connection).</summary>
    internal void SyncCards()
    {
        syncing = true;
        try
        {
            var id = Selected;
            cardChatgpt.Checked = id == "chatgpt";
            cardCustom.Checked = id == "custom";
            cardLocal.Checked = id is "ollama" or "studio" or "minicpm";
            var saved = Str(Config["provider"]) ?? "";
            cardChatgpt.Badge = saved == "chatgpt" ? Tr("In use") : "";
            cardCustom.Badge = saved == "custom" ? Tr("In use") : "";
            cardLocal.Badge = saved is "ollama" or "studio" or "minicpm" ? Tr("In use") : "";
            foreach (var c in new[] { cardChatgpt, cardCustom, cardLocal }) c.Invalidate();
            bool primary = id is "chatgpt" or "custom" or "ollama" or "studio" or "minicpm";
            providerRow.Visible = showOthers || !primary || id is "studio" or "minicpm";
            otherProviders.Visible = !providerRow.Visible;
        }
        finally { syncing = false; }
    }

    // The notice under the card: the connection's own text, or the cloud caveat whenever the edited setup sends
    // speech to Groq or Gemini.
    string noticeBase = "";
    string GroqNotice => Voice.CloudChoice == "gemini"
        ? Tr("With the wake word and Gemini, each speech segment goes to Google Gemini (cloud, gemini-transcribe-1) for " +
            "transcription. {provider} receives the text and screen images when needed.",
            new Dictionary<string, string> { ["provider"] = Tr(SettingsWindow.ProviderNames[Selected]) })
        : Tr("With the wake word and Groq, each speech segment goes to Groq (cloud, Whisper Large V3) for transcription. " +
            "{provider} receives the text and screen images when needed.",
            new Dictionary<string, string> { ["provider"] = Tr(SettingsWindow.ProviderNames[Selected]) });

    void SetNotice(string text)
    {
        noticeBase = text;
        // With Groq the connection's own text (which promises local audio in every language) gives way to one
        // that says where speech goes; nothing depends on removing translated fragments.
        notice.Text = CloudAvailable && Voice.CloudOn ? GroqNotice : text;
    }

    /// <summary>Shows the notice of the current voice route again.</summary>
    internal void RefreshNotice() => SetNotice(noticeBase);

    /// <summary>The route's texts: the language hint, the capability line, Voice's listening options and the buttons.</summary>
    internal void RefreshVoice()
    {
        UpdateLanguage();
        bool live = Providers.LiveModels.ContainsKey(Selected) || Selected == "minicpm";
        capability.Text = live ? Tr("Live audio + video") : CanSpeak ? Tr("Voice + screen") : Tr("Text + screen");
        Voice.ShowRoute(live);
        Window.Buttons();
    }

    // A removal pending in this form counts as no saved key.
    bool KeyAvailable(string id)
    {
        var cred = Providers.Credentials(Config, Providers.ProcessEnv()).GetValueOrDefault(id);
        if (Selected == id && cred?.Env == null) return Js.Trim(key.Text).Length > 0 || (cred?.Saved == true && !remove);
        return cred?.Env != null || cred?.Saved == true;
    }
}
