// Loading a provider into the Connection section — its key field, its models (Live list, gateway or local discovery,
// the ChatGPT account or the OpenRouter catalog), the local Whisper check, the languages and the setup guide.
using Piloto.Connection;
using Piloto.Infrastructure;
using Piloto.Models;
using Piloto.Compat;
using static Piloto.App.PilotContext;
namespace Piloto.Settings;

internal sealed partial class ConnectionSection
{
    /// <summary>Loads the selected provider: key field, notices and its model list. A newer load wins
    /// (tickets).</summary>
    /// <param name="signIn">Sign in to ChatGPT first (the "Sign in" button).</param>
    /// <param name="detect">Without a ChatGPT session, switch to a connection that has a key.</param>
    /// <param name="refresh">Keep what was typed (the "Refresh" button, the guide on the same Live provider).</param>
    internal async Task LoadProvider(bool signIn = false, bool detect = false, bool refresh = false)
    {
        int ticket = ++generation;
        chooseSetup.Enabled = !signIn;
        var id = Selected;
        var env = Providers.ProcessEnv();
        Providers.Credentials(Config, env).TryGetValue(id, out var cred);
        PrepareFields(id, env, cred, signIn, refresh);
        if (Providers.LiveModels.TryGetValue(id, out var live)) { Populate(live.Select(m => new ModelChoice(m, true)).ToArray()); return; }
        if (id == "api")
        {
            Populate([new("gpt-realtime-2.1", true), new("gpt-realtime-2.1-mini", true), new("gpt-realtime", true)], true);
            return;
        }
        if (id is "vercel" or "custom") { await LoadGateway(id, ticket, refresh, env); return; }
        if (id is "studio" or "minicpm" or "ollama") { await LoadLocal(id, ticket, refresh); return; }
        await LoadAccount(id, ticket, signIn, detect, env);
    }

    // The fields of the provider before its models load: listening and control names off unless already saved for
    // it, the key field and its placeholder, which rows show, the notice.
    void PrepareFields(string id, IReadOnlyDictionary<string, string?> env, Providers.Credential? cred, bool signIn, bool refresh)
    {
        var savedProvider = Str(Config["provider"]) ?? Providers.AvailableKey(Config, env) ?? "chatgpt";
        // Switching providers must never opt someone into sharing their screen on launch.
        if (!refresh) Voice.AutoListen.Checked = savedProvider == id && True(Config["autoListen"])
            && (id != "chatgpt" || ChatWhisper == True(Config["localVoice"]));
        Window.Permissions.OfferControls(id != "minicpm", refresh ? null : savedProvider == id && True(Config["shareControls"]));
        getKey.Visible = cred != null && cred.Env == null && id != "custom";
        if (!refresh)
        {
            remove = false;
            key.Text = "";
            Voice.AutoListen.Enabled = true;
            if (id == "custom")
            {
                baseUrl.Text = (Str(Config["customBaseUrl"]) is { Length: > 0 } b ? b : cred?.EnvBaseUrl) ?? "";
                UpdateCustomRoot();
            }
        }
        Warning();
        customBase.Visible = id == "custom";
        api.Visible = cred != null;
        plan.Visible = id == "chatgpt";
        chatVoice.Visible = id == "chatgpt";
        localPanel.Visible = id is "studio" or "minicpm" or "ollama" || UsesWhisper;
        localSpeech = false;
        SetNotice(Tr(SettingsWindow.Descriptions[id]));
        fallback.Visible = false;
        login.Visible = false;
        account.Text = signIn ? Tr("Finish signing in in your browser…") : Tr("Checking ChatGPT…");
        if (cred != null) keyLabel.Text = id == "custom" ? Tr("API key (optional)")
            : Tr("{provider} API key", new Dictionary<string, string> { ["provider"] = SettingsWindow.ProviderNames[id] });
        if (cred != null && id != "custom" && !refresh)
        {
            key.Enabled = cred.Env == null;
            key.PlaceholderText = cred.Env != null ? Tr("Using {variable}", new Dictionary<string, string> { ["variable"] = cred.Env })
                : cred.Saved ? Tr("Saved in your key store")
                : id == "vercel" ? Tr("Paste your AI Gateway key") : id == "gemini" ? Tr("Paste your Google AI Studio key")
                    : id is "openrouter" or "routerlive" ? "sk-or-…" : "sk-…";
            removeKey.Visible = cred.Saved && cred.Env == null;
        }
    }

