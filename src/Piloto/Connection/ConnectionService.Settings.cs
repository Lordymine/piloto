// The settings handlers that change the connection: save, the account's models (Codex sign-in) and a gateway's models.
using System.Diagnostics;
using System.Text.Json.Nodes;
using Piloto.App;
using Piloto.Models;
namespace Piloto.Connection;

internal sealed partial class ConnectionService
{
    /// <summary>The account's vision models, signing in through the browser when asked.</summary>
    internal async Task<ModelChoice[]> AccountModels(bool login)
    {
        auth?.Close("Sign-in cancelled.");
        // Isolated launches never start the Codex CLI or read the signed-in account.
        if (PilotContext.Isolated) return [];
        var codex = auth = new CodexServer();
        try
        {
            async Task<ModelChoice[]> List() =>
                Providers.CodexModels(((await codex.Request("model/list")) as JsonObject)?["data"] as JsonArray ?? [])
                .Select(m => new ModelChoice(m.Id, m.Audio, m.Tiers)).ToArray();
            if (await codex.Account()) return await List();
            if (!login) return [];
            var start = await codex.Request("account/login/start", new { type = "chatgpt" }) as JsonObject;
            var authUrl = (string?)start?["authUrl"] ?? "";
            var loginId = (string?)start?["loginId"];
            if (!Uri.TryCreate(authUrl, UriKind.Absolute, out var url)
                || url.GetLeftPart(UriPartial.Authority) != "https://auth.openai.com")
                throw new InvalidOperationException("Unexpected sign-in location.");
            var done = new TaskCompletionSource();
            codex.OnError = message => done.TrySetException(new InvalidOperationException(message));
            codex.OnEvent = msg =>
            {
                if ((string?)msg["method"] != "account/login/completed" || (string?)msg["params"]?["loginId"] != loginId) return;
                if ((bool?)msg["params"]?["success"] == true) done.TrySetResult();
                else done.TrySetException(new InvalidOperationException("Sign-in was cancelled."));
            };
            Process.Start(new ProcessStartInfo(authUrl) { UseShellExecute = true });
            try { await done.Task.WaitAsync(TimeSpan.FromMinutes(3)); }
            catch (TimeoutException) { throw new InvalidOperationException("Sign-in timed out. Try again."); }
            return await List();
        }
        finally
        {
            codex.Close();
            if (auth == codex) auth = null;
        }
    }

    /// <summary>A gateway's models (the Vercel catalog) and whether local Whisper is ready.</summary>
    internal async Task<(ModelChoice[] Models, bool Speech)> GatewayModelsFor(string id)
    {
        var models = id == "vercel" ? VercelClient.GatewayModels(ChatRequests.Fetch)
            .ContinueWith(t => t.IsCompletedSuccessfully ? t.Result : [], TaskScheduler.Default)
            : Task.FromResult<VercelClient.GatewayModel[]>([]);
        var speech = Context.LocalServices.WhisperReady(CancellationToken.None);
        await Task.WhenAll(models, speech);
        return ((await models).Select(m => new ModelChoice(m.Id, false)).ToArray(), await speech);
    }

    /// <summary>
    /// The cloud transcriber's part of a save: one write in which connection, wake word and cloud transcriber
    /// agree (the cloud only where eligible). cloudVoice is "groq", "gemini" or "" (local); a request in the old
    /// format (groq: true, from old files) means Groq, and the old flag is removed. cloudVoiceChoice is
    /// the user's transcriber choice, remembered while the connection cannot use it (Gemini Live has its own audio),
    /// so going back to ChatGPT brings Gemini or Groq back instead of local Whisper.
    /// </summary>
    internal static void WriteCloudVoice(JsonObject next, JsonObject prefs)
    {
        var choice = CloudVoiceChoice(prefs);
        next["cloudVoice"] = choice.Length > 0
            && CloudVoiceEligible(Str(next["provider"]) ?? "", True(next["localVoice"]), Str(next["language"]) ?? "auto") ? choice : "";
        if (prefs.ContainsKey("cloudVoiceChoice")) next["cloudVoiceChoice"] = Str(prefs["cloudVoiceChoice"]) is "groq" or "gemini"
            ? Str(prefs["cloudVoiceChoice"]) : "";
        next.Remove("groq");
    }

    /// <summary>Saves the settings: writes, stops, and then the new connection becomes active.</summary>
    internal JsonObject SaveSettings(JsonObject prefs)
    {
        var next = Providers.SaveConfig(Config, prefs, Context.KeyStore, Providers.ProcessEnv());
        next["wakeWord"] = True(prefs["wakeWord"]);
        WriteCloudVoice(next, prefs);
        if (Str(prefs["groqKey"]) is { Length: > 0 } groqKey)
        {
            if (!Context.KeyStore.IsEncryptionAvailable()) throw new InvalidOperationException(
                Tr("Windows key store unavailable. Set GROQ_API_KEY."));
            next["groqSecret"] = Convert.ToBase64String(Context.KeyStore.Encrypt(groqKey));
        }
        // The Gemini key of Voice is the key of the Gemini Live connection: same slot, same cipher; the provider stays.
        if (Str(prefs["geminiKey"]) is { Length: > 0 } geminiKey)
        {
            if (GeminiKeyProblem(geminiKey) is string problem) throw new InvalidOperationException(problem);
            if (!Context.KeyStore.IsEncryptionAvailable()) throw new InvalidOperationException(
                Tr("Windows key store unavailable. Set GEMINI_API_KEY."));
            next["geminiSecret"] = Convert.ToBase64String(Context.KeyStore.Encrypt(geminiKey));
        }
        if ((string?)prefs["provider"] == "openrouter")
        {
            var entry = RouterList?.FirstOrDefault(r => r.Id == (string?)prefs["model"]);
            next["routerAudio"] = entry?.Audio ?? (string?)prefs["model"] == Providers.Defaults["openrouter"];
            if (!True(next["routerAudio"])) next["autoListen"] = false;
        }
        Context.PreferencesFile.Save(next);
        Context.Config = next;
        Actions.StopAll();
        Activate(next);
        return next;
    }
}
