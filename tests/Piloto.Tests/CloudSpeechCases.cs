// The cloud transcribers (Groq, Gemini) against fake servers, the cloud filter,
// the fallback router and the preferences of the choice. No real request is made here.
using System.Text.Json.Nodes;
using Piloto.Connection;
using Piloto.Voice;
namespace Piloto.Tests;
/// <summary>
/// The cloud transcribers (Groq, Gemini) against fake servers, the cloud filter, the
/// fallback and the preferences of the choice. No real request leaves from here.
/// </summary>
internal static partial class Scenarios
{
    const string Said =
        "{\"status\":\"completed\",\"steps\":[{\"content\":[{\"text\":\"Piloto, abra a " +
        "calculadora.\",\"type\":\"text\"}],\"type\":\"model_output\"}]}";
    static readonly float[] Second = new float[16000];
    static async Task<SpeechException> Refused(ISpeechProvider provider)
    {
        try { await provider.Transcribe(Second, "pt-BR", CancellationToken.None); }
        catch (SpeechException e) { return e; }
        throw new InvalidOperationException("no refusal from " + provider.Id);
    }
    static (GeminiSpeech Speech, CloudSpeechFakes.Fake Server) GeminiWith(Func<HttpRequestMessage, string, HttpResponseMessage> answer,
        string key = "AQ.fake-key")
    {
        var server = new CloudSpeechFakes.Fake(answer);
        return (new GeminiSpeech(new HttpClient(server), () => key), server);
    }
    static (GroqSpeech Speech, CloudSpeechFakes.Fake Server) GroqWith(Func<HttpRequestMessage, string, HttpResponseMessage> answer,
        string key = "gsk_fake")
    {
        var server = new CloudSpeechFakes.Fake(answer);
        return (new GroqSpeech(new HttpClient(server), () => key), server);
    }

