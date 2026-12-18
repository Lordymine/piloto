// --voice-choice: the ChatGPT connection with the Gemini transcriber (the user's setup, 12/16/2026) — after the restore,
// in Settings → Voice, and after saving the connection again, the chosen transcriber stays Gemini (temporary preferences;
// the Gemini key only has to look usable, nothing is sent).
using System.Text.Json.Nodes;
using Piloto.Connection;
using Piloto.Ui;
namespace Piloto.DesktopTests;
/// <summary>The --voice-choice part: the Gemini transcriber on the ChatGPT connection.</summary>
partial class TestPilot
{
    /// <summary>
    /// On Shown, restores, opens Voice, switches the connection and saves with temporary preferences, checking that the chosen transcriber
    /// stays Gemini; exit code 0 if everything passes, 1 otherwise.
    /// </summary>
    public void TestVoiceChoice()
    {
        Shown += async (_, _) =>
        {
            var lines = new List<string>();
            void Note(string s) { lines.Add(s); Console.WriteLine(s); }
            bool ok = true;
            void Assert(bool c, string name) { Note((c ? "OK " : "FAIL ") + name); ok &= c; }
            T Find<T>(Control root, string name) where T : Control =>
                (T)(root.Controls.Find(name, true).FirstOrDefault() ?? throw new TestFailureException("missing " + name));
            var temp = Path.Combine(Path.GetTempPath(), "piloto-voice-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                Context.PreferencesFile = new Piloto.Infrastructure.Preferences(temp);
                Providers.IsolatedEnv = new Dictionary<string, string?> { ["GEMINI_API_KEY"] = "AQ.test-key-not-real" };
                var prefs = new JsonObject { ["onboarded"] = true, ["provider"] = "chatgpt", ["localVoice"] = true, ["wakeWord"] = false,
                    ["cloudVoice"] = "gemini", ["liveConversation"] = true, ["language"] = "auto" };
                Context.PreferencesFile.Save(prefs);
                Context.Config = Context.PreferencesFile.Load();
                Activate(Context.Config);
                var choice = ConnectionService.CloudVoiceChoice(Context.Config);
                Note($"restore: choice={choice} " +
                    $"eligible={ConnectionService.CloudVoiceEligible(liveProvider, True(Context.Config["localVoice"]), Context.Language)} "
                    + $"key={CloudKeyUsable(choice)} cloud.Enabled={cloud.Enabled}");
                if (choice.Length > 0 && ConnectionService.CloudVoiceEligible(liveProvider, True(Context.Config["localVoice"]),
                    Context.Language) && CloudKeyUsable(choice) && cloud.Enabled) SetCloud(true, choice);
                Assert(cloud.Checked && cloudVoice == "gemini"
                    && CloudVoice, $"after opening: cloud={cloud.Checked} transcriber={cloudVoice} CloudVoice={CloudVoice}");
                OpenSettings();
                var form = settingsWindow!;
                await Task.Delay(500);
                Find<NavItem>(form, "tabVoice").PerformClick();
                await Task.Delay(300);
                var gemini = Find<OptionCard>(form, "cardGemini"); var whisper = Find<OptionCard>(form, "cardWhisper");
                Assert(gemini.Checked
                    && !whisper.Checked, $"Voice shows Gemini: gemini={gemini.Checked} (enabled={gemini.Enabled}) " +
                    $"whisper={whisper.Checked}");
                Find<NavItem>(form, "tabConnection").PerformClick();
                await Task.Delay(200);
                var save = Find<Control>(form, "save");
                Note($"save button visible={save.Visible} enabled={save.Enabled}");
                form.Close();
                await Task.Delay(300);
                Assert(cloud.Checked && cloudVoice == "gemini", $"after closing: cloud={cloud.Checked} transcriber={cloudVoice}");
                var saved = Context.PreferencesFile.Load();
                Assert((string?)saved["cloudVoice"] == "gemini", "preference stays gemini: " + saved["cloudVoice"]);

                // 2. From the Gemini Live connection to ChatGPT in Settings (what the user did).
                prefs["provider"] = "gemini"; prefs["models"] = new JsonObject { ["gemini"] = "gemini-4-live" };
                Context.PreferencesFile.Save(prefs);
                Context.Config = Context.PreferencesFile.Load();
                Activate(Context.Config);
                SetCloud(false, "gemini");
                Note($"on Gemini Live: cloud={cloud.Checked} transcriber={cloudVoice}");
                OpenSettings();
                form = settingsWindow!;
                await Task.Delay(500);
                Find<OptionCard>(form, "cardChatgpt").PerformClick();
                await Task.Delay(300);
                var local = Find<CheckBox>(form, "localVoice");
                Note($"ChatGPT chosen: 'Talk to ChatGPT'={local.Checked} (enabled={local.Enabled})");
                Find<NavItem>(form, "tabVoice").PerformClick();
                await Task.Delay(300);
                gemini = Find<OptionCard>(form, "cardGemini"); whisper = Find<OptionCard>(form, "cardWhisper");
                Note($"Voice right after switching: gemini={gemini.Checked} (enabled={gemini.Enabled}) whisper={whisper.Checked}");
                if (!gemini.Checked && gemini.Enabled) { gemini.PerformClick(); await Task.Delay(300); }
                Note($"Voice after clicking Gemini: gemini={gemini.Checked} whisper={whisper.Checked}");
                Assert(gemini.Checked && !whisper.Checked, "switching from Gemini Live to ChatGPT brings Gemini back");
                Find<NavItem>(form, "tabConnection").PerformClick();
                await Task.Delay(400);
                var state = Find<Label>(form, "localState");
                Assert(state.Text.Contains("Gemini") && !state.Text.Contains("Verificando"),
                    "Connection says the transcription is Gemini's: " + state.Text);
                SettingsWindow.AskDiscard = _ => true;
                settingsWindow?.Close();
                await Task.Delay(300);
                // 3. Saving on Gemini Live (which cannot use a transcriber) keeps the choice for later.
                SaveSettings(new JsonObject { ["provider"] = "gemini", ["model"] = "gemini-4-live", ["language"] = "auto",
                    ["localVoice"] = true, ["wakeWord"] = false, ["cloudVoice"] = "", ["cloudVoiceChoice"] = "gemini", ["key"] = "",
                    ["remove"] = false, ["preferences"] = "" });
                saved = Context.PreferencesFile.Load();
                Assert((string?)saved["cloudVoice"] == ""
                    && (string?)saved["cloudVoiceChoice"] == "gemini", $"on Gemini Live: effective='{saved["cloudVoice"]}' " +
                    $"remembered='{saved["cloudVoiceChoice"]}'");
                Context.Config = saved;
                OpenSettings();
                form = settingsWindow!;
                await Task.Delay(500);
                Find<OptionCard>(form, "cardChatgpt").PerformClick();
                await Task.Delay(300);
                Find<NavItem>(form, "tabVoice").PerformClick();
                await Task.Delay(300);
                Assert(Find<OptionCard>(form, "cardGemini").Checked, "after saving on Gemini Live, going back to ChatGPT shows Gemini");
                settingsWindow?.Close();
            }
            catch (Exception e) { Note("FAIL exception: " + e); ok = false; }
            finally { try { File.Delete(temp); } catch { } }
            Environment.ExitCode = ok ? 0 : 1;
            Close();
        };
    }
}
