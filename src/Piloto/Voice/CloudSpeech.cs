using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace Piloto.Voice;

// The cloud transcribers behind one interface and one base (CloudSpeechProvider). Groq sends the 16 kHz WAV to Whisper
// large v3; Gemini sends the same WAV to gemini-transcribe-1 (Interactions API, audio inline).
/// <summary>
/// Why a cloud transcription failed: Other (any refusal), Quota (429), Key (key refused) or Unavailable (5xx); guides the fallback
/// (SpeechRouter).
/// </summary>
internal enum SpeechFailure
{
    /// <summary>Any other refusal (4xx, unexpected reply, missing key): shown as it is, no fallback.</summary>
    Other,
    /// <summary>Limit reached (429): the provider may be paused and the fallback moves to the next one.</summary>
    Quota,
    /// <summary>Key refused: shown to the user, never hidden by a fallback.</summary>
    Key,
    /// <summary>Provider unavailable (5xx): the fallback moves to the next one without a pause.</summary>
    Unavailable
}

/// <summary>A refused transcription: the message is the one shown to the user (as before); the kind and the status guide the fallback.</summary>
internal sealed class SpeechException(string message, SpeechFailure kind, int status, TimeSpan? wait = null) : Exception(message)
{
    /// <summary>The kind of failure, which decides whether SpeechRouter moves to the next provider.</summary>
    internal SpeechFailure Kind { get; } = kind;
    /// <summary>The HTTP code of the response; 0 when nothing was sent.</summary>
    internal int Status { get; } = status;
    /// <summary>The wait asked for by a 429 (Retry-After or retryDelay); null when the provider did not say.</summary>
    internal TimeSpan? Wait { get; } = wait;
}

/// <summary>A cloud transcriber (Groq or Gemini) as SpeechRouter sees it; the common base is CloudSpeechProvider.</summary>
internal interface ISpeechProvider
{
    /// <summary>"groq" or "gemini" (the cloudVoice preference).</summary>
    string Id { get; }
    /// <summary>The name shown to the user ("Groq", "Gemini").</summary>
    string Name { get; }
    /// <summary>The key in effect now (environment first, then the saved one); never goes to the log.</summary>
    string Key { get; }
    /// <summary>Whether the value is a key this provider would send (the CloudSpeech.Usable rule).</summary>
    bool Usable(string? key);
    /// <summary>Transcribes 16 kHz mono float samples in the given language: one HTTP request; throws SpeechException on a refusal.</summary>
    Task<string> Transcribe(float[] samples, string language, CancellationToken token);
}

/// <summary>Groq: Whisper large v3 (OpenAI-compatible multipart request); a refusal is read from the status only.</summary>
internal sealed class GroqSpeech(HttpClient http, Func<string> key) : CloudSpeechProvider(http, key)
{
    /// <inheritdoc/>
    public override string Id => "groq";
    /// <inheritdoc/>
    public override string Name => "Groq";
    /// <inheritdoc/>
    protected override string MissingKey => "GROQ_API_KEY ausente. Selecione o modo local.";
    /// <summary>
    /// Multipart POST to api.groq.com with the whisper-large-v3 model, the chosen language and, in Portuguese, a prompt with the app's names.
    /// </summary>
    protected override HttpRequestMessage Request(string key, byte[] wav, string language)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "https://api.groq.com/openai/v1/audio/transcriptions");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        var body = new MultipartFormDataContent();
        req.Content = body;
        var file = new ByteArrayContent(wav);
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        body.Add(file, "file", "pedido.wav");
        body.Add(new StringContent("whisper-large-v3"), "model");
        var code = Piloto.Infrastructure.Languages.Token(language);
        if (code != null && code != "auto") body.Add(new StringContent(code), "language");
        if (code == "pt") body.Add(new StringContent(
            "Comandos de voz em português brasileiro para Windows. O assistente se chama Piloto. Outras palavras: Computador, Codex, " +
            "ChatGPT."), "prompt");
        return req;
    }
    /// <summary>The text field of the response JSON, trimmed.</summary>
    protected override string Read(string reply)
    {
        using var json = JsonDocument.Parse(reply);
        return Piloto.Compat.Js.Trim(json.RootElement.GetProperty("text").GetString() ?? "");
    }
}