    // The Gemini request and reply, the errors of both providers, the preference and the shared key.
    static async Task CloudProviders()
    {
        HttpRequestMessage? seen = null; string body = "";
        var (gemini, server) = GeminiWith((r, b) => { seen = r; body = b; return CloudSpeechFakes.Reply(200, Said); }, " AQ.fake-key ");
        Check(await gemini.Transcribe(Second, "pt-BR", CancellationToken.None) == "Piloto, abra a calculadora.",
            "Gemini text from steps[0].content[0].text");
        Check(seen!.RequestUri!.AbsoluteUri == "https://generativelanguage.googleapis.com/v1beta/interactions"
            && seen.Method == HttpMethod.Post, "Gemini URL");
        Check(seen.Headers.GetValues("x-goog-api-key").Single() == "AQ.fake-key" && seen.Headers.Authorization == null,
            "Gemini key header (trimmed), no Bearer");
        var json = JsonNode.Parse(body)!;
        Check((string?)json["model"] == "gemini-transcribe-1", "Gemini model");
        var input = json["input"]![0]!;
        var wav = Convert.FromBase64String((string)input["data"]!);
        Check((string?)input["type"] == "audio" && (string?)input["mime_type"] == "audio/wav" && wav.Length == 44 + 32000
            && System.Text.Encoding.ASCII.GetString(wav, 0, 4) == "RIFF" && BitConverter.ToInt32(wav, 24) == 16000
                && BitConverter.ToInt16(wav, 22) == 1, "inline 16 kHz mono WAV");
        var config = json["generation_config"]!["transcription_config"]!;
        Check(config["language_codes"]!.AsArray().Single()!.GetValue<string>() == "pt-BR" && (string?)config["mode"] == "verbatim"
            && config["custom_vocabulary"]!.AsArray().Select(v => (string)v!).SequenceEqual(["Piloto", "Computador", "Codex", "ChatGPT"]),
                "pt-BR, verbatim and the app's names");
        await gemini.Transcribe(Second, "auto", CancellationToken.None);
        Check(JsonNode.Parse(body)!["generation_config"]!["transcription_config"]!["language_codes"] == null,
            "automatic language sends no language code");
        Check(GeminiSpeech.Text("{\"steps\":[{\"content\":[]}]}") == ""
            && GeminiSpeech.Text("{\"steps\":[{\"type\":\"thought\"},{\"content\":[{\"type\":\"text\",\"text\":\" oi \"}]}]}") == "oi",
            "empty reply is silence; the first text is read");
        // Errors: an invalid key answers 400 INVALID_ARGUMENT; malformed audio 400 invalid_request.
        var e = await Refused(GeminiWith((_, _) =>
            CloudSpeechFakes.Reply(400, "{\"error\":{\"code\":400,\"message\":\"API key not valid.\",\"status\":\"INVALID_ARGUMENT\"}}"))
            .Speech);
        Check(e.Kind == SpeechFailure.Key && e.Status == 400 && e.Message.Contains("chave do Gemini"),
            "400 INVALID_ARGUMENT is a key error: " + e.Message);
        e = await Refused(GeminiWith((_, _) =>
            CloudSpeechFakes.Reply(400, "{\"error\":{\"code\":\"invalid_request\",\"message\":\"bad audio\"}}")).Speech);
        Check(e.Kind == SpeechFailure.Other && e.Message == "Transcrição recusada (400). Verifique a chave, a cota e o acesso ao modelo.",
            "400 invalid_request is refused, not a key error");
        foreach (int code in new[] { 401, 403 })
        {
            e = await Refused(GeminiWith((_, _) => CloudSpeechFakes.Reply(code, "{}")).Speech);
            Check(e.Kind == SpeechFailure.Key
                && e.Message == $"Transcrição recusada ({code}). Verifique a chave do Gemini em Configurações → Voz.", $"Gemini {code}");
        }
        foreach (int code in new[] { 500, 503 })
        {
            e = await Refused(GeminiWith((_, _) => CloudSpeechFakes.Reply(code, "{}")).Speech);
            Check(e.Kind == SpeechFailure.Unavailable && e.Status == code, $"Gemini {code} is unavailable");
        }
        e = await Refused(GeminiWith((_, _) =>
            CloudSpeechFakes.Reply(429,
            "{\"error\":{\"code\":429,\"status\":\"RESOURCE_EXHAUSTED\"," +
            "\"details\":[{\"@type\":\"type.googleapis.com/google.rpc.RetryInfo\",\"retryDelay\":\"37s\"}]}}")).Speech);
        Check(e.Kind == SpeechFailure.Quota && e.Wait == TimeSpan.FromSeconds(37)
            && e.Message == "Limite do Gemini atingido. Tente de novo em 37 s.", "Gemini 429 with retryDelay: " + e.Message);
        e = await Refused(GeminiWith((_, _) => CloudSpeechFakes.Reply(429, "{}")).Speech);
        Check(e.Wait == null && e.Message == "Limite do Gemini atingido (429). Aguarde um pouco ou verifique a cota da sua chave.",
            "Gemini 429 without a time");
        int tries = 0;
        var retried = GeminiWith((_, _) => ++tries == 1 ? CloudSpeechFakes.Reply(429, "{}", 0.01) : CloudSpeechFakes.Reply(200, Said))
            .Speech;
        Check(await retried.Transcribe(Second, "pt-BR", CancellationToken.None) == "Piloto, abra a calculadora." && tries == 2,
            "a short Retry-After is waited once");
        e = await Refused(GeminiWith((_, _) => CloudSpeechFakes.Reply(200, Said), "").Speech);
        Check(e.Message.StartsWith("Chave do Gemini ausente", StringComparison.Ordinal), "no key, no request");
        // Groq: the same code as before, now with the kind of each refusal.
        e = await Refused(GroqWith((_, _) => CloudSpeechFakes.Reply(429, "{}", 864)).Speech);
        Check(e.Kind == SpeechFailure.Quota && e.Message == "Limite do Groq atingido. Tente de novo em 864 s.",
            "Groq 429 message unchanged");
        e = await Refused(GroqWith((_, _) => CloudSpeechFakes.Reply(403, "{}")).Speech);
        Check(e.Kind == SpeechFailure.Key && e.Message == "Transcrição recusada (403). Verifique a chave, a cota e o acesso ao modelo.",
            "Groq 403 message unchanged");
        e = await Refused(GroqWith((_, _) => CloudSpeechFakes.Reply(502, "{}")).Speech);
        Check(e.Kind == SpeechFailure.Unavailable, "Groq 5xx is unavailable");
        e = await Refused(GroqWith((_, _) => CloudSpeechFakes.Reply(200, "{\"text\":\"x\"}"), "\u0085").Speech);
        Check(e.Message == "GROQ_API_KEY ausente. Selecione o modo local.", "Groq without a key");
        Check(await CloudSpeechFakes.Check(), "--mock: both providers and one fallback");
        // The preference: cloudVoice, with the older files that only have groq: true.
        Check(ConnectionService.CloudVoiceChoice(new JsonObject { ["groq"] = true }) == "groq"
            && ConnectionService.CloudVoiceChoice(new JsonObject()) == ""
            && ConnectionService.CloudVoiceChoice(new JsonObject { ["groq"] = true, ["cloudVoice"] = "gemini" }) == "gemini"
            && ConnectionService.CloudVoiceChoice(new JsonObject { ["groq"] = true, ["cloudVoice"] = "" }) == ""
            && ConnectionService.CloudVoiceChoice(new JsonObject { ["cloudVoice"] = "fish" }) == "", "cloudVoice and its migration");
        Check(ConnectionService.CloudVoiceEligible("custom", false) && ConnectionService.CloudVoiceEligible("vercel", false)
            && ConnectionService.CloudVoiceEligible("chatgpt", true)
            && !ConnectionService.CloudVoiceEligible("chatgpt", false) && !ConnectionService.CloudVoiceEligible("ollama", false)
                && !ConnectionService.CloudVoiceEligible("gemini", false), "one eligibility rule for both providers");
        // The Gemini key is the key of the Gemini Live connection; a GEMINI_API_KEY never switches a saved connection.
        var env = new Dictionary<string, string?> { ["GEMINI_API_KEY"] = "AQ.env" };
        Check(ConnectionService.ChosenProvider(new JsonObject { ["provider"] = "chatgpt" }, env) == "chatgpt"
            && ConnectionService.ChosenProvider(new JsonObject { ["provider"] = "custom" }, env) == "custom"
            && ConnectionService.ChosenProvider(new JsonObject(), env) == "gemini"
                && ConnectionService.ChosenProvider(new JsonObject(), new Dictionary<string, string?>()) == "chatgpt",
                "GEMINI_API_KEY only chooses when no connection is saved");
        var store = new FakeVault();
        var saved = new JsonObject { ["provider"] = "chatgpt", ["geminiSecret"] = Convert.ToBase64String(store.Encrypt("AQ.saved")) };
        Check(Providers.ReadKey("gemini", saved, store, new Dictionary<string, string?>()) == "AQ.saved"
            && Providers.ReadKey("gemini", saved, store, env) == "AQ.env", "transcriber key: environment first, then geminiSecret");
        Check(ConnectionService.GeminiKeyProblem("sk-abc") != null && ConnectionService.GeminiKeyProblem("vck_x") != null
            && ConnectionService.GeminiKeyProblem("AQ.abc") == null && ConnectionService.GeminiKeyProblem("AIzaSy") == null,
            "Gemini key mixups refused like the connection");
        Check(CloudSpeech.Usable("AQ.Ab-c_1") && !CloudSpeech.Usable("AQ. x") && CloudSpeech.Effective(" AQ.x﻿") == "AQ.x",
            "one usable-key rule for both providers");
    }
    sealed class FakeVault : IKeyStore
    {
        public bool IsEncryptionAvailable() => true;
        public byte[] Encrypt(string value) => System.Text.Encoding.UTF8.GetBytes("v:" + value);
        public string Decrypt(byte[] value) => System.Text.Encoding.UTF8.GetString(value)[2..];
    }

