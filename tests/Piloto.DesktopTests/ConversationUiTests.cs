// The live conversation on the bar, with a fake Gemini socket (Scenarios.FakeGeminiSocket)
// and a mock Codex transport behind the real Subscription client. Run by --live-test after its wiring checks.
using System.Text.Json.Nodes;
using Piloto.Conversation;
using Piloto.Models;
using Piloto.Voice;
using Piloto.Tests;
namespace Piloto.DesktopTests;
/// <summary>
/// The --live-test part: the live conversation checks with a fake Gemini socket and a simulated Codex transport, run after the
/// wiring checks.
/// </summary>
partial class TestPilot
{
    async Task ConversationChecks(Action<bool, string> assert, Func<Func<bool>, Task> takeover)
    {
        async Task Until(Func<bool> done, int ms = 6000) { for (int i = 0; i < ms / 20 && !done(); i++) await Task.Delay(20); }
        var savedConfig = Context.Config.DeepClone().AsObject();
        var savedProvider = liveProvider;
        var savedFactory = LiveFactory;
        try
        {
            StopAll();
            // 1. Off by default: nothing starts, no second client, the bar's own voice is unchanged.
            Context.Config["provider"] = "chatgpt"; liveProvider = "chatgpt";
            assert(!LiveConversationOn, "the mode is off by default");
            string? refused = null;
            try { await StartConversation(); } catch (InvalidOperationException e) { refused = e.Message; }
            assert(refused != null && refused.Contains("Configurações") && voiceClient == null && !Conversing,
                "off: no conversation and no voiceClient");
            // 2. On, with the ChatGPT connection: Gemini on a fake socket, the voice into a sink, no microphone.
            Context.Config["liveConversation"] = true;
            var codex = new CountingCodex();
            LiveFactory = cb => new Subscription(cb, () => codex);
            Scenarios.FakeGeminiSocket? ws = null;
            VoiceFactory = cb => new LiveConversation("google-test", "gemini-4-live", cb,
                (url, headers) => (ws = new Scenarios.FakeGeminiSocket(url, headers)));
            MemorySpeaker? sink = null;
            SpeakerFactory = () => sink = new MemorySpeaker();
            VoiceWithoutMic = true;
            async Task Open()
            {
                var starting = StartConversation();
                ws!.Open();
                ws.Push(new { setupComplete = new { } });
                await starting;
            }
            // The plain microphone button opens the live conversation when the mode is on (not the turn-by-turn voice).
            Listen();
            await Until(() => ws != null);
            ws!.Open();
            ws.Push(new { setupComplete = new { } });
            await Until(() => Conversing && !connecting);
            assert(Conversing && !Services.Voice.Transcribing && clientMic == null, "the microphone button opens the live conversation");
            EndConversation("test");
            assert(!Conversing, "and the button's second press closes it");
            ws = null;
            await Open();
            assert(Conversing && Listening && liveClient == null && sink != null,
                "the conversation is a second client; the agent is not connected yet");
            var gemini = ws!;
            JsonNode[] Responses() => gemini.Sent.Where(m => m["toolResponse"] != null)
                .Select(m => m["toolResponse"]!["functionResponses"]![0]!).ToArray();
            JsonNode? Response(string id, Func<JsonNode, bool>? where = null) => Responses()
                .LastOrDefault(r => (string?)r["id"] == id && (where == null || where(r)));
            void Call(string id, string name, JsonObject? args = null) =>
                gemini.Push(new JsonObject { ["toolCall"] =
                new JsonObject { ["functionCalls"] =
                new JsonArray(new JsonObject { ["id"] = id, ["name"] = name, ["args"] = args ?? new JsonObject() }) } });
            int TurnStarts() => codex.Messages.Count(m => (string?)m["method"] == "turn/start");
            bool Interrupted() => codex.Messages.Any(m => (string?)m["method"] == "turn/interrupt");
            void Codex(string json) => codex.OnEvent!(JsonNode.Parse(json.Replace("TURN", codex.TurnId))!.AsObject());
            // Setup: the four tools, delegation non-blocking, the Portuguese spoken prompt.
            var tools = gemini.Sent[0]["setup"]!["tools"]![0]!["functionDeclarations"]!.AsArray();
            assert(tools.Select(t => (string?)t!["name"])
                .SequenceEqual(["desktop", "delegar_ao_agente", "estado_do_agente", "parar_agente"])
                && (string?)tools[1]!["behavior"] == "NON_BLOCKING"
                && ((string)gemini.Sent[0]["setup"]!["systemInstruction"]!["parts"]![0]!["text"]!).Contains("Nunca diga que fez"),
                    "tools and prompt");

            // 3. Delegation: "iniciado" at once, silently; the goal reaches Codex through the bar's path.
            Call("d1", "delegar_ao_agente", new JsonObject { ["objetivo"] = "Desenhe uma casa no Paint" });
            var started = Response("d1");
            assert(started != null && (string?)started["response"]!["status"] == "iniciado" && (string?)started["scheduling"] == "SILENT"
                && (bool?)started["willContinue"] == true, "started at once (SILENT, willContinue)");
            await Until(() => TurnStarts() == 1 && chatBusy);
            var asked = codex.Messages.First(m => (string?)m["method"] == "turn/start")["p"]!["input"]!.AsArray()
                .Select(i => (string?)i!["text"]).LastOrDefault(t => t != null);
            assert(asked == "Desenhe uma casa no Paint" && agentGoal != null && pendingGoal != null && liveClient is Subscription,
                "the goal reached the agent");
            // 4. The user's voice during the goal only silences Gemini.
            gemini.Push(new JsonObject { ["serverContent"] =
                new JsonObject { ["modelTurn"] = new JsonObject { ["parts"] =
                new JsonArray(new JsonObject { ["inlineData"] =
                new JsonObject { ["mimeType"] = "audio/pcm", ["data"] = Convert.ToBase64String(new byte[48000]) } }) } } });
            assert(sink!.Playing, "the voice plays");
            gemini.Push(new { serverContent = new { interrupted = true } });
            gemini.Push(new { serverContent = new { inputTranscription = new { text = "o que você está fazendo?" } } });
            await Task.Delay(LiveConversation.CommandPause + 150);
            assert(!sink.Playing && sink.Flushes >= 1 && agentGoal != null && pendingGoal != null && chatBusy && !Interrupted()
                && Conversing, "a barge-in never ends the goal");
            // 5. Progress, state, a blocked desktop and a second delegation while busy.
            AgentPlan(JsonNode.Parse("""[{"title":"Abrir o Paint","status":"done"},{"title":"Desenhar a casa","status":"active"}]"""));
            var note = Response("d1", r => r["response"]!["andamento"] != null);
            assert(note != null && ((string)note["response"]!["andamento"]!).Contains("Abrir o Paint")
                && (string?)note["scheduling"] == "SILENT" && (bool?)note["willContinue"] == true,
                "a finished plan step is a SILENT note");
            Call("s1", "estado_do_agente");
            await Until(() => Response("s1") != null, 1000);
            var state = (string?)Response("s1")?["response"]!["estado"] ?? "";
            assert(state.Contains("Desenhe uma casa no Paint") && state.Contains("Passo 2 de 2"), "estado_do_agente: " + state);
            Call("k1", "desktop", new JsonObject { ["steps"] = JsonNode.Parse("""[{"action":"scroll","dy":300}]""") });
            await Until(() => Response("k1") != null, 1000);
            assert(((string?)Response("k1")?["response"]!["output"] ?? "").Contains("O agente está trabalhando"),
                "desktop is blocked while the agent acts");
            Call("d2", "delegar_ao_agente", new JsonObject { ["objetivo"] = "Outra coisa" });
            assert((string?)Response("d2")?["response"]!["status"] == "ocupado"
                && (string?)Response("d2")?["response"]!["objetivo_atual"] == "Desenhe uma casa no Paint" && TurnStarts() == 1,
                "one goal at a time");
            // 6. The agent finishes: the result goes back on the same call (WHEN_IDLE, last response).
            Codex(
                """{"method":"item/completed","params":{"threadId":"test","turnId":"TURN","item":{"type":"agentMessage","text":"Desenhei a casa com telhado.\nSTATUS: done"}}}""");
            Codex("""{"method":"turn/completed","params":{"threadId":"test","turn":{"id":"TURN","status":"completed"}}}""");
            await Until(() => Response("d1", r => r["response"]!["resultado"] != null) != null, 2000);
            var result = Response("d1", r => r["response"]!["resultado"] != null);
            assert(result != null && (string?)result["response"]!["resultado"] == "Desenhei a casa com telhado."
                && !((string)result["response"]!["resultado"]!).Contains("STATUS")
                && (string?)result["scheduling"] == "WHEN_IDLE" && (bool?)result["willContinue"] == false
                    && (bool?)result["response"]!["concluido"] == true, "the result returns WHEN_IDLE");
            assert(Responses().Count(r => (string?)r["id"] == "d1" && (string?)r["scheduling"] != "SILENT") == 1,
                "only one audible result for the whole goal");
            assert(pendingGoal == null && !chatBusy && Conversing, "the goal ended, the conversation goes on");

            // 7. "pare" (local, no model needed) cancels the agent in under a second; the session stays.
            async Task<string> Delegate(string id, string goal)
            {
                int before = TurnStarts();
                Call(id, "delegar_ao_agente", new JsonObject { ["objetivo"] = goal });
                await Until(() => TurnStarts() == before + 1 && chatBusy);
                assert(pendingGoal != null && chatBusy, "delegated " + id);
                return id;
            }
            await Delegate("d3", "Desenhe um sol no Paint");
            var said = Environment.TickCount64;
            gemini.Push(new { serverContent = new { inputTranscription = new { text = " Pare." } } });
            await Until(() => Response("d3", r => r["response"]!["resultado"] != null) != null, 1500);
            long elapsed = Environment.TickCount64 - said;
            var stopped = Response("d3", r => r["response"]!["resultado"] != null);
            assert(stopped != null && (string?)stopped["scheduling"] == "INTERRUPT" && (bool?)stopped["response"]!["concluido"] == false
                && elapsed < 1000, $"\"pare\" cancels in {elapsed} ms");
            assert(pendingGoal == null && agentGoal == null && !chatBusy && Conversing && gemini.ReadyState == 1,
                "\"pare\" keeps the conversation open");
            // "para" that begins a longer sentence is not a command.
            await Delegate("d4", "Descreva o que aparece na tela");
            gemini.Push(new { serverContent = new { inputTranscription = new { text = " para" } } });
            gemini.Push(new { serverContent = new { inputTranscription = new { text = " onde vai o sol?" } } });
            await Task.Delay(LiveConversation.CommandPause + 200);
            assert(pendingGoal != null && chatBusy, "\"para onde…\" does not stop the agent");
            // 8. parar_agente stops it too.
            Call("p1", "parar_agente");
            await Until(() => Response("d4", r => r["response"]!["resultado"] != null) != null, 1500);
            assert((string?)Response("p1")?["response"]!["status"] == "parado" && pendingGoal == null && !chatBusy && Conversing,
                "parar_agente");
            // 9. Esc ends the goal and keeps the session (a second Esc would hide the bar and close it).
            await Delegate("d5", "Desenhe uma árvore");
            EscapePressed();
            await Until(() => Response("d5", r => r["response"]!["resultado"] != null) != null, 1500);
            assert(Response("d5", r => r["response"]!["resultado"] != null) is { } escaped && (string?)escaped["scheduling"] == "INTERRUPT"
                && pendingGoal == null && Conversing, "Esc stops the goal, the conversation stays");
            await Task.Delay(1150);
            // 10. A takeover (mouse) pauses the agent as today and tells Gemini.
            await Delegate("d6", "Desenhe uma nuvem");
            await takeover(() => chatBusy);
            await Until(() => Response("d6", r => r["response"]!["resultado"] != null) != null, 1500);
            var paused = Response("d6", r => r["response"]!["resultado"] != null);
            assert(paused != null && ((string)paused["response"]!["resultado"]!).Contains("assumiu o controle")
                && (string?)paused["scheduling"] == "INTERRUPT" && Conversing, "takeover reported to Gemini");
            // 11. The echo gate on the microphone path, and no audio during a review.
            byte[] Quiet() { var b = new byte[640]; for (int i = 0; i < b.Length; i += 2) b[i] = 60; return b; }
            string? LastAudio() => (string?)gemini.Sent.LastOrDefault(m =>
                m["realtimeInput"]?["audio"] != null)?["realtimeInput"]!["audio"]!["data"];
            echo.Headset = false;
            FeedVoice(Quiet());
            assert(LastAudio() == Convert.ToBase64String(Quiet()), "idle speaker: the microphone passes");
            gemini.Push(new JsonObject { ["serverContent"] =
                new JsonObject { ["modelTurn"] = new JsonObject { ["parts"] =
                new JsonArray(new JsonObject { ["inlineData"] =
                new JsonObject { ["mimeType"] = "audio/pcm", ["data"] = Convert.ToBase64String(new byte[96000]) } }) } } });
            for (int i = 0; i < EchoGate.Calibration + 1; i++) FeedVoice(Quiet());
            assert(LastAudio() == Convert.ToBase64String(new byte[640]), "while the Piloto speaks a quiet block is silence");
            echo.Headset = true;
            FeedVoice(Quiet());
            assert(LastAudio() == Convert.ToBase64String(Quiet()), "headset: full duplex");
            echo.Headset = false;
            int sent = gemini.Sent.Count;
            var review = approval = new TaskCompletionSource<bool>();
            FeedVoice(Quiet());
            approval = null; review.TrySetResult(false);
            assert(gemini.Sent.Count(m => m["realtimeInput"]?["audio"] != null) == gemini.Sent.Take(sent)
                .Count(m => m["realtimeInput"]?["audio"] != null), "no microphone during a review");
            // 11b. Coordinator clarification: the live microphone goes straight to Gemini Live (its own VAD takes turns). No
            // wake word, no clip filter (CloudGate) and no transcription provider: a 0.3 s utterance still arrives
            // whole. When the session ends, the normal path (CloudGate before any cloud transcription) applies again.
            int routed = 0;
            var routerLog = SpeechRouter.Shared.Log;
            SpeechRouter.Shared.Log = line => { routed++; routerLog(line); };
            try
            {
                sink.Flush();
                await Task.Delay(EchoGate.Tail + 60);
                FeedVoice(Quiet());
                byte[] Loud() { var b = new byte[640]; for (int i = 0; i < b.Length; i += 2) { b[i] = 0xB8; b[i + 1] = 0x0B; } return b; }
                int audioBefore = gemini.Sent.Count(m => m["realtimeInput"]?["audio"] != null);
                var utterance = Enumerable.Range(0, 15).Select(_ => Loud()).ToArray(); // 15 × 20 ms = 0.3 s
                foreach (var block in utterance) FeedVoice(block);
                var delivered = gemini.Sent.Where(m => m["realtimeInput"]?["audio"] != null).Skip(audioBefore)
                    .Select(m => (string?)m["realtimeInput"]!["audio"]!["data"]).ToArray();
                assert(delivered.Length == 15 && delivered.All(d => d == Convert.ToBase64String(Loud())),
                    "a 0.3 s utterance reaches Gemini Live whole");
                assert(!CloudGate.Worth(utterance.SelectMany(b => b).ToArray(), false, out _),
                    "(the same clip would be dropped by CloudGate)");
                assert(routed == 0 && !Services.Voice.Transcribing && clientMic == null,
                    "no wake word, no transcribing session, no transcription provider during the conversation");
            }
            finally { SpeechRouter.Shared.Log = routerLog; }
            // 12. "encerrar conversa" closes the session locally.
            gemini.Push(new { serverContent = new { inputTranscription = new { text = "Encerrar conversa." } } });
            await Until(() => !Conversing, 1500);
            assert(!Conversing && gemini.ReadyState == 3 && !Listening, "\"encerrar conversa\" closes it");
            {
                // After the session: the bar's cloud transcriber filters the same short clip again, before any provider.
                int calls = 0;
                var log = SpeechRouter.Shared.Log;
                SpeechRouter.Shared.Log = line => { calls++; log(line); };
                try
                {
                    var shortClip = Enumerable.Range(0, 15)
                        .SelectMany(_ =>
                        {
                            var b = new byte[640];
                            for (int i = 0; i < b.Length; i += 2) { b[i] = 0xB8; b[i + 1] = 0x0B; }
                            return b;
                        }).Concat(new byte[640 * 10]).ToArray();
                    var text = await CloudTranscriber("gemini", "pt-BR")(shortClip, "pt-BR", CancellationToken.None);
                    assert(text == "" && calls == 0 && !CloudGate.Admit(shortClip, wakeWord: false),
                        "after the session CloudGate applies again");
                }
                finally { SpeechRouter.Shared.Log = log; }
            }
            // 13. Two minutes without speech (shortened here) and hiding the bar also close it.
            ConversationIdleMs = 300;
            await Open();
            await Until(() => !Conversing, 2000);
            assert(!Conversing, "idle conversation ends");
            ConversationIdleMs = 120_000;
            await Open();
            Hide();
            assert(!Conversing, "hiding the bar ends it");
            Show();
            // 14. Off again: Settings turned it off, so nothing starts.
            Context.Config["liveConversation"] = false;
            refused = null;
            try { await StartConversation(); } catch (InvalidOperationException e) { refused = e.Message; }
            assert(refused != null && voiceClient == null, "turned off: nothing starts");
        }
        finally
        {
            EndConversation();
            VoiceFactory = null; SpeakerFactory = null; VoiceWithoutMic = false; ConversationIdleMs = 120_000;
            StopAll();
            Context.Config = savedConfig; liveProvider = savedProvider; LiveFactory = savedFactory;
        }
    }
}
