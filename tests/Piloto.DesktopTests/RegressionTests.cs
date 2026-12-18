// --state-regression: the three state bugs of the week of 12/16/2026, one check each, now that the
// state lives in services (ConversationService, ConnectionService, VoiceService, ActionService):
//   (a) speaking in the live conversation never cancels the agent's goal;
//   (b) the chosen transcriber does not change when the connection changes;
//   (c) the cloud choice (cloudVoiceChoice) is remembered while a connection cannot use it.
// Temporary preferences, fake Gemini socket and fake Codex: nothing reaches a provider; the Gemini key only has to look
// usable.
using System.Text.Json.Nodes;
using Piloto.Connection;
using Piloto.Infrastructure;
using Piloto.Conversation;
using Piloto.Models;
using Piloto.Tests;
using Piloto.Voice;
namespace Piloto.DesktopTests;
/// <summary>The --state-regression part: the three state bugs of 12/16/2026.</summary>
partial class TestPilot
{
    /// <summary>
    /// On Shown, runs the --state-regression checks (a), (b) and (c) with temporary preferences and fake sockets; exit code 0 if all
    /// pass, 1 otherwise.
    /// </summary>
    public void TestRegression()
    {
        Shown += async (_, _) =>
        {
            bool ok = true;
            void Assert(bool c, string name) { Console.WriteLine((c ? "OK " : "FAIL ") + name); ok &= c; }
            var temp = Path.Combine(Path.GetTempPath(), "piloto-regression-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                await SpeechKeepsAgent(Assert);
                ChoiceSurvivesConnection(Assert, temp);
                ChoiceIsRemembered(Assert);
            }
            catch (Exception e) { Console.WriteLine("FAIL exception: " + e); ok = false; }
            finally
            {
                LiveFactory = null; VoiceFactory = null; SpeakerFactory = null;
                StopAll(); EndConversation();
                try { File.Delete(temp); } catch (IOException) { }
            }
            Environment.ExitCode = ok ? 0 : 1;
            Close();
        };
    }

    // (a) The user's voice during a delegated goal (barge-in, a transcribed question, microphone blocks) only silences
    // Gemini: the goal, the agent's turn and its busy state stay; nothing interrupts the agent.
    async Task SpeechKeepsAgent(Action<bool, string> assert)
    {
        async Task Until(Func<bool> done, int ms = 6000) { for (int i = 0; i < ms / 20 && !done(); i++) await Task.Delay(20); }
        StopAll();
        Context.Config["provider"] = "chatgpt"; liveProvider = "chatgpt";
        Context.Config["liveConversation"] = true;
        var codex = new CountingCodex();
        LiveFactory = cb => new Subscription(cb, () => codex);
        Scenarios.FakeGeminiSocket? ws = null;
        VoiceFactory = cb => new LiveConversation("google-test", "gemini-4-live", cb,
            (url, headers) => (ws = new Scenarios.FakeGeminiSocket(url, headers)));
        MemorySpeaker? sink = null;
        SpeakerFactory = () => sink = new MemorySpeaker();
        VoiceWithoutMic = true;
        var starting = StartConversation();
        await Until(() => ws != null);
        ws!.Open();
        ws.Push(new { setupComplete = new { } });
        await starting;
        assert(Conversing, "(a) the live conversation opened");
        var gemini = ws;
        gemini.Push(new JsonObject { ["toolCall"] =
            new JsonObject { ["functionCalls"] =
            new JsonArray(new JsonObject { ["id"] = "r1", ["name"] = "delegar_ao_agente",
            ["args"] = new JsonObject { ["objetivo"] = "Desenhe uma casa no Paint" } }) } });
        await Until(() => codex.Messages.Any(m => (string?)m["method"] == "turn/start") && chatBusy && pendingGoal != null
            && agentGoal != null);
        bool Interrupted() => codex.Messages.Any(m => (string?)m["method"] == "turn/interrupt");
        assert(pendingGoal != null && chatBusy && !Interrupted(), "(a) the delegated goal reached the agent");
        gemini.Push(new JsonObject { ["serverContent"] =
            new JsonObject { ["modelTurn"] = new JsonObject { ["parts"] =
            new JsonArray(new JsonObject { ["inlineData"] =
            new JsonObject { ["mimeType"] = "audio/pcm", ["data"] = Convert.ToBase64String(new byte[48000]) } }) } } });
        gemini.Push(new { serverContent = new { interrupted = true } });
        gemini.Push(new { serverContent = new { inputTranscription = new { text = "e agora, o que falta?" } } });
        FeedVoice(new byte[640]);
        await Task.Delay(LiveConversation.CommandPause + 150);
        assert(sink != null && !sink.Playing && pendingGoal != null && agentGoal != null && chatBusy && !Interrupted() && Conversing,
            $"(a) speaking in the live conversation silences Gemini and doesn't cancel the agent (voice={sink?.Playing} " +
                $"goal={pendingGoal != null} agent={agentGoal != null} busy={chatBusy} interrupted={Interrupted()} " +
                    $"conversation={Conversing})");
        StopAll("Canceled.");
        EndConversation();
        Context.Config.Remove("liveConversation");
        LiveFactory = null; VoiceFactory = null; SpeakerFactory = null; VoiceWithoutMic = false;
    }

