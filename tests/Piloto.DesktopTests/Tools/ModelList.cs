using System.Text.Json.Nodes;
using Piloto.Connection;
using Piloto.Infrastructure;
using Piloto.Models;
using Piloto.Compat;
namespace Piloto.Tests;
/// <summary>
/// The Scenarios part with the --models tool: lists the model ids of the user's own custom connection (read-only; prints only
/// ids).
/// </summary>
internal static partial class Scenarios
{
    /// <summary>
    /// Reads the user's preferences and key, calls GET /models on the custom connection and prints the status and the ids. Returns 2 with
    /// an incomplete connection, 3 if the response isn't a success, otherwise 0.
    /// </summary>
    internal static async Task<int> ModelList()
    {
        var config = new Preferences().Load();
        string? key = Providers.ReadKey("custom", config, new WindowsKeyStore(), Providers.ProcessEnv());
        string baseUrl = LocalServices.Text(config["customBaseUrl"]) ?? "";
        if (string.IsNullOrEmpty(key) || baseUrl.Length == 0) { Console.WriteLine("Custom connection incomplete."); return 2; }
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        using var request = new HttpRequestMessage(HttpMethod.Get, baseUrl.TrimEnd('/') + "/models");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
        using var response = await http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        Console.WriteLine("status=" + (int)response.StatusCode);
        if (Js.Parse(text) is JsonObject o && o["data"] is JsonArray data)
            foreach (var m in data) Console.WriteLine((m as JsonObject)?["id"]?.ToString());
        else Console.WriteLine(text.Length > 300 ? text[..300] : text);
        return response.IsSuccessStatusCode ? 0 : 3;
    }
}
