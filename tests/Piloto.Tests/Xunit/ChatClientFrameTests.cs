// The Chat Completions turn: a repeated screenshot is announced to the model instead of looking like a new one.
using System.Text;
using System.Text.Json.Nodes;
using Piloto.Models;
using Xunit;
namespace Piloto.Tests;
/// <summary>The per-round frame hint of ChatClient.</summary>
public sealed class ChatClientFrameTests
{
    /// <summary>After a tool call, an unchanged screenshot adds the note and keeps the image.</summary>
    [Fact]
    public async Task AnUnchangedFrameIsAnnounced()
    {
        var requests = new List<JsonObject>();
        var responses = new Queue<string>();
        var call = """{"choices":[{"finish_reason":"tool_calls","message":{"role":"assistant","tool_calls":[{"id":"id","type":"function","function":{"name":"desktop","arguments":"{\"steps\":[{\"action\":\"press\",\"text\":\"Tab\"}]}"}}]}}]}""";
        const string answer = """{"choices":[{"message":{"role":"assistant","content":"feito"}}]}""";
        var cb = new ChatCallbacks
        {
            Model = "google/gemini-4-neon",
            Frame = () => Task.FromResult<string?>("data:image/jpeg;base64,AAAA"),
            Act = (_, _) => Task.FromResult(""),
        };
        var session = new OpenRouterClient("dummy", cb, (url, _, headers, body, redirect, _) =>
        {
            requests.Add(JsonNode.Parse(body!.ReadAsStringAsync(CancellationToken.None).Result)!.AsObject());
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent(responses.Dequeue(), Encoding.UTF8, "application/json") });
        });
        responses.Enqueue(call);
        responses.Enqueue(answer);
        await session.Ask("teste");
        var last = requests[1]["messages"]!.AsArray()[^1]!["content"]!.AsArray();
        Assert.Contains(last, part => ((string?)part!["text"])?.Contains("The screen did not change") == true);
        Assert.Single(last, part => (string?)part!["type"] == "image_url");
    }

    /// <summary>An invalid batch goes back to the model as a correction, not as an error.</summary>
    [Fact]
    public async Task AnInvalidBatchGoesBackToTheModel()
    {
        var requests = new List<JsonObject>();
        var responses = new Queue<string>();
        var errors = new List<string>();
        var acted = 0;
        var cb = new ChatCallbacks
        {
            Model = "google/gemini-4-neon",
            Frame = () => Task.FromResult<string?>("data:image/jpeg;base64,AAAA"),
            Act = (_, _) => { acted++; return Task.FromResult(""); },
            Error = errors.Add,
        };
        var session = new OpenRouterClient("dummy", cb, (url, _, headers, body, redirect, _) =>
        {
            requests.Add(JsonNode.Parse(body!.ReadAsStringAsync(CancellationToken.None).Result)!.AsObject());
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent(responses.Dequeue(), Encoding.UTF8, "application/json") });
        });
        responses.Enqueue(Reply("bad", "fly"));
        responses.Enqueue(Reply("id", "press"));
        responses.Enqueue(Answer());
        await session.Ask("teste");
        Assert.Empty(errors);
        Assert.Equal(1, acted);
        Assert.Contains("This batch was not run", requests[1].ToJsonString());
    }

    /// <summary>A tool that cannot change the screen (fetch) does not capture again in the next round.</summary>
    [Fact]
    public async Task AQuietToolDoesNotCaptureAgain()
    {
        var responses = new Queue<string>();
        int frames = 0;
        var cb = new ChatCallbacks
        {
            Model = "google/gemini-4-neon",
            Frame = () => { frames++; return Task.FromResult<string?>("data:image/jpeg;base64,AAAA"); },
            Act = (_, _) => Task.FromResult(""),
        };
        var session = new OpenRouterClient("dummy", cb, (url, _, headers, body, redirect, _) =>
            Task.FromResult(new HttpResponseMessage { Content = new StringContent(responses.Dequeue(), Encoding.UTF8, "application/json") }));
        responses.Enqueue(Reply("id", "fetch", "https://example.com"));
        responses.Enqueue(Answer());
        await session.Ask("teste");
        Assert.Equal(1, frames);
    }

    // A tool-call reply of the desktop tool, and a final text answer.
    static string Reply(string id, string action, string text = "Tab") => new JsonObject
    {
        ["choices"] = new JsonArray(new JsonObject
        {
            ["finish_reason"] = "tool_calls",
            ["message"] = new JsonObject
            {
                ["role"] = "assistant",
                ["tool_calls"] = new JsonArray(new JsonObject
                {
                    ["id"] = id, ["type"] = "function",
                    ["function"] = new JsonObject
                    {
                        ["name"] = "desktop",
                        ["arguments"] = new JsonObject { ["steps"] = new JsonArray(new JsonObject { ["action"] = action, ["text"] = text }) }.ToJsonString(),
                    },
                }),
            },
        }),
    }.ToJsonString();
    static string Answer() => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = "feito" } }) }.ToJsonString();
}