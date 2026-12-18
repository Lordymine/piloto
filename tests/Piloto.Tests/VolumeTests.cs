// The volume mixer, the volume action and its local shortcuts.
using NAudio.Wave;
using Piloto.Actions;
using Piloto.Agent;
using Piloto.Conversation;
using Piloto.Local;
using Piloto.Models;
using Piloto.App;
namespace Piloto.Tests;
/// <summary>
/// The volume mixer (fake, and the real one only on the test's own session), the volume action and its local
/// shortcuts.
/// </summary>
internal static partial class Scenarios
{
    // A mixer in memory: every change is recorded; nothing reaches Windows.
    sealed class FakeMixer : IAudioMixer
    {
        internal int MasterVolume = 60;
        internal bool MasterMuted;
        internal readonly List<AudioSession> All = [];
        internal readonly List<string> Changes = [];
        internal bool NoDevice;
        public (int Volume, bool Muted) Master() => NoDevice
            ? throw new InvalidOperationException("Nenhuma saída de áudio ativa no Windows.") : (MasterVolume, MasterMuted);
        public void SetMaster(int? volume, bool? mute)
        {
            Changes.Add($"master {volume?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"} {mute?.ToString() ?? "-"}");
            if (volume is int v) MasterVolume = v;
            if (mute is bool m) MasterMuted = m;
        }
        public IReadOnlyList<AudioSession> Sessions() => All.ToList();
        public void SetSession(string id, int? volume, bool? mute)
        {
            Changes.Add($"{id} {volume?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"} {mute?.ToString() ?? "-"}");
            int i = All.FindIndex(s => s.Id == id);
            if (i < 0) throw new InvalidOperationException("O aplicativo parou de tocar antes da mudança.");
            All[i] = All[i] with { Volume = volume ?? All[i].Volume, Muted = mute ?? All[i].Muted };
        }
        internal AudioSession Session(string id) => All.Single(s => s.Id == id);
    }
    static FakeMixer Mixer() => new()
    {
        All =
        {
            new("c1", 101, "chrome", "", 80, false, true),
            new("c2", 102, "chrome", "", 80, false, false),
            new("s1", 201, "Spotify", "Spotify", 45, true, true),
            new("d1", 301, "Discord", "", 30, false, false),
            new("e1", 401, "msedge", "", 70, false, false),
            new("w1", 501, "WhatsApp", "WhatsApp", 90, false, false),
            new("sys", 0, "", "", 100, false, false, System: true),
        },
    };
    static Step Volume(string? target = null, int? level = null, int? change = null, bool? mute = null) =>
        new("volume", target: target, level: level, change: change, mute: mute);