    // Vercel and a custom gateway: the local Whisper check, then the gateway's catalog (Vercel) or nothing (custom).
    async Task LoadGateway(string id, int ticket, bool refresh, IReadOnlyDictionary<string, string?> env)
    {
        localState.Text = Tr("Checking local Whisper…");
        if (id == "vercel" || !refresh) Populate([]);
        if (id == "vercel") Placeholder(Tr("Loading vision models…"));
        var result = await Pilot.Services.Connection.GatewayModelsFor(id);
        if (ticket != generation) return;
        localSpeech = result.Speech;
        localState.Text = localSpeech ? Tr("Whisper ready") : Tr("Text only · Start Whisper to use voice");
        if (id == "custom") { RefreshVoice(); return; }
        if (result.Models.Length == 0) Warning(Tr("Couldn’t load the gateway catalog. Check the model ID or refresh."));
        Populate(result.Models.Length > 0 ? result.Models : [new(Providers.ModelSettings(Config, env)["vercel"], false)], true);
    }

    // Studio, MiniCPM and Ollama: discovery of the local services and their models.
    async Task LoadLocal(string id, int ticket, bool refresh)
    {
        localState.Text = Tr("Checking local services…");
        bool keepModel = refresh && id == "ollama";
        if (!keepModel) { Populate([]); Placeholder(Tr("Looking for models…")); }
        var result = await Pilot.Context.LocalServices.Discover(id, CancellationToken.None);
        if (ticket != generation) return;
        localSpeech = result.Speech;
        bool mini = id == "minicpm";
        var models = mini && result.Error.Length == 0 ? [Providers.Defaults["minicpm"]] : result.Models;
        localState.Text = result.Error.Length > 0 ? Tr(result.Error) : mini ? Tr("Live server ready · On this computer") : result.Speech
            ? Tr("Whisper ready") : Tr("Text only · Start Whisper to use voice");
        // Read the draft after discovery so edits made during Refresh survive.
        var picked = keepModel ? ModelId : null;
        Populate(models.Select(m => new ModelChoice(m, mini || localSpeech)).ToArray(), id == "ollama", string.IsNullOrEmpty(picked) ? null
            : picked);
        if (models.Length == 0 && id != "ollama") Placeholder(Tr("No model connected"));
    }

    // ChatGPT (the account's models, signing in when asked) and OpenRouter (the public catalog).
    async Task LoadAccount(string id, int ticket, bool signIn, bool detect, IReadOnlyDictionary<string, string?> env)
    {
        Populate([]);
        Placeholder(Tr("Checking available models…"));
        if (id == "chatgpt") _ = CheckChatSpeech();
        ModelChoice[] list = [];
        string reason = "";
        try
        {
            if (id == "chatgpt") list = await Pilot.Services.Connection.AccountModels(signIn);
            else
            {
                var catalog = await OpenRouterClient.Catalog(ChatRequests.Fetch);
                // Only the catalog of the current load may become the shared one.
                if (ticket == generation && Pilot.settingsWindow == Window) Pilot.Services.Connection.RouterList = catalog;
                list = catalog.Select(m => new ModelChoice(m.Id, m.Audio)).ToArray();
            }
        }
        catch (Exception e) { reason = Tr(e.Message); }
        if (ticket != generation) return;
        if (id == "chatgpt")
        {
            chooseSetup.Enabled = true;
            if (list.Length == 0 && detect) { await FallBack(env); return; }
            account.Text = list.Length > 0 ? Tr("Connected to ChatGPT") : reason.Length > 0 ? reason : Tr("Sign in to load your models.");
            login.Visible = list.Length == 0;
            if (list.Length == 0) { Placeholder(Tr("No available models")); return; }
        }
        if (id == "openrouter" && list.Length == 0)
        {
            list = [new(Providers.Defaults["openrouter"], true)];
            Warning(Tr("Could not load the OpenRouter catalog. Showing the default model."));
        }
        Populate(list);
    }

    // No usable ChatGPT session on the first run: select a connection that has a key and load it.
    async Task FallBack(IReadOnlyDictionary<string, string?> env)
    {
        // One load: the selection itself raises no event.
        Loading = true;
        try { provider.SelectedIndex = Array.IndexOf(SettingsWindow.SettingsOrder, Providers.AvailableKey(Config, env) ?? "gemini"); }
        finally { Loading = false; }
        var load = LoadProvider();
        fallback.Visible = true;
        fallback.Text = Tr("No usable ChatGPT session detected. Enter a key above or select ChatGPT to sign in.");
        await load;
    }

