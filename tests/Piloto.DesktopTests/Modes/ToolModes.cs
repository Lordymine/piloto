// Diagnostic tools: not part of the suite. Some read the user's own connection on purpose (read-only) and some make
// real requests with keys from the environment (never printed).
using Piloto.Tests;
namespace Piloto.DesktopTests.Modes;

// --models: the user's own ChatGPT connection, read-only: which models accept images.
/// <summary>
/// <c>--models</c> (tool): lists the model ids of the user's own custom connection (GET /models with the saved key, read-only;
/// prints only ids). Real network; exit code 2 with an incomplete connection, 3 if the server refuses.
/// </summary>
internal sealed class ModelsMode : TestMode
{
    /// <inheritdoc/>
    internal override string Flag => "--models";
    /// <summary>False: this diagnostic deliberately reads the user's own connection (preferences and key, read-only).</summary>
    protected override bool Isolated => false;
    /// <inheritdoc/>
    protected override void Execute() => Environment.ExitCode = Scenarios.ModelList().GetAwaiter().GetResult();
}

/// <summary>
/// <c>--vision-probe</c> (tool): asks the user's custom connection the color of a synthetic square, to see whether the configured
/// model sees images; no screen content is sent. PILOTO_PROBE_MODEL tests another model on the same connection. Real network.
/// </summary>
internal sealed class VisionProbeMode : TestMode
{
    /// <inheritdoc/>
    internal override string Flag => "--vision-probe";
    /// <summary>False: this diagnostic deliberately reads the user's own connection (preferences and key, read-only).</summary>
    protected override bool Isolated => false;
    /// <inheritdoc/>
    protected override void Execute() => Environment.ExitCode = Scenarios.VisionProbe().GetAwaiter().GetResult();
}

/// <summary>
/// <c>--voice-test file.wav</c> (tool): a real audio turn on the user's ChatGPT subscription through Codex — the WAV (PCM16 mono 24
/// kHz) in 20 ms blocks followed by silence. The requested actions are only logged, never executed, and the frame sent is a white
/// image; passes if the model asks to open Chrome. PILOTO_CHATGPT_MODEL picks the model.
/// </summary>
internal sealed class VoiceTestMode : TestMode
{
    /// <inheritdoc/>
    internal override string Flag => "--voice-test";
    /// <summary>False: this diagnostic deliberately reads the user's own connection (preferences and key, read-only).</summary>
    protected override bool Isolated => false;
    /// <inheritdoc/>
    protected override void Execute() => Environment.ExitCode = Scenarios.SubscriptionVoice(Args[Array.IndexOf(Args, Flag) + 1]).GetAwaiter()
        .GetResult();
}

/// <summary>
/// <c>--subscription-test</c> (tool): two real ChatGPT turns through the Codex CLI with synthetic images — a simulated click on the
/// blue rectangle, the new color seen in the second image and the memory of the previous turn. Nothing is executed on screen;
/// PILOTO_CHATGPT_MODEL picks the model.
/// </summary>
internal sealed class SubscriptionTestMode : TestMode
{
    /// <inheritdoc/>
    internal override string Flag => "--subscription-test";
    /// <summary>False: this diagnostic deliberately reads the user's own connection (preferences and key, read-only).</summary>
    protected override bool Isolated => false;
    /// <inheritdoc/>
    protected override void Execute() => Environment.ExitCode = Scenarios.SubscriptionLive().GetAwaiter().GetResult();
}

/// <summary>
/// <c>--codex-account</c> (tool): the ChatGPT account signed in to Codex and its models with vision (35 s limit); exit code 1 without an
/// account, without models or on a protocol failure.
/// </summary>
internal sealed class CodexAccountMode : TestMode
{
    /// <inheritdoc/>
    internal override string Flag => "--codex-account";
    /// <summary>False: this diagnostic deliberately reads the user's own connection (preferences and key, read-only).</summary>
    protected override bool Isolated => false;
    /// <summary>Inspects the account through SetupGuide and prints how many and which models have vision.</summary>
    protected override void Execute()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        try
        {
            var catalog = SetupGuide.InspectAccount(limit.Token).GetAwaiter().GetResult();
            Console.WriteLine(catalog == null ? "No ChatGPT account."
                : $"ChatGPT confirmed • {catalog.Length} models with vision: " + string.Join(", ", catalog.Select(m => m.Id)));
            Environment.ExitCode = catalog is { Length: > 0 } ? 0 : 1;
        }
        catch (Exception ex) { Console.WriteLine("Codex protocol failure • " + ex.GetType().Name); Environment.ExitCode = 1; }
    }
}