    // Names, groups, limits, mute and the model's cap on the master, all on a fake mixer.
    static void VolumeMixer()
    {
        var saved = VolumeControl.DefaultBrowser;
        VolumeControl.DefaultBrowser = () => "msedge";
        try
        {
            var m = Mixer();
            var state = VolumeControl.Apply(m, Volume(), fromModel: true);
            Check(state == "chrome 80% · spotify 45% (mudo) · discord 30% · edge 70% · whatsapp 90% · sons do sistema 100% · geral 60%"
                && m.Changes.Count == 0, "state only, apps playing first: " + state);
            Check(VolumeControl.Apply(m, Volume("chrome"), fromModel: true) == state, "a target without a change only reports");

            // Names: process or display name, any case, accents and ".exe"; the spoken names of a process.
            foreach (var (said, key) in new[] { ("Chrome", "chrome"), ("GOOGLE CHROME", "chrome"), ("chrome.exe", "chrome"),
                ("o Spotify", "spotify"), ("Spotífy", "spotify"),
                ("edge", "msedge"), ("Microsoft Edge", "msedge"), ("whats", "whatsapp"), ("Sons do sistema", ""), ("discord", "discord") })
                Check(VolumeControl.Find(VolumeControl.Apps(m.All), said, out _)?.Key == key, "name " + said + " => " + key);
            // Aliases: the default browser, then a music app playing.
            Check(VolumeControl.Find(VolumeControl.Apps(m.All), "navegador", out _)?.Key == "msedge", "navegador = the default browser");
            VolumeControl.DefaultBrowser = () => null;
            Check(VolumeControl.Find(VolumeControl.Apps(m.All), "navegador", out _)?.Key == "chrome",
                "navegador without a default: the browser playing");
            Check(VolumeControl.Find(VolumeControl.Apps(m.All), "música", out _)?.Key == "spotify", "música = the music app");
            foreach (var master in new[] { "master", "geral", "Sistema", "tudo", null }) Check(VolumeControl.IsMaster(master),
                "master name " + master);
            Check(!VolumeControl.IsMaster("chrome"), "an app is not the master");

            // Every session of the app changes together; the master and other apps stay.
            m = Mixer();
            var result = VolumeControl.Apply(m, Volume("Chrome", level: 20), fromModel: true);
            Check(m.Changes.SequenceEqual(["c1 20 -", "c2 20 -"]) && m.MasterVolume == 60,
                "all chrome sessions to 20: " + string.Join(", ", m.Changes));
            Check(result.StartsWith("Volume do chrome: 20%. Agora: chrome 20%", StringComparison.Ordinal)
                && result.EndsWith("geral 60%", StringComparison.Ordinal), "result with the new state: " + result);

            // Relative changes are limited to 0–100; mute, unmute, and a new level unmutes.
            m = Mixer();
            VolumeControl.Apply(m, Volume("whatsapp", change: 30), fromModel: false);
            Check(m.Session("w1").Volume == 100, "change capped at 100");
            VolumeControl.Apply(m, Volume("discord", change: -50), fromModel: false);
            Check(m.Session("d1").Volume == 0, "change floored at 0");
            VolumeControl.Apply(m, Volume("discord", mute: true), fromModel: false);
            Check(m.Session("d1") is { Muted: true, Volume: 0 }, "mute keeps the level");
            VolumeControl.Apply(m, Volume("spotify", mute: false), fromModel: false);
            Check(m.Session("s1") is { Muted: false, Volume: 45 }, "unmute");
            m = Mixer();
            VolumeControl.Apply(m, Volume("spotify", level: 60), fromModel: true);
            Check(m.Session("s1") is { Muted: false, Volume: 60 }, "a new level unmutes, as the slider does");
            VolumeControl.Apply(m, Volume("spotify", level: 0), fromModel: true);
            Check(m.Changes[^1] == "s1 0 -", "level 0 does not unmute");
            VolumeControl.Apply(m, Volume("spotify", level: 50, mute: true), fromModel: true);
            Check(m.Session("s1") is { Muted: true, Volume: 50 }, "an explicit mute wins");

            // Master: the model's raise past 80% in one step stops at 80% with a note; the person's own words do not.
            m = Mixer();
            result = VolumeControl.Apply(m, Volume("master", level: 100), fromModel: true);
            Check(m.MasterVolume == 80 && result.StartsWith("Subi até 80%; peça de novo para passar disso. Volume geral: 80%.",
                StringComparison.Ordinal), "model raise capped at 80%: " + result);
            VolumeControl.Apply(m, Volume("geral", level: 100), fromModel: true);
            Check(m.MasterVolume == 100, "asked again from 80%: allowed");
            m = Mixer();
            VolumeControl.Apply(m, Volume(change: 40), fromModel: true);
            Check(m.MasterVolume == 80, "a relative raise is capped too (no target = master)");
            m = Mixer();
            VolumeControl.Apply(m, Volume("geral", level: 100), fromModel: false);
            Check(m.MasterVolume == 100, "the person's own words: no cap");
            m = Mixer(); m.MasterVolume = 90;
            VolumeControl.Apply(m, Volume("geral", level: 70), fromModel: true);
            Check(m.MasterVolume == 70, "lowering is never capped");
            m = Mixer();
            VolumeControl.Apply(m, Volume("whatsapp", level: 100), fromModel: true);
            Check(m.Session("w1").Volume == 100, "an app's volume has no cap");
            m = Mixer(); m.MasterMuted = true;
            VolumeControl.Apply(m, Volume("tudo", mute: false), fromModel: true);
            Check(!m.MasterMuted && m.MasterVolume == 60 && m.Changes.SequenceEqual(["master - False"]), "unmute the master only");

            // Unknown and ambiguous names return the list (nothing changes), so the model can try again.
            m = Mixer();
            result = VolumeControl.Apply(m, Volume("Netflix", level: 10), fromModel: true);
            Check(m.Changes.Count == 0 && result.StartsWith("Não achei \"Netflix\"", StringComparison.Ordinal)
                && result.EndsWith(state, StringComparison.Ordinal), "unknown target returns the list: " + result);
            m.All.Add(new("d2", 302, "DiscordPTB", "", 50, false, false));
            result = VolumeControl.Apply(m, Volume("disc", level: 10), fromModel: true);
            Check(m.Changes.Count == 0 && result.StartsWith("\"disc\" pode ser discord ou discordptb. Diga qual.",
                StringComparison.Ordinal), "ambiguous target: " + result);
            m = new FakeMixer();
            Check(VolumeControl.Apply(m, Volume(), true) == "Nenhum aplicativo com som agora. geral 60%", "no app with sound");
            m.NoDevice = true;
            try { VolumeControl.Apply(m, Volume(), true); Check(false, "no device accepted"); }
            catch (InvalidOperationException e) { Check(e.Message.Contains("saída de áudio"), "no output device reported"); }
        }
        finally { VolumeControl.DefaultBrowser = saved; }
    }

