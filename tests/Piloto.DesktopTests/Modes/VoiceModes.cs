// Voice modes: the cloud transcriber against its fake server (--mock), and the local Whisper on the recorded clips in
// obj/ (--check: obj/voice.wav, --wake: obj/wake.wav, made by synth.ps1 and wake.ps1). They build the bar but never show it.
using NAudio.Wave;
using Piloto.Tests;
using Piloto.Voice;
namespace Piloto.DesktopTests.Modes;

/// <summary>
/// <c>--mock</c>: the cloud transcribers (Groq and Gemini) against fake servers and a fallback from Groq to Gemini
/// (CloudSpeechFakes.Check). No network; the bar is built but never shown.
/// </summary>
internal sealed class MockMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--mock";
    /// <summary>False: the mode checks without showing the bar or running the message loop.</summary>
    protected override bool MessageLoop => false;
    /// <summary>Runs the check off the UI thread and puts 0 or 1 in Environment.ExitCode.</summary>
    protected override void Start(TestPilot ui) => Environment.ExitCode = Task.Run(CloudSpeechFakes.Check).GetAwaiter().GetResult() ? 0 : 1;
}

/// <summary>
/// <c>--check</c>: local Whisper transcribes the request recorded in obj/voice.wav (made by synth.ps1) and the intent contains "calculadora";
/// "confirmar" alone is not a request. Requires the local Whisper model and the clip; the bar is not shown. Base of WakeMode.
/// </summary>
internal class CheckMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--check";
    /// <summary>False: the mode checks without showing the bar or running the message loop.</summary>
    protected override bool MessageLoop => false;
    /// <summary>The clip read, relative to the repository root (here obj/voice.wav).</summary>
    protected virtual string Clip => "obj/voice.wav";

    /// <summary>Reads up to 5 s of the clip converted to 16 kHz, 16-bit, mono and calls Check; an exception becomes exit code 1.</summary>
    protected override void Start(TestPilot ui)
    {
        try
        {
            using var audio = new WaveFileReader(Clip);
            using var stream = new WaveFormatConversionStream(new WaveFormat(16000, 16, 1), audio);
            var buffer = new byte[160000]; int n = stream.Read(buffer, 0, buffer.Length);
            Check(ui, buffer, n);
        }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }

    /// <summary>
    /// Transcribes the samples with local Whisper and checks the intent; exit code 2 if it doesn't have "calculadora" or if "confirmar"
    /// becomes a request.
    /// </summary>
    protected virtual void Check(TestPilot ui, byte[] buffer, int n)
    {
        var data = Enumerable.Range(0, n / 2).Select(i => BitConverter.ToInt16(buffer, i * 2) / 32768f).ToArray();
        var text = Task.Run(() => VoiceInput.Decode(data, CancellationToken.None)).GetAwaiter().GetResult();
        Console.WriteLine(text);
        if (!Piloto.Voice.VoiceService.Intent(text).Contains("calculadora")
            || Piloto.Voice.VoiceService.Intent("confirmar") != "") Environment.ExitCode = 2;
    }
}

/// <summary>
/// <c>--wake</c>: the wake word in the obj/wake.wav clip (made by wake.ps1) arms the bar, approximate spellings arm it too and common
/// phrases never arm it. Requires the local Whisper model; the bar is not shown.
/// </summary>
internal sealed class WakeMode : CheckMode
{
    /// <inheritdoc/>
    internal override string Flag => "--wake";
    /// <summary>The wake word clip: obj/wake.wav.</summary>
    protected override string Clip => "obj/wake.wav";

    /// <summary>
    /// Turns the wake word on, passes the clip through VoiceInput and checks the phrases that arm and don't arm the bar; exit codes 3 to 6
    /// say which check failed.
    /// </summary>
    protected override void Check(TestPilot ui, byte[] buffer, int n)
    {
        ui.UseWakeWord();
        var result = new TaskCompletionSource<string>();
        using var listener = new VoiceInput((t, _) => result.TrySetResult(t), e => result.TrySetException(new TestFailureException(e)));
        for (int i = 0; i < n + 24000; i += 2560) listener.Feed(buffer[i..(i + 2560)]);
        var transcript = result.Task.WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();
        ui.OnSpeech(transcript);
        Console.WriteLine($"Wake: {transcript} waiting={ui.Waiting}");
        if (!ui.Waiting) Environment.ExitCode = 3;
        ui.OnSpeech("cancelar");
        if (ui.Waiting) Environment.ExitCode = 4;
        foreach (var word in new[] { "E o outro?", "Peeroto.", "Pi roto", "Olá, Piloto!", "Computador" })
        {
            ui.OnSpeech(word);
            Console.WriteLine($"{word}: {ui.Waiting}");
            if (!ui.Waiting) Environment.ExitCode = 5;
            ui.OnSpeech("cancelar");
        }
        foreach (var word in new[] { "e o outro dia", "peeroto confirmar", "confirmar", "meu piloto" })
        {
            ui.OnSpeech(word);
            if (ui.Waiting) Environment.ExitCode = 6;
        }
    }
}
