// The base of the cloud transcribers. The request flow is the same in GroqSpeech and GeminiSpeech: key check, 16 kHz WAV, one HTTP request, one wait on a short 429, and the same
// classification of a refusal (quota, key, unavailable). Only the request and the reading of the reply differ.
namespace Piloto.Voice;

/// <summary>
/// A cloud transcription request with its error rules: a missing key never leaves the computer, a 429 with a wait
/// of up to 5 s is waited out once and retried, a longer one is <see cref="SpeechFailure.Quota"/> with its time, a key
/// refusal is <see cref="SpeechFailure.Key"/>, a 5xx is <see cref="SpeechFailure.Unavailable"/>.
/// </summary>
/// <remarks>
/// <para>
/// Lifecycle: stateless; one instance per provider lives as long as the app (<c>CloudSpeech.Groq</c>,
/// <c>CloudSpeech.Gemini</c>). The <see cref="HttpClient"/> (and its 25 s limit) belongs to <c>CloudSpeech</c>;
/// the key is read on each request and never goes to the log. The provider order and each request's log line
/// (provider, audio length, time, HTTP code) belong to <c>SpeechRouter</c>.
/// </para>
/// <para>
/// The derived class supplies its <see cref="Id"/> and its <see cref="Name"/> (the name goes into the quota messages),
/// the missing-key message, builds the request (<see cref="Request"/>) and reads the text
/// (<see cref="Read"/>). It can also read error details from the response (<see cref="ReadsReply"/>,
/// <see cref="ReplyDelay"/>, <see cref="KeyRefused"/>, <see cref="KeyRefusedMessage"/>).
/// </para>
/// </remarks>
internal abstract class CloudSpeechProvider(HttpClient http, Func<string> key) : ISpeechProvider
{
    /// <summary>"groq" or "gemini": the cloudVoice preference.</summary>
    public abstract string Id { get; }

    /// <summary>The name shown to the user ("Groq", "Gemini").</summary>
    public abstract string Name { get; }

    /// <summary>The key in effect now (environment first, then the saved one); never goes to the log.</summary>
    public string Key => key();

    /// <summary>Whether <paramref name="value"/> is a key this provider would send (CloudSpeech.Usable).</summary>
    public bool Usable(string? value) => CloudSpeech.Usable(value);

    /// <summary>Transcribes 16 kHz mono samples with the current <see cref="Key"/>.</summary>
    public Task<string> Transcribe(float[] samples, string language, CancellationToken token) => Send(Key, samples, language, token);

    /// <summary>The error shown when there is no usable key (nothing is sent).</summary>
    protected abstract string MissingKey { get; }

    /// <summary>The request for one clip: <paramref name="wav"/> is the 16 kHz WAV, <paramref name="key"/> the trimmed key.</summary>
    protected abstract HttpRequestMessage Request(string key, byte[] wav, string language);

    /// <summary>The transcription of a successful response (trimmed; empty for silence).</summary>
    protected abstract string Read(string reply);

    /// <summary>
    /// Whether the response is read before looking at the status (Gemini puts the wait of a 429 and the reason of a 400 in it).
    /// Otherwise only a successful response is read.
    /// </summary>
    protected virtual bool ReadsReply => false;

    /// <summary>The wait of a 429 found in the response, when there is no Retry-After header (only with <see cref="ReadsReply"/>).</summary>
    protected virtual TimeSpan? ReplyDelay(string reply) => null;

    /// <summary>Whether a refusal is a key error (401 and 403; <paramref name="reply"/> is null without <see
    /// cref="ReadsReply"/>).</summary>
    protected virtual bool KeyRefused(int status, string? reply) => status is 401 or 403;

    /// <summary>The message of a key error (by default, the same as any other refusal).</summary>
    protected virtual string KeyRefusedMessage(int status) => Refused(status);

    static string Refused(int status) => $"Transcrição recusada ({status}). Verifique a chave, a cota e o acesso ao modelo.";

    async Task<string> Send(string key, float[] samples, string language, CancellationToken token, bool retry = true)
    {
        if (!Usable(key)) throw new SpeechException(MissingKey, SpeechFailure.Other, 0);
        var wav = Audio.Wave(Audio.Pcm(samples), 16000);
        using var req = Request(CloudSpeech.Effective(key), wav, language);
        using var result = await http.SendAsync(req, token);
        int status = (int)result.StatusCode;
        var reply = ReadsReply ? await result.Content.ReadAsStringAsync(token) : null;
        if (status == 429)
        {
            // Rate limit: a short Retry-After is waited once; a longer one is said with its time.
            var wait = CloudSpeech.RetryAfter(result) ?? (reply == null ? null : ReplyDelay(reply));
            if (retry && wait is { } pause && pause <= TimeSpan.FromSeconds(5))
            {
                await Task.Delay(pause, token);
                return await Send(key, samples, language, token, retry: false);
            }
            throw new SpeechException(wait is { } later
                ? $"Limite do {Name} atingido. Tente de novo em {Math.Ceiling(later.TotalSeconds)} s." : $"Limite do {Name} atingido " +
                $"(429). Aguarde um pouco ou verifique a cota da sua chave.", SpeechFailure.Quota, 429, wait);
        }
        if (!result.IsSuccessStatusCode)
        {
            if (KeyRefused(status, reply)) throw new SpeechException(KeyRefusedMessage(status), SpeechFailure.Key, status);
            throw new SpeechException(Refused(status), status >= 500 ? SpeechFailure.Unavailable : SpeechFailure.Other, status);
        }
        return Read(reply ?? await result.Content.ReadAsStringAsync(token));
    }
}