    // The volume action in StepRules, the executor, the guard, the tool, the prompts and the sandbox.
    static async Task VolumeAction()
    {
        // Validation: target, level 0–100, change ±1–100, mute; only a report without them.
        var steps =
            Steps(
            """[{"action":"volume","target":" Chrome ","level":20},{"action":"volume","change":-10},{"action":"volume","target":"spotify","mute":true},{"action":"volume"},{"action":"volume","target":"geral","level":33.6,"mute":false}]""");
        Check(steps[0] is { action: "volume", target: "Chrome", level: 20, change: null, mute: null, text: null },
            "level with a trimmed target");
        Check(steps[1] is { target: null, change: -10, level: null } && steps[2] is { target: "spotify", mute: true }
            && steps[3] is { target: null, level: null, change: null, mute: null }, "change, mute and report");
        Check(steps[4] is { level: 34, mute: false }, "a fractional level is rounded");
        Check(StepRules.Validate(StepRules.Nodes(steps)).SequenceEqual(steps), "volume steps survive the JSON round trip");
        foreach (var (json, error) in new[]
        {
            ("""{"action":"volume","level":101}""", "Invalid volume level"), ("""{"action":"volume","level":-1}""", "Invalid volume level"),
            ("""{"action":"volume","level":"50"}""", "Invalid volume level"),
                ("""{"action":"volume","change":0}""", "Invalid volume change"),
            ("""{"action":"volume","change":101}""", "Invalid volume change"),
                ("""{"action":"volume","change":2.5}""", "Invalid volume change"),
            ("""{"action":"volume","level":10,"change":5}""", "Use level or change, not both"),
                ("""{"action":"volume","mute":"yes"}""", "Invalid volume mute"),
            ("""{"action":"volume","target":""}""", "Invalid volume target"),
                ("""{"action":"volume","target":"a\nb"}""", "Invalid volume target"),
            ("""{"action":"volume","target":5}""", "Invalid volume target"),
                ("{\"action\":\"volume\",\"target\":\"" + new string('a', 81) + "\"}", "Invalid volume target"),
        })
            Check(Rejected("[" + json + "]") == error, "rejected " + json);

        // No review, no screen check, no frame comparison; never "no visible change".
        Check(steps.All(s => !Piloto.Actions.StepGuard.NeedsReview(s) && !Piloto.Actions.StepGuard.Mutates(s)),
            "volume is not reviewed and does not touch the screen");
        Check(StepRules.ToPlan(steps[0]) is { action: "volume", value: "Chrome 20%" } && StepRules.Volume(steps[1]) == "geral -10"
            && StepRules.Volume(steps[2]) == "spotify mudo" && StepRules.Volume(steps[3]) == "geral (consulta)",
            "short description (log: target and level only)");

        // Executor: a model batch has the 80% cap; a local command does not; the result is the mixer state.
        var (executor, desktop, reviews) = OperatorSetup();
        var mixer = Mixer();
        executor.Mixer = mixer;
        var result = await executor.Act(Steps("""[{"action":"volume","target":"master","level":100}]"""), false, CancellationToken.None);
        Check(mixer.MasterVolume == 80 && result.StartsWith("Subi até 80%", StringComparison.Ordinal) && result.Contains("chrome 80%")
            && reviews.Count == 0 && !desktop.Events.Contains("ask"), "model batch: capped, no review: " + result);
        Check(!result.Contains(Piloto.Actions.StepGuard.Uncertain) && !result.Contains(Piloto.Actions.StepGuard.Changed),
            "no screen feedback for volume");
        result = await executor.Act(Steps("""[{"action":"volume","target":"master","level":100}]"""), true, CancellationToken.None);
        Check(mixer.MasterVolume == 100 && result.StartsWith("Volume geral: 100%", StringComparison.Ordinal), "local command: no cap");
        result =
            await executor.Act(
            Steps("""[{"action":"volume","target":"chrome","level":10},{"action":"volume","target":"spotify","mute":false}]"""), false,
            CancellationToken.None);
        Check(mixer.Session("c2").Volume == 10 && !mixer.Session("s1").Muted && result.Contains("Volume do chrome: 10%")
            && result.Contains("Volume do spotify: 45%"), "two volume steps in one batch: " + result);
        result = await executor.Act(Steps("""[{"action":"volume","target":"netflix","level":10}]"""), false, CancellationToken.None);
        Check(result.StartsWith("Não achei \"netflix\"", StringComparison.Ordinal), "unknown app: the list goes back to the model");
        // A volume step and a screen step in one batch: both run, in order.
        (executor, desktop, _) = OperatorSetup();
        executor.Mixer = Mixer();
        result = await executor.Act(Steps("""[{"action":"volume","target":"discord","level":50},{"action":"press","text":"tab"}]"""), false,
            CancellationToken.None);
        Check(desktop.Events.Contains("press tab") && result.Contains("Volume do discord: 50%"), "volume then a key: " + result);

        // The test sandbox never lets a model change the volume.
        Check(SandboxRules.Admit(steps[0], new FakeSandbox()) == "the volume is not available in this test.", "sandbox refuses volume");

        // Every client: the desktop tool, the Windows prompt, the agent tool, Gemini Live and the live conversation.
        var item = DesktopCommands.DesktopTool["parameters"]!["properties"]!["steps"]!["items"]!["properties"]!;
        Check(item["action"]!["enum"]!.AsArray().Any(a => (string?)a == "volume") && (string?)item["level"]!["type"] == "integer"
            && (string?)item["mute"]!["type"] == "boolean"
            && (int)item["change"]!["minimum"]! == -100
                && ((string?)item["target"]!["description"])!.StartsWith("volume:", StringComparison.Ordinal),
                "desktop tool has volume and its fields");
        var agentItem = AgentGoal.Tool(DesktopCommands.DesktopTool)["parameters"]!["properties"]!["steps"]!["items"]!["properties"]!;
        var agentTarget = (string?)agentItem["target"]!["description"];
        Check(agentItem["action"]!["enum"]!.AsArray().Count(a => (string?)a == "volume") == 1
            && agentTarget!.StartsWith("volume:", StringComparison.Ordinal) && agentTarget.Contains("window:"),
            "agent tool keeps volume and window targets: " + agentTarget);
        // Every field the tool describes passes validation.
        Check(
            Steps("""[{"action":"volume","target":"spotify","level":30,"mute":false},{"action":"volume","target":"master","change":-10}]""")
            .Length == 2, "schema and rules agree");
        using (var prompt = typeof(BarWindow).Assembly.GetManifestResourceStream("piloto.liveprompt")!)
            Check(DesktopCommands.WindowsPrompt(prompt).Contains("use the volume action")
                && RealtimeLive.Instructions.Contains("use the volume action"), "the Windows prompt teaches the volume action");
        var wire = new GeminiWire(true, "fake+key", "gemini-4-live", "pt").Setup().ToJsonString();
        Check(wire.Contains("\"volume\"") && wire.Contains("use the volume action"), "Gemini Live gets the volume action");
        Check(LiveConversation.Instructions("pt-BR").Contains("ação volume"), "the live conversation knows the volume action");
    }

