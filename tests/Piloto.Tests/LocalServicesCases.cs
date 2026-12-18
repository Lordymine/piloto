// Local services: null and malformed metadata.
using System.Net;
using System.Text;
using Piloto.Models;
namespace Piloto.Tests;
/// <summary>Null or malformed metadata and transcription errors of the local services.</summary>
internal static partial class Scenarios
{
    sealed class Responder(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(respond(request));
    }
    static LocalServices Ok(string json) =>
        new(new HttpClient(new Responder(_ =>
        new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") })));
    static async Task Rejects(Func<Task> body, string pattern, string name)
    {
        try { await body(); Check(false, name + " accepted"); }
        catch (Exception e) { Check(System.Text.RegularExpressions.Regex.IsMatch(e.Message, pattern), name + ": " + e.Message); }
    }
    static async Task LocalMetadataNull()
    {
        await Rejects(() => Ok("null").StudioModel(default), "MonstarX Studio", "studio null");
        await Rejects(() => Ok("""{"data":"bad"}""").StudioModel(default), "MonstarX Studio", "studio non-array");
        await Rejects(() => Ok("null").VerifyOllama("qwen3-vl:2b", default), "vision support", "ollama null");
        await Rejects(() => Ok("""{"capabilities":"vision"}""").VerifyOllama("qwen3-vl:2b", default), "vision support", "ollama non-array");
    }
    static async Task LocalDiscoverMalformed()
    {
        var result =
            await Ok(
            """{"models":[null,{"name":123},{"name":"qwen3-vl:2b-instruct"},{"name":"remote-tag","remote_host":"https://example.com"}]}""")
            .Discover("ollama", default, false);
        Check(result.Error == "" && result.Models.SequenceEqual(["qwen3-vl:2b-instruct"]), "skips malformed");
        var nonArray = await Ok("""{"models":"bad"}""").Discover("ollama", default, false);
        Check(nonArray.Models.Length == 0 && nonArray.Error.Contains("Install a local vision model"), "non-array: " + nonArray.Error);
    }
    static async Task LocalTranscribeErrors()
    {
        var wav = Convert.FromBase64String("UklGRg==");
        await Rejects(() => Ok("null").Transcribe(wav, "en", default), "Missing local transcript", "null transcript");
        await Rejects(() => Ok("<html>").Transcribe(wav, "en", default), "Local speech recognition failed", "non-JSON");
    }
}