/// <summary>
/// <c>--cloud-measure</c> (tool): what the cloud path would receive from the clips recorded in obj/ (wake.wav, voice.wav,
/// stt-fish/) and from synthetic noise, with and without the CloudGate filter. Nothing is sent; always exits with 0.
/// </summary>
internal sealed class CloudMeasureMode : TestMode
{
    /// <inheritdoc/>
    internal override string Flag => "--cloud-measure";
    /// <inheritdoc/>
    protected override void Execute() => Environment.ExitCode = Scenarios.CloudMeasure();
}

/// <summary>
/// <c>--capture-test</c> (tool): captures the desktop with the CPU path and with Windows Graphics Capture,
/// compares their sizes, saves both in obj/ and reports the time and a rough pixel difference of each.
/// Exit code 1 when the GPU capture fails or the sizes differ.
/// </summary>
internal sealed class CaptureTestMode : TestMode
{
    /// <inheritdoc/>
    internal override string Flag => "--capture-test";
    /// <inheritdoc/>
    protected override void Execute()
    {
        var all = Piloto.Desktop.Monitors.All;
        var cpuClock = System.Diagnostics.Stopwatch.StartNew();
        using var cpu = Piloto.Desktop.Capture.Screen(cursor: false);
        cpuClock.Stop();
        var gpuClock = System.Diagnostics.Stopwatch.StartNew();
        using var gpu = Piloto.Desktop.GraphicsCapture.Screen();
        gpuClock.Stop();
        Console.WriteLine($"desktop {all.Width}x{all.Height} • CPU {cpu.Width}x{cpu.Height} {cpuClock.ElapsedMilliseconds} ms");
        if (gpu == null)
        {
            Console.WriteLine("GPU capture unavailable • " + Piloto.Desktop.GraphicsCapture.LastError);
            Environment.ExitCode = 1;
            return;
        }
        Console.WriteLine($"GPU {gpu.Width}x{gpu.Height} {gpuClock.ElapsedMilliseconds} ms");
        Directory.CreateDirectory("obj");
        cpu.Save(System.IO.Path.Combine("obj", "capture-cpu.png"));
        gpu.Save(System.IO.Path.Combine("obj", "capture-gpu.png"));
        if (cpu.Width != gpu.Width || cpu.Height != gpu.Height)
        {
            Console.WriteLine("the sizes differ");
            Environment.ExitCode = 1;
            return;
        }
        long sum = 0;
        int count = 0;
        for (int y = 0; y < cpu.Height; y += 25)
            for (int x = 0; x < cpu.Width; x += 25)
            {
                var a = cpu.GetPixel(x, y);
                var b = gpu.GetPixel(x, y);
                sum += Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
                count += 3;
            }
        Console.WriteLine($"mean channel difference: {(double)sum / count:0.0} (samples {count})");
        var more = new List<long>();
        for (int i = 0; i < 3; i++)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            using var shot = Piloto.Desktop.GraphicsCapture.Screen();
            clock.Stop();
            more.Add(clock.ElapsedMilliseconds);
        }
        Console.WriteLine("GPU next captures: " + string.Join(", ", more) + " ms");
    }
}

/// <summary>
/// <c>--gemini-test file.wav…</c> (tool): one real request per file to Gemini transcription with GEMINI_API_KEY (never
/// printed); prints only text and time. Exit code 2 without a key, 1 if any file fails.
/// </summary>
internal sealed class GeminiTestMode : TestMode
{
    /// <inheritdoc/>
    internal override string Flag => "--gemini-test";
    /// <inheritdoc/>
    protected override void Execute() => Environment.ExitCode = Scenarios.GeminiSmoke(Args.SkipWhile(a => a != Flag).Skip(1).ToArray())
        .GetAwaiter().GetResult();
}

/// <summary>Real model resuming a task on an isolated, synthetic screen.</summary>
internal sealed class ResumeLiveMode : TestMode
{
    internal override string Flag => "--resume-live";
    protected override bool Isolated => false;
    protected override void Execute() => Environment.ExitCode = Scenarios.ResumeLive();
}