    // The person's own Portuguese phrases become the volume action without the model.
    static async Task VolumeShortcuts()
    {
        var commands = new LocalCommands();
        Step? Said(string text) => commands.Match(text, "pt-BR", extras: true);
        foreach (var (text, expected) in new (string, Step?)[]
        {
            ("volume 30", Volume(level: 30)), ("Volume em 30%", Volume(level: 30)), ("volume a 5 por cento", Volume(level: 5)),
            ("coloca o volume em 45", Volume(level: 45)), ("Piloto, volume 30.", Volume(level: 30)),
                ("volume 30, por favor", Volume(level: 30)),
            ("aumenta o volume", Volume(change: 10)), ("Abaixa o volume!", Volume(change: -10)),
                ("aumenta o volume em 20", Volume(change: 20)),
            ("abaixa o volume para 15", Volume(level: 15)), ("diminui o volume do spotify", Volume("spotify", change: -10)),
            ("volume do chrome em 20", Volume("chrome", level: 20)), ("volume do Google Chrome em 20%", Volume("google chrome", level: 20)),
            ("muta o spotify", Volume("spotify", mute: true)), ("silencia o discord", Volume("discord", mute: true)),
                ("muta", Volume(mute: true)),
            ("desmuta", Volume(mute: false)), ("desmuta o spotify", Volume("spotify", mute: false)),
                ("tira o mudo do discord", Volume("discord", mute: false)),
            ("tira o mudo", Volume(mute: false)), ("volume no máximo", Volume(level: 100)), ("volume no mínimo", Volume(level: 0)),
            ("volume do spotify no maximo", Volume("spotify", level: 100)), ("silencia tudo", Volume(mute: true)),
                ("muta o som", Volume(mute: true)),
            ("volume geral em 50", Volume(level: 50)), ("qual o volume?", Volume()), ("qual é o volume do chrome", Volume("chrome")),
            ("volume 250", new Step("answer", "Use um volume de 0 a 100.")),
            // Not volume phrases: the model (or another local command) decides.
            ("muta o vídeo que está tocando na outra aba agora", null), ("abaixa a tela", null), ("volume", Volume()),
        })
        {
            var step = Said(text);
            Check(step == expected, $"\"{text}\" => {step} (expected {expected})");
            // Every local volume step passes the same validation as a model's.
            if (step?.action == "volume") Check(StepRules.Validate(StepRules.Nodes([step])).Single() == step, "valid " + text);
        }
        Check(commands.Match("volume 30", "en", extras: false) == null, "the default grammar is unchanged");
        Check(Said("nova aba") is { action: "press" } && Said("role para baixo") is { action: "scroll" },
            "other Portuguese commands unchanged");
        Check(Subscription.Navigation(Said("volume 30")) && Subscription.Navigation(Said("muta o spotify")),
            "a local volume phrase bypasses the ChatGPT turn");

        // Run locally: the person's own words have no cap.
        var (executor, _, reviews) = OperatorSetup();
        var mixer = Mixer();
        executor.Mixer = mixer;
        var result = await executor.Act([Said("volume 100")!], true, CancellationToken.None);
        Check(mixer.MasterVolume == 100 && reviews.Count == 0 && result.StartsWith("Volume geral: 100%", StringComparison.Ordinal),
            "local volume 100: " + result);
        await executor.Act([Said("muta o spotify")!], true, CancellationToken.None);
        Check(mixer.Session("s1").Muted, "local mute");

        // "volume 30" by voice in ChatGPT mode: acted locally, no frame and no model turn.
        await Serial(async () =>
        {
            var (bot, server, events, _, push) = WithWhisper(_ => Task.FromResult("Volume 30."));
            await bot.VoiceReady();
            push(10, true); push(12, false); await Ticks(); push(1, false); await Ticks();
            var actions = events.Where(e => e is Step[]).ToArray();
            Check(actions.Length == 1 && StepsEqual(actions[0], [Volume(level: 30)]), "voice: volume 30 is a local action");
            Check(!events.Contains("frame") && !server.Messages.Any(m => (string?)m["method"] == "turn/start"),
                "voice: volume 30 never calls the model");
        });
    }