    // (b) With the cloud transcriber on (Gemini, ChatGPT speaking through Whisper), changing the connection keeps the
    // user's choice: another connection that can use it keeps it on; one that cannot (Gemini Live) turns the switch off
    // but the choice stays Gemini, and coming back restores it.
    void ChoiceSurvivesConnection(Action<bool, string> assert, string temp)
    {
        Context.PreferencesFile = new Preferences(temp);
        Providers.IsolatedEnv = new Dictionary<string, string?> { ["GEMINI_API_KEY"] = "AQ.test-key-not-real" };
        var chatgpt = new JsonObject { ["onboarded"] = true, ["provider"] = "chatgpt", ["localVoice"] = true, ["wakeWord"] = false,
            ["cloudVoice"] = "gemini", ["language"] = "auto" };
        Context.PreferencesFile.Save(chatgpt);
        Context.Config = Context.PreferencesFile.Load();
        Activate(Context.Config);
        SetCloud(true, ConnectionService.CloudVoiceChoice(Context.Config));
        assert(cloud.Checked && cloudVoice == "gemini" && CloudVoice, "(b) ChatGPT with Gemini transcribing");
        var custom = (JsonObject)Context.Config.DeepClone();
        custom["provider"] = "custom"; custom["customBaseUrl"] = "http://127.0.0.1:9/v1";
        Activate(custom);
        assert(liveProvider == "custom" && cloud.Checked && cloudVoice == "gemini" && CloudVoice,
            "(b) switching to another connection with Whisper keeps Gemini");
        var live = (JsonObject)Context.Config.DeepClone();
        live["provider"] = "gemini";
        Activate(live);
        SetCloud(false, cloudVoice);
        assert(liveProvider == "gemini" && cloudVoice == "gemini",
            "(b) on Gemini Live the choice stays Gemini (the audio is Gemini's own)");
        Activate(Context.Config);
        SetCloud(true, ConnectionService.CloudVoiceChoice(Context.Config));
        assert(liveProvider == "chatgpt" && cloud.Checked && cloudVoice == "gemini" && CloudVoice,
            "(b) going back to ChatGPT brings Gemini back, not local Whisper");
    }

    // (c) Saving a connection that cannot use a cloud transcriber keeps the user's choice as cloudVoiceChoice; saving
    // ChatGPT again with it brings the same transcriber back.
    void ChoiceIsRemembered(Action<bool, string> assert)
    {
        SaveSettings(new JsonObject { ["provider"] = "gemini", ["model"] = "gemini-4-live", ["language"] = "auto", ["localVoice"] = true,
            ["wakeWord"] = false, ["cloudVoice"] = "", ["cloudVoiceChoice"] = "gemini", ["key"] = "", ["remove"] = false,
            ["preferences"] = "" });
        var saved = Context.PreferencesFile.Load();
        assert((string?)saved["cloudVoice"] == ""
            && (string?)saved["cloudVoiceChoice"] == "gemini", $"(c) on Gemini Live: effective='{saved["cloudVoice"]}' " +
            $"remembered='{saved["cloudVoiceChoice"]}'");
        SaveSettings(new JsonObject { ["provider"] = "chatgpt", ["model"] = "default", ["language"] = "auto", ["localVoice"] = true,
            ["wakeWord"] = false, ["cloudVoice"] = (string?)saved["cloudVoiceChoice"],
            ["cloudVoiceChoice"] = (string?)saved["cloudVoiceChoice"], ["key"] = "", ["remove"] = false, ["preferences"] = "" });
        saved = Context.PreferencesFile.Load();
        assert((string?)saved["cloudVoice"] == "gemini" && (string?)saved["cloudVoiceChoice"] == "gemini"
            && ConnectionService.CloudVoiceChoice(saved) == "gemini",
            $"(c) back on ChatGPT: effective='{saved["cloudVoice"]}' remembered='{saved["cloudVoiceChoice"]}'");
    }
}
