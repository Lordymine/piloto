// The fake cloud transcription servers and the --mock self-check, kept out of the app.
// Used by the scenarios (CloudSpeechCases.cs) and by Piloto.DesktopTests --mock.
using System.Globalization;
using Piloto.Voice;
namespace Piloto.Tests;
/// <summary>
/// Fake cloud transcription servers and the --mock self-check, outside the app. Used by CloudSpeechCases.cs,
/// Xunit/HierarchyTests.cs and the --mock of Piloto.DesktopTests.
/// </summary>
internal static class CloudSpeechFakes
{
    /// <summary>A scripted server: every request is checked by the test and answered by the given function.</summary>
    internal sealed class Fake(Func<HttpRequestMessage, string, HttpResponseMessage> answer) : HttpMessageHandler
    {
        /// <summary>How many requests reached the fake server.</summary>
        internal int Calls;
        /// <summary>Counts the request, reads the body and returns the response of the test's function.</summary>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(token);
            return answer(request, body);
        }
    }
    /// <summary>Builds a response with the given status and body and, if asked, the Retry-After header in seconds.</summary>
    internal static HttpResponseMessage Reply(int status, string body, double? retryAfter = null)
    {
        var reply = new HttpResponseMessage((System.Net.HttpStatusCode)status) { Content = new StringContent(body) };
        if (retryAfter is double s) reply.Headers.TryAddWithoutValidation("Retry-After", s.ToString(CultureInfo.InvariantCulture));
        return reply;
    }
    /// <summary>
    /// --mock: the two providers against fake servers and a fallback from Groq to Gemini; true when all three pass.
    /// </summary>
    public static async Task<bool> Check()
    {
        using var groqHttp = new HttpClient(new Fake((request, body) =>
            request.RequestUri?.AbsoluteUri != "https://api.groq.com/openai/v1/audio/transcriptions" || !body.Contains("RIFF")
                || !body.Contains("whisper-large-v3") || request.Headers.Authorization?.Parameter != "dummy"
                ? throw new InvalidDataException("Invalid format.") : Reply(200, "{\"text\":\"Piloto, abra a calculadora.\"}")));
        var groq = new GroqSpeech(groqHttp, () => "dummy");
        bool groqOk = Piloto.Voice.VoiceService.Intent(
            await groq.Transcribe(new float[16000], "pt-BR", CancellationToken.None)) == "abra a calculadora";
        using var geminiHttp = new HttpClient(new Fake((request, body) =>
            request.RequestUri?.AbsoluteUri != GeminiSpeech.Endpoint || !request.Headers.TryGetValues("x-goog-api-key", out var k)
                || k.Single() != "dummy-gemini"
                || !body.Contains("\"gemini-transcribe-1\"") || !body.Contains("\"pt-BR\"") || !body.Contains("UklGR")
                    || !body.Contains("\"audio/wav\"")
                ? throw new InvalidDataException("Invalid format.")
                : Reply(200,
                    "{\"status\":\"completed\",\"steps\":[{\"content\":[{\"text\":\"Piloto, abra a " +
                    "calculadora.\",\"type\":\"text\"}],\"type\":\"model_output\"}]}")));
        var gemini = new GeminiSpeech(geminiHttp, () => "dummy-gemini");
        bool geminiOk = Piloto.Voice.VoiceService.Intent(
            await gemini.Transcribe(new float[16000], "pt-BR", CancellationToken.None)) == "abra a calculadora";
        using var limited = new HttpClient(new Fake((_, _) => Reply(429, "{}", 864)));
        var router = new SpeechRouter([new GroqSpeech(limited, () => "dummy"), gemini]) { Log = _ => { } };
        string? notice = null; router.Notice = n => notice = n;
        bool fallbackOk = Piloto.Voice.VoiceService.Intent(await router.Transcribe(new float[16000], "pt-BR", "groq", null,
            CancellationToken.None)) == "abra a calculadora"
            && notice == "Groq no limite · usando Gemini" && router.PausedFor("groq") > TimeSpan.FromSeconds(800);
        Console.WriteLine($"Groq {(groqOk ? "OK" : "FAIL")} • Gemini {(geminiOk ? "OK" : "FAIL")} • "
            + $"fallback {(fallbackOk ? "OK" : "FAIL")}");
        return groqOk && geminiOk && fallbackOk;
    }
}