    void Populate(ModelChoice[] list, bool custom = false, string? saved = null)
    {
        saved ??= Providers.ModelSettings(Config, Providers.ProcessEnv()).GetValueOrDefault(Selected, "");
        choices = list;
        bool manual = Selected == "custom";
        modelList.Items.Clear();
        foreach (var m in list) modelList.Items.Add(
            new ModelOption(m.Id, m.Id + (m.Audio && (!UsesWhisper || ChatWhisper) ? Tr(" · Voice") : "")));
        if (custom) modelList.Items.Add(new ModelOption("custom", Tr("Custom model…")));
        modelList.Visible = !manual;
        var options = modelList.Items.Cast<ModelOption>().ToArray();
        if (list.Any(m => m.Id == saved)) modelList.SelectedItem = options.First(o => o.Id == saved);
        else if (custom && saved.Length > 0
            && (Selected != "ollama" || list.Length == 0
            || saved != Providers.ModelSettings(Config, Providers.ProcessEnv()).GetValueOrDefault("ollama", "")))
            modelList.SelectedItem = options.First(o => o.Id == "custom");
        else if (options.Length > 0) modelList.SelectedIndex = 0;
        model.Text = saved;
        model.Visible = manualModel = manual || (modelList.SelectedItem as ModelOption)?.Id == "custom";
        Capabilities();
    }

    void Placeholder(string text) { modelList.Items.Clear(); modelList.Items.Add(new ModelOption("", text)); modelList.SelectedIndex = 0; }

    // The speed tiers of the chosen ChatGPT model (the saved one when it still exists).
    void Capabilities()
    {
        var tiers = Selected == "chatgpt" ? choices.FirstOrDefault(m => m.Id == ModelId)?.Tiers : null;
        speedOptions.Visible = tiers is { Length: > 0 };
        speed.Items.Clear();
        speed.Items.Add(new SpeedOption("", Tr("Use Codex settings")));
        foreach (var t in tiers ?? []) speed.Items.Add(new SpeedOption(t.Id, t.Name ?? t.Id));
        var saved = Str(Config["speed"]) ?? "";
        speed.SelectedItem = speed.Items.Cast<SpeedOption>()
            .FirstOrDefault(o => tiers != null && tiers.Any(t => t.Id == saved) && o.Id == saved) ?? speed.Items[0];
        RefreshVoice();
    }

    /// <summary>ChatGPT's voice: the cloud transcriber chosen in Voice, or the local Whisper server (checked here).</summary>
    internal async Task CheckChatSpeech()
    {
        int ticket = ++speechCheck, providerTicket = generation;
        localSpeech = false;
        localPanel.Visible = ChatWhisper;
        if (CloudChosen)
        {
            var name = Voice.CloudChoice == "gemini" ? "Google Gemini" : "Groq";
            var values = new Dictionary<string, string> { ["provider"] = name };
            localState.Text = Tr("Cloud transcription: {provider}. Local Whisper is not used.", values);
            SetNotice(Tr("Your speech goes to {provider} to become text; ChatGPT receives the text and screen images when needed. " +
                "Account limits apply.", values));
            RefreshVoice();
            return;
        }
        SetNotice(ChatWhisper
            ? Tr("Audio stays on this computer. If Whisper stops, you can still type. ChatGPT plan limits apply to model requests.")
            : Tr(SettingsWindow.Descriptions["chatgpt"]));
        RefreshVoice();
        if (!ChatWhisper) return;
        localState.Text = Tr("Checking local Whisper…");
        bool speech;
        try { speech = (await Pilot.Services.Connection.GatewayModelsFor("chatgpt")).Speech; } catch (Exception) { speech = false; }
        if (ticket != speechCheck || providerTicket != generation) return;
        localSpeech = speech;
        localState.Text = localSpeech ? Tr("Whisper ready") : Tr("Text only · Start Whisper to use voice");
        RefreshVoice();
    }

    void UpdateCustomRoot()
    {
        var cred = Providers.Credentials(Config, Providers.ProcessEnv())["custom"];
        string root = "";
        string hint = Tr("Use HTTPS or a local server. Piloto adds /chat/completions.");
        try { root = GatewayUrl.Normalize(baseUrl.Text); }
        catch (Exception e) { if (Js.Trim(baseUrl.Text).Length > 0) hint = Tr(e.Message); }
        // Never carry a freshly typed key across a change of destination either.
        if (customRoot != root) key.Text = "";
        customRoot = root;
        var savedRoot = Str(Config["customBaseUrl"]) ?? "";
        bool changed = savedRoot.Length > 0 && root != savedRoot;
        bool fromEnv = root.Length > 0 && root == cred.EnvBaseUrl;
        bool saved = cred.Saved && !changed && !remove;
        if (changed && root.Length > 0) hint = Tr("Saving a new URL clears the previous key and turns off automatic listening.");
        baseHint.Text = hint;
        key.Enabled = root.Length > 0 && !fromEnv;
        key.PlaceholderText = fromEnv ? Tr("Using {variable}", new Dictionary<string, string> { ["variable"] = "PILOTO_CUSTOM_API_KEY" })
            : saved ? Tr("Saved in your key store") : remove ? Tr("Key will be removed on save") : Tr("Leave blank if no key is required");
        removeKey.Visible = saved && !fromEnv;
        Voice.AutoListen.Enabled = !changed;
        if (changed) Voice.AutoListen.Checked = false;
    }

