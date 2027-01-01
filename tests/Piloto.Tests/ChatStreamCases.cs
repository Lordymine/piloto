// Chat streams: SSE streaming of the gateways, one block per case.
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Models;
namespace Piloto.Tests;
/// <summary>
/// SSE streaming of the gateways (JSON, tools, UTF-8 and CRLF, refusals, Stop, oversize), one
/// block per case.
/// </summary>
internal static partial class Scenarios
{
    static string SseEvent(object x) => "data: " + JsonSerializer.Serialize(x) + "\n\n";
    static string SseDelta(object part, string? finish = null) =>
        SseEvent(new { choices = new[] { new { index = 0, delta = part, finish_reason = finish } } });
    static object SseTool(object args, string name = "desktop") =>
        new { index = 0, id = "call-1", type = "function", function = new { name, arguments = args } };
    static object SseCalls(params object[] parts) => new { tool_calls = parts };
    static readonly string SseFinish = SseDelta(new { }, "tool_calls");
    static readonly string SseArgs = JsonSerializer.Serialize(new { steps = new[] { new { action = "scroll", dy = 200 } } });
    static HttpResponseMessage SseText(string data)
    {
        var response = new HttpResponseMessage { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(data)) };
        response.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("Text/Event-Stream ; charset=utf-8");
        return response;
    }
    static bool SameJson(JsonNode? a, JsonNode? b) => JsonNode.DeepEquals(a, b);

    static async Task StreamNonStreaming()
    {
        var message = new JsonObject { ["role"] = "assistant", ["content"] = "Hello", ["provider"] = "custom" };
        Check(SameJson(await ChatStream.Read(Json(new { choices = new[] { new { message } } }), default), message), "complete JSON");
        // A headerless mock: no content type at all is still JSON.
        var bare = new HttpResponseMessage { Content =
            new ByteArrayContent(Encoding.UTF8.GetBytes(
            new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = message.DeepClone() }) }.ToJsonString())) };
        Check(SameJson(await ChatStream.Read(bare, default), message), "headerless mock");
        var empty = new HttpResponseMessage { Content = new ByteArrayContent("{}"u8.ToArray()) };
        Check(await ChatStream.Read(empty, default) == null, "no choices is undefined");
    }
    static async Task StreamJsonTools()
    {
        JsonObject Message()
        {
            var tool = JsonSerializer.SerializeToNode(SseTool(SseArgs))!.AsObject();
            tool["extra_content"] = new JsonObject { ["signature"] = "opaque" };
            return new JsonObject { ["role"] = "assistant", ["tool_calls"] = new JsonArray(tool) };
        }
        JsonObject Choice() => new() { ["index"] = 0, ["message"] = Message(), ["finish_reason"] = "tool_calls" };
        foreach (var entry in new[] { Choice(), new JsonObject { ["message"] = Message() } })
            Check(SameJson(await ChatStream.Read(Json(new JsonObject { ["choices"] = new JsonArray(entry) }), default), Message()),
                "metadata preserved");
        JsonObject With(Action<JsonObject> change)
        {
            var c = Choice();
            change(c);
            return new JsonObject { ["choices"] = new JsonArray(c) };
        }
        var results = new List<JsonObject>
        {
            new() { ["choices"] = new JsonArray(Choice(), Choice()) },
            With(c => c["index"] = 1),
            new() { ["error"] = new JsonObject { ["message"] = "private" }, ["choices"] = new JsonArray(Choice()) },
            new() { ["type"] = "error", ["choices"] = new JsonArray(Choice()) },
            With(c => c["error"] = "private"),
            With(c => c["message"]!["error"] = "private"),
            With(c => c["message"]!["function_call"] = new JsonObject()),
            With(c => c["message"]!["refusal"] = "private"),
            With(c => c["message"]!["role"] = "user"),
        };
        foreach (var reason in new[] { "length", "content_filter", "stop", "error", null }) results.Add(
            With(c => c["finish_reason"] = reason));
        foreach (var result in results)
        {
            Exception? rejected = null;
            try { await ChatStream.Read(Json(result), default); }
            catch (Exception e) { rejected = e; }
            Check(rejected?.Message == "The model sent an invalid response.",
                "message: " + rejected?.Message + " for " + result.ToJsonString());
        }
    }
    static async Task StreamTerminal()
    {
        var body = new LiveBody();
        var previews = new List<string>();
        using var response = Sse(body);
        var read = ChatStream.Read(response, default, previews.Add);
        var extra = new { google = new { thought_signature = "signed" } };
        var details = new[] { new { type = "reasoning.encrypted", data = "opaque" } };
        body.Send(": OPENROUTER PROCESSING\n\n" + SseDelta(new { role = "assistant", reasoning_details = details }));
        body.Send(SseDelta(SseCalls(new { index = 0, id = "call-1", type = "function",
            function = new { name = "desk", arguments = SseArgs[..8] }, extra_content = extra })));
        body.Send(SseDelta(SseCalls(new { index = 0, function = new { name = "top", arguments = SseArgs[8..] } })));
        await body.Waiting();
        Check(!read.IsCompleted, "every fragment read, still open");
        body.Send(SseFinish);
        var result = await read.WaitAsync(TimeSpan.FromSeconds(2));
        var expected = JsonNode.Parse(JsonSerializer.Serialize(new
        {
            role = "assistant", content = (string?)null, reasoning_details = details,
            tool_calls = new[] { new { id = "call-1", type = "function", function = new { name = "desktop", arguments = SseArgs },
                extra_content = extra } },
        }));
        Check(SameJson(result, expected), "exact message " + result?.ToJsonString());
        Check(previews.Count == 0 && body.Closed == 1 && !body.Locked, "no previews, reader cancelled and released");
    }
    static async Task StreamCrlf()
    {
        var body = new LiveBody();
        var previews = new List<string>();
        using var response = Sse(body);
        var read = ChatStream.Read(response, default, previews.Add);
        var text = ": keepalive\r\nid: update\r\n" + "data: {\"choices\": [\r\ndata: {\"delta\":{\"content\":\"오늘\"}}]}\r\n\r\n"
            + "data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\" 🌻\"},\"finish_reason\":\"stop\"}]}\r\r";
        Check(Encoding.UTF8.GetBytes(text).Length > text.Length + 4, "raw UTF-8 split across bytes");
        foreach (var b in Encoding.UTF8.GetBytes(text)) body.Send([b]);
        var result = await read.WaitAsync(TimeSpan.FromSeconds(2));
        Check(SameJson(result, new JsonObject { ["role"] = "assistant", ["content"] = "오늘 🌻" }),
            "exact text message " + result?.ToJsonString());
        Check(previews.SequenceEqual(["오늘", "오늘 🌻"]) && body.Closed == 1, "previews and cancel");
    }
    static async Task StreamSameEvent()
    {
        var data = SseEvent(new { choices = Array.Empty<object>(), usage = new { } }) + SseDelta(SseCalls(SseTool(SseArgs)), "tool_calls")
            + "data: [DONE]\n\n";
        var message = await ChatStream.Read(SseText(data), default);
        Check((string?)message?["tool_calls"]?[0]?["function"]?["arguments"] == SseArgs, "final fragment");
    }
    static async Task StreamTwoCalls()
    {
        var first = new { index = 0, id = "call-a", type = "function",
            function = new { name = "desktop", arguments = "{\"steps\":[{\"action\":\"press\",\"text\":\"Tab\"}]}" } };
        var second = new { index = 1, id = "call-b", type = "function",
            function = new { name = "desktop", arguments = "{\"steps\":[{\"action\":\"scroll\",\"dy\":200}]}" } };
        // The fragments of two calls arrive together, identified by index.
        var data = SseDelta(SseCalls(first, second)) + SseFinish + "data: [DONE]\n\n";
        var calls = (await ChatStream.Read(SseText(data), default))?["tool_calls"]!.AsArray();
        Check(calls!.Count == 2 && (string?)calls[0]!["id"] == "call-a" && (string?)calls[1]!["id"] == "call-b", "two calls kept in order");
    }

    static async Task StreamRefusals()
    {
        var pending = SseDelta(SseCalls(SseTool(SseArgs)));
        var tool = SseTool(SseArgs);
        JsonObject ToolWith(Action<JsonObject> change) { var t = JsonSerializer.SerializeToNode(tool)!.AsObject(); change(t); return t; }
        foreach (var data in new[]
        {
            pending, pending + "data: [DONE]\n\n", pending + SseFinish.TrimEnd(),
            pending + SseDelta(new { }, "length"), pending + SseDelta(new { }, "stop"), pending + SseDelta(new { }, "content_filter"),
            pending + SseDelta(new { refusal = "no" }, "tool_calls"), pending + SseDelta(new { error = "private" }, "tool_calls"),
            SseEvent(new { id = "one", choices = new[] { new { delta = SseCalls(tool) } } })
                + SseEvent(new { id = "two", choices = new[] { new { delta = new { }, finish_reason = "tool_calls" } } }),
            pending + SseEvent(new { error = new { message = "private" }, choices = Array.Empty<object>() }) + SseFinish,
            pending + "event: error\ndata: {}\n\n" + SseFinish,
            pending + "data: private\n\n" + SseFinish,
            pending + SseDelta(SseCalls(new { index = 1 })) + SseFinish,
            pending + SseDelta(SseCalls(new { id = "call-2", index = 0 })) + SseFinish,
            SseDelta(SseCalls(tool, tool)) + SseFinish,
            SseDelta(SseCalls(ToolWith(t => t["type"] = "command"))) + SseFinish,
            SseEvent(new { choices = new[] { new { index = 1, delta = SseCalls(tool) } } }) + SseFinish,
            SseEvent(new { choices = new object[] { new { delta = SseCalls(tool) }, new { delta = new { } } } }) + SseFinish,
            SseDelta(SseCalls(SseTool("{\"private\":"))) + SseFinish,
            SseDelta(SseCalls(SseTool("[]"))) + SseFinish,
            SseDelta(SseCalls(SseTool(new { }))) + SseFinish,
            SseDelta(SseCalls(ToolWith(t => t["id"] = ""))) + SseFinish,
            SseDelta(SseCalls(ToolWith(t => t["id"] = "\uFEFF"))) + SseFinish,
            SseDelta(new { content = "Text only" }, "tool_calls"),
        })
        {
            Exception? rejected = null;
            try { await ChatStream.Read(SseText(data), default); }
            catch (Exception e) { rejected = e; }
            Check(rejected != null, "accepted " + data);
            Check(!rejected!.Message.Contains("private"), "redacted: " + rejected.Message);
        }
    }
    static async Task StreamStop()
    {
        foreach (bool waiting in new[] { true, false })
        {
            using var controller = new CancellationTokenSource();
            var body = new LiveBody();
            using var response = Sse(body);
            var read = ChatStream.Read(response, controller.Token, _ => controller.Cancel());
            if (waiting)
            {
                body.Send(SseDelta(SseCalls(SseTool(SseArgs))));
                await body.Waiting();
                Check(!read.IsCompleted, "the unfinished call keeps reading");
                controller.Cancel();
            }
            else body.Send(SseDelta(new { content = "Wait" }) + SseDelta(SseCalls(SseTool(SseArgs)), "tool_calls"));
            try { await read.WaitAsync(TimeSpan.FromSeconds(2)); Check(false, "released after Stop"); }
            catch (OperationCanceledException) { Check(true, "AbortError"); }
            Check(body.Closed == 1, "cancelled once");
        }
    }
    static async Task StreamOversized()
    {
        var body = new LiveBody();
        using var response = Sse(body);
        var read = ChatStream.Read(response, default);
        body.Send("data: " + new string('x', 1024 * 1024));
        try { await read.WaitAsync(TimeSpan.FromSeconds(2)); Check(false, "oversized accepted"); }
        catch (InvalidDataException e) { Check(e.Message.Contains("too large"), "too large"); }
        Check(body.Closed == 1, "cancelled");
    }
    // OpenRouter and Vercel run a finished call before EOF and send a fresh frame.
    static async Task StreamProvider(bool router)
    {
        LiveBody first = new(), next = new();
        bool firstReleased = false;
        var requests = new List<JsonObject>();
        var actions = new List<Step[]>();
        var previews = new List<string>();
        var answers = new List<string>();
        int frames = 0;
        var cb = new ChatCallbacks
        {
            Model = "example", Preferences = "",
            Status = previews.Add,
            Frame = () => Task.FromResult<string?>("screen-" + ++frames),
            Observe = url => Task.FromResult("controls-" + url),
            Act = (steps, _) => { actions.Add(steps); firstReleased = first.Closed == 1 && !first.Locked; return Task.FromResult(""); },
            Done = answers.Add,
            Error = e => throw new InvalidOperationException(e),
        };
        ChatRequest request = async (_, _, _, body, _, _) =>
        {
            requests.Add(JsonNode.Parse(await body!.ReadAsStringAsync(CancellationToken.None))!.AsObject());
            return Sse(requests.Count == 1 ? first : next);
        };
        ChatClient client = router ? new OpenRouterClient("test", cb, request) : new VercelClient("test", cb, request);
        var turn = client.Ask("Show more of this article");
        await first.Waiting();
        first.Send(SseDelta(SseCalls(SseTool(SseArgs))));
        await first.Waiting();
        Check(requests[0]["stream"]?.GetValue<bool>() == true && actions.Count == 0, "streams and waits after reading the call");
        // Neither provider connection ever sends [DONE] or closes on its own.
        first.Send(SseFinish);
        await next.Waiting();
        Check(first.Closed == 1 && firstReleased, "first reader released before the action ran");
        Check(actions.Count == 1 && actions[0].SequenceEqual([new Step("scroll", dy: 200)]), "action before EOF");
        Check(requests.Count == 2 && requests[1]["stream"]?.GetValue<bool>() == true, "second streamed request");
        var messages = requests[1]["messages"]!.AsArray();
        Check((string?)messages[^3]!["tool_calls"]![0]!["function"]!["arguments"] == SseArgs, "arguments preserved");
        Check((string?)messages[^2]!["tool_call_id"] == "call-1", "tool result");
        var content = messages[^1]!["content"]!.AsArray();
        Check((string?)content[^1]!["image_url"]!["url"] == "screen-2" && !messages.ToJsonString().Contains("screen-1"),
            "fresh frame only");
        next.Send(SseDelta(new { content = "All " }));
        await next.Waiting();
        Check(previews.Count > 0 && previews[^1] == "All " && answers.Count == 0, "preview");
        next.Send(SseDelta(new { content = "done" }, "stop"));
        await turn.WaitAsync(TimeSpan.FromSeconds(2));
        Check(next.Closed == 1 && answers.SequenceEqual(["All done"]) && actions.Count == 1, "answer");
    }
}