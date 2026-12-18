using System.Text.Json.Nodes;
using Piloto.Connection;
using Piloto.Infrastructure;
using Piloto.Models;
using Piloto.Compat;
namespace Piloto.Tests;
/// <summary>
/// The Scenarios part with the --vision-probe tool: asks the user's custom connection (preferences and key, read-only) the color of a
/// synthetic square. Sends no screen content; shows whether the configured model sees images.
/// </summary>
internal static partial class Scenarios
{
    /// <summary>
    /// Sends the synthetic image to the custom connection's /chat/completions (PILOTO_PROBE_MODEL switches the model without touching the
    /// preferences). Returns 0 if the answer says red, 2 with an incomplete connection, 3 otherwise.
    /// </summary>
    internal static async Task<int> VisionProbe()
    {
        var config = new Preferences().Load();
        var env = Providers.ProcessEnv();
        string? key = Providers.ReadKey("custom", config, new WindowsKeyStore(), env);
        string baseUrl = LocalServices.Text(config["customBaseUrl"]) ?? "";
        // PILOTO_PROBE_MODEL: probe another model of the same connection without changing the user's settings.
        string model = Environment.GetEnvironmentVariable("PILOTO_PROBE_MODEL")
            ?? LocalServices.Text((config["models"] as JsonObject)?["custom"]) ?? "";
        if (string.IsNullOrEmpty(key) || baseUrl.Length == 0 || model.Length == 0)
        {
            Console.WriteLine("Custom connection incomplete.");
            return 2;
        }
        using var bmp = new Bitmap(256, 256);
        using (var g = Graphics.FromImage(bmp)) { g.Clear(Color.White); g.FillRectangle(Brushes.Red, 64, 64, 128, 128); }
        var body = new JsonObject
        {
            ["model"] = model,
            ["messages"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["content"] = new JsonArray(
                    new JsonObject { ["type"] = "text", ["text"] = "What color is the square in the image? Answer with one English word." },
                    new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = Capture.JpegDataUrl(bmp) } }),
            }),
        };
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        using var request = new HttpRequestMessage(HttpMethod.Post,
            baseUrl.TrimEnd('/') + "/chat/completions") { Content =
            new StringContent(Js.Stringify(body), System.Text.Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var response = await http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        Console.WriteLine($"model={model} status={(int)response.StatusCode} time={clock.ElapsedMilliseconds} ms");
        Console.WriteLine(text.Length > 400 ? text[..400] : text);
        return response.IsSuccessStatusCode && text.Contains("red", StringComparison.OrdinalIgnoreCase) ? 0 : 3;
    }
}
