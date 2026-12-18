// Codex protocol server: request ids, ignored lines, unsupported requests, close and timeout messages.
using System.Text.Json.Nodes;
using Piloto.Models;
namespace Piloto.Tests;
/// <summary>
/// The Codex protocol server: request ids, ignored lines, unsupported requests, close and timeout
/// messages.
/// </summary>
internal static partial class Scenarios
{
    static async Task CodexProtocolTests()
    {
        var sent = new List<JsonObject>();
        using var server = new CodexServer(line => sent.Add(JsonNode.Parse(line)!.AsObject()));
        var first = server.Request("demo/call");
        Check((int?)sent[^1]["id"] == 1 && (string?)sent[^1]["method"] == "demo/call" && sent[^1]["params"] is JsonObject { Count: 0 },
            "rpc id and empty params");
        foreach (var line in new[] { "null", "123", "[]", "{", """{"id":100,"result":{}}""" }) server.Receive(line);
        Check(!first.IsCompleted, "ignore invalid messages");
        server.Receive("""{"id":1,"result":{"ok":true}}""");
        Check((bool?)(await first)?["ok"] == true, "result");
        var login = server.Account();
        Check((string?)sent[^1]["method"] == "initialize" && (bool?)sent[^1]["params"]?["capabilities"]?["experimentalApi"] == true
            && (string?)sent[^1]["params"]?["clientInfo"]?["name"] == "piloto", "initialize");
        server.Receive("""{"id":2,"result":{}}""");
        await Task.Delay(20);
        Check((string?)sent[^2]["method"] == "initialized" && (string?)sent[^1]["method"] == "account/read"
            && (bool?)sent[^1]["params"]?["refreshToken"] == false, "account read");
        server.Receive("""{"id":3,"result":{"account":{"type":"chatgpt"}}}""");
        Check(await login, "ChatGPT account");
        server.Receive("""{"method":"unknown","id":"x"}""");
        Check((int?)sent[^1]["error"]?["code"] == -32601 && (string?)sent[^1]["id"] == "x", "unsupported request");
        JsonObject? tool = null;
        server.OnEvent = m => tool = m;
        server.Receive("""{"method":"item/tool/call","id":9,"params":{}}""");
        Check(tool != null && (int?)tool["id"] == 9, "tool calls reach the subscription");
        string? error = null;
        server.OnError = m => error = m;
        var last = server.Request("last");
        server.Close("Codex stopped. Update the Codex CLI and retry.");
        try
        {
            await last;
            Check(false, "disconnect");
        }
        catch (IOException e)
        {
            Check(e.Message == "Codex stopped. Update the Codex CLI and retry.", "pending rejected with the close message");
        }
        Check(error == "Codex stopped. Update the Codex CLI and retry.", "onError");
        try
        {
            await server.Request("after");
            Check(false, "closed accepted");
        }
        catch (IOException e) { Check(e.Message == "Codex disconnected.", "closed"); }
        var command = CodexServer.Command(new Dictionary<string, string?> { ["APPDATA"] = @"C:\AppData", ["PATH"] = "" },
            f => f == @"C:\AppData\npm\node_modules\@openai\codex\bin\codex.js");
        Check(command.Program == "node.exe" && command.Args.SequenceEqual([@"C:\AppData\npm\node_modules\@openai\codex\bin\codex.js"]),
            "npm package through Node");
        try { CodexServer.Command(new Dictionary<string, string?> { ["PATH"] = "" }, _ => false); Check(false, "missing CLI"); }
        catch (InvalidOperationException e)
        {
            Check(e.Message == "Install Codex CLI, then reopen Settings and sign in with ChatGPT.", "missing CLI message");
        }
    }
}
