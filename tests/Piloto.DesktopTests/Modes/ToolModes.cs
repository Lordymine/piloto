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
