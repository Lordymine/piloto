// OpenRouter and Chat Completions: request shape, history and duplicate calls.
using System.Text;
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Connection;
using Piloto.Models;
namespace Piloto.Tests;

/// <summary>
/// OpenRouter and Chat Completions: request shape, history and duplicate calls (block "chat completions").
/// </summary>
internal static partial class Scenarios
{
    static async Task Chat()
    {
        var catalog = new JsonArray(
            JsonNode.Parse("""{"id":"c","architecture":{"input_modalities":["image"]},"supported_parameters":["tools"]}"""),
            JsonNode.Parse("""{"id":"d","architecture":{"input_modalities":["image","audio"]},"supported_parameters":["tools"]}"""));
        var routers = await OpenRouterClient.Catalog((url, _, headers, _, redirect, _) =>
        {
            Check(url == OpenRouterClient.ModelsUrl && headers == null, "public OpenRouter catalog");
            return Task.FromResult(new HttpResponseMessage { Content =
                new StringContent(new JsonObject { ["data"] = catalog }.ToJsonString()) });
        });
        Check(routers.Select(m => m.Id).SequenceEqual(Providers.RouterModels(catalog).Select(m => m.Id)),
            "OpenRouter catalog uses routerModels");

        var requests = new List<JsonObject>();
        var responses = new Queue<string>();
        var call =
            """{"choices":[{"finish_reason":"tool_calls","message":{"role":"assistant","tool_calls":[{"id":"id","type":"function","function":{"name":"desktop","arguments":"{\"steps\":[{\"action\":\"press\",\"text\":\"Tab\"}]}"}}]}}]}""";
        const string answer = """{"choices":[{"message":{"role":"assistant","content":"feito"}}]}""";
        var done = new List<string>();
        var errors = new List<string>();
        var acted = new List<Step[]>();
        var cb = new ChatCallbacks
        {
            Model = "google/gemini-4-neon", Preferences = "",
            Frame = () => Task.FromResult<string?>("data:image/jpeg;base64,AA=="),
            Act = (steps, _) => { acted.Add(steps); return Task.FromResult(""); },
            Done = done.Add, Error = errors.Add,
        };
        var session = new OpenRouterClient("dummy", cb, async (url, _, headers, body, redirect, _) =>
        {
            Check(url == OpenRouter.Root + "/chat/completions", "API URL");
            Check(headers?["Authorization"] == "Bearer dummy" && headers["X-Title"] == "Piloto", "API key and app title");
            var json = JsonNode.Parse(await body!.ReadAsStringAsync(CancellationToken.None))!.AsObject();
            Check(json["stream"]!.GetValue<bool>() && (string?)json["reasoning"]!["effort"] == "low", "OpenRouter options");
            Check((string?)json["tools"]![0]!["function"]!["name"] == "desktop", "tool schema");
            requests.Add(json);
            return new HttpResponseMessage { Content = new StringContent(responses.Dequeue(), Encoding.UTF8, "application/json") };
        });
        responses.Enqueue(call); responses.Enqueue(answer);
        await session.Ask("teste");
        Check(acted.Count == 1 && acted[0][0].text == "Tab" && done.SequenceEqual(["feito"]), "action then answer");
        var second = requests[1]["messages"]!.AsArray();
        Check(second[1]!["content"]!.AsArray().Count == 1 && (string?)second[3]!["tool_call_id"] == "id"
            && second[4]!["content"]!.AsArray().Count == 2, "one frame per turn");
        for (int i = 0; i < 6; i++) { responses.Enqueue(answer); await session.Ask("test"); }
        Check(session.History.Count == 8 && requests.Last()["messages"]!.AsArray().Count == 10, "bounded history");
        responses.Enqueue(call); responses.Enqueue(call);
        await session.Ask("test");
        Check(errors.SequenceEqual(["Paused · Duplicate tool request."]), "duplicate rejected");
    }
}