    // Synthetic PCM16 at 16 kHz: silence, steady noise, and "speech" (a 220 Hz tone with a syllable envelope).
    static byte[] Pcm(params (string Kind, double Seconds)[] parts)
    {
        var random = new Random(7);
        var samples = new List<float>();
        foreach (var (kind, seconds) in parts)
            for (int i = 0; i < (int)(seconds * 16000); i++)
                samples.Add(kind switch
                {
                    "speech" => (float)(0.3 * Math.Sin(2 * Math.PI * 220 * i / 16000) * (0.6
                        + 0.4 * Math.Sin(2 * Math.PI * 4 * i / 16000))),
                    "noise" => (float)((random.NextDouble() * 2 - 1) * 0.06),
                    "noisy speech" => (float)((random.NextDouble() * 2 - 1) * 0.06 + 0.3 * Math.Sin(2 * Math.PI * 220 * i / 16000)),
                    _ => 0f,
                });
        return Audio.Pcm(samples.ToArray());
    }
    // What may go to the cloud.
    static async Task CloudGateCases()
    {
        Check(CloudGate.SpeechSeconds(Pcm(("silence", 2))) == 0 && !CloudGate.Worth(Pcm(("silence", 2)), false, out _), "silence stays");
        Check(!CloudGate.Worth(Pcm(("noise", 3)), false, out var noise) && noise < 0.1, "steady noise stays (" + noise + ")");
        Check(Speech.Rms(Pcm(("noise", 0.02))) > 380, "the noise is above the fixed 380 RMS");
        Check(!CloudGate.Worth(Pcm(("silence", 0.3), ("speech", 0.3), ("silence", 0.4)), false, out var short3)
            && Math.Abs(short3 - 0.3) < 0.03, "0.3 s of speech stays (" + short3 + ")");
        Check(CloudGate.Worth(Pcm(("silence", 0.3), ("speech", 1), ("silence", 0.4)), false, out var one) && Math.Abs(one - 1) < 0.03,
            "1 s of speech goes");
        Check(CloudGate.Worth(Pcm(("noise", 0.5), ("noisy speech", 1), ("noise", 0.4)), false, out _),
            "1 s of speech over steady noise goes");
        Check(CloudGate.Worth(Pcm(("silence", 0.3), ("speech", 0.6), ("silence", 0.4)), false, out _)
            && !CloudGate.Worth(Pcm(("silence", 0.3), ("speech", 0.6), ("silence", 0.4)), true, out _), "wake word: 0.6 s stays");
        Check(CloudGate.Worth(Pcm(("silence", 0.3), ("speech", 0.9), ("silence", 0.4)), true, out _), "wake word: 0.9 s goes");
        var lines = new List<string>();
        Check(!CloudGate.Admit(Pcm(("silence", 0.3), ("speech", 0.3), ("silence", 0.4)), false, lines.Add)
            && lines.Single() == "cloud: clip dropped (0.3 s)", "log without content: " + string.Join("|", lines));
        // In the voice session: a short clip never reaches the router nor reports an error; a long one is uploaded once;
        // without the cloud (local Whisper) the filter does not apply.
        var calls = 0;
        var provider = new Scripted("groq", "Groq", "gsk_x", () => { calls++; return Task.FromResult("Piloto, abra a calculadora."); });
        var heard = new List<string>(); var errors = new List<string>(); var log = new List<string>();
        using (var voice = new VoiceInput((t, _) => { lock (heard) heard.Add(t); }, e => { lock (errors) errors.Add(e); }, -1, true,
            "pt-BR")
        { Router = new SpeechRouter([provider]) { Log = _ => { } }, Log = l => { lock (log) log.Add(l); } })
        {
            void Feed(byte[] pcm) { for (int i = 0; i + 640 <= pcm.Length; i += 640) voice.Feed(pcm[i..(i + 640)]); }
            Feed(Pcm(("silence", 0.5), ("speech", 0.3), ("silence", 0.8)));
            for (int i = 0; i < 100 && log.Count == 0; i++) await Task.Delay(20);
            Check(calls == 0 && log.Count == 1 && log[0].StartsWith("cloud: clip dropped (", StringComparison.Ordinal)
                && errors.Count == 0 && heard.Count == 0, "short clip dropped quietly: " + string.Join("|", log.Concat(errors)));
            Feed(Pcm(("silence", 0.5), ("speech", 1.2), ("silence", 0.8)));
            for (int i = 0; i < 100 && heard.Count == 0; i++) await Task.Delay(20);
            Check(calls == 1 && heard.SequenceEqual(["Piloto, abra a calculadora."]) && errors.Count == 0,
                "speech uploaded once: " + string.Join("|", errors));
        }
    }
    sealed class Late : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            await Task.Delay(2000, token);
            return CloudSpeechFakes.Reply(200, "{\"text\":\"tarde\"}");
        }
    }
    sealed class Scripted(string id, string name, string key, Func<Task<string>> answer) : ISpeechProvider
    {
        public string Id => id;
        public string Name => name;
        public string Key => key;
        public bool Usable(string? value) => CloudSpeech.Usable(value);
        public Task<string> Transcribe(float[] samples, string language, CancellationToken token) => answer();
    }

    // The fallback order, the pause after a long 429 and what is never hidden.
    static async Task SpeechRouterCases()
    {
        var now = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
        var log = new List<string>();
        string? notice = null;
        Func<HttpRequestMessage, string, HttpResponseMessage> groqAnswer = (_, _) => CloudSpeechFakes.Reply(429, "{}", 864);
        Func<HttpRequestMessage, string, HttpResponseMessage> geminiAnswer = (_, _) => CloudSpeechFakes.Reply(200, Said);
        var (groq, groqServer) = GroqWith((r, b) => groqAnswer(r, b));
        var (gemini, geminiServer) = GeminiWith((r, b) => geminiAnswer(r, b));
        var router = new SpeechRouter([groq, gemini], () => now) { Log = log.Add, Notice = n => notice = n };
        int locals = 0;
        Task<string> Local(float[] _, CancellationToken __) { locals++; return Task.FromResult("abra a calculadora"); }
        // Groq 429 (864 s) → Gemini, and Groq pauses.
        Check(await router.Transcribe(Second, "pt-BR", "groq", null, CancellationToken.None) == "Piloto, abra a calculadora."
            && groqServer.Calls == 1 && geminiServer.Calls == 1, "Groq limited → Gemini");
        Check(notice == "Groq no limite · usando Gemini" && router.PausedFor("groq") == TimeSpan.FromSeconds(864),
            "bar line and the pause: " + notice);
        await router.Transcribe(Second, "pt-BR", "groq", null, CancellationToken.None);
        Check(groqServer.Calls == 1 && geminiServer.Calls == 2, "a paused provider is not called");
        // Both limited → local Whisper; without it, the shortest wait.
        geminiAnswer = (_, _) => CloudSpeechFakes.Reply(429, "{\"error\":{\"details\":[{\"retryDelay\":\"40s\"}]}}");
        Check(await router.Transcribe(Second, "pt-BR", "groq", Local, CancellationToken.None) == "abra a calculadora" && locals == 1
            && notice == "Groq no limite · usando Whisper local", "both limited → local Whisper: " + notice);
        Check(router.PausedFor("gemini") == TimeSpan.FromSeconds(40), "Gemini paused by its retryDelay");
        try { await router.Transcribe(Second, "pt-BR", "groq", null, CancellationToken.None); Check(false, "no transcriber left"); }
        catch (SpeechException e)
        {
            Check(e.Kind == SpeechFailure.Quota
                && e.Message == "Limite do Groq e do Gemini atingido. Tente de novo em 40 s.", "both limited, no Whisper: " + e.Message);
        }
        Check(groqServer.Calls == 1 && geminiServer.Calls == 3, "nothing sent while both are paused");
        // The pause expires and Groq comes back.
        now = now.AddSeconds(865);
        groqAnswer = (_, _) => CloudSpeechFakes.Reply(200, "{\"text\":\"Piloto, abra o Paint.\"}");
        Check(await router.Transcribe(Second, "pt-BR", "groq", null, CancellationToken.None) == "Piloto, abra o Paint."
            && groqServer.Calls == 2 && notice == "", "the pause ends: Groq again, no bar line");
        // A key error is shown, never hidden by a fallback.
        groqAnswer = (_, _) => CloudSpeechFakes.Reply(403, "{}");
        geminiAnswer = (_, _) => CloudSpeechFakes.Reply(200, Said);
        int before = geminiServer.Calls;
        try { await router.Transcribe(Second, "pt-BR", "groq", Local, CancellationToken.None); Check(false, "403 fell back"); }
        catch (SpeechException e)
        {
            Check(e.Kind == SpeechFailure.Key && e.Message.Contains("(403)") && geminiServer.Calls == before
                && locals == 1, "403 → the key error");
        }
        geminiAnswer = (_, _) => CloudSpeechFakes.Reply(400,
            "{\"error\":{\"status\":\"INVALID_ARGUMENT\",\"message\":\"API key not valid.\"}}");
        int groqBefore = groqServer.Calls;
        try
        {
            await router.Transcribe(Second, "pt-BR", "gemini", Local, CancellationToken.None);
            Check(false, "invalid Gemini key fell back");
        }
        catch (SpeechException e)
        {
            Check(e.Kind == SpeechFailure.Key && groqServer.Calls == groqBefore, "Gemini 400 INVALID_ARGUMENT → the key error");
        }
        // A 5xx moves on without a pause; so does a timeout.
        groqAnswer = (_, _) => CloudSpeechFakes.Reply(503, "{}");
        geminiAnswer = (_, _) => CloudSpeechFakes.Reply(200, Said);
        Check(await router.Transcribe(Second, "pt-BR", "groq", null, CancellationToken.None) == "Piloto, abra a calculadora."
            && router.PausedFor("groq") == TimeSpan.Zero && notice == "Groq indisponível · usando Gemini",
            "5xx → next, no pause: " + notice);
        var slow = new GroqSpeech(new HttpClient(new Late()) { Timeout = TimeSpan.FromMilliseconds(100) }, () => "gsk_slow");
        var timed = new SpeechRouter([slow, gemini], () => now) { Log = log.Add, Notice = n => notice = n };
        Check(await timed.Transcribe(Second, "pt-BR", "groq", null, CancellationToken.None) == "Piloto, abra a calculadora."
            && timed.PausedFor("groq") == TimeSpan.Zero && notice == "Groq sem resposta · usando Gemini",
            "timeout → next, no pause: " + notice);
        // A 429 without a time pauses 60 s.
        groqAnswer = (_, _) => CloudSpeechFakes.Reply(429, "{}");
        await router.Transcribe(Second, "pt-BR", "groq", null, CancellationToken.None);
        Check(router.PausedFor("groq") == TimeSpan.FromSeconds(60), "429 without Retry-After pauses 60 s");
        // Without another usable key nor Whisper, the message of before.
        var alone = new SpeechRouter([GroqWith((_, _) => CloudSpeechFakes.Reply(429, "{}", 864)).Speech,
            GeminiWith((_, _) => CloudSpeechFakes.Reply(200, Said), "").Speech], () => now) { Log = _ => { } };
        try { await alone.Transcribe(Second, "pt-BR", "groq", null, CancellationToken.None); Check(false, "no fallback expected"); }
        catch (SpeechException e)
        {
            Check(e.Message == "Limite do Groq atingido. Tente de novo em 864 s.", "single provider keeps its message: " + e.Message);
        }
        try { await alone.Transcribe(Second, "pt-BR", "groq", null, CancellationToken.None); Check(false, "paused provider answered"); }
        catch (SpeechException e)
        {
            Check(e.Message == "Limite do Groq atingido. Tente de novo em 864 s.",
                "paused single provider: the remaining time: " + e.Message);
        }
        // The log: provider, length, time and HTTP code; never the text or a key.
        Check(log.Any(l => l.StartsWith("voice: groq · 1.0 s of audio · ", StringComparison.Ordinal)
            && l.EndsWith("ms · HTTP 429", StringComparison.Ordinal))
            && log.Any(l => l.Contains("voice: gemini") && l.EndsWith("HTTP 200", StringComparison.Ordinal))
            && log.Any(l => l.EndsWith("HTTP 503", StringComparison.Ordinal))
                && log.Any(l => l.EndsWith("timed out", StringComparison.Ordinal)), "log lines: " + string.Join(" | ", log.Take(4)));
        Check(!log.Any(l => l.Contains("calculadora", StringComparison.OrdinalIgnoreCase) || l.Contains("Paint") || l.Contains("gsk_")
            || l.Contains("AQ.")), "no text and no key in the log");
    }
}
