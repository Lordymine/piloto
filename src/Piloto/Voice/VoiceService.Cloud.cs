// The cloud transcriber choice of the voice (Groq or Gemini), part of VoiceService: the
// environment keys, the consent and key dialogs, the switch's label and the transcriber of the client's direct voice.
using Piloto.App;
using Piloto.Connection;
using Piloto.Infrastructure;
using Piloto.Models;
using Piloto.Settings;
namespace Piloto.Voice;

internal sealed partial class VoiceService
{
    /// <summary>GROQ_API_KEY, outside the isolated tests.</summary>
    internal static string? GroqEnvironmentKey => Environment.GetEnvironmentVariable("GROQ_API_KEY") is { Length: > 0 } env
        && !PilotContext.Isolated ? env : null;

    /// <summary>GEMINI_API_KEY, outside the isolated tests.</summary>
    internal static string? GeminiEnvironmentKey => Environment.GetEnvironmentVariable("GEMINI_API_KEY") is { Length: > 0 } env
        && !PilotContext.Isolated ? env : null;

    /// <summary>The tests answer the key dialogs (provider → key, or null for Cancel) without showing them.</summary>
    internal static Func<string, string?>? KeyAnswer { get; set; }

    /// <summary>The Groq consent dialog: the typed key (trimmed), or null when declined.</summary>
    internal string? AskGroqKey() => KeyAnswer is { } answer ? Usable(answer("groq"))
        : CloudKeyDialog.Ask(Context.Window, "groq", CloudSpeech.Key, GroqEnvironmentKey);

    /// <summary>The Gemini consent dialog; the key shown is the one of the Gemini Live connection.</summary>
    internal string? AskGeminiKey() => KeyAnswer is { } answer ? Usable(answer("gemini"))
        : CloudKeyDialog.Ask(Context.Window, "gemini", Connection.GeminiKey(), GeminiEnvironmentKey);

    /// <summary>The consent dialog of a cloud provider.</summary>
    internal string? AskCloudKey(string provider) => provider == "gemini" ? AskGeminiKey() : AskGroqKey();

    static string? Usable(string? key) => CloudSpeech.Usable(key) ? CloudSpeech.Effective(key) : null;

    /// <summary>Applies a cloud choice that was already consented to and saved: no dialog.</summary>
    internal void SetCloud(bool on, string provider)
    {
        if (on) CloudChoice = provider == "gemini" ? "gemini" : "groq";
        CloudLabel();
        if (!Bar.CloudAvailable || Bar.CloudOn == on) return;
        restoringCloud = true;
        try { Bar.CloudOn = on; } finally { restoringCloud = false; }
    }

    void CloudLabel() => Bar.CloudLabel = CloudChoice == "gemini" ? Tr("Use Gemini • Gemini Transcribe (cloud audio)")
        : Tr("Use Groq • Whisper Large V3 (cloud audio)");

    void CloudNotice(string note)
    {
        if (Context.Window.IsDisposed || !Context.Window.IsHandleCreated) { CloudNote = note; return; }
        Post(() => CloudNote = note);
    }

    /// <summary>The cloud transcriber of the client's voice (direct voice, no wake word): 16 kHz mono PCM16 in,
    /// clean text out.</summary>
    internal Func<byte[], string, CancellationToken, Task<string>> CloudTranscriber(string provider, string lang)
    {
        SpeechRouter.Shared.Notice = CloudNotice;
        Func<float[], CancellationToken, Task<string>>? local = File.Exists(SetupGuide.WhisperPath) && Languages.Token(lang) is string token
            ? (samples, ct) => VoiceInput.Decode(samples, ct, token) : null;
        return async (pcm, _, ct) =>
        {
            if (!CloudGate.Admit(pcm, wakeWord: false)) return "";
            return LocalServices.Cleaned(await SpeechRouter.Shared.Transcribe(Audio.Floats(pcm), lang, provider, local, ct));
        };
    }
}