/// <summary>
/// Gemini: gemini-transcribe-1 (Interactions API, inline audio); the response carries the wait of a 429 and the reason of a 400, so it
/// is read first.
/// </summary>
internal sealed class GeminiSpeech(HttpClient http, Func<string> key) : CloudSpeechProvider(http, key)
{
    /// <summary>The URL of the Gemini Interactions API, which receives the POST of each clip.</summary>
    internal const string Endpoint = "https://generativelanguage.googleapis.com/v1beta/interactions";
    /// <summary>The app's names sent as custom_vocabulary, so the transcription gets "Piloto" and the like right.</summary>
    internal static readonly string[] Vocabulary = ["Piloto", "Computador", "Codex", "ChatGPT"];
    /// <inheritdoc/>
    public override string Id => "gemini";
    /// <inheritdoc/>
    public override string Name => "Gemini";
    /// <inheritdoc/>
    protected override string MissingKey => "Chave do Gemini ausente. Coloque a chave em Configurações → Voz ou selecione o modo local.";
    /// <summary>
    /// The request: inline base64 WAV, the language when one is chosen, the app's names, verbatim mode like Whisper.
    /// </summary>
    internal static string Body(byte[] wav, string language)
    {
        var config = new JsonObject { ["mode"] = "verbatim",
            ["custom_vocabulary"] = new JsonArray(Vocabulary.Select(v => (JsonNode)v).ToArray()) };
        var code = Piloto.Infrastructure.Languages.Code(language);
        if (code != "auto") config["language_codes"] = new JsonArray(code);
        return new JsonObject
        {
            ["model"] = "gemini-transcribe-1",
            ["input"] = new JsonArray(new JsonObject { ["type"] = "audio", ["data"] = Convert.ToBase64String(wav),
                ["mime_type"] = "audio/wav" }),
            ["generation_config"] = new JsonObject { ["transcription_config"] = config },
        }.ToJsonString();
    }
    /// <summary>
    /// steps[0].content[0].text of the response; a response without text (silence) is an empty transcription. Without steps it throws
    /// SpeechException.
    /// </summary>
    internal static string Text(string reply)
    {
        using var json = JsonDocument.Parse(reply);
        if (!json.RootElement.TryGetProperty("steps", out var steps) || steps.ValueKind != JsonValueKind.Array)
            throw new SpeechException("Resposta inesperada do Gemini.", SpeechFailure.Other, 200);
        foreach (var step in steps.EnumerateArray())
            if (step.ValueKind == JsonValueKind.Object && step.TryGetProperty("content", out var content)
                && content.ValueKind == JsonValueKind.Array)
                foreach (var part in content.EnumerateArray())
                    if (part.ValueKind == JsonValueKind.Object && part.TryGetProperty("text", out var text)
                        && text.ValueKind == JsonValueKind.String)
                        return Piloto.Compat.Js.Trim(text.GetString() ?? "");
        return "";
    }
    /// <summary>JSON POST to Endpoint with the key in the x-goog-api-key header.</summary>
    protected override HttpRequestMessage Request(string key, byte[] wav, string language)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, Endpoint);
        req.Headers.Add("x-goog-api-key", key);
        req.Content = new StringContent(Body(wav, language), Encoding.UTF8, "application/json");
        return req;
    }
    /// <inheritdoc/>
    protected override string Read(string reply) => Text(reply);
    /// <summary>Yes: Gemini puts the wait of a 429 and the reason of a 400 in the body.</summary>
    protected override bool ReadsReply => true;
    /// <summary>The wait of a 429 read from error.details[].retryDelay.</summary>
    protected override TimeSpan? ReplyDelay(string reply) => RetryDelay(reply);
    /// <summary>An invalid key answers 400 INVALID_ARGUMENT (not 401/403); it is still a key error.</summary>
    protected override bool KeyRefused(int status, string? reply) =>
        status is 401 or 403 || status == 400
            && (ErrorStatus(reply!) == "INVALID_ARGUMENT" || reply!.Contains("API_KEY_INVALID", StringComparison.Ordinal));
    /// <summary>The key-refused message, which points to Settings → Voice.</summary>
    protected override string KeyRefusedMessage(
        int status) => $"Transcrição recusada ({status}). Verifique a chave do Gemini em Configurações → Voz.";
    static string? ErrorStatus(string reply)
    {
        try { return JsonNode.Parse(reply)?["error"]?["status"]?.GetValue<string>(); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return null; }
    }
    /// <summary>
    /// Google puts the wait in error.details[].retryDelay ("37s") instead of a Retry-After header; null when there is none.
    /// </summary>
    internal static TimeSpan? RetryDelay(string reply)
    {
        try
        {
            if (JsonNode.Parse(reply)?["error"]?["details"] is not JsonArray details) return null;
            foreach (var detail in details)
                if (detail?["retryDelay"]?.GetValue<string>() is string delay && delay.EndsWith('s')
                    && double.TryParse(delay[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds >= 0)
                    return TimeSpan.FromSeconds(seconds);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
        return null;
    }
}

/// <summary>
/// The app's cloud transcribers: the single HttpClient (25 s, no redirects), the keys and the Groq and Gemini instances, plus the
/// usable-key rules.
/// </summary>
static class CloudSpeech
{
    static readonly HttpClient client = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(25) };
    /// <summary>
    /// The Groq key: GROQ_API_KEY or the saved one (groqSecret, restored by ConnectionService.Load and changed by the bar); never goes to
    /// the log.
    /// </summary>
    public static string Key { get; set; } = Environment.GetEnvironmentVariable("GROQ_API_KEY") ?? "";
    /// <summary>
    /// The Gemini key is the one of the Gemini Live connection (GEMINI_API_KEY, then geminiSecret), read at use so both stay the same.
    /// Set by the bar from the preferences; empty in tests and tools.
    /// </summary>
    public static Func<string> GeminiKey { get; set; } = () => "";
    /// <summary>The app's Groq transcriber, with the key from Key.</summary>
    internal static readonly GroqSpeech Groq = new(client, () => Key);
    /// <summary>The app's Gemini transcriber, with the key from GeminiKey.</summary>
    internal static readonly GeminiSpeech Gemini = new(client, () => GeminiKey());
    /// <summary>The provider of a preference id: "gemini" gives Gemini; anything else, Groq.</summary>
    internal static ISpeechProvider Provider(string id) => id == "gemini" ? Gemini : Groq;
    /// <summary>The display name of an id ("Gemini" or "Groq").</summary>
    internal static string Name(string id) => id == "gemini" ? "Gemini" : "Groq";
    /// <summary>Transcribes directly through Groq, with no fallback and no speech gate.</summary>
    public static Task<string> Decode(float[] samples, CancellationToken token, string language = "pt-BR") =>
        Groq.Transcribe(samples, language, token);

    /// <summary>
    /// The single rule for a usable cloud key (save, restore, start): what Send accepts. The effective key is the text trimmed as in
    /// ECMAScript (environment or saved); usable when something Send accepts remains.
    /// </summary>
    internal static string Effective(string? key) => Piloto.Compat.Js.Trim(key ?? "");
    /// <summary>
    /// Usable means a header value that is valid as it is (visible ASCII), so the value checked is exactly the one sent.
    /// </summary>
    internal static bool Usable(string? key) => Effective(key) is { Length: > 0 } k && k.All(c => c is > '\x20' and < '\x7F');
    /// <summary>The wait from the Retry-After header (delta or seconds); null when there is none.</summary>
    internal static TimeSpan? RetryAfter(HttpResponseMessage result) =>
        result.Headers.RetryAfter?.Delta ?? (result.Headers.TryGetValues("retry-after", out var values)
            && double.TryParse(values.FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            ? TimeSpan.FromSeconds(seconds) : null);
}

/// <summary>
/// The order of the cloud transcribers. The chosen one first, then the other one with a usable key, then local Whisper when ready.
/// A long 429 pauses a provider until the time it gave (60 s without one); a 5xx, a network failure or a timeout moves on without a
/// pause; a key error is shown, never hidden by a fallback. The log gets the provider, the audio length, the time and the HTTP
/// code: never the text, never the key.
/// </summary>
internal sealed class SpeechRouter(ISpeechProvider[] clouds, Func<DateTime>? clock = null)
{
    /// <summary>The app's instance (Groq and Gemini), used by VoiceInput and by VoiceService.CloudTranscriber.</summary>
    internal static readonly SpeechRouter Shared = new([CloudSpeech.Groq, CloudSpeech.Gemini]);
    static readonly TimeSpan DefaultPause = TimeSpan.FromSeconds(60), ShortWait = TimeSpan.FromSeconds(5);
    readonly Dictionary<string, DateTime> paused = [];
    DateTime Now => (clock ?? (() => DateTime.UtcNow))();
    /// <summary>
    /// The bar's discreet line ("Groq no limite · usando Gemini"); "" when the chosen provider answered. VoiceService connects it to
    /// CloudNote.
    /// </summary>
    internal Action<string>? Notice;
    /// <summary>Where each request's line goes (DiagnosticLog by default; the tests replace it).</summary>
    internal Action<string> Log = Piloto.Infrastructure.DiagnosticLog.Write;
    /// <summary>How much of a provider's limit pause is left; zero when it is free.</summary>
    internal TimeSpan PausedFor(string id)
    {
        lock (paused) return paused.TryGetValue(id, out var until) && until > Now ? until - Now : TimeSpan.Zero;
    }
    void Pause(string id, TimeSpan wait) { lock (paused) paused[id] = Now + wait; }
    void Record(string id, float[] samples, Stopwatch watch, string code) =>
        Log(string.Format(CultureInfo.InvariantCulture, "voice: {0} · {1:0.0} s of audio · {2} ms · {3}", id, samples.Length / 16000.0,
            watch.ElapsedMilliseconds, code));

    /// <summary>
    /// Transcribes 16 kHz float samples in fallback order: chosen, the other provider with a key, then local (Whisper; null without a
    /// model). Makes HTTP requests off the UI thread; throws SpeechException or the network failure when nothing transcribed.
    /// </summary>
    internal async Task<string> Transcribe(float[] samples, string language, string chosen, Func<float[], CancellationToken,
        Task<string>>? local, CancellationToken token)
    {
        var first = clouds.FirstOrDefault(p => p.Id == chosen) ?? clouds[0];
        var order = new List<ISpeechProvider> { first };
        order.AddRange(clouds.Where(p => p != first && p.Usable(p.Key)));
        var run = new Fallback();
        foreach (var provider in order)
        {
            if (PausedFor(provider.Id) is var left && left > TimeSpan.Zero)
            {
                run.Soonest = run.Soonest is { } s && s < left ? s : left;
                run.Limited.Add(provider.Name);
                if (run.Reason == "") run.Reason = "no limite";
                Log($"voice: {provider.Id} paused by rate limit ({Math.Ceiling(left.TotalSeconds)} s)");
                continue;
            }
            var (answered, text) = await Attempt(provider, first, samples, language, run, token).ConfigureAwait(false);
            if (answered) return text;
        }
        if (local != null)
        {
            var watch = Stopwatch.StartNew();
            var text = await local(samples, token).ConfigureAwait(false);
            Record("whisper-local", samples, watch, "local");
            Notice?.Invoke($"{first.Name} {run.Reason} · usando Whisper local");
            return text;
        }
        throw Exhausted(run, order.Count);
    }

    // What the providers tried so far left: the shortest limit pause, the last failure, why the first choice was skipped
    // and which providers are at their limit.
    sealed class Fallback
    {
        internal TimeSpan? Soonest;
        internal Exception? Last;
        internal string Reason = "";
        internal readonly List<string> Limited = [];
    }

    // One provider: (true, text) when it transcribed (the bar's notice says so when it was not the first choice);
    // (false, "") after a limit, an outage, a network failure or a timeout, recorded in run. A key error, or a request
    // the provider refuses, is rethrown as it is.
    async Task<(bool answered, string text)> Attempt(ISpeechProvider provider, ISpeechProvider first, float[] samples, string language,
        Fallback run, CancellationToken token)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            var text = await provider.Transcribe(samples, language, token).ConfigureAwait(false);
            Record(provider.Id, samples, watch, "HTTP 200");
            Notice?.Invoke(provider == first ? "" : $"{first.Name} {run.Reason} · usando {provider.Name}");
            return (true, text);
        }
        catch (SpeechException e) when (e.Kind == SpeechFailure.Quota)
        {
            Record(provider.Id, samples, watch, "HTTP 429");
            var wait = e.Wait ?? DefaultPause;
            if (e.Wait == null || wait > ShortWait) Pause(provider.Id, wait);
            run.Soonest = run.Soonest is { } s && s < wait ? s : wait;
            run.Limited.Add(provider.Name);
            if (run.Reason == "") run.Reason = "no limite";
            run.Last = e;
        }
        catch (SpeechException e) when (e.Kind == SpeechFailure.Unavailable)
        {
            Record(provider.Id, samples, watch, $"HTTP {e.Status}");
            if (run.Reason == "") run.Reason = "indisponível";
            run.Last = e;
        }
        catch (HttpRequestException e)
        {
            Record(provider.Id, samples, watch, "no connection");
            if (run.Reason == "") run.Reason = "indisponível";
            run.Last = e;
        }
        catch (OperationCanceledException e) when (!token.IsCancellationRequested)
        {
            Record(provider.Id, samples, watch, "timed out");
            if (run.Reason == "") run.Reason = "sem resposta";
            run.Last = e;
        }
        catch (SpeechException e)
        {
            // A key error, or a request the provider refuses: shown as it is.
            Record(provider.Id, samples, watch, e.Status > 0 ? $"HTTP {e.Status}" : "not sent");
            throw;
        }
        return (false, "");
    }

    // Nothing transcribed: every provider at its limit gives one limit message; otherwise the last failure.
    static Exception Exhausted(Fallback run, int providers)
    {
        if (run.Soonest is { } shortest && run.Limited.Count == providers)
        {
            // One provider that just answered 429: its own message.
            if (run.Limited.Count == 1 && run.Last is SpeechException { Kind: SpeechFailure.Quota } own) return own;
            string names = run.Limited.Count > 1 ? $"do {string.Join(" e do ", run.Limited.Distinct())}" : $"do {run.Limited[0]}";
            return new SpeechException($"Limite {names} atingido. Tente de novo em {Math.Ceiling(shortest.TotalSeconds)} s.",
                SpeechFailure.Quota, 429, shortest);
        }
        return run.Last ?? new SpeechException("Transcrição indisponível.", SpeechFailure.Unavailable, 0);
    }
}
