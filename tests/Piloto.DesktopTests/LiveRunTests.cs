// --live-run [--sandbox paint] — the acceptance of the live conversation with a real
// gemini-4-live session and the real agent (the user's ChatGPT/Codex connection, model read-only from their preferences,
// as --agent-run). The microphone is Windows text-to-speech (Microsoft Maria Desktop, pt-BR, 16 kHz mono) written to
// obj/live-run/ and fed block by block in real time; the answer audio goes to a sink that counts bytes (never to the
// speakers). The Google key comes only from the GEMINI_API_KEY environment variable and is never printed or written.
// Logs hold events, sizes and times only (no transcript, no audio).
//  1. A simple question: a spoken answer arrives, nothing is delegated.
//  2. (--sandbox paint) "Desenhe uma casa com telhado e um sol no Paint": delegated, the agent draws inside the Paint
//     sandbox (as --agent-run --sandbox paint), the result returns to Gemini; obj/paint-live.png.
//  3. (--sandbox paint) a second goal, then "Pare." while the agent works: the agent is cancelled.
// Paint always closes WITHOUT saving at the end.
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Text.Json;
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Infrastructure;
using Piloto.Conversation;
using Piloto.Models;
using Piloto.Voice;
using Piloto.Tests;
namespace Piloto.DesktopTests;
/// <summary>The --live-run part (restricted use): the live conversation with the real Gemini and agent.</summary>
partial class TestPilot
{
    // Counts what the app sends and receives on the real socket (kinds only, never content).
    sealed class WatchedSocket(IGeminiSocket inner, Action<JsonObject> sent) : IGeminiSocket
    {
        public int ReadyState => inner.ReadyState;
        public long BufferedAmount => inner.BufferedAmount;
        public event Action? Opened { add => inner.Opened += value; remove => inner.Opened -= value; }
        public event Action<Exception>? Errored { add => inner.Errored += value; remove => inner.Errored -= value; }
        public event Action<int>? Refused { add => inner.Refused += value; remove => inner.Refused -= value; }
        public event Action<int>? Closed { add => inner.Closed += value; remove => inner.Closed -= value; }
        public event Action<string>? Message { add => inner.Message += value; remove => inner.Message -= value; }
        public void Send(string json) { try { sent(JsonNode.Parse(json)!.AsObject()); } catch (Exception) { } inner.Send(json); }
        public void Close() => inner.Close();
    }

    /// <summary>Real voice transport with a synthetic command, no screen or desktop, and a simulated agent.</summary>
    public void TestSingleReply()
    {
        Shown += async (_, _) =>
        {
            LiveConversation? bot = null;
            try
            {
                var key = Environment.GetEnvironmentVariable("GEMINI_API_KEY") ??
                    Environment.GetEnvironmentVariable("GEMINI_API_KEY", EnvironmentVariableTarget.User) ?? "";
                var command = Synthesize("single", "Desenhe uma estrela azul na minha tela.");
                var question = Synthesize("repeat", "Pode repetir o que você fez?");
                ConversationCall? agent = null;
                int turns = 0, bytes = 0, calls = 0;
                string? failure = null;
                var cb = new ConversationCallbacks
                {
                    Delegate = (_, _, call) => { calls++; agent = call; return true; },
                    AgentBusy = () => agent is { Finished: false },
                    Act = _ => Task.FromResult("Use delegar_ao_agente para desenhar."),
                    Speak = pcm => bytes += pcm.Length,
                    TurnDone = () =>
                    {
                        if (bytes == 0) return;
                        Console.WriteLine($"audio turn {++turns}, bytes={bytes}, result delivered={agent?.Finished}");
                        bytes = 0;
                    },
                    Error = message => failure = message
                };
                bot = new LiveConversation(key, GeminiWire.GoogleModels[0], cb, (url, headers) => new GeminiSocket(url, headers));
                await bot.Connect();
                async Task Feed(byte[] speech, int ms, Func<bool>? until = null)
                {
                    var clock = Stopwatch.StartNew();
                    var silence = new byte[640];
                    for (int i = 0; i < speech.Length / 640 + ms / 20; i++)
                    {
                        if (failure != null) throw new TestFailureException(failure);
                        if (until?.Invoke() == true) return;
                        bot.Audio(i * 640 < speech.Length ? speech[(i * 640)..(i * 640 + 640)] : silence);
                        await Task.Delay(Math.Max(1, 20 * (i + 1) - (int)clock.ElapsedMilliseconds));
                    }
                }
                await Feed([], 400);
                await Feed(command, 12000, () => agent != null);
                if (agent == null) throw new TestFailureException("no delegation");
                await Feed([], 1500);
                agent.Progress("Passo concluído: escolher a cor");
                await Feed([], 2000);
                agent.Progress("Passo concluído: desenhar a estrela");
                await Feed([], 2000);
                if (bytes != 0 || turns != 0) throw new TestFailureException("unsolicited speech before the result");
                agent.Finish("Desenhei a estrela azul.", false);
                await Feed([], 12000, () => turns > 0);
                await Feed([], 2000);
                if (turns != 1 || bytes != 0) throw new TestFailureException("expected a single spoken result");
                await Feed(question, 12000, () => turns > 1);
                await Feed([], 1500);
                if (turns != 2 || bytes != 0 || calls != 1) throw new TestFailureException("repeat question");
                Console.WriteLine("OK one result and one requested repetition, one delegation");
            }
            catch (Exception e) { Console.WriteLine(e.Message); Environment.ExitCode = 1; }
            finally { bot?.Close(); Close(); }
        };
    }