    void LoadLanguages()
    {
        language.Items.Clear();
        language.Items.Add(new LanguageOption("auto", null, Tr("Automatic · Match my request")));
        foreach (var entry in Languages.Catalog.Where(l => l.id != "auto"))
            language.Items.Add(new LanguageOption(entry.id, entry, entry.native.Length == 0 || entry.label == entry.native ? entry.label
                : entry.label + " · " + entry.native));
        var saved = Languages.Code(Str(Config["language"]) ?? "auto");
        language.SelectedItem = language.Items.Cast<LanguageOption>().FirstOrDefault(o => o.Id == saved) ?? language.Items[0];
    }

    void UpdateLanguage()
    {
        var entry = LanguageEntry;
        languageHint.Visible = entry != null || UsesWhisper;
        languageHint.Text = Selected == "minicpm"
            ? Tr("MiniCPM handles spoken language itself. This setting applies to built-in text commands.")
            : SpeechBlocked ? Tr("Text only. Whisper can’t transcribe {language}. To speak, choose a connection that supports it.",
                new Dictionary<string, string> { ["language"] = entry!.label })
            : UsesWhisper ? Tr("Use multilingual Whisper for speech. Older base.en installs only recognize English.")
            : Tr("Applies to commands and replies. Voice support depends on the model.");
        var examples = entry == null ? [] : Languages.Examples(entry.id).Take(2).ToArray();
        languageExamples.Visible = examples.Length > 0;
        languageExamples.Text = examples.Length == 0 ? "" : Tr("Try ") + string.Join(Tr(" or "), examples.Select(e => "“" + e + "”"));
    }

    // $("useSetup").onclick: one operation — provider, voice and listening, then the model once the provider loaded.
    async void Guide()
    {
        var lang = LanguageEntry;
        var advice = SetupGuide.Show(Window, Pilot.Context.LocalServices, index => KeyAvailable(ConnectionService.ProviderIds[index]),
            lang?.token != null || lang == null);
        if (advice == null) return;
        var id = ConnectionService.ProviderIds[advice.Provider];
        // keepKey: the same Live provider keeps a typed key and a pending removal.
        bool keepKey = id == Selected && Providers.LiveModels.ContainsKey(id);
        Loading = true;
        try
        {
            provider.SelectedIndex = Array.IndexOf(SettingsWindow.SettingsOrder, id);
            localVoice.Checked = id == "chatgpt";
            // The local suggestion keeps voice on this computer: the cloud transcriber goes off with it.
            if (id is "ollama" or "studio") Voice.CloudOn = false;
        }
        finally { Loading = false; }
        Window.Tabs("Connection");
        var load = LoadProvider(false, false, keepKey);
        int ticket = generation;
        Voice.AutoListen.Checked = false;
        try
        {
            await load;
            if (ticket != generation || Window.Page != "Connection" || Window.IsDisposed) return;
            ApplyAdvice(id, advice.Model);
        }
        catch (Exception e) { if (ticket == generation) Warning(Tr(e.Message)); }
    }

    // The guide's model once its provider loaded, and the focus on what is still missing.
    void ApplyAdvice(string id, string recommended)
    {
        if (recommended.Length > 0 && choices.Any(m => m.Id == recommended))
            modelList.SelectedItem = modelList.Items.Cast<ModelOption>().First(o => o.Id == recommended);
        else if (id == "ollama")
        {
            // Do not silently replace a missing recommendation with a text-only tag.
            modelList.SelectedItem = modelList.Items.Cast<ModelOption>().FirstOrDefault(o => o.Id == "custom");
            model.Text = "";
            Warning(Tr("Install a vision model, then refresh or enter its model ID."));
            return;
        }
        if (Providers.LiveModels.ContainsKey(id) && !KeyAvailable(id)) key.Focus();
        else if (id == "chatgpt" && choices.Length == 0) login.Focus();
        else provider.Focus();
    }
}
