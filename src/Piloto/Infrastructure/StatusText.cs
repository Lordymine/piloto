// The status texts that would reach the bar in English with the interface in Portuguese ("Thinking…", "Listening…",
// "Paused · The target changed. Ask again."…). The clients and the guard keep producing the English texts: the tests
// read them, and several are also the tool result the model reads. Only the bar's status line translates them, through
// the same catalog as the rest of the interface (Resources/i18n.pt.json).
using System.Text.RegularExpressions;
namespace Piloto.Infrastructure;

/// <summary>
/// Translates a status line on its way to the bar: the known English status texts of the clients, the guard and the executor become the
/// UI language (<see cref="I18n.Tr"/>); the rest (a model's answer, an already translated text, a message the app writes in
/// Portuguese) passes unchanged.
/// </summary>
/// <remarks>
/// Only exact texts are translated, never parts of a larger text: a model answer that merely contains "Thinking…" stays as it was
/// written. A language without the key (English, or a key missing from the catalog) keeps the English text, as before.
/// </remarks>
internal static class StatusText
{
    // The fixed English texts that end in the status line: progress, pauses and the errors of the clients.
    static readonly HashSet<string> Known = new(StringComparer.Ordinal)
    {
        // Progress of a request.
        "Thinking…", "Thinking locally…", "Transcribing locally…", "Checking…", "Listening…", "Looking…",
        "Done", "Marked",
        // Pauses of the guard, the executor and the clients.
        "Paused · You took control", "Paused · The target changed. Ask again.",
        "Paused · Another action is pending.", "Paused · The pointer moved off target",
        "Paused · Waiting for a new screen.", "Paused · That action had no visible effect.",
        "Paused · Couldn’t confirm this button. No second click was sent.", "Paused · Duplicate tool request.",
        "Paused · Duplicate or missing tool ID.", "Paused · Duplicate or overlapping tool request.",
        "Paused · The completed call changed.", "Paused a repeated action. Ask to continue.", "Paused. Ask to continue.",
        "No current screen. Paused.",
        // The executor's result of a local command (Finish shows it when there is no answer).
        "The screen changed. Check the result in the new image before continuing.",
        "No visible change. Inspect the next image. Do not repeat this input or assume it worked.",
        // Errors of the connections and the local models.
        "Connection timed out.", "Disconnected. Try again.", "Response interrupted.",
        "Gemini Live connection failed. Check your network and API key.", "Gemini Live connection timed out.",
        "Gemini Live request failed. Check model access and quota.", "Gemini Live timed out. Start again to retry.",
        "Gemini Live upload stalled. Check your connection.", "Choose a Gemini Live model in Settings.",
        "Waiting for a screen image. Retry your request.", "Screen capture timed out.", "No answer from this model.",
        "The model response ended early.", "The model response was too large.", "ChatGPT ended the turn during an action.",
        "Codex disconnected.", "Sign in with ChatGPT in Piloto Settings.", "Select an available ChatGPT vision model in Settings.",
        "Install Codex CLI, then reopen Settings and sign in with ChatGPT.",
        "This ChatGPT model needs local Whisper for voice. Enable it in Connection or use system dictation.",
        "MiniCPM is falling behind. Close other models and try again.",
        "Ask MiniCPM by voice. You can still type built-in commands like “scroll down”.",
        "Local Whisper disconnected. Restart whisper-server and try again.", "Local speech recognition failed. Check whisper-server.",
        "Whisper has no speech model for this language. Type a command or choose another connection.",
        "The local model didn’t return valid JSON. Try a shorter request or a different model.",
        "The Studio model changed. Refresh your connection in Settings.", "Choose a locally installed Ollama model.",
        "Choose an installed Ollama model with vision support.", "Ollama cloud models are disabled in local mode.",
        "Choose an OpenRouter model with audio input in Settings.", "OpenRouter model list unavailable.",
        "Vercel AI Gateway model list unavailable.", "I couldn’t locate that control.", "Pointer outside the primary display.",
        "Windows blocked input to this window.", "Windows did not bring that window to the front.",
    };

    // The texts with a value inside: the pattern and the catalog key it fills.
    static readonly (Regex Pattern, string Key, string Name)[] Shaped =
    [
        (new(@"\APaused after ([0-9]+) steps\. Ask to continue\.\z", RegexOptions.CultureInvariant),
            "Paused after {steps} steps. Ask to continue.", "steps"),
        (new(@"\APaused after ([0-9]+) steps\.\z", RegexOptions.CultureInvariant), "Paused after {steps} steps.", "steps"),
        (new(@"\ADone · (.+)\z", RegexOptions.CultureInvariant | RegexOptions.Singleline), "Done · {text}", "text"),
        (new(@"\AMarked · (.+)\z", RegexOptions.CultureInvariant | RegexOptions.Singleline), "Marked · {target}", "target"),
    ];

    /// <summary>The status in the UI language when it is one of the known English texts; otherwise unchanged.</summary>
    internal static string Localize(string text) => Localize(text, I18n.Current);

    /// <summary>The status in <paramref name="language"/> (an I18n language: "pt", "ko"…) when it is a known text.</summary>
    internal static string Localize(string text, string language)
    {
        if (Known.Contains(text)) return I18n.Translate(language, text);
        foreach (var (pattern, key, name) in Shaped)
            if (pattern.Match(text) is { Success: true } match)
                return I18n.Translate(language, key, new Dictionary<string, string> { [name] = match.Groups[1].Value });
        return text;
    }

    /// <summary>The exact texts this class translates (the catalog test checks that each one has a Portuguese text).</summary>
    internal static IEnumerable<string> Keys => Known.Concat(Shaped.Select(s => s.Key));
}