    static byte[] Synthesize(string name, string text)
    {
        Directory.CreateDirectory(Path.Combine("obj", "live-run"));
        var path = Path.GetFullPath(Path.Combine("obj", "live-run", name + ".wav"));
        var script =
            "Add-Type -AssemblyName System.Speech; $s = New-Object System.Speech.Synthesis.SpeechSynthesizer; $s.SelectVoice('Microsoft " +
            "Maria Desktop'); " +
            "$f = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo 16000, " +
                "([System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen), ([System.Speech.AudioFormat.AudioChannel]::Mono); " +
            "$s.SetOutputToWaveFile($env:PILOTO_WAV, $f); $s.Speak($env:PILOTO_TEXT); $s.Dispose()";
        var info = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", script }) info.ArgumentList.Add(a);
        info.Environment["PILOTO_WAV"] = path; info.Environment["PILOTO_TEXT"] = text;
        using (var p = Process.Start(info)!)
        {
            if (!p.WaitForExit(30000) || p.ExitCode != 0) throw new InvalidOperationException("The synthetic voice failed.");
        }
        using var reader = new NAudio.Wave.WaveFileReader(path);
        if (reader.WaveFormat.SampleRate != 16000 || reader.WaveFormat.Channels != 1
            || reader.WaveFormat.BitsPerSample != 16) throw new InvalidOperationException("Unexpected synthetic voice format.");
        var pcm = new byte[reader.Length];
        int n = reader.Read(pcm, 0, pcm.Length);
        return pcm[..(n - n % 640)];
    }

