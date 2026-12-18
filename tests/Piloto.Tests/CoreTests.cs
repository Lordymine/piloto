// Core: local commands and batch validation. The Realtime cases live in RealtimeLiveTests.cs.
using System.Text.Json;
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Infrastructure;
using Piloto.Models;
namespace Piloto.Tests;
/// <summary>
/// Local commands (fast path) and malformed batches. The Realtime cases live in RealtimeLiveTests.cs.
/// </summary>
internal static partial class Scenarios
{
    // The batch of FastPath serialized with null fields left out.
    static readonly JsonSerializerOptions IgnoreNulls =
        new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
    static void FastPath()
    {
        Check(StepRules.Local("Open my Calendar", "auto")?.text == "calendar", "open my calendar");
        Check(StepRules.Local("type Hi, Sky!", "auto")?.text == "Hi, Sky!", "literal type");
        Check(StepRules.Local("scroll up 200", "auto")?.dy == -200, "scroll up 200");
        Check(StepRules.Local("open mail and find lunch", "auto") == null, "compound request goes to the model");
        Check(StepRules.Local("open constructor", "auto") == null, "unlisted program");
    }

    static void RejectMalformed()
    {
        var infinite = new JsonObject { ["action"] = "scroll", ["dy"] = JsonValue.Create(double.PositiveInfinity) };
        foreach (var bad in new JsonNode[]
        {
            JsonNode.Parse("""{"action":"shell"}""")!, JsonNode.Parse("""{"action":"open","text":"__proto__"}""")!,
                JsonNode.Parse("""{"action":"move","x":-1,"y":0}""")!,
            JsonNode.Parse("""{"action":"click","x":3}""")!, JsonNode.Parse("""{"action":"box","x":900,"y":30,"w":200,"h":5}""")!,
                JsonNode.Parse("""{"action":"type","text":""}""")!,
            infinite, JsonNode.Parse("""{"action":"record","seconds":60}""")!,
        })
        {
            try
            {
                StepRules.Validate(new JsonArray(new JsonObject { ["action"] = "click" }, bad.DeepClone()));
                Check(false, "accepted " + bad);
            }
            catch (InvalidDataException) { Check(true, "rejected"); }
        }
        var screenshot = StepRules.Local("screenshot", "auto")!;
        var record = StepRules.Local("record 3", "auto")!;
        var batch = JsonSerializer.SerializeToNode(new[] { screenshot, record }, IgnoreNulls);
        Check(StepRules.Validate(batch).Length == 2, "local steps validate");
    }
}
/// <summary>Idiomas: escritas chinesas e tokens de idioma do Whisper.</summary>
internal static partial class Scenarios
{
    static void ChineseScripts()
    {
        var rows = Languages.Phrases().Where(p => p.Id is "zh" or "zh-Hant").ToList();
        Check(rows.Count > 0, "Chinese phrases");
        foreach (var language in new[] { "zh", "zh-Hans", "zh-Hant" })
        {
            foreach (var (_, _, text) in rows)
            {
                Check(StepRules.Local(text + "。 ", language) == StepRules.Local(text, "auto") && StepRules.Local(text, "auto") != null,
                    "script-independent " + text);
                Check(StepRules.Local(text + "再点击", language) == null, "no fragment " + text);
            }
            Check(StepRules.Local("向下碌", language) == null, "Cantonese colloquial");
        }
        Check(StepRules.Local("向下滚动", "ja") == null && StepRules.Local("向下捲動", "yue") == null, "other languages");
        Check(Languages.Examples("zh-Hans").First() == "向下滚动" && Languages.Examples("zh-Hant").First() == "向下捲動", "examples");
    }

    static async Task WhisperTokens()
    {
        foreach (var (id, code) in new[] { ("auto", "auto"), ("fr", "fr"), ("fil", "tl"), ("nb", "no"), ("jv", "jw"), ("zh-Hans", "zh"),
            ("zh-Hant", "zh"), ("pt-BR", "pt"), ("ar", "ar"), ("hi", "hi"), ("ja", "ja"), ("ko", "ko") })
        {
            Check(Languages.Token(id) == code, "token " + id);
            using var mock = new MultipartMock();
            using var http = new HttpClient(mock);
            var text = await new LocalServices(http).Transcribe([1, 2, 3, 4], id, CancellationToken.None);
            Check(text == "電卓を開いて", "keeps original script " + id);
            var form = mock.Form!;
            Check(mock.Method == HttpMethod.Post && form["language"] == code && form["translate"] == "false"
                && mock.FileType == "audio/wav", "multipart " + id);
            if (form.TryGetValue("prompt", out var prompt)) Check(StepRules.Local(prompt, "auto") == null && prompt.Length < 100,
                "hint is not a command " + id);
            else Check(code is not ("ar" or "hi" or "ja" or "ko"), "hint present for " + id);
        }
        Check(Languages.Token("ig") == null && Languages.Token("yue") == null, "unsupported tokens");
        using var none = new MultipartMock();
        using var client = new HttpClient(none);
        try { await new LocalServices(client).Transcribe([], "ig", CancellationToken.None); Check(false, "ig accepted"); }
        catch (InvalidDataException e) { Check(e.Message.Contains("Whisper") && none.Form == null, "no request for ig"); }
    }
    sealed class MultipartMock : HttpMessageHandler
    {
        internal Dictionary<string, string>? Form;
        internal string? FileType;
        internal HttpMethod? Method;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Check(request.RequestUri?.Host == "127.0.0.1", "loopback");
            Method = request.Method;
            Form = [];
            foreach (var part in (MultipartFormDataContent)request.Content!)
            {
                var name = part.Headers.ContentDisposition!.Name!.Trim('"');
                if (name == "file") FileType = part.Headers.ContentType?.MediaType;
                else Form[name] = await part.ReadAsStringAsync(token);
            }
            return new HttpResponseMessage { Content = new StringContent("""{"text":"電卓を開いて。"}""") };
        }
    }
}