/// <summary>Real subscription pointing test on a synthetic file list.</summary>
internal sealed class InkLiveMode : TestMode
{
    internal override string Flag => "--ink-live";
    protected override bool Isolated => false;
    protected override void Execute() => Environment.ExitCode = Scenarios.InkLive(Args.Contains("--edit")).GetAwaiter().GetResult();
}

/// <summary>Replay a saved declarative scene without a provider or any app automation.</summary>
internal sealed class MotionDemoMode : TestMode
{
    internal override string Flag => "--motion-demo";

    protected override void Execute()
    {
        bool scored = Args.Contains("--scored");
        bool tap = Args.Contains("--tap");
        var states = Piloto.Actions.Interaction.Parse("interact:" + File.ReadAllText(Args.Contains("--drive") ? "docs/impulso.json" : tap ? "docs/bolas.json" : Args.Contains("--track") ? "docs/voo.json" : scored ? "docs/tesouros.json" : Args.Contains("--trip") ? "docs/viagem.json" : Args.Contains("--gravity") ? "docs/gravidade.json" : Args.Contains("--drag") ? "docs/arraste.json" : Args.Contains("--zones") ? "docs/alvos.json" : Args.Contains("--sketch") ? "docs/desenhe.json" : "docs/movimento.json"))!;
        var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
        using var scene = new Piloto.Desktop.InteractionBoard(screen, states);
        Task? opening = null;
        int state = 0, releases = 0, ticks = 0;
        bool verified = false;
        Task<bool>? result = null;
        bool trip = Args.Contains("--trip");
        bool showResult = trip || scored || tap;
        bool verifyDrag = Args.Contains("--verify-drag") && Args.Contains("--drag");
        using var timer = new System.Windows.Forms.Timer { Interval = 60 };
        timer.Tick += (_, _) =>
        {
            opening ??= scene.Reveal(CancellationToken.None);
            if (showResult && !scene.IsDisposed && opening.IsCompletedSuccessfully)
            {
                if (result == null && scene.Answer.IsCompletedSuccessfully)
                {
                    if (tap && scene.Chosen == "Concluir") { Application.ExitThread(); return; }
                    if (Args.Contains("--verify-motion") && (tap ? scene.Chosen != "Verde" : trip ? scene.Chosen != "Serra" : scene.Score != 6))
                    {
                        Application.ExitThread();
                        return;
                    }
                    result = scene.Result(scored ? "Partida concluída!" : $"Você escolheu {scene.Chosen}!", CancellationToken.None);
                }
                if (result?.IsCompletedSuccessfully == true && result.Result)
                {
                    scene.ContinueWith(states);
                    opening = scene.Reveal(CancellationToken.None);
                    result = null;
                }
                if (result?.IsCompleted == true) { Application.ExitThread(); return; }
                if (result != null && Args.Contains("--verify-motion") && scene.ReplyTurn != null)
                    scene.Command("Concluir");
            }
            if (opening.IsFaulted || opening.IsCanceled || scene.IsDisposed || (result == null && scene.Answer.IsCompleted))
            {
                timer.Stop();
                Application.ExitThread();
                return;
            }
            if (scored && Args.Contains("--verify-motion"))
            {
                if (++ticks > 600) { Application.ExitThread(); return; }
                if (result == null && scene.ReplyTurn != null && state < states.Length)
                {
                    var target = states[state].targets.Single(t => t.points == state + 1);
                    if (!scene.Command(target.id)) throw new TestFailureException("score gesture rejected");
                    state++;
                    Console.WriteLine($"Move {state}, score {scene.Score}");
                    verified = state == states.Length;
                }
            }
            if (trip && Args.Contains("--verify-motion"))
            {
                if (++ticks > 600) { Application.ExitThread(); return; }
                if (scene.ReplyTurn != null && !verified)
                {
                    var center = WindowPointer.Pack(new Point(screen.Width / 2, screen.Height / 2));
                    Win32.PostMessage(scene.Input.Handle, 0x201, 1, center);
                    Win32.PostMessage(scene.Input.Handle, 0x202, 0, center);
                    verified = true;
                }
            }
            if (verifyDrag)
            {
                if (++ticks > 600) { Application.ExitThread(); return; }
                if (!scene.Input.Visible) return;
                var page = states[state];
                if (!scene.Artwork.SequenceEqual(page.marks)) return;
                Console.WriteLine($"Confirmed stage {state}: {scene.InkFrames} frames, ready for input");
                if (releases == 2)
                {
                    verified = true;
                    timer.Stop();
                    Application.ExitThread();
                    return;
                }
                var source = page.targets.Single(t => t.carry != null);
                var goal = page.targets.First(t => t != source);
                Point Center(Piloto.Actions.Interaction.Target t) =>
                    new((t.x + t.w / 2) * screen.Width / 1000, (t.y + t.h / 2) * screen.Height / 1000);
                void Send(uint message, Point point) => Win32.PostMessage(scene.Input.Handle, message,
                    message == 0x202 ? 0 : 1, WindowPointer.Pack(point));
                Send(0x201, Center(source));
                Send(0x200, Center(goal));
                Send(0x202, Center(goal));
                state = source.drops![goal.id];
                releases++;
            }
            if (Args.Contains("--verify-motion") && scene.Frames >= 30)
            {
                if (tap)
                {
                    if (verified) return;
                    var ball = Application.OpenForms.OfType<MotionLayer.Sprite>().Single(s => s.AccessibleName == "Verde");
                    var middle = WindowPointer.Pack(new Point(ball.Width / 2, ball.Height / 2));
                    Win32.PostMessage(ball.Handle, 0x201, 1, middle);
                    Win32.PostMessage(ball.Handle, 0x202, 0, middle);
                    verified = true;
                    return;
                }
                if (Args.Contains("--track"))
                {
                    var sprite = Application.OpenForms.OfType<MotionLayer.Sprite>().Single();
                    var snapshot = scene.SaveTurn().Physics!.Bodies.Single();
                    var center = sprite.PointToScreen(new Point(sprite.Width / 2, sprite.Height / 2));
                    if (Math.Abs(center.X - scene.Left - snapshot.X) > 1 || Math.Abs(center.Y - scene.Top - snapshot.Y) > 1 ||
                        Win32.WindowFromPoint(center) == sprite.Handle)
                        throw new TestFailureException("Rotating sprite misplaced or blocking mouse");
                    Console.WriteLine("OK rotating layer position and pass-through");
                }
                scene.Command("Concluir");
            }
        };
        timer.Start();
        Application.Run();
        if (opening?.IsFaulted == true) throw opening.Exception!;
        if (result?.IsFaulted == true) throw result.Exception!;
        if (showResult && Args.Contains("--verify-motion") && (!verified || scene.Chosen != "Concluir"))
            throw new InvalidOperationException("Missed middle option or result.");
        if (verifyDrag && !verified)
            throw new InvalidOperationException($"Drag demo failed after {releases} releases, expected stage {state}.");
        Console.WriteLine($"Ink frames: {scene.InkFrames}, physics ticks: {scene.Frames}");
        if (scene.Answer.IsCompletedSuccessfully && !Args.Contains("--sketch")) Console.WriteLine(scene.Answer.Result);
        else if (scene.Answer.IsFaulted) throw scene.Answer.Exception!;
    }
}

/// <summary>Test model-generated real-time bodies on a synthetic desktop.</summary>
internal sealed class MotionLiveMode : TestMode
{
    internal override string Flag => "--motion-live";
    protected override bool Isolated => false;
    protected override void Execute() => Environment.ExitCode = Scenarios.MotionLive(Args.Contains("--zones"), Args.Contains("--gravity"), Args.Contains("--drive")).GetAwaiter().GetResult();
}

/// <summary>Real model interactive drawing test.</summary>
internal sealed class InteractionLiveMode : TestMode
{
    internal override string Flag => "--interaction-live";
    protected override bool Isolated => false;
    protected override void Execute() => Environment.ExitCode = Scenarios.InteractionLive(Args.Contains("--sketch"), Args.Contains("--drag")).GetAwaiter().GetResult();
}

/// <summary>Real model choice test with a synthetic selection.</summary>
internal sealed class ChoiceLiveMode : TestMode
{
    internal override string Flag => "--choice-live";
    protected override bool Isolated => false;
    protected override void Execute() => Environment.ExitCode = Scenarios.ChoiceLive().GetAwaiter().GetResult();
}