    /// <summary>
    /// Runs the --live-run cases (a simple question; with the Paint sandbox, a delegated drawing and "Pare.") with synthetic voice in real
    /// time and the audio in a sink; logs only events, sizes and times. Exit code 0 without failures, 3 with failures, 1 on error (including
    /// without GEMINI_API_KEY).
    /// </summary>
    public void TestLiveRun(string? sandboxApp, bool stopOnly = false)
    {
        var key = Environment.GetEnvironmentVariable("GEMINI_API_KEY", EnvironmentVariableTarget.Process) is { Length: > 0 } k ? k
            : Environment.GetEnvironmentVariable("GEMINI_API_KEY", EnvironmentVariableTarget.User) ?? "";
        var saved = new Preferences().Load();
        string model = (saved["models"] as JsonObject)?["chatgpt"] is JsonValue m && m.TryGetValue<string>(out var chosen) ? chosen : "";
        Context.Config["provider"] = "chatgpt";
        Context.Config["models"] = new JsonObject { ["chatgpt"] = model.Length > 0 ? model : "default" };
        Context.Config["agentSteps"] = 60;
        Context.Config["agentMinutes"] = 12;
        Context.Config["liveConversation"] = true;
        liveProvider = "chatgpt";
        bool sandbox = sandboxApp != null;
        if (sandbox && sandboxApp != SandboxRules.App) throw new InvalidOperationException("Available sandbox: paint.");
        var started = DateTime.Now;
        void Log(string text) => Console.WriteLine($"{(DateTime.Now - started).TotalSeconds,6:0.00}s {text}");
        var actions = new List<string>();
        var refusals = new List<string>();
        PaintSession? paint = null;
        LiveFactory = cb =>
        {
            var act = cb.Act;
            cb.Act = async (steps, local) =>
            {
                var json = JsonSerializer.Serialize(steps, StepJson);
                actions.Add(json);
                Log($"agent: batch {actions.Count} ({steps.Length} steps: {string.Join(",", steps.Select(s => s.action))})");
                return await act(steps, local);
            };
            return new Subscription(cb, () => new CodexServer());
        };
        int toolResults = 0, progressNotes = 0, chunks = 0;
        long firstAudioAt = 0;
        VoiceFactory = cb =>
        {
            var log = cb.Log;
            cb.Log = line => { Log(line); log(line); };
            var speak = cb.Speak;
            cb.Speak = pcm => { chunks++; if (firstAudioAt == 0) firstAudioAt = Environment.TickCount64; speak(pcm); };
            return new LiveConversation(key, GeminiWire.GoogleModels[0], cb,
                (url, headers) => new WatchedSocket(new GeminiSocket(url, headers), message =>
            {
                if (message["toolResponse"]?["functionResponses"]?[0]?["response"] is JsonObject r)
                {
                    if (r["resultado"] != null)
                    {
                        toolResults++;
                        Log("sent to Gemini: the agent's result (" + ((string?)r["resultado"])?.Length + " characters)");
                    }
                    else if (r["andamento"] != null) { progressNotes++; Log("sent to Gemini: progress"); }
                }
            }));
        };
        MemorySpeaker? sink = null;
        SpeakerFactory = () => sink = new MemorySpeaker();
        VoiceWithoutMic = true;
        var events = new List<(long At, string Name)>();
        TakeoverProbe = reason => Log("takeover detected: " + reason);
        ConversationEvent += name => { events.Add((Environment.TickCount64, name)); Log("event: " + name); };
        Shown += async (_, _) =>
        {
            Form? backdrop = null;
            System.Windows.Forms.Timer? watch = null;
            bool confirm = Piloto.Actions.StepGuard.Confirm;
            var queue = new Queue<byte[]>();
            bool pumping = true;
            int failures = 0;
            void Result(bool ok, string text) { if (!ok) failures++; Console.WriteLine((ok ? "RESULT OK " : "RESULT FAIL ") + text); }
            // The microphone: 20 ms blocks in real time, silence between utterances (Gemini's VAD needs the stream).
            async Task Pump()
            {
                var clock = Stopwatch.StartNew();
                long fed = 0;
                var silence = new byte[640];
                while (pumping && !IsDisposed)
                {
                    long due = clock.ElapsedMilliseconds / 20;
                    for (; fed < due; fed++) FeedVoice(queue.Count > 0 ? queue.Dequeue() : silence);
                    await Task.Delay(5);
                }
            }
            async Task<long> Say(byte[] pcm)
            {
                for (int i = 0; i < pcm.Length; i += 640) queue.Enqueue(pcm[i..(i + 640)]);
                while (queue.Count > 0) await Task.Delay(5);
                return Environment.TickCount64;
            }
            async Task<bool> Until(Func<bool> done, int ms)
            {
                var w = Stopwatch.StartNew();
                while (!done() && w.ElapsedMilliseconds < ms) await Task.Delay(50);
                return done();
            }
            try
            {
                if (key.Length == 0) throw new InvalidOperationException("GEMINI_API_KEY missing.");
                Log($"agent model: {(model.Length > 0 ? model : "account default")} · Gemini: {GeminiWire.GoogleModels[0]} · " +
                    $"sandbox: {(sandbox ? sandboxApp : "no")}");
                var question = Synthesize("question", "Que horas são em Lisboa quando é meio-dia em Brasília?");
                var drawing = sandbox ? Synthesize("drawing", "Desenhe uma casa com telhado e um sol no Paint.") : null;
                var tree = sandbox ? Synthesize("tree", stopOnly ? "Abra o Paint e desenhe uma árvore grande."
                    : "Agora desenhe uma árvore grande ao lado da casa no Paint.") : null;
                var stop = sandbox ? Synthesize("stop", "Pare.") : null;
                Log($"synthetic voice: {question.Length / 32000.0:0.0} s, {(drawing?.Length ?? 0) / 32000.0:0.0} s, " +
                    $"{(tree?.Length ?? 0) / 32000.0:0.0} s, {(stop?.Length ?? 0) / 32000.0:0.0} s");
                if (sandbox)
                {
                    if (PaintPids().Length > 0) throw new InvalidOperationException(
                        "Paint is already open; close it before the test (the test never touches a user's Paint).");
                    paint = new PaintSession();
                    var session = paint;
                    backdrop = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
                        Bounds = Screen.PrimaryScreen!.Bounds,
                        BackColor = Color.FromArgb(32, 36, 44), TopMost = true, ShowInTaskbar = false, Text = "Sandbox" };
                    backdrop.Show();
                    var view = new PaintView(this, session);
                    watch = new System.Windows.Forms.Timer { Interval = 150 };
                    watch.Tick += (_, _) =>
                    {
                        if (backdrop == null || view.Window == null) return;
                        bool first = backdrop.TopMost;
                        backdrop.TopMost = false;
                        SetWindowPos(backdrop.Handle, session.Window, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
                        if (first) Log("sandbox: Paint was opened " + session.Bounds);
                    };
                    watch.Start();
                    Executor.Admit = step =>
                    {
                        var refused = SandboxRules.Admit(step, view);
                        if (refused != null) { refusals.Add(step.action); Log("REFUSED by the sandbox: " + step.action); }
                        return refused;
                    };
                    Piloto.Actions.StepGuard.Confirm = false;
                }
                Reveal(); await Task.Delay(300);
                var connectWatch = Stopwatch.StartNew();
                await StartConversation();
                Log($"connected in {connectWatch.ElapsedMilliseconds} ms");
                // The synthetic voice is fed straight in (the sink never sounds): the echo gate has nothing to filter.
                echo.Headset = true;
                _ = Pump();
                await Task.Delay(1500);

                // ---- 1. A simple question ----
                firstAudioAt = 0; chunks = 0;
                long spoken = await Say(question);
                bool answered = await Until(() => firstAudioAt != 0, 20000);
                await Until(() => firstAudioAt != 0 && !sink!.Playing && Environment.TickCount64 - firstAudioAt > 1500, 30000);
                long latency = firstAudioAt != 0 ? firstAudioAt - spoken : -1;
                Result(answered && !events.Any(e =>
                    e.Name == "delegate"), $"case 1: spoken answer {sink!.Received} bytes ({sink.Received / 48000.0:0.0} s), " +
                    $"{chunks} blocks, first audio {latency} ms after the end of speech, delegated={events.Any(e => e.Name == "delegate")}");
                if (!Conversing) throw new InvalidOperationException("The conversation dropped: " + status.Text);

                if (sandbox && !stopOnly)
                {
                    // ---- 2. A drawing, delegated ----
                    await Task.Delay(1500);
                    long before = sink.Received;
                    spoken = await Say(drawing!);
                    bool delegated = await Until(() => events.Any(e => e.Name == "delegate"), 25000);
                    long delegatedAt = events.FirstOrDefault(e => e.Name == "delegate").At;
                    Log($"delegation {(delegated ? delegatedAt - spoken + " ms after the end of speech" : "didn't happen")}");
                    bool finished = delegated && await Until(() => events.Any(e => e.Name.StartsWith("result:", StringComparison.Ordinal)),
                        12 * 60_000);
                    var result = events.FirstOrDefault(e => e.Name.StartsWith("result:", StringComparison.Ordinal)).Name ?? "";
                    long resultBytes = sink.Received;
                    await Until(() => sink.Received > resultBytes && !sink.Playing, 20000);
                    bool told = sink.Received > resultBytes;
                    bool drew = actions.Any(a => a.Contains("\"drag\"") || a.Contains("click"));
                    if (paint is { Window: not 0 } ps && IsWindow(ps.Window))
                    {
                        ForceForeground(ps.Window); await Task.Delay(500);
                        using var shot = CaptureScreen(ps.Bounds);
                        shot.Save("obj/paint-live.png", ImageFormat.Png);
                        Log("capture obj/paint-live.png");
                    }
                    Result(delegated && finished && result == "result:concluido" && toolResults >= 1 && drew && told,
                        $"case 2: delegated={delegated} {result} batches={actions.Count} refusals={refusals.Count} " +
                            $"progress notes={progressNotes} results to Gemini={toolResults} Gemini told the result={told} " +
                                $"({(sink.Received - resultBytes) / 48000.0:0.0} s) drew={drew}");
                }
                if (sandbox)
                {
                    // ---- 3. "Pare" while the agent works ----
                    if (!Conversing) throw new InvalidOperationException("The conversation dropped: " + status.Text);
                    await Task.Delay(2000);
                    int lots = actions.Count;
                    int delegations = events.Count(e => e.Name == "delegate");
                    int results = events.Count(e => e.Name.StartsWith("result:", StringComparison.Ordinal));
                    await Say(tree!);
                    bool again = await Until(() => events.Count(e => e.Name == "delegate") > delegations, 25000);
                    bool working = again && await Until(() => actions.Count > lots, 90_000);
                    await Task.Delay(1500);
                    bool stillBusy = pendingGoal != null;
                    long stopSpoken = await Say(stop!);
                    bool cancelled = await Until(() => pendingGoal == null, 8000);
                    long cancelledAt = Environment.TickCount64;
                    await Until(() => events.Count(e => e.Name.StartsWith("result:", StringComparison.Ordinal)) > results, 3000);
                    var command = events.LastOrDefault(e => e.Name == "command:stop");
                    long afterSpeech = cancelledAt - stopSpoken, afterCommand = command.Name != null ? cancelledAt - command.At : -1;
                    var stopResult = events.LastOrDefault(e => e.Name.StartsWith("result:", StringComparison.Ordinal)).Name;
                    Result(again && working && stillBusy && cancelled && stopResult == "result:interrompido" && Conversing,
                        $"case 3: delegated={again} agent acting={working} busy before stop={stillBusy} " +
                            $"cancelled={cancelled} ({stopResult}) · {afterSpeech} ms after the end of the \"pare\" audio · " +
                                $"{afterCommand} ms after local recognition · conversation open={Conversing} · " +
                                    $"via={(command.Name != null ? "local command" : "model (parar_agente)")}");
                }
                await Task.Delay(1500);
                Console.WriteLine($"RESULT total time={(DateTime.Now - started).TotalSeconds:0}s failures={failures}");
                Environment.ExitCode = failures == 0 ? 0 : 3;
            }
            catch (Exception e) { Console.WriteLine("FAIL " + e.GetType().Name + ": " + e.Message); Environment.ExitCode = 1; }
            finally
            {
                pumping = false;
                Piloto.Actions.StepGuard.Confirm = confirm;
                if (executor != null) executor.Admit = null;
                EndConversation();
                LiveFactory = null; VoiceFactory = null; SpeakerFactory = null; StopAll();
                watch?.Dispose();
                backdrop?.Close();
                ClosePaint(paint);
                if (paint != null) Log("Paint closed without saving");
                Close();
            }
        };
    }
}
