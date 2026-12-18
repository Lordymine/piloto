using Piloto.Connection;
using Piloto.Infrastructure;
namespace Piloto.Tests;
/// <summary>
/// The providers' key pages and the screen and microphone permission check on Windows (block "setup").
/// </summary>
internal static partial class Scenarios
{
    static async Task SetupTests()
    {
        Check(ConnectionService.KeyPage(0)==null&&ConnectionService.KeyPage(3)==null
            &&ConnectionService.KeyPage(8)==ConnectionService.KeyPage(1),"provider key routes");
        Check(new[]{1,2,7,8,9}.All(i=>new Uri(ConnectionService.KeyPage(i)!).Scheme=="https"),"fixed https key pages");
        var permissions = new Permissions();
        Check(Permissions.Input == "ready" && permissions is { Screen: "test", Mic: "test" }, "Windows defaults");
        int frames = 0, recordings = 0;
        Bitmap Capture() { frames++; return new Bitmap(10, 10); }
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task Sample(CancellationToken ct) { recordings++; return started.Task.WaitAsync(ct); }
        await permissions.Check(false, Capture, Sample, default);
        Check(frames == 1 && recordings == 0 && permissions.Screen == "ready", "screen only");
        using var stop = new CancellationTokenSource();
        var first = permissions.Check(true, Capture, Sample, stop.Token);
        await permissions.Check(true, Capture, Sample, default);
        Check(permissions.Checking && recordings == 1, "single sample");
        stop.Cancel();
        try { await first; Check(false, "cancelled sample"); } catch (OperationCanceledException) { }
        Check(!permissions.Checking && permissions.Mic == "test", "cancelled probe");
        try
        {
            await permissions.Check(true, Capture, _ => throw new UnauthorizedAccessException(), default);
        }
        catch (UnauthorizedAccessException) { }
        Check(permissions.Mic == "settings", "denied microphone");
        started.SetResult();
        await permissions.Check(true, Capture, Sample, default);
        Check(permissions.Mic == "ready" && frames == 1, "microphone only");
        var local = SetupGuide.Pick(-1, false, false, true, false, ("", "model", true));
        Check(local is { Provider: 5, Model: "model", Server: true }, "auto studio");
        Check(SetupGuide.Pick(-1, false, false, true, true, ("qwen", "model", true)) is { Provider: 4, Model: "qwen", Server: false },
            "prefer Ollama");
        Check(SetupGuide.Pick(4, false, false, false, false, ("", "studio", true)) is { Provider: 4, Model: "", Server: false },
            "no silent switch");
        Check(SetupGuide.Pick(0, false, true, true, true, ("", "", false)).Note
            .Contains(I18n.Tr("ChatGPT sign-in confirmed in Codex."), StringComparison.Ordinal), "signed in");
        Check(SetupGuide.Pick(0, false, false, true, true, ("", "", false)).Note
            .Contains(I18n.Tr("Sign in to ChatGPT through Codex and refresh the check."), StringComparison.Ordinal), "signed out");
        foreach (int provider in new[] { 7, 8 })
        {
            var suggestion = SetupGuide.Pick(provider, false, false, true, false, ("", "", false));
            Check(suggestion.Note == I18n.Tr("Add your {provider} API key on the next screen.", new Dictionary<string,
                string> { ["provider"] = provider == 7 ? "Gemini Live · Google AI Studio" : "Gemini Live · OpenRouter" })
                && suggestion.Model.Length > 0 && suggestion.Privacy == I18n.Tr(provider == 7
                ? "While listening, Google receives mic audio and your primary screen at up to 1 frame/sec, even during silence. " +
                "Free-tier data may be used to improve Google products."
                    : "While listening, OpenRouter and Google receive mic audio and your primary screen at up to 1 frame/sec, even " +
                    "during silence. Uses your OpenRouter key and credits. Realtime is in alpha."), "live suggestion");
            Check(SetupGuide.Pick(provider, true, false, true, false, ("", "", false)).Note == I18n.Tr("API key found"), "live key found");
        }
        // The setup guide picks gpt-6.1-terra, else the preferred model, else the first.
        Providers.CodexModel M(string id, bool preferred = false) => new(id, false, preferred, []);
        Check(SetupGuide.ChatModel([M("a"), M("gpt-6.1-terra"), M("b", true)]) == "gpt-6.1-terra"
            && SetupGuide.ChatModel([M("a"), M("b", true)]) == "b"
            && SetupGuide.ChatModel([M("a")]) == "a" && SetupGuide.ChatModel(null) == "", "chat model priority");
    }
}