    // Only this test's own sessions may change; the master may only be read.
    sealed class OwnSessionsOnly(IAudioMixer real) : IAudioMixer
    {
        public (int Volume, bool Muted) Master() => real.Master();
        public void SetMaster(int? volume, bool? mute) =>
            throw new InvalidOperationException("the test must never change the master volume");
        public IReadOnlyList<AudioSession> Sessions() => real.Sessions().Where(s => s.ProcessId == Environment.ProcessId).ToList();
        public void SetSession(string id, int? volume, bool? mute)
        {
            if (!Sessions().Any(s => s.Id == id)) throw new InvalidOperationException("the test may only change its own audio session");
            real.SetSession(id, volume, mute);
        }
    }

    // The real Windows mixer. The master and the sessions are only read; the only change is to the session of a
    // silent sound this test plays itself, restored before it ends.
    static async Task VolumeRealMixer()
    {
        var real = new CoreAudioMixer();
        (int Volume, bool Muted) master;
        try { master = real.Master(); }
        catch (InvalidOperationException) { Check(true, "no audio output: the real mixer check is skipped"); return; }
        Check(master.Volume is >= 0 and <= 100, "master read");
        var others = real.Sessions();
        Check(others.All(s => s.Volume is >= 0 and <= 100), "sessions read: " + others.Count);
        using var output = new WaveOutEvent();
        output.Init(new SilenceProvider(new WaveFormat(44100, 16, 2)));
        output.Play();
        var own = new OwnSessionsOnly(real);
        AudioSession? mine = null;
        for (int i = 0; i < 50 && mine == null; i++)
        {
            await Task.Delay(100);
            mine = own.Sessions() is { Count: > 0 } found ? found[0] : null;
        }
        Check(mine != null, "the test's own silent session appears in the mixer");
        try
        {
            own.SetSession(mine!.Id, 50, null);
            Check(own.Sessions().Single(s => s.Id == mine.Id).Volume == 50, "own session set to 50% and read back");
            // The action by name, limited to this process: "piloto" is how the app's own sessions are shown.
            var result = VolumeControl.Apply(own, Volume("piloto", level: 30), fromModel: true);
            Check(own.Sessions().Single(s => s.Id == mine.Id).Volume == 30
                && result.StartsWith("Volume do piloto: 30%", StringComparison.Ordinal), "volume action on the own session: " + result);
            try
            {
                own.SetMaster(50, null);
                Check(false, "master changed");
            }
            catch (InvalidOperationException) { Check(true, "the master is never changed by the test"); }
        }
        finally
        {
            real.SetSession(mine!.Id, mine.Volume, mine.Muted);
            output.Stop();
        }
        Check(real.Master() == master, "master volume unchanged by the test");
    }
}
