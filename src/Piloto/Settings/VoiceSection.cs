// The Voice section of the settings window.
using System.Text.Json.Nodes;
using Piloto.Connection;
using Piloto.Ui;
using Piloto.Voice;
using static Piloto.App.PilotContext;
namespace Piloto.Settings;

/// <summary>
/// Voice: who transcribes (Groq, Google Gemini or the local Whisper), listening on launch, the wake word, the microphone
/// (its access and a level test) and the live conversation. The transcriber, the wake word and listening are part of the
/// connection's voice route and are saved with it; the live conversation applies at once.
/// </summary>
internal sealed class VoiceSection : SettingsSection
{
    // English texts, translated on display.
    const string GroqText = "More accurate and faster. Uses your Groq key.";
    const string GeminiText = "Free with a daily limit. On the free tier, Google may use the audio to improve its products.";
    readonly SettingsRow voiceOptions = new(Tr("Listen when Piloto opens"));
    readonly CheckBox autoListen = new ToggleSwitch { Name = "autoListen" };
    readonly Label voiceNote = Note(), micDetail = Note();
    // The wake word and cloud transcription keep the transcribing voice path.
    readonly CheckBox wakeWord = new ToggleSwitch { Name = "wakeWord" }, cloudSwitch = new ToggleSwitch { Name = "cloudVoice" };
    // The live conversation (Gemini Live in front, the agent behind), off by default, applied at once.
    readonly CheckBox liveConversation = new ToggleSwitch { Name = "liveConversation" },
        liveHeadset = new ToggleSwitch { Name = "liveHeadset" };
    readonly Label liveState = Note("liveState"), liveNotice = Note("liveNotice");
    readonly PillButton micTest = new(PillKind.Outline) { Name = "micTest", Text = Tr("Test") };
    readonly Meter meter = new() { Name = "micLevel" };
    readonly Label meterState = Note("micState");
    readonly OptionCard cardGroq = new() { Name = "cardGroq", Inset = true }, cardWhisper = new() { Name = "cardWhisper", Inset = true };
    // The third transcriber; the hidden cloud switch says "cloud on" and cloudChoice says which provider.
    readonly OptionCard cardGemini = new() { Name = "cardGemini", Inset = true };
    string cloudChoice = "groq";
    bool syncing;
    // The microphone test: 4 seconds of level on the meter, from the device chosen in the bar. Nothing is stored.
    NAudio.Wave.WaveInEvent? micSession;

    /// <summary>Builds the Voice page.</summary>
    internal VoiceSection(SettingsWindow window) : base(window, "Voice", "voicePage")
    {
        BuildPage();
        autoListen.Text = Tr("Listen automatically on launch");
        wakeWord.Text = Tr("Wake word “Piloto” / “Computador”");
        cloudSwitch.Text = Tr("Transcribe voice with Groq (Whisper Large V3, cloud)");
        Wire();
    }

    /// <inheritdoc/>
    internal override string Title => Tr("Voice");

    /// <inheritdoc/>
    internal override string Hint => Tr("Microphone and transcription");

    /// <inheritdoc/>
    internal override IEnumerable<Control> HiddenControls => [cloudSwitch];

    ConnectionSection Conn => Window.Connection;

    /// <summary>The cloud transcriber is on (the hidden cloud switch, whatever the provider).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool CloudOn { get => cloudSwitch.Checked; set => cloudSwitch.Checked = value; }

    /// <summary>The chosen cloud transcriber ("groq" or "gemini").</summary>
    internal string CloudChoice => cloudChoice;

    /// <summary>The wake word is on.</summary>
    internal bool WakeWordOn => wakeWord.Checked;

    /// <summary>"Listen when Piloto opens": the connection loads turn it off when they change the route.</summary>
    internal CheckBox AutoListen => autoListen;

    // The transcriber the user chose last ("groq", "gemini" or ""), even if the saved connection cannot use it.
    string RememberedCloud => Config.ContainsKey("cloudVoiceChoice")
        ? Str(Config["cloudVoiceChoice"]) is "groq" or "gemini" ? Str(Config["cloudVoiceChoice"])! : ""
        : ConnectionService.CloudVoiceChoice(Config);

