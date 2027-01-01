// Chat Completions with two tool calls in one reply: both run, each is answered.
using System.Text;
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Models;
using Xunit;
namespace Piloto.Tests;
/// <summary>Several desktop calls in one assistant message.</summary>
public sealed class ChatMultiCallTests
{
    const string TwoCalls = """
        {"choices":[{"finish_reason":"tool_calls","message":{"role":"assistant","tool_calls":[
         {"id":"a","type":"function","function":{"name":"desktop","arguments":"{\"steps\":[{\"action\":\"press\",\"text\":\"Tab\"}]}"}},
         {"id":"b","type":"function","function":{"name":"desktop","arguments":"{\"steps\":[{\"action\":\"scroll\",\"dy\":200}]}"}}]}}]}
        """;
    const string Answer = """{"choices":[{"message":{"role":"assistant","content":"feito"}}]}""";

    /// <summary>Two calls of one reply run in order, each gets a tool message and the turn ends with the answer.</summary>
    [Fact]
    public async Task EveryCallRunsAndIsAnswered()
    {
        var acted = new List<Step[]>();
        var requests = new List<JsonObject>();
        var responses = new Queue<string>([TwoCalls, Answer]);
        var done = new List<string>();
        var cb = new ChatCallbacks
        {
            Model = "google/gemini-4-neon",
            Frame = () => Task.FromResult<string?>("data:image/jpeg;base64,AAAA"),
            Act = (steps, _) => { acted.Add(steps); return Task.FromResult(""); },
            Done = done.Add,
        };
        var session = new OpenRouterClient("dummy", cb, (url, _, headers, body, redirect, _) =>
        {
            requests.Add(JsonNode.Parse(body!.ReadAsStringAsync(TestContext.Current.CancellationToken).Result)!.AsObject());
            return Task.FromResult(new HttpResponseMessage
                { Content = new StringContent(responses.Dequeue(), Encoding.UTF8, "application/json") });
        });
        await session.Ask("teste");
        Assert.Equal(2, acted.Count);
        Assert.Equal("press", acted[0][0].action);
        Assert.Equal("scroll", acted[1][0].action);
        Assert.Equal(new[] { "feito" }, done);
        var messages = requests[1]["messages"]!.AsArray();
        Assert.Equal(new[] { "a", "b" },
            messages.Where(m => (string?)m!["role"] == "tool").Select(m => (string?)m!["tool_call_id"]));
    }
}