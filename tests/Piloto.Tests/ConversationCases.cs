// The live conversation over a fake Gemini socket.
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Conversation;
using Piloto.Models;
using Piloto.Voice;
namespace Piloto.Tests;
/// <summary>The live conversation, voice and tools, over a fake Gemini socket.</summary>
internal static partial class Scenarios
{
    static async Task<FakeGeminiSocket> CStart(LiveConversation bot)
    {
        var ready = bot.Connect();
        var ws = (FakeGeminiSocket)bot.Ws!;
        ws.Open();
        Check(ws.Sent.Count == 1 && ws.Sent[0]["setup"] is JsonObject, "one setup message");
        ws.Push(new { setupComplete = new { } });
        await ready;
        return ws;
    }
    static LiveConversation CBot(ConversationCallbacks cb) =>
        new("google-test", "gemini-4-live", cb, (url, headers) => new FakeGeminiSocket(url, headers));
    // A block of 20 ms at 16 kHz with a constant level (its RMS).
    static byte[] Level(short value, int bytes = 640)
    {
        var block = new byte[bytes];
        for (int i = 0; i < bytes; i += 2) { block[i] = (byte)value; block[i + 1] = (byte)(value >> 8); }
        return block;
    }
    static JsonObject AudioEvent(params byte[][] chunks) => new JsonObject
    {
        ["serverContent"] = new JsonObject
        {
            ["modelTurn"] = new JsonObject { ["parts"] =
                new JsonArray(chunks.Select(c => (JsonNode)new JsonObject { ["inlineData"] =
                new JsonObject { ["mimeType"] = "audio/pcm;rate=24000", ["data"] = Convert.ToBase64String(c) } }).ToArray()) },
        },
    };

    // The voice plays in order, a barge-in empties it, the echo gate closes while it plays and opens for a loud
    // voice, and the headset option turns the gate off.
    static Task ConversationVoice() => Serial(async () =>
    {
        long clock = 1000;
        var speaker = new MemorySpeaker(() => clock);
        var said = new List<string>();
        var cb = new ConversationCallbacks { Speak = speaker.Play, Hush = speaker.Flush, Said = said.Add };
        var bot = CBot(cb);
        try { await ConversationVoiceBody(bot, speaker, said, () => clock, t => clock = t); }
        finally { bot.Close(); }
    });
    static async Task ConversationVoiceBody(LiveConversation bot, MemorySpeaker speaker, List<string> said, Func<long> now,
        Action<long> set)
    {
        long clock = now();
        var ws = await CStart(bot);
        var setup = ws.Sent[0]["setup"]!;
        Check((string?)setup["model"] == "models/gemini-4-live" && (string?)setup["generationConfig"]!["responseModalities"]![0] == "AUDIO"
            && setup["outputAudioTranscription"] is JsonObject, "audio answers with their transcript");
        Check(new Uri(ws.Url).Host == "generativelanguage.googleapis.com" && ws.Headers == null,
            "direct Google endpoint, key in the query only");
        byte[] a = Level(7, 4800), b = Level(9, 2400), c = Level(11, 4800);
        ws.Push(AudioEvent(a, b));
        ws.Push(new JsonObject { ["serverContent"] = new JsonObject { ["outputTranscription"] = new JsonObject { ["text"] = "Olá" } } });
        ws.Push(AudioEvent(c));
        Check(speaker.Chunks.Count == 3 && speaker.Chunks[0].SequenceEqual(a) && speaker.Chunks[1].SequenceEqual(b)
            && speaker.Chunks[2].SequenceEqual(c) && speaker.Received == 12000, "chunks play in order");
        Check(said.SequenceEqual(["Olá"]) && bot.Speaking && speaker.Playing, "transcript and playing state");
        // The wire helper reads only audio parts; Read() keeps its original shape (no audio field).
        var mixed = new JsonObject { ["serverContent"] =
            new JsonObject { ["modelTurn"] = new JsonObject { ["parts"] =
            new JsonArray(new JsonObject { ["text"] = "x" },
            new JsonObject { ["inlineData"] = new JsonObject { ["mimeType"] = "image/png", ["data"] = "AA==" } },
            new JsonObject { ["inlineData"] = new JsonObject { ["mimeType"] = "audio/pcm", ["data"] = "AQI=" } }) } } };
        Check(GeminiWire.AudioChunks(mixed) is [var only] && only.SequenceEqual(new byte[] { 1, 2 }), "only audio parts");
        Check(new GeminiWire(true, "k", "gemini-4-live", "").Read(mixed)["audio"] == null, "Read stays unchanged");
        // Barge-in: interrupted and ACTIVITY_START empty the buffer at once.
        ws.Push(new { serverContent = new { interrupted = true } });
        Check(speaker.Flushes == 1 && !speaker.Playing && !bot.Speaking, "interrupted flushes");
        ws.Push(AudioEvent(a));
        ws.Push(new { voiceActivity = new { type = "ACTIVITY_START" } });
        Check(speaker.Flushes == 2 && !speaker.Playing, "activity start flushes");
        Check(!bot.Closed && bot.Ready, "a barge-in keeps the session");

        // The echo gate (fake clock, 20 ms blocks).
        var gate = new EchoGate(() => clock);
        set(clock);
        Check(gate.Admit(Level(3000), false), "silent speaker: everything passes");
        // Playing: the first blocks measure the echo (never sent).
        for (int i = 0; i < EchoGate.Calibration; i++) { Check(!gate.Admit(Level(500), true), "calibration " + i); clock += 20; }
        Check(Math.Abs(gate.Echo - 500) < 1, "echo measured");
        Check(!gate.Admit(Level(900), true), "below 2.5x the echo: closed"); clock += 20;
        Check(gate.Admit(Level(2000), true), "a loud voice interrupts"); clock += 20;
        Check(gate.Admit(Level(300), true), "the voice keeps passing for a moment"); clock += EchoGate.Hold + 20;
        Check(!gate.Admit(Level(300), true), "then the gate closes again"); clock += 20;
        // 300 ms after the last playing block the gate opens.
        Check(!gate.Admit(Level(300), false), "tail"); clock += EchoGate.Tail + 1;
        Check(gate.Admit(Level(300), false) && gate.Echo == 0, "open after the tail");
        var headset = new EchoGate(() => clock) { Headset = true };
        for (int i = 0; i < 8; i++) Check(headset.Admit(Level(400), true), "headset: full duplex");
        bot.Close();
        Check(bot.Closed && ws.ReadyState == 3, "closed");
    }

    // The tools without the bar: delegation with progress and result, desktop through Act, local commands, and a
    // result for a call of an older connection (after goAway) told as text.
    static Task ConversationTools() => Serial(async () =>
    {
        var acted = new List<Step[]>();
        var commands = new List<string>();
        ConversationCall? open = null;
        bool busy = false;
        var cb = new ConversationCallbacks
        {
            Act = steps => { acted.Add(steps); return Task.FromResult("feito"); },
            AgentBusy = () => busy,
            Delegate = (goal, context, call) => { open = call; busy = true; return goal == "desenhe" && context == "azul"; },
            Command = commands.Add,
            Delay = async _ => await Task.Yield(),
        };
        var bot = CBot(cb);
        try
        {
            var ws = await CStart(bot);
            JsonNode? Last(string id) => ws.Sent.Where(m => m["toolResponse"] != null)
                .Select(m => m["toolResponse"]!["functionResponses"]![0]!).LastOrDefault(r => (string?)r["id"] == id);
            void Call(string id, string name, JsonObject args) =>
                ws.Push(new JsonObject { ["toolCall"] =
                new JsonObject { ["functionCalls"] = new JsonArray(new JsonObject { ["id"] = id, ["name"] = name, ["args"] = args }) } });
            Call("a", "desktop", new JsonObject { ["steps"] = JsonNode.Parse("""[{"action":"scroll","dy":300}]""") });
            await Ticks();
            Check(acted.Count == 1 && acted[0][0].action == "scroll" && (string?)Last("a")?["response"]!["output"] == "feito"
                && Last("a")?["scheduling"] == null, "desktop runs through Act (blocking reply)");
            Call("b", "desktop", new JsonObject { ["steps"] = JsonNode.Parse("""[{"action":"teleport"}]""") });
            await Ticks();
            Check(acted.Count == 1 && ((string?)Last("b")?["response"]!["output"] ?? "").StartsWith("Nada foi executado",
                StringComparison.Ordinal), "an invalid batch never runs");
            Call("c", "delegar_ao_agente", new JsonObject { ["objetivo"] = " desenhe ", ["contexto"] = "azul" });
            await Ticks();
            Check(open != null && (string?)Last("c")?["response"]!["status"] == "iniciado", "delegated with goal and context");
            open!.Progress("Passo concluído: abrir");
            Check((string?)Last("c")?["response"]!["andamento"] == "Passo concluído: abrir" && (bool?)Last("c")?["willContinue"] == true,
                "progress on the same call");
            Check((string?)Last("c")?["scheduling"] == "SILENT" && LiveConversation.Instructions("pt").Contains("fale uma única vez"),
                "silent progress and one spoken result");
            Call("d", "desktop", new JsonObject { ["steps"] = JsonNode.Parse("""[{"action":"scroll","dy":300}]""") });
            await Ticks();
            Check(acted.Count == 1 && ((string?)Last("d")?["response"]!["output"] ?? "").Contains("agente está trabalhando"),
                "desktop blocked while busy");
            Call("e", "delegar_ao_agente", new JsonObject { ["objetivo"] = "" });
            Call("f", "ferramenta", new JsonObject());
            await Ticks();
            Check((string?)Last("e")?["response"]!["erro"] != null && (string?)Last("f")?["response"]!["erro"] != null,
                "empty goal and unknown tool");
            Call("c", "delegar_ao_agente", new JsonObject { ["objetivo"] = "desenhe" });
            await Ticks();
            Check(ws.Sent.Count(m => (string?)m["toolResponse"]?["functionResponses"]?[0]?["id"] == "c") == 2,
                "a repeated call id is ignored");
            open.Finish("Casa desenhada.", false);
            open.Finish("de novo", true);
            Check((string?)Last("c")?["response"]!["resultado"] == "Casa desenhada." && (string?)Last("c")?["scheduling"] == "WHEN_IDLE"
                && (bool?)Last("c")?["willContinue"] == false, "one final result");
            // Local commands: the whole last phrase, after a pause.
            foreach (var (text, expected) in new[] { ("Pare.", "stop"), ("para", "stop"), ("Piloto, cancela!", "stop"),
                ("pare agora", "stop"), ("encerrar conversa", "end"), ("Desenhe uma casa. Encerre a conversa.", "end"),
                ("para onde vai?", null), ("não pare", null), ("parede azul", null), ("cancelar a assinatura do jornal", null) })
                Check(LiveConversation.LocalCommand(text) == expected, "local command: " + text);
            ws.Push(new { serverContent = new { inputTranscription = new { text = "Pare." } } });
            await Ticks();
            Check(commands.SequenceEqual(["stop"]), "\"pare\" in the transcript");
            // The model starting to answer during the pause does not cancel the local command.
            ws.Push(new { serverContent = new { inputTranscription = new { text = " Pare." } } });
            ws.Push(AudioEvent(new byte[960]));
            await Ticks();
            Check(commands.SequenceEqual(["stop", "stop"]), "the local command survives the model's answer");
            ws.Push(new { serverContent = new { turnComplete = true } });
            busy = false;
            var picks = new List<string>();
            cb.BoardInput = text => { picks.Add(text); return true; };
            busy = true;
            ws.Push(new { serverContent = new { inputTranscription = new { text = "Tesoura" } } });
            ws.Push(AudioEvent(new byte[960]));
            ws.Push(new { serverContent = new { turnComplete = true } });
            await Ticks();
            Check(picks.SequenceEqual(["Tesoura"]), "a spoken option reaches a waiting board while busy");
            ws.Push(new { serverContent = new { inputTranscription = new { text = "Marte" } } });
            Call("pick", "delegar_ao_agente", new JsonObject { ["objetivo"] = "selecionar Marte" });
            ws.Push(new { serverContent = new { turnComplete = true } });
            await Ticks();
            Check(picks.SequenceEqual(["Tesoura", "Marte"]) && (string?)Last("pick")?["scheduling"] == "SILENT" &&
                ((string?)Last("pick")?["response"]!["status"])?.StartsWith("Escolha recebida", StringComparison.Ordinal) == true,
                "a delegated option reaches the pending question only once");
            cb.BoardInput = _ => false;
            busy = false;
            var points = new List<string>();
            cb.PointRequested = points.Add;
            ws.Push(new { serverContent = new { inputTranscription = new { text = "Me mostra onde está o arquivo " } } });
            ws.Push(new { serverContent = new { inputTranscription = new { text = "Relatorio.pdf na minha tela?" } } });
            ws.Push(AudioEvent(new byte[960]));
            ws.Push(new { serverContent = new { turnComplete = true } });
            await Ticks();
            Check(points.SequenceEqual(["Relatorio.pdf"]), "a spoken answer alone still produces a visual request");
            ws.Push(new { serverContent = new { inputTranscription = new { text = "Onde está o arquivo Outro.pdf?" } } });
            Call("pointed", "delegar_ao_agente", new JsonObject { ["objetivo"] = "desenhe", ["contexto"] = "azul" });
            await Ticks();
            busy = false;
            ws.Push(new { serverContent = new { turnComplete = true } });
            await Ticks();
            Check(points.Count == 1, "do not duplicate a delegation");
            // goAway while a delegation is open: reconnect with the resumption handle; the old call's result becomes text.
            busy = false; open = null;
            Call("g", "delegar_ao_agente", new JsonObject { ["objetivo"] = "desenhe", ["contexto"] = "azul" });
            await Ticks();
            var old = open!;
            ws.Push(new { sessionResumptionUpdate = new { resumable = true, newHandle = "h1" } });
            ws.Push(new { goAway = new { timeLeft = "1s" } });
            var next = (FakeGeminiSocket)bot.Ws!;
            Check(next != ws && ws.ReadyState == 3 && bot.Connections == 2, "goAway reconnects");
            next.Open();
            Check((string?)next.Sent[0]["setup"]!["sessionResumption"]!["handle"] == "h1", "resumes with the handle");
            next.Push(new { setupComplete = new { } });
            await Ticks();
            int sent = next.Sent.Count;
            old.Progress("Etapa intermediária");
            Check(next.Sent.Count == sent, "reconnecting cannot turn a progress note into speech");
            old.Finish("Pronto.", false);
            Check((string?)next.Sent.LastOrDefault()?["realtimeInput"]?["text"] == "Resultado do agente: Pronto.",
                "an older call's result is told as text");
        }
        finally { bot.Close(); }
    });
}