    void BuildPage()
    {
        cardGroq.Set(Tr("Groq (cloud)"), Tr(GroqText));
        cardGemini.Set(Tr("Google Gemini (cloud)"), Tr(GeminiText));
        cardWhisper.Set(Tr("Local Whisper"), Tr("Offline. Audio never leaves the computer."));
        var transcription = new SettingsRow(Tr("Transcription")) { Name = "transcriptionRow", Stacked = true };
        transcription.AddBelow(new CardGrid(3, cardGroq, cardGemini, cardWhisper) { Name = "voiceCards" });
        voiceOptions.Hint(voiceNote).AddRight(autoListen);
        var meterRow = new SettingsRow(Tr("Microphone level")) { Name = "meterRow" };
        meterRow.Hint(meterState).AddRight(meter, micTest);
        meterState.Text = Tr("Click Test and speak normally. Nothing is recorded.");
        Add(new SectionHeader(Tr("Voice"), Tr("Talk to Piloto instead of typing.")),
            new SettingsCard(transcription) { Name = "transcriptionCard" },
            new SettingsCard(voiceOptions,
                new SettingsRow(Tr("Wake word “Piloto”"),
                    wakeWord).Hint(Note().With(Tr("Say “Piloto” or “Computador” before the request"))),
                new SettingsRow(Tr("Microphone"), Window.Permissions.MicButton).Hint(micDetail),
                meterRow) { Name = "voiceCard" },
            new SettingsCard(
                new SettingsRow(Tr("Live conversation"), liveConversation) { Name = "liveRow" }.Hint(liveState),
                new SettingsRow(Tr("I’m wearing headphones"), liveHeadset) { Name = "headsetRow"
                    }.Hint(Note().With(Tr("With headphones, you can talk over Piloto at any time")))) { Name = "liveCard" },
            liveNotice);
        liveNotice.Text = Tr(SettingsWindow.LiveNoticeText);
        liveConversation.AccessibleName = Tr("Live conversation");
        liveHeadset.AccessibleName = Tr("I’m wearing headphones");
    }

    void Wire()
    {
        wakeWord.CheckedChanged += (_, _) => VoiceOptions();
        liveConversation.CheckedChanged += (_, _) => LiveChanged();
        liveHeadset.CheckedChanged += (_, _) => LiveChanged();
        cloudSwitch.CheckedChanged += (_, _) => { VoiceOptions(); SyncVoiceCards(); };
        micTest.Click += async (_, _) => await TestMicrophone();
        Cloud(cardGroq, "groq"); Cloud(cardGemini, "gemini");
        cardWhisper.CheckedChanged += (_, _) => { if (!syncing && cardWhisper.Checked) cloudSwitch.Checked = false; SyncVoiceCards(); };
        // The Connection state line follows the transcriber chosen here (cloud or the local Whisper).
        cloudSwitch.CheckedChanged += (_, _) => { if (!Loading && Conn.Selected == "chatgpt") _ = Conn.CheckChatSpeech(); };
        cloudSwitch.EnabledChanged += (_, _) => SyncVoiceCards();
    }

    void Cloud(OptionCard card, string id) => card.CheckedChanged += (_, _) =>
    {
        if (!syncing && card.Checked && cloudSwitch.Enabled)
        {
            bool changed = cloudChoice != id;
            cloudChoice = id;
            if (cloudSwitch.Checked && changed) VoiceOptions();
            cloudSwitch.Checked = true;
        }
        SyncVoiceCards();
    };

    void LiveChanged()
    {
        LiveOptions();
        if (!Window.Visible || Loading) return;
        try { Pilot.Services.Conversation.ApplyLiveSettings(liveConversation.Checked, liveHeadset.Checked); }
        catch (Exception e) { Warning(Tr(e.Message)); }
    }

