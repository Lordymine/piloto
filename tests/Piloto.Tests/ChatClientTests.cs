// Chat Completions client: null or non-JSON replies, malformed arguments, truncated JSON and a closed client.
using System.Net;
using System.Text;
using System.Text.Json;
using Piloto.Actions;
using Piloto.Models;
namespace Piloto.Tests;
/// <summary>
/// Chat Completions client: null or non-JSON replies, malformed arguments, truncated JSON and a closed client.
/// </summary>
internal static partial class Scenarios
{
    static HttpResponseMessage Body(string text, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(text, Encoding.UTF8, "text/plain") };
    static HttpResponseMessage ToolReply(string args, string? finish = null)
    {
        var choice = new Dictionary<string,
            object?> { ["message"] = new { role = "assistant",
            tool_calls = new[] { new { id = "call-1", type = "function", function = new { name = "desktop", arguments = args } } } } };
        if (finish != null) choice["finish_reason"] = finish;
        return new() { Content = new StringContent(JsonSerializer.Serialize(new { choices = new[] { choice } }), Encoding.UTF8,
            "application/json") };
    }
    static CustomGatewayClient MakeClient(Func<HttpResponseMessage> respond, List<string> errors, out ChatCallbacks cb)
    {
        cb = new ChatCallbacks
        {
            BaseUrl = "http://127.0.0.1:8081/v1", Model = "vision/model", Preferences = "",
            Frame = () => Task.FromResult<string?>("data:image/jpeg;base64,AA=="),
            Act = (_, _) => throw new InvalidOperationException("act"),
            Done = _ => throw new InvalidOperationException("done"),
            Error = errors.Add,
        };
        return new CustomGatewayClient("sample", cb, (_, _, _, _, _, _) => Task.FromResult(respond()));
    }
    static async Task ChatNullJson()
    {
        var errors = new List<string>();
        await MakeClient(() => Body("null"), errors, out _).Ask("What is on screen?");
        await MakeClient(() => Body("<html>proxy error</html>"), errors, out _).Ask("What is on screen?");
        Check(errors.SequenceEqual(["No response from Custom gateway.", "Invalid response from Custom gateway."]),
            "clean provider errors: " + string.Join(" | ", errors));
    }
    static async Task ChatMalformedArgs()
    {
        var errors = new List<string>();
        await MakeClient(() => ToolReply("{truncated"), errors, out _).Ask("Scroll down");
        await MakeClient(() => ToolReply("null"), errors, out _).Ask("Scroll down");
        Check(errors.Count == 2 && errors[0] == "Invalid tool arguments from Custom gateway.",
            "invalid arguments: " + string.Join(" | ", errors));
        Check(errors.Count == 2 && errors[1].Contains("Expected 1–8 actions"), "null steps");
    }
    static async Task ChatTruncated()
    {
        var errors = new List<string>();
        var actions = new List<Step[]>();
        int frames = 0;
        var args = JsonSerializer.Serialize(new { steps = new[] { new { action = "scroll", dy = 90 } } });
        var client = MakeClient(() => ToolReply(args, "length"), errors, out var cb);
        cb.Frame = () => Task.FromResult<string?>("screen-" + ++frames);
        cb.Act = (steps, _) => { actions.Add(steps); return Task.FromResult(""); };
        await client.Ask("Show more of this article");
        Check(actions.Count == 0 && frames == 1, "no dispatch, no follow-up frame");
        Check(errors.SequenceEqual(["The model sent an invalid response."]), "invalid response: " + string.Join(" | ", errors));
    }
    static async Task ChatClosed()
    {
        int requests = 0;
        var errors = new List<string>();
        var client = MakeClient(() =>
        {
            requests++;
            return new() { Content = new StringContent("""{"choices":[{"message":{"content":"ok"}}]}""", Encoding.UTF8, "application/json")
                };
        }, errors, out _);
        client.Close();
        client.Fail("late error");
        await client.Ask("Hello");
        Check(requests == 0 && errors.Count == 0, "closed client stays quiet");
    }
}
