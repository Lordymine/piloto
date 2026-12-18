// --settings-test: the settings form — tabs, provider panels, validation before saving and Cancel.
using Piloto.Actions;
using Piloto.Connection;
namespace Piloto.DesktopTests;
/// <summary>The --settings-test part: the Settings window.</summary>
partial class TestPilot
{
    /// <summary>
    /// On Shown, checks the tabs, the provider panels, validation, saving and closing, the first run, the removed key, Groq, the
    /// Gemini card and Live conversation, with temporary preferences.
    /// </summary>
    public void TestSettings()
    {
        Shown += async (_, _) =>
        {
            void Assert(bool ok, string name) { if (!ok) throw new TestFailureException(name); }
            T Find<T>(Control root, string name) where T : Control =>
                (T)(root.Controls.Find(name, true).FirstOrDefault() ?? throw new TestFailureException("missing " + name));
            var before = Context.Config.ToJsonString();
            // Closing with an unsaved connection asks first; this test always discards it.
            int asked = 0;
            SettingsWindow.AskDiscard = _ => { asked++; return true; };
            try
            {
                await Task.Delay(120);
                OpenSettings();
                var form = settingsWindow!;
                await Task.Delay(200);
                var provider = Find<ComboBox>(form, "provider");
                Assert(provider.Items.Count == SettingsOrder.Length, "every connection listed");
                provider.SelectedIndex = Array.IndexOf(SettingsOrder, "custom");
                for (int i = 0; i < 100 && !Find<TextBox>(form, "baseUrl").Visible; i++) await Task.Delay(30);
                Assert(Find<TextBox>(form, "baseUrl").Visible && Find<TextBox>(form, "model").Visible, "custom gateway fields");
                Find<TextBox>(form, "baseUrl").Text = "";
                Find<TextBox>(form, "model").Text = "vision/model";
                Find<Button>(form, "save").PerformClick();
                await Task.Delay(100);
                var error = Find<Label>(form, "setupError");
                Assert(error.Visible && error.Text.Length > 0, "a missing base URL is reported before saving: " + error.Text);
                Find<Button>(form, "tabPermissions").PerformClick();
                await Task.Delay(100);
                Assert(Find<FlowLayoutPanel>(form, "permissionPage").Visible && Find<Button>(form, "inputPerm").Text.Length > 0,
                    "permissions tab");
                Find<Button>(form, "tabOptions").PerformClick();
                Assert(Find<FlowLayoutPanel>(form, "optionsPage").Visible && Find<ComboBox>(form, "pointerMode").SelectedItem != null,
                    "options tab");
                provider.SelectedIndex = Array.IndexOf(SettingsOrder, "gemini");
                await Task.Delay(100);
                Find<Button>(form, "tabConnection").PerformClick();
                Assert(Find<ComboBox>(form, "modelList").Items.Count == Providers.LiveModels["gemini"].Length
                    && Find<Label>(form, "capability").Text.Length > 0, "live models");
                Find<Button>(form, "back").PerformClick();
                await Task.Delay(100);
                Assert(settingsWindow == null && Context.Config.ToJsonString() == before && asked > 0,
                    "closing keeps the saved settings (after asking)");
                // A successful save from another tab: the manual model and the controls consent are kept.
                var saved = Context.PreferencesFile;
                var temp = Path.Combine(Path.GetTempPath(), "piloto-settings-" + Guid.NewGuid().ToString("N") + ".json");
                Context.PreferencesFile = new Piloto.Infrastructure.Preferences(temp);
                Context.Config["onboarded"] = true;
                try
                {
                    OpenSettings();
                    form = settingsWindow!;
                    await Task.Delay(200);
                    provider = Find<ComboBox>(form, "provider");
                    provider.SelectedIndex = Array.IndexOf(SettingsOrder, "custom");
                    for (int i = 0; i < 100 && !Find<TextBox>(form, "baseUrl").Visible; i++) await Task.Delay(30);
                    Find<TextBox>(form, "baseUrl").Text = "https://gateway.example.com/v1";
                    Find<TextBox>(form, "key").Text = "test-key";
                    var list = Find<ComboBox>(form, "modelList");
                    var custom = list.Items.Cast<object>()
                        .FirstOrDefault(o => o.ToString()!.Length > 0 && o.GetType().GetProperty("Id")?.GetValue(o) as string == "custom");
                    if (custom != null) list.SelectedItem = custom;
                    Find<TextBox>(form, "model").Text = "vision/model";
                    Find<Button>(form, "tabOptions").PerformClick();
                    Find<CheckBox>(form, "shareControls").Checked = true;
                    Find<Button>(form, "tabPermissions").PerformClick();
                    Find<Button>(form, "save").PerformClick();
                    for (int i = 0; i < 100 && settingsWindow != null; i++) await Task.Delay(30);
                    var written = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(temp))!.AsObject();
                    Assert(settingsWindow == null && (string?)written["provider"] == "custom"
                        && (string?)written["customBaseUrl"] == "https://gateway.example.com/v1",
                        "saved the custom gateway: " + written.ToJsonString());
                    Assert(Piloto.Connection.Providers.ModelSettings(written,
                        Piloto.Connection.Providers.ProcessEnv())["custom"] == "vision/model", "manual model kept from another tab");
                    Assert(True(written["shareControls"]), "controls consent kept from another tab");
                    Assert(liveProvider == "custom" && liveClient == null, "activated without connecting");
                }
                finally { Context.PreferencesFile = saved; try { File.Delete(temp); } catch (IOException) { } }
                // Case 1: the first run moves from Connection to Permissions before saving anything.
                temp = Path.Combine(Path.GetTempPath(), "piloto-settings-" + Guid.NewGuid().ToString("N") + ".json");
                Context.PreferencesFile = new Piloto.Infrastructure.Preferences(temp);
                Context.Config = new System.Text.Json.Nodes.JsonObject();
                try
                {
                    OpenSettings();
                    form = settingsWindow!;
                    await Task.Delay(200);
                    provider = Find<ComboBox>(form, "provider");
                    provider.SelectedIndex = Array.IndexOf(SettingsOrder, "api");
                    await Task.Delay(200);
                    Find<TextBox>(form, "key").Text = "sk-first";
                    Find<Button>(form, "save").PerformClick();
                    await Task.Delay(150);
                    Assert(Find<FlowLayoutPanel>(form, "permissionPage").Visible && !File.Exists(temp),
                        "first run continues to Permissions without saving");
                    // Save from Permissions: the key goes to the API slot, encrypted.
                    Find<Button>(form, "secondary").PerformClick();
                    for (int i = 0; i < 100 && settingsWindow != null; i++) await Task.Delay(30);
                    var written = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(temp))!.AsObject();
                    Assert((string?)written["provider"] == "api" && Str(written["secret"]) is { Length: > 0 } && True(written["onboarded"]),
                        "first run saved: " + written.ToJsonString());
                    // Case 4: removing the key saves without it; the next request is refused.
                    OpenSettings();
                    form = settingsWindow!;
                    await Task.Delay(250);
                    Find<Button>(form, "remove").PerformClick();
                    Find<Button>(form, "save").PerformClick();
                    for (int i = 0; i < 100 && settingsWindow != null; i++) await Task.Delay(30);
                    written = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(temp))!.AsObject();
                    Assert(Str(written["secret"]) is null or { Length: 0 } && liveProvider == "api",
                        "key removed: " + written.ToJsonString());
                    // A sentinel factory: the key check must refuse before any client exists.
                    bool built = false;
                    LiveFactory = _ => { built = true; throw new TestFailureException("client built without a key"); };
                    try { Connect(); Assert(false, "connected without a key"); }
                    catch (InvalidOperationException e)
                    {
                        Assert(e.Message == Tr("Add an OpenAI API key in Settings for voice and screen requests.") && !built,
                            "refused for the missing key: " + e.Message);
                    }
                    finally { LiveFactory = null; }
                    // Case 6: Groq and the wake word apply only on save; closing keeps the transcriber unchanged.
                    bool groqBefore = cloud.Checked;
                    OpenSettings();
                    form = settingsWindow!;
                    await Task.Delay(200);
                    // A Whisper connection in edit makes the wake word and Groq available.
                    Find<ComboBox>(form, "provider").SelectedIndex = Array.IndexOf(SettingsOrder, "custom");
                    await Task.Delay(150);
                    Find<Button>(form, "tabOptions").PerformClick();
                    Find<CheckBox>(form, "wakeWord").Checked = true;
                    var groq = Find<CheckBox>(form, "cloudVoice");
                    Assert(groq.Enabled, "Groq available with the wake word on a Whisper connection");
                    groq.Checked = true;
                    // N11-1: no claim of local audio next to Groq, whatever the interface language.
                    var notice = Find<Label>(form, "notice").Text;
                    Assert(notice.Contains("Groq") && !notice.Contains(Tr(Descriptions["custom"]))
                        && !notice.Contains("Whisper keeps microphone audio"), "Groq notice: " + notice);
                    groq.Checked = false;
                    Find<Button>(form, "back").PerformClick();
                    await Task.Delay(100);
                    Assert(cloud.Checked == groqBefore && !True(Context.Config["wakeWord"]), "closing keeps Groq and the wake word");
                    // A local connection never saves Groq on, whatever the request says.
                    var local = SaveSettings(new System.Text.Json.Nodes.JsonObject { ["provider"] = "ollama", ["model"] = "llava",
                        ["wakeWord"] = true, ["groq"] = true, ["language"] = "auto", ["preferences"] = "" });
                    var onDisk = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(temp))!.AsObject();
                    Assert(!True(local["groq"]) && !True(onDisk["groq"]) && !ConnectionService.CloudVoiceEligible("ollama", false)
                        && !ConnectionService.CloudVoiceEligible("studio", false)
                        && ConnectionService.CloudVoiceEligible("custom", false)
                            && ConnectionService.CloudVoiceEligible("chatgpt", true)
                            && !ConnectionService.CloudVoiceEligible("chatgpt", false), "Groq only where eligible");
                    Assert(Str(local["cloudVoice"]) == "" && local["groq"] == null, "cloudVoice written, the old groq flag gone");
                    // The Gemini card on a Whisper connection: saved with its key in the slot of the Gemini Live
                    // connection (geminiSecret), the connection itself unchanged.
                    KeyAnswer = p => p == "gemini" ? "AQ.test-gemini-key" : null;
                    try
                    {
                        OpenSettings();
                        form = settingsWindow!;
                        await Task.Delay(200);
                        provider = Find<ComboBox>(form, "provider");
                        provider.SelectedIndex = Array.IndexOf(SettingsOrder, "custom");
                        for (int i = 0; i < 100 && !Find<TextBox>(form, "baseUrl").Visible; i++) await Task.Delay(30);
                        Find<TextBox>(form, "baseUrl").Text = "https://gateway.example.com/v1";
                        Find<TextBox>(form, "key").Text = "test-key";
                        var models = Find<ComboBox>(form, "modelList");
                        var manual = models.Items.Cast<object>()
                            .FirstOrDefault(o => o.GetType().GetProperty("Id")?.GetValue(o) as string == "custom");
                        if (manual != null) models.SelectedItem = manual;
                        Find<TextBox>(form, "model").Text = "vision/model";
                        Find<Button>(form, "tabVoice").PerformClick();
                        Find<CheckBox>(form, "wakeWord").Checked = true;
                        var gemini = Find<RadioButton>(form, "cardGemini");
                        Assert(gemini.Enabled && Find<RadioButton>(form, "cardGroq").Enabled, "both cloud cards available");
                        gemini.Checked = true;
                        Assert(Find<CheckBox>(form, "cloudVoice").Checked && !Find<RadioButton>(form, "cardGroq").Checked
                            && !Find<RadioButton>(form, "cardWhisper").Checked, "Gemini card chosen");
                        notice = Find<Label>(form, "notice").Text;
                        Assert(notice.Contains("Gemini") && !notice.Contains("Groq"), "Gemini notice: " + notice);
                        Find<Button>(form, "save").PerformClick();
                        for (int i = 0; i < 100 && settingsWindow != null; i++) await Task.Delay(30);
                        var stored = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(temp))!.AsObject();
                        Assert(settingsWindow == null && Str(stored["provider"]) == "custom" && Str(stored["cloudVoice"]) == "gemini"
                            && Str(stored["geminiSecret"]) is { Length: > 0 } secret
                            && !File.ReadAllText(temp).Contains("test-gemini-key")
                                && Context.KeyStore.Decrypt(Convert.FromBase64String(secret)) == "AQ.test-gemini-key",
                                "Gemini saved, key encrypted in geminiSecret: " + stored.ToJsonString());
                        Assert(liveProvider == "custom" && cloud.Checked && cloudVoice == "gemini" && CloudKeyUsable("gemini")
                            && CloudVoice, "Gemini transcribes the custom connection");
                        // Reopened: the Gemini card is the chosen one, and choosing Whisper turns the cloud off on save.
                        OpenSettings();
                        form = settingsWindow!;
                        await Task.Delay(200);
                        Find<Button>(form, "tabVoice").PerformClick();
                        Assert(Find<RadioButton>(form, "cardGemini").Checked, "Gemini card restored");
                        Find<RadioButton>(form, "cardWhisper").Checked = true;
                        Find<Button>(form, "save").PerformClick();
                        for (int i = 0; i < 100 && settingsWindow != null; i++) await Task.Delay(30);
                        stored = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(temp))!.AsObject();
                        Assert(Str(stored["cloudVoice"]) == "" && !cloud.Checked && Str(stored["geminiSecret"]) is { Length: > 0 },
                            "Whisper chosen: cloud off, key kept");
                    }
                    finally { KeyAnswer = null; }
                    // Case 8: a pointer tolerance that cannot be written returns to the saved value with a warning.
                    var blocked = Path.Combine(Path.GetTempPath(), "piloto-blocked-" + Guid.NewGuid().ToString("N"));
                    File.WriteAllText(blocked, "");
                    Context.PreferencesFile = new Piloto.Infrastructure.Preferences(Path.Combine(blocked, "preferences.json"));
                    var mode = InputGuard.Mode(Str(Context.Config["pointerMode"]));
                    OpenSettings();
                    form = settingsWindow!;
                    await Task.Delay(200);
                    Find<Button>(form, "tabOptions").PerformClick();
                    var pointer = Find<ComboBox>(form, "pointerMode");
                    pointer.SelectedIndex = (pointer.SelectedIndex + 1) % pointer.Items.Count;
                    await Task.Delay(50);
                    Assert(pointer.SelectedItem?.GetType().GetProperty("Id")?.GetValue(pointer.SelectedItem) as string == mode
                        && pointerMode == mode
                        && Find<Label>(form, "setupError").Text.Length > 0, "failed pointer write reverts");
                    Find<Button>(form, "back").PerformClick();
                    File.Delete(blocked);
                }
                finally { Context.PreferencesFile = saved; try { File.Delete(temp); } catch (IOException) { } }
                Console.WriteLine(
                    "OK settings • connection panels, validation, permissions, preferences, close, save from another tab, first run, key " +
                    "removal, Groq on close, failed pointer write");
                // Live conversation in Voice: off by default, unavailable (with the reason) without the Google key or the
                // ChatGPT connection, applied at once (not on "Salvar conexão"), with the privacy notice.
                {
                    settingsWindow?.Close();
                    await Task.Delay(100);
                    var savedLive = Context.Config.DeepClone().AsObject(); var savedId = liveProvider;
                    try
                    {
                        Context.Config["provider"] = "chatgpt"; liveProvider = "chatgpt";
                        // Earlier checks may have stored a test Gemini key in the test preferences.
                        Context.Config.Remove("geminiSecret");
                        OpenSettings(); form = settingsWindow!; await Task.Delay(200);
                        Find<Button>(form, "tabVoice").PerformClick(); await Task.Delay(100);
                        var live = Find<CheckBox>(form, "liveConversation");
                        Assert(!live.Checked && !live.Enabled
                            && Find<Label>(form, "liveState").Text.StartsWith("Indisponível", StringComparison.Ordinal)
                            && Find<Label>(form, "liveState").Text.Contains("Google"), "unavailable without the Google key");
                        Assert(Find<Label>(form, "liveNotice").Text == Piloto.Infrastructure.I18n.Tr(SettingsWindow.LiveNoticeText)
                            && Find<Label>(form, "liveNotice").Text.Contains("vão para o Google"), "privacy notice");
                        form.Close(); await Task.Delay(100);
                        liveProvider = "custom";
                        Assert(ConversationProblem!.Contains("ChatGPT via Codex"), "needs the ChatGPT connection");
                        liveProvider = "chatgpt";
                        VoiceFactory = _ => throw new InvalidOperationException("not in this test");
                        OpenSettings(); form = settingsWindow!; await Task.Delay(200);
                        Find<Button>(form, "tabVoice").PerformClick(); await Task.Delay(100);
                        live = Find<CheckBox>(form, "liveConversation");
                        var headset = Find<CheckBox>(form, "liveHeadset");
                        Assert(live.Enabled && !headset.Enabled
                            && !Find<Label>(form, "liveState").Text.StartsWith("Indisponível", StringComparison.Ordinal),
                            "available with the key and ChatGPT");
                        live.Checked = true;
                        Assert(LiveConversationOn && headset.Enabled && True(Context.PreferencesFile.Load()["liveConversation"]),
                            "applies and saves at once");
                        headset.Checked = true;
                        Assert(LiveHeadset && echo.Headset, "headset applies at once");
                        live.Checked = false;
                        Assert(!LiveConversationOn && !True(Context.PreferencesFile.Load()["liveConversation"]), "turned off at once");
                        form.Close(); await Task.Delay(100);
                    }
                    finally { VoiceFactory = null; Context.Config = savedLive; liveProvider = savedId; echo.Headset = false; }
                    Console.WriteLine("OK live conversation • off, unavailable with the reason, notice, applies at once");
                }
            }
            catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
            finally { SettingsWindow.AskDiscard = null; settingsWindow?.Close(); Close(); }
        };
    }
}