    /// <inheritdoc/>
    internal override void Load()
    {
        wakeWord.Checked = True(Config["wakeWord"]);
        liveConversation.Checked = Pilot.Services.Conversation.LiveConversationOn;
        liveHeadset.Checked = Pilot.Services.Conversation.LiveHeadset;
        LiveOptions();
        // The remembered choice when the current connection does not transcribe (Gemini Live): switching back to
        // ChatGPT shows Gemini or Groq again, not the local Whisper.
        var remembered = RememberedCloud;
        bool cloudOn = Pilot.Context.Bar.CloudOn;
        cloudSwitch.Checked = cloudOn || remembered.Length > 0;
        cloudChoice = cloudOn ? Pilot.Services.Voice.CloudChoice : remembered.Length > 0 ? remembered : Pilot.Services.Voice.CloudChoice;
        // The cloud transcriber is the transcriber of the wake-word path only.
        VoiceOptions();
        autoListen.Checked = True(Config["autoListen"]);
        SyncVoiceCards();
        Tab.Hint = (Pilot.Context.Bar.CloudOn ? Pilot.Services.Voice.CloudName : "Whisper") + Tr(" · microphone");
    }

    /// <inheritdoc/>
    internal override string Snapshot() =>
        string.Join("|", wakeWord.Checked, cloudSwitch.Checked, cloudSwitch.Checked ? cloudChoice : "", autoListen.Checked);

    /// <summary>
    /// The cloud transcriber of this save. Changing the provider (or a missing key) asks again, for that provider's
    /// key; a transcriber chosen before (remembered through a connection without it) with a usable key asks
    /// nothing. Declining the key turns the cloud transcriber off.
    /// </summary>
    internal void PrepareCloud(SettingsSave save)
    {
        bool wantCloud = cloudSwitch.Checked && Conn.CloudAvailable;
        string provider = cloudChoice;
        if (wantCloud && (!Pilot.Services.Connection.CloudKeyUsable(provider)
            || (!Pilot.Context.Bar.CloudOn || Pilot.Services.Voice.CloudChoice != provider) && RememberedCloud != provider))
        {
            var typed = Pilot.Services.Voice.AskCloudKey(provider);
            if (typed == null) { wantCloud = false; cloudSwitch.Checked = false; VoiceOptions(); }
            else if (provider == "gemini") save.GeminiKey = typed; else save.GroqKey = typed;
        }
        save.WantCloud = wantCloud;
        save.CloudProvider = provider;
    }

    /// <inheritdoc/>
    internal override void Collect(JsonObject prefs, SettingsSave save)
    {
        prefs["autoListen"] = Conn.CanSpeak && autoListen.Checked && (!Window.First || save.Start);
        prefs["wakeWord"] = wakeWord.Checked;
        prefs["cloudVoice"] = save.WantCloud ? save.CloudProvider : "";
        // Kept while this connection cannot use it; an explicit Whisper choice (on a connection that could) clears it.
        prefs["cloudVoiceChoice"] = save.WantCloud ? save.CloudProvider : cloudSwitch.Checked && !Conn.CloudAvailable
            ? save.CloudProvider : "";
    }

    /// <summary>The wake word and the cloud transcriber follow the connection being edited; the notices follow both.</summary>
    internal void VoiceOptions()
    {
        wakeWord.Enabled = Conn.WhisperSelected;
        cloudSwitch.Enabled = Conn.CloudAvailable;
        Conn.RefreshNotice();
        Conn.RefreshVoice();
    }

    /// <summary>The route's listening options: they show when it can speak, with what leaves the computer.</summary>
    /// <param name="live">The connection streams live audio and video.</param>
    internal void ShowRoute(bool live)
    {
        bool canSpeak = Conn.CanSpeak;
        voiceOptions.Visible = canSpeak;
        micDetail.Text = canSpeak ? Tr("Allow voice commands. Optional for typing.")
            : Tr("You can check access now. Choose a voice model or enable local speech to listen.");
        var selected = Conn.Selected;
        voiceNote.Text = !autoListen.Enabled ? Tr("Save the new API URL first. You can then turn on automatic listening here.")
            : selected == "minicpm" ? Tr("Starts streaming mic audio and screen images to the local MiniCPM server when Piloto opens.")
            // With the cloud on the wake-word path the speech leaves this computer; say so.
            : Conn.UsesWhisper && Conn.CloudAvailable && cloudSwitch.Checked
                ? (cloudChoice == "gemini"
                ? Tr("Turns on the microphone at launch. Each speech segment goes to Google Gemini for transcription; the chosen " +
                "model receives text and screen images when needed.")
                    : Tr("Turns on the microphone at launch. Each speech segment goes to Groq (Whisper Large V3) for transcription; " +
                    "the chosen model receives text and screen images when needed."))
            : Conn.UsesWhisper
                ? Tr(
                "Starts the microphone on launch. Whisper transcribes speech locally. Your selected vision model gets text and screen " +
                "images as needed.")
            : live ? Tr("Opening Piloto will stream your mic and primary screen to {provider} until you stop. API charges may apply.",
                new Dictionary<string, string> { ["provider"] = selected == "gemini" ? "Google" : Tr("OpenRouter and Google") })
            : selected == "api" ? Tr("Starts streaming microphone audio to OpenAI when Piloto opens.")
            : Tr("Starts the microphone when Piloto opens. Spoken commands and screen images go to {provider}.", new Dictionary<string,
                string> { ["provider"] = SettingsWindow.ProviderNames[selected] });
    }

