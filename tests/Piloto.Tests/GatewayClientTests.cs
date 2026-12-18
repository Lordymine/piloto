// Vercel and custom gateway clients.
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Connection;
using Piloto.Models;
namespace Piloto.Tests;
/// <summary>
/// The Vercel and custom gateway clients (catalog, Whisper, built-in commands, Stop,
/// failures, custom provider).
/// </summary>
internal static partial class Scenarios
{
    const string GatewayBase = "https://ai-gateway.vercel.sh/v1";
    const string Clip = "data:audio/wav;base64,YXVkaW8=";
    static HttpResponseMessage JsonReply(object data) =>
        new() { Content = new StringContent(JsonSerializer.Serialize(data), Encoding.UTF8, "application/json") };
    static HttpResponseMessage Reply(object message) => JsonReply(new { choices = new[] { new { message } } });
    static HttpResponseMessage ToolSteps(object steps) =>
        Reply(new { role = "assistant", tool_calls = new[] {
        new { id = "test-call", type = "function",
        function = new { name = "desktop", arguments = JsonSerializer.Serialize(new { steps }) } } } });
    static async Task<string?> FilePart(HttpContent? body)
    {
        if (body is not MultipartFormDataContent form) return null;
        foreach (var part in form)
            if (part.Headers.ContentDisposition?.Name?.Trim('"') == "file") return Encoding.UTF8.GetString(
                await part.ReadAsByteArrayAsync());
        return null;
    }
    static VercelClient VercelBot(ChatRequest request, Action<ChatCallbacks>? overrides = null)
    {
        var cb = new ChatCallbacks
        {
            Model = Providers.Defaults["vercel"], Preferences = "",
            Frame = () => Task.FromResult<string?>("data:image/jpeg;base64,AA=="),
            Act = (_, _) => throw new InvalidOperationException("act"),
            Error = e => throw new InvalidOperationException("error " + e),
            Done = _ => throw new InvalidOperationException("done"),
        };
        overrides?.Invoke(cb);
        return new VercelClient("gateway-only", cb, request);
    }
    static async Task VercelCatalog()
    {
        var model = new JsonObject { ["type"] = "language",
            ["modalities"] = new JsonObject { ["input"] = new JsonArray("text", "image"), ["output"] = new JsonArray("text") },
            ["tags"] = new JsonArray("tool-use") };
        JsonObject M(string id, Action<JsonObject>? change = null)
        {
            var m = (JsonObject)model.DeepClone();
            m["id"] = id;
            change?.Invoke(m);
            return m;
        }
        var list = await VercelClient.GatewayModels((url, method, headers, body, redirect, _) =>
        {
            Check(url == GatewayBase + "/models" && redirect == "error" && headers == null && body == null, "public catalog request");
            var data = new JsonArray(M("a/vision-batch"), M("b/nontool", m => m["supported_parameters"] = new JsonArray()),
                M("c/text", m => m["modalities"] = new JsonObject { ["input"] = new JsonArray("text"),
                    ["output"] = new JsonArray("text") }),
                M("d/vision"), M("a/camera", m => m["supported_parameters"] = new JsonArray("tools")));
            return Task.FromResult(new HttpResponseMessage { Content =
                new StringContent(new JsonObject { ["data"] = data }.ToJsonString()) });
        });
        Check(list.SequenceEqual([new VercelClient.GatewayModel("a/camera"), new VercelClient.GatewayModel("d/vision")]),
            "catalog " + string.Join(",", list.Select(m => m.Id)));
    }
    static async Task VercelWhisper()
    {
        int frames = 0;
        var events = new List<object>();
        var whisper = LocalServices.Endpoint("whisper");
        VercelClient? bot = null;
        bot = VercelBot(async (url, method, headers, body, redirect, _) =>
        {
            Check(redirect == "error", "redirect error");
            if (url == whisper + "/health") return JsonReply(new { status = "ok" });
            if (url == whisper + "/inference")
            {
                Check(headers == null && await FilePart(body) == "audio", "Whisper gets the audio");
                return JsonReply(new { text = "Next page please." });
            }
            Check(url == GatewayBase + "/chat/completions" && headers?["Authorization"] == "Bearer gateway-only", "gateway auth");
            var text = await body!.ReadAsStringAsync(CancellationToken.None);
            Check(!text.Contains("YXVkaW8=") && !text.Contains("input_audio"), "no audio to the gateway");
            var sent = JsonNode.Parse(text)!;
            var messages = sent["messages"]!.AsArray();
            Check((string?)sent["model"] == "google/gemini-4-neon-fast" && (string?)sent["tools"]![0]!["function"]!["name"] == "desktop",
                "model and tool");
            Check((string?)messages[^1]!["content"]![1]!["image_url"]!["url"] == "screen" + frames, "fresh image");
            if (frames == 1)
            {
                Check((string?)messages[^1]!["content"]![0]!["text"] == "Next page please", "transcript");
                return ToolSteps(new[] { new { action = "scroll", dy = 600 } });
            }
            Check((string?)messages[^2]!["tool_call_id"] == "test-call" && !text.Contains("screen1"), "one fresh image after each action");
            return Reply(new { content = "Done" });
        }, cb =>
        {
            cb.Frame = () => Task.FromResult<string?>("screen" + ++frames);
            cb.Act = (steps, _) => { events.Add(steps); return Task.FromResult(""); };
            cb.Done = events.Add;
        });
        Check(bot.Speech.Rate == 16000, "rate");
        await bot.VoiceReady();
        await bot.Ask(null, Clip);
        Check(events.Count == 2 && events[0] is Step[] s && s.SequenceEqual([new Step("scroll", dy: 600)]) && Equals(events[1], "Done"),
            "scroll then Done");
        Check(!JsonSerializer.Serialize(bot.History.Select(h => h.ToJsonString())).Contains("screen"), "history keeps no screen");
    }
    static async Task VercelBuiltIns()
    {
        var events = new List<object>();
        var whisper = LocalServices.Endpoint("whisper");
        await VercelBot((url, _, _, _, redirect, _) =>
        {
            Check(url == whisper + "/inference", "only Whisper is contacted");
            return Task.FromResult(JsonReply(new { text = "Scroll down." }));
        }, cb =>
        {
            cb.Frame = () => throw new InvalidOperationException("frame");
            cb.Act = (steps, local) => { events.Add(steps); events.Add(local); return Task.FromResult(""); };
            cb.Done = _ => { };
        }).Ask(null, Clip);
        Check(events.Count == 2 && events[0] is Step[] s && s.SequenceEqual([new Step("scroll", dy: 600)]) && Equals(events[1], true),
            "local scroll");
    }
    static async Task VercelStop()
    {
        foreach (var voice in new[] { true, false })
        {
            VercelClient? bot = null;
            bool aborted = false;
            int acts = 0, dones = 0, errors = 0, requests = 0;
            bot = VercelBot((_, _, _, _, _, ct) =>
            {
                requests++;
                bot!.Interrupt();
                aborted = ct.IsCancellationRequested;
                return Task.FromResult(voice ? JsonReply(new { text = "Scroll down" })
                    : ToolSteps(new[] { new { action = "scroll", dy = 600 } }));
            }, cb => { cb.Act = (_, _) => { acts++; return Task.FromResult(""); }; cb.Done = _ => dones++; cb.Error = _ => errors++; });
            await bot.Ask(voice ? null : "Go to the end", voice ? Clip : null);
            Check(aborted && requests == 1 && acts == 0 && dones == 0 && errors == 0, "signal aborted, nothing after Stop " + voice);
        }
    }
    static async Task VercelFailures()
    {
        var errors = new List<string>();
        foreach (var status in new[] { 401, 402, 429 })
            await VercelBot((_, _, _, _, _, _) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)),
                cb => cb.Error = errors.Add).Ask("What is this?");
        await VercelBot((_, _, _, _, _, _) => Task.FromResult(ToolSteps(new[] { new { action = "scroll", dy = 9000 } })),
            cb => cb.Error = errors.Add).Ask("Show me more");
        Check(errors.Count == 4 && errors[0].Contains("Vercel AI Gateway API key") && errors[1].Contains("credits")
            && errors[2].Contains("rate limit") && errors[3].Contains("Invalid scroll"),
            "actionable errors: " + string.Join(" | ", errors));
    }
    static async Task VercelCustom()
    {
        var prefs = new JsonObject { ["provider"] = "custom", ["baseUrl"] = "https://gateway.example.com/compatible/v1/",
            ["key"] = "sk-gateway", ["model"] = "vision/model", ["preferences"] = "" };
        var before = new JsonObject { ["gatewaySecret"] = "vercel-secret" };
        var config = Providers.SaveConfig(before, prefs, storage, NoEnv);
        Check(Get(config, "customBaseUrl") == "https://gateway.example.com/compatible/v1"
            && Get(config, "gatewaySecret") == "vercel-secret", "own base URL");
        try
        {
            Providers.SaveConfig(before, With(prefs, new { baseUrl = "file:///tmp/model" }), storage, NoEnv);
            Check(false, "file URL accepted");
        }
        catch (Exception e) { Check(e.Message.Contains("base URL"), "file URL: " + e.Message); }
        var local = Providers.SaveConfig(config, With(prefs, new { baseUrl = "http://127.0.0.1:8081/v1", key = "" }), storage, NoEnv);
        foreach (var saved in new[] { config, local })
        {
            var endpoint = Get(saved, "customBaseUrl") + "/chat/completions";
            var answers = new List<string>();
            var cb = new ChatCallbacks
            {
                Model = (string)saved["models"]!["custom"]!, BaseUrl = Get(saved, "customBaseUrl"), Preferences = "",
                Frame = () => Task.FromResult<string?>("data:image/jpeg;base64,AA=="),
                Act = (_, _) => throw new InvalidOperationException("act"), Error = e => throw new InvalidOperationException(e),
                    Done = answers.Add,
            };
            var bot = new CustomGatewayClient(Providers.ReadKey("custom", saved, storage, NoEnv) ?? "", cb,
                async (url, _, headers, body, redirect, _) =>
            {
                Check(url == endpoint && redirect == "error", "endpoint " + url);
                headers!.TryGetValue("Authorization", out var auth);
                Check(auth == (saved == config ? "Bearer sk-gateway" : null), "optional key");
                var sent = JsonNode.Parse(await body!.ReadAsStringAsync(CancellationToken.None))!;
                Check((string?)sent["model"] == "vision/model"
                    && (string?)sent["messages"]!.AsArray()[^1]!["content"]![1]!["type"] == "image_url"
                    && (string?)sent["tools"]![0]!["function"]!["name"] == "desktop", "request");
                return Reply(new { content = "Custom model response" });
            });
            await bot.Ask("What is on my screen?");
            Check(answers.SequenceEqual(["Custom model response"]), "answer");
        }
    }
    // A tiny HTTP/1.1 server on 127.0.0.1.
    static async Task<(string Path, string? Auth, string Body, Stream Stream)> ReadHttp(System.Net.Sockets.TcpClient client)
    {
        var stream = client.GetStream();
        var head = new List<byte>();
        var one = new byte[1];
        while (!(head.Count >= 4 && head[^4] == 13 && head[^3] == 10 && head[^2] == 13 && head[^1] == 10))
            if (await stream.ReadAsync(one) == 0) break; else head.Add(one[0]);
        var lines = Encoding.ASCII.GetString(head.ToArray()).Split("\r\n");
        var path = lines[0].Split(' ')[1];
        string? Header(string name) => lines.Skip(1).Where(l => l.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase))
            .Select(l => l[(name.Length + 1)..].Trim()).FirstOrDefault();
        var length = int.Parse(Header("Content-Length") ?? "0", System.Globalization.CultureInfo.InvariantCulture);
        var body = new byte[length];
        for (int read = 0; read < length;) read += await stream.ReadAsync(body.AsMemory(read));
        return (path, Header("Authorization"), Encoding.UTF8.GetString(body), stream);
    }
    static async Task LocalGatewayServer()
    {
        var requests = new List<(string Path, string? Auth, JsonNode Body)>();
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var origin = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
        using var stop = new CancellationTokenSource();
        var serving = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                System.Net.Sockets.TcpClient client;
                try { client = await listener.AcceptTcpClientAsync(stop.Token); } catch (Exception) { return; }
                using (client)
                {
                    var (path, auth, text, stream) = await ReadHttp(client);
                    lock (requests) requests.Add((path, auth, JsonNode.Parse(text)!));
                    string response;
                    if (path == "/redirect/chat/completions") response =
                        "HTTP/1.1 307 Temporary Redirect\r\nLocation: /unexpected\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                    else
                    {
                        object message = requests.Count == 1
                            ? new { role = "assistant", tool_calls = new[] {
                                new { id = "move", type = "function",
                                function = new { name = "desktop", arguments = JsonSerializer.Serialize(
                                new { steps = new[] { new { action = "scroll", dy = 90 } } }) } } } }
                            : new { role = "assistant", content = "Done" };
                        var json = JsonSerializer.Serialize(new { choices = new[] { new { message } } });
                        response = $"HTTP/1.1 200 OK\r\nContent-Length: {Encoding.UTF8.GetByteCount(json)}\r\nConnection: " +
                            $"close\r\n\r\n{json}";
                    }
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(response));
                }
            }
        });
        var events = new List<object>();
        int frames = 0;
        var whisper = LocalServices.Endpoint("whisper");
        CustomGatewayClient Client(string baseUrl) => new("sample", new ChatCallbacks
        {
            BaseUrl = baseUrl, Model = "@org/vision+local", Preferences = "",
            Frame = () => Task.FromResult<string?>("image-" + ++frames),
            Act = (steps, _) => { events.Add(steps); return Task.FromResult(""); },
            Done = events.Add, Error = e => events.Add(new KeyValuePair<string, string>("error", e)),
        }, async (url, method, headers, body, redirect, ct) =>
        {
            if (url == whisper + "/inference")
            {
                Check(headers == null && await FilePart(body) == "audio", "Whisper request");
                return JsonReply(new { text = "Next page please." });
            }
            Check(new Uri(url).GetLeftPart(UriPartial.Authority) == origin, "origin " + url);
            return await ChatRequests.Fetch(url, method, headers, body, redirect, ct);
        });
        try
        {
            await Client(origin + "/v1/").Ask(null, Clip);
            Check(events.Count == 2 && events[0] is Step[] s && s.SequenceEqual([new Step("scroll", dy: 90)]) && Equals(events[1], "Done"),
                "scroll then Done");
            Check(requests.Count == 2, "two requests");
            for (int i = 0; i < 2; i++)
            {
                var (path, auth, body) = requests[i];
                Check(path == "/v1/chat/completions" && auth == "Bearer sample" && (string?)body["model"] == "@org/vision+local"
                    && (string?)body["tools"]![0]!["function"]!["name"] == "desktop", "request " + i);
                Check((string?)body["messages"]!.AsArray()[^1]!["content"]![1]!["image_url"]!["url"] == "image-" + (i + 1), "image " + i);
                Check(!System.Text.RegularExpressions.Regex.IsMatch(body.ToJsonString(), "input_audio|YXVkaW8="), "no audio " + i);
            }
            Check((string?)requests[0].Body["messages"]!.AsArray()[^1]!["content"]![0]!["text"] == "Next page please", "transcript");
            Check((string?)requests[1].Body["messages"]!.AsArray()[^2]!["tool_call_id"] == "move", "tool result");
            await Client(origin + "/redirect").Ask("What is on screen?");
            Check(events[^1] is KeyValuePair<string, string> { Key: "error", Value.Length: > 0 }, "redirect fails with a message");
            Check(requests.Count == 3 && requests[^1].Path == "/redirect/chat/completions", "redirect not followed");
        }
        finally
        {
            stop.Cancel();
            listener.Stop();
            await serving;
        }
    }
}
/// <summary>A Vercel roteia atalhos do Whisper sem pedir tela nem modelo.</summary>
internal static partial class Scenarios
{
    // Vercel routes Whisper shortcuts without requesting a screen or a model.
    static async Task VercelWhisperShortcuts()
    {
        var lines = new Queue<string>(["Scroll down.", "A little more.", "Next tab."]);
        var steps = new List<Step>();
        var whisper = LocalServices.Endpoint("whisper");
        var client = new VercelClient("", new ChatCallbacks
        {
            Error = e => throw new InvalidOperationException(e),
            Frame = () => throw new InvalidOperationException("frame"),
            Act = (batch, localOnly) =>
            {
                Check(localOnly && batch.Length == 1, "one local step");
                steps.Add(batch[0]);
                return Task.FromResult("");
            },
        }, (url, _, _, _, redirect, _) =>
        {
            Check(url == whisper + "/inference", "only Whisper");
            return Task.FromResult(JsonReply(new { text = lines.Dequeue() }));
        });
        for (int turn = 0; turn < 3; turn++) await client.Ask(null, Clip);
        Check(steps.SequenceEqual([new Step("scroll", dy: 600), new Step("scroll", dy: 200), new Step("press", "ctrl+tab")]),
            "steps " + string.Join(",", steps));
    }
}