    // The three transcriber cards follow the hidden switch and the chosen provider.
    void SyncVoiceCards()
    {
        syncing = true;
        try
        {
            cardGroq.Enabled = cardGemini.Enabled = cloudSwitch.Enabled;
            cardGroq.Description = Tr(cloudSwitch.Enabled ? GroqText : "Unavailable with this connection or language.");
            cardGemini.Description = Tr(cloudSwitch.Enabled ? GeminiText : "Unavailable with this connection or language.");
            cardGroq.Checked = cloudSwitch.Checked && cloudSwitch.Enabled && cloudChoice == "groq";
            cardGemini.Checked = cloudSwitch.Checked && cloudSwitch.Enabled && cloudChoice == "gemini";
            cardWhisper.Checked = !cardGroq.Checked && !cardGemini.Checked;
            cardGroq.Invalidate(); cardGemini.Invalidate(); cardWhisper.Invalidate();
        }
        finally { syncing = false; }
    }

    // Available with the saved ChatGPT via Codex connection and a Google Gemini key; turning it off is always possible.
    void LiveOptions()
    {
        var problem = Pilot.Services.Conversation.ConversationProblem;
        liveConversation.Enabled = problem == null || liveConversation.Checked;
        liveHeadset.Enabled = liveConversation.Checked;
        var shortcutText = Pilot.Services.Conversation.ConversationShortcut is { Length: > 0 } keys ? Tr(" or ") + keys : "";
        var shortcut = new Dictionary<string, string> { ["shortcut"] = shortcutText };
        liveState.Text = problem != null ? Tr("Unavailable. ") + problem
            : Pilot.Services.Conversation.GeminiVoiceMode
                ? Tr("Gemini Live answers by voice and operates the PC on its own. Turn on the microphone{shortcut} to talk.", shortcut)
            : Tr("Gemini Live talks by voice and hands bigger tasks to the agent. Hold the microphone button{shortcut} to start or end.",
                shortcut);
    }

    async Task TestMicrophone()
    {
        if (micSession != null) return;
        micTest.Enabled = false;
        int peak = 0;
        try
        {
            var session = micSession = new NAudio.Wave.WaveInEvent { WaveFormat = new NAudio.Wave.WaveFormat(16000, 16, 1),
                BufferMilliseconds = 50, DeviceNumber = Pilot.Context.Bar.Microphone };
            session.DataAvailable += (_, e) =>
            {
                int level = (int)Math.Min(100, Speech.Rms(e.Buffer.AsSpan(0, e.BytesRecorded).ToArray()) * 1500 / 32768);
                peak = Math.Max(peak, level);
                if (!Window.IsDisposed) Window.BeginInvoke(() => meter.Level = level);
            };
            meterState.Text = Tr("Listening… say something");
            session.StartRecording();
            await Task.Delay(4000);
            session.StopRecording();
            meterState.Text = peak >= 25 ? Tr("Good level · ok") : peak >= 8 ? Tr("A little low · move the microphone closer")
                : Tr("Almost nothing picked up · check the microphone");
        }
        catch (Exception e) { meterState.Text = Tr("Microphone unavailable · ") + e.Message; }
        finally
        {
            micSession?.Dispose(); micSession = null;
            if (!Window.IsDisposed) { micTest.Enabled = true; meter.Level = 0; }
        }
    }

    /// <summary>The window closed: a microphone test in progress stops.</summary>
    internal void Close() => micSession?.Dispose();
}
