// Local vision, Ollama and local models, plus the LocalVision cases of early transcription and shortcuts.
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Models;
namespace Piloto.Tests;
/// <summary>
/// Local vision, Ollama and local models, plus the LocalVision cases of early transcription and shortcuts.
/// </summary>
internal static partial class Scenarios
{
    // { ok: true, json: async () => data }: a headerless JSON reply.
    static HttpResponseMessage Ok(object? data) =>
        new() { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(data is JsonNode n ? n.ToJsonString()
        : JsonSerializer.Serialize(data))) };
    static HttpResponseMessage OkNode(string json) => new() { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(json)) };
    static HttpResponseMessage StudioInfo(bool vision = true) =>
        Ok(new JsonObject { ["data"] = new JsonArray(new JsonObject { ["id"] = "Qwen 4+test", ["owned_by"] = "monstarx-studio",
        ["capabilities"] = new JsonObject { ["vision"] = vision } }) });
    static HttpResponseMessage OllamaVision() => OkNode("""{"capabilities":["vision"]}""");
    static async Task<JsonObject> BodyOf(HttpContent? body) => JsonNode.Parse(await body!.ReadAsStringAsync())!.AsObject();
    // fetch() never settles in the same turn: the fake yields first.
    static ChatRequest Fetching(Func<string, HttpMethod, IReadOnlyDictionary<string, string>?, HttpContent?, string, CancellationToken,
        Task<HttpResponseMessage>> respond) =>
        async (url, method, headers, body, redirect, ct) =>
            { await Task.Yield(); return await respond(url, method, headers, body, redirect, ct); };
    // validate() is checked against its own app list only; this keeps installed apps on the test machine out of it.
    static async Task WithoutInstalledApps(Func<Task> body)
    {
        var installed = StepRules.AnyInstalled;
        StepRules.AnyInstalled = _ => false;
        try { await body(); } finally { StepRules.AnyInstalled = installed; }
    }

    sealed record LvSetup(LocalVision Client, List<string> Errors, List<string> Done, List<object> Events);
    static LvSetup LvClient(ChatRequest request, Action<ChatCallbacks>? overrides = null)
    {
        var errors = new List<string>(); var done = new List<string>(); var events = new List<object>();
        var cb = new ChatCallbacks
        {
            Provider = "studio", Model = "Qwen 4+test", Preferences = "",
            Frame = () => Task.FromResult<string?>("data:image/jpeg;base64,YWJj"),
            Act = (_, _) => Task.FromResult(""),
            Done = t => { done.Add(t); events.Add(t); },
            Error = t => { errors.Add(t); events.Add(t); },
        };
        overrides?.Invoke(cb);
        return new(new LocalVision(cb, request), errors, done, events);
    }

    // Local vision
    static Task LvNullJson() => Serial(async () =>
    {
        foreach (var (label, response, expected) in new (string, Func<HttpResponseMessage>, string)[]
        {
            ("null json", () => OkNode("null"), "Missing local model response"),
            ("invalid json", () => OkNode("<html>"), "Invalid local model response"),
        })
        {
            var (client, errors, done, _) = LvClient(
                Fetching((url, _, _, _, _, _) => Task.FromResult(url.EndsWith("/v1/models", StringComparison.Ordinal) ? StudioInfo()
                : response())));
            await client.Ask("describe");
            Check(errors.Count == 1 && errors[0].Contains(expected) && done.Count == 0, label + ": " + string.Join(";", errors));
        }
    });
    static Task LvBadFrames() => Serial(async () =>
    {
        foreach (var bad in new string?[] { null, "", "not-a-data-url" })
        {
            var (client, errors, _, _) = LvClient(Fetching((url, _, _, _, _, _) =>
            {
                if (url.EndsWith("/api/show", StringComparison.Ordinal)) return Task.FromResult(OllamaVision());
                throw new InvalidOperationException("should not call /api/chat without a valid screen image");
            }), cb => { cb.Provider = "ollama"; cb.Model = "qwen3-vl:2b-instruct"; cb.Frame = () => Task.FromResult(bad); });
            await client.Ask("describe");
            Check(errors.Count == 1 && errors[0].Contains("Missing screen image"), "bad frame " + bad);
        }
    });
    static Task LvClosed() => Serial(async () =>
    {
        int requests = 0;
        var (client, errors, _, _) = LvClient(Fetching((_, _, _, _, _, _) => { requests++; return Task.FromResult(StudioInfo()); }));
        client.Close();
        await client.Ask("describe");
        for (int i = 0; i < 20; i++) client.Audio(Enumerable.Repeat((byte)20, 640).ToArray());
        client.Fail("late error");
        Check(requests == 0 && errors.Count == 0, "closed client stays quiet");
    });
    static Task LvRetry() => WithoutInstalledApps(() => Serial(async () =>
    {
        var replies = new Queue<string>(["""{"answer":"","steps":[{"action":"open","text":"YouTube"}]}""",
            """{"answer":"","steps":[{"action":"open","text":"Safari"}]}""", """{"answer":"Opened","steps":[]}"""]);
        var prompts = new List<string?>();
        var acted = new List<Step[]>();
        var (client, errors, done, _) = LvClient(Fetching(async (url, _, _, body, _, _) =>
        {
            if (url.EndsWith("/api/show", StringComparison.Ordinal)) return OllamaVision();
            prompts.Add((string?)(await BodyOf(body))["messages"]!.AsArray()[^1]!["content"]);
            return Ok(new { message = new { content = replies.Dequeue() } });
        }), cb =>
        {
            cb.Provider = "ollama";
            cb.Model = "qwen3-vl:2b-instruct";
            cb.Act = (s, _) => { acted.Add(s); return Task.FromResult(""); };
        });
        await client.Ask("open youtube");
        Check(errors.Count == 0 && done.SequenceEqual(["Opened"]) && acted.Count == 1
            && acted[0].SequenceEqual([new Step("open", "browser")]), "corrected batch: " + string.Join(";", errors));
        Check(prompts[1]?.Contains("rejected those steps before running them: Unsupported app") == true, "names the reason");
    }));
    static Task LvSecondReject() => WithoutInstalledApps(() => Serial(async () =>
    {
        var acted = new List<Step[]>();
        var prompts = new List<string?>();
        var (client, errors, done, _) = LvClient(Fetching(async (url, _, _, body, _, _) =>
        {
            if (url.EndsWith("/api/show", StringComparison.Ordinal)) return OllamaVision();
            prompts.Add((string?)(await BodyOf(body))["messages"]!.AsArray()[^1]!["content"]);
            return Ok(new { message = new { content = """{"answer":"","steps":[{"action":"open","text":"YouTube"}]}""" } });
        }),
            cb =>
            {
                cb.Provider = "ollama";
                cb.Model = "qwen3-vl:2b-instruct";
                cb.Act = (s, _) => { acted.Add(s); return Task.FromResult(""); };
            });
        await client.Ask("open youtube");
        Check(acted.Count == 0 && done.Count == 0 && errors.SequenceEqual(["Unsupported app"]),
            "second rejection stops: " + string.Join(";", errors));
        Check(prompts.Count == 2 && prompts[1]?.Contains("rejected those steps before running them: Unsupported app") == true,
            "one retry with the reason");
    }));

    // Ollama
    sealed record OllamaSetup(LocalVision Client, List<JsonObject> Calls, List<object> Events);
    static OllamaSetup Ollama(List<JsonNode?> replies, Action<ChatCallbacks>? overrides = null)
    {
        var calls = new List<JsonObject>();
        var events = new List<object>();
        string provider = "";
        var cb = new ChatCallbacks
        {
            Model = "test", Preferences = "",
            Done = events.Add,
            Frame = () => Task.FromResult<string?>("data:image/jpeg;base64,abc"),
            Act = (s, _) => { events.Add(s); return Task.FromResult(""); },
            Error = events.Add,
        };
        overrides?.Invoke(cb);
        provider = cb.Provider;
        var client = new LocalVision(cb, Fetching(async (url, _, _, body, redirect, _) =>
        {
            if (url.EndsWith("/api/show", StringComparison.Ordinal)) return OllamaVision();
            if (url.EndsWith("/v1/models", StringComparison.Ordinal)) return OkNode(
                """{"data":[{"id":"test","owned_by":"monstarx-studio"}]}""");
            bool studio = provider == "studio";
            Check(url == (studio ? LocalServices.Endpoint("studio") + "/v1/chat/completions" : "http://127.0.0.1:11434/api/chat")
                && redirect == "error", "chat endpoint");
            calls.Add(await BodyOf(body));
            var content = replies[0]!.ToJsonString();
            replies.RemoveAt(0);
            return studio ? Ok(new { choices = new[] { new { message = new { content } } } }) : Ok(new { message = new { content } });
        }));
        return new(client, calls, events);
    }
    static bool EventsAre(List<object> events, params object[] expected) => events.Count == expected.Length &&
        events.Zip(expected).All(p => p.First is Step[] a && p.Second is Step[] b ? a.SequenceEqual(b) : Equals(p.First, p.Second));
    static Task OllamaLatestFrame() => Serial(async () =>
    {
        var steps = new Step[] { new("scroll", dy: 300) };
        var (client, calls, events) = Ollama([JsonNode.Parse("""{"answer":"","steps":[{"action":"scroll","dy":300}]}"""),
            JsonNode.Parse("""{"answer":"At the next heading","steps":[]}""")]);
        await client.Ask("scroll");
        Check(calls.Count == 2, "two calls");
        var images = calls[1]["messages"]!.AsArray().Where(m => m!["images"] != null).Select(m => m!["images"]!.ToJsonString()).ToArray();
        Check(images.SequenceEqual(["[\"abc\"]"]), "only the latest frame");
        Check(EventsAre(events, steps, "At the next heading") && !client.History.Any(m => m["images"] != null), "events and history");
    });
    static Task OllamaPromptContext() => Serial(async () =>
    {
        var (client, calls, _) = Ollama([JsonNode.Parse("""{"answer":"Done","steps":[]}""")], cb =>
        {
            cb.Provider = "ollama";
            cb.Memory = "fact kept";
            cb.Skills = "skill text";
            cb.Recap = "earlier exchange";
        });
        await client.Ask("anything");
        var system = (string?)calls[0]["messages"]!.AsArray()[0]!["content"];
        Check(system != null && system.Contains("fact kept") && system.Contains("skill text")
            && system.Contains("earlier exchange"), "memory, skills and recap reach the local prompt");
    });

    static Task OllamaHints() => Serial(async () =>
    {
        foreach (var provider in new[] { "ollama", "studio" })
        {
            string[] frames = ["data:image/jpeg;base64,AA==", "data:image/jpeg;base64,AQ=="];
            List<JsonObject>? seen = null;
            var setup = Ollama([JsonNode.Parse("""{"answer":"","steps":[{"action":"scroll","dy":300}]}"""),
                JsonNode.Parse("""{"answer":"Done","steps":[]}""")], cb =>
            {
                cb.Provider = provider;
                cb.Frame = () => Task.FromResult<string?>(frames[seen!.Count]);
                cb.Observe = frame => Task.FromResult(frame == frames[0] ? "first controls" : "updated controls");
            });
            seen = setup.Calls;
            await setup.Client.Ask("read");
            Check(setup.Calls.Count == 2, "two calls " + provider);
            for (int index = 0; index < 2; index++)
            {
                var user = setup.Calls[index]["messages"]!.AsArray()[^1]!;
                var hint = index > 0 ? "updated controls" : "first controls";
                if (provider == "studio") Check((string?)user["content"]![0]!["image_url"]!["url"] == frames[index]
                    && ((string)user["content"]![1]!["text"]!).StartsWith(hint + "\n", StringComparison.Ordinal), "studio hint " + index);
                else Check(user["images"]!.ToJsonString() == "[\"" + frames[index].Split(',')[1] + "\"]"
                    && ((string)user["content"]!).StartsWith(hint + "\n", StringComparison.Ordinal), "ollama hint " + index);
            }
            Check(!setup.Calls[1].ToJsonString().Contains("first controls"), "old hint dropped " + provider);
            Check(setup.Client.History.Count == 2
                && JsonNode.DeepEquals(setup.Client.History[0], JsonNode.Parse("""{"role":"user","content":"read"}"""))
                && JsonNode.DeepEquals(setup.Client.History[1], JsonNode.Parse("""{"role":"assistant","content":"Done"}""")),
                "history " + provider);
            Check(Equals(setup.Events[^1], "Done"), "done " + provider);
        }
    });
    static Task OllamaLateHint() => Serial(async () =>
    {
        var late = new TaskCompletionSource<string>();
        bool observed = false;
        var (client, calls, events) = Ollama([], cb => cb.Observe = _ => { observed = true; return late.Task; });
        var pending = client.Ask("look");
        await Ticks();
        Check(observed, "observing");
        client.Close();
        late.SetResult("late controls");
        await pending;
        Check(calls.Count == 0 && events.Count == 0, "late hint discarded");
    });
    static Task OllamaVoicePoint() => Serial(async () =>
    {
        const string transcript = "Point to the Play button";
        var (client, calls, events) = Ollama([], cb =>
        {
            cb.Frame = () => throw new InvalidOperationException("frame");
            cb.Point = text => Task.FromResult(text == transcript);
        });
        await client.Ask(null, "voice", new SpeechSegmenter.Pending(new CancellationTokenSource(), Task.FromResult<string?>(transcript)));
        Check(calls.Count == 0 && EventsAre(events, "Marked"), "marked without a frame");
    });
    static Task OllamaChinese() => Serial(async () =>
    {
        foreach (var provider in new[] { "ollama", "studio" })
        {
            var click = Ollama([JsonNode.Parse("""{"answer":"","steps":[{"action":"click","x":502,"y":193}]}""")],
                cb => { cb.Provider = provider; cb.Language = "zh-Hant"; });
            await click.Client.Ask("指出静音按钮");
            Check(EventsAre(click.Events, "I couldn’t locate that control."), "no click " + provider);
            var (client, _, events) = Ollama([JsonNode.Parse("[502,193]")], cb => { cb.Provider = provider; cb.Language = "zh-Hant"; });
            await client.Ask("指出靜音按鈕。");
            Check(EventsAre(events, new Step[] { new("label", "靜音按鈕", 502, 193) }, "Marked · 靜音按鈕"), "label only " + provider);
        }
    });
    static Task OllamaThinking() => Serial(async () =>
    {
        var (client, calls, events) = Ollama([JsonNode.Parse("[502,193]"), JsonNode.Parse("""{"answer":"Blue","steps":[]}""")]);
        await client.Ask("point to the Permissions tab");
        await client.Ask("what color is it?");
        Check(calls.Select(c => (bool?)c["think"]).SequenceEqual([false, false]), "thinking off");
        Check(EventsAre(events, new Step[] { new("label", "Permissions tab", 502, 193) }, "Marked · Permissions tab", "Blue"), "events");
    });
    static Task OllamaUnsupported() => Serial(async () =>
    {
        var (client, calls, events) = Ollama([JsonNode.Parse("""{"answer":"","steps":[{"action":"shell"}]}"""),
            JsonNode.Parse("""{"answer":"","steps":[{"action":"shell"}]}""")]);
        await client.Ask("look");
        Check(EventsAre(events, "Unsupported action") && calls.Count == 2, "one retry then the error");
        Check(((string)calls[1]["messages"]!.AsArray()[^1]!["content"]!).Contains(
            "rejected those steps before running them: Unsupported action"), "reason");
    });
    static Task OllamaTakeover() => Serial(async () =>
    {
        var (client, calls, events) = Ollama([]);
        var turn = client.Ask("look");
        client.Interrupt();
        await turn;
        Check(calls.Count == 0 && events.Count == 0, "late result discarded");
    });

    // Local models
    static ChatRequest Setup1(List<string> checkedModels) => Fetching(async (url, _, _, body, redirect, _) =>
    {
        Check(new Uri(url).Host == "127.0.0.1" && redirect == "error", "loopback and no redirect");
        if (url.EndsWith("/health", StringComparison.Ordinal)) return OkNode("""{"status":"ok"}""");
        if (url.EndsWith("/v1/models", StringComparison.Ordinal)) return StudioInfo();
        if (url.EndsWith("/api/tags", StringComparison.Ordinal)) return OkNode(
            """{"models":[{"name":"text"},{"name":"vision:cloud"},{"name":"qwen3-vl:4b-instruct"},{"name":"qwen3-vl:2b-instruct"}]}""");
        Check(url.EndsWith("/api/show", StringComparison.Ordinal), "show");
        var model = (string)(await BodyOf(body))["model"]!;
        checkedModels.Add(model);
        return OkNode(model == "text" ? """{"capabilities":[]}""" : """{"capabilities":["vision"]}""");
    });
    static Task LocalSetupPrefers() => Serial(async () =>
    {
        var checkedModels = new List<string>();
        var result = await LocalServices.With(Setup1(checkedModels)).Suggest(default);
        Check(checkedModels.Count == 3 && !checkedModels.Contains("vision:cloud"), "three checks");
        Check(result == ("qwen3-vl:2b-instruct", "Qwen 4+test", true), "suggestion " + result);
    });
    static Task LocalSetupRemote() => Serial(async () =>
    {
        var result = await LocalServices.With(Fetching(async (url, _, _, body, _, _) =>
        {
            if (url.EndsWith("/v1/models", StringComparison.Ordinal)) return StudioInfo(false);
            if (url.EndsWith("/api/tags", StringComparison.Ordinal)) return OkNode("""{"models":[{"name":"proxy"},{"name":"plain"}]}""");
            if (url.EndsWith("/api/show", StringComparison.Ordinal))
                return OkNode((string?)(await BodyOf(body))["model"] == "proxy"
                    ? """{"capabilities":["vision"],"remote_host":"https://example.org"}""" : """{"capabilities":["completion"]}""");
            throw new HttpRequestException("offline");
        })).Suggest(default);
        Check(result == ("", "", false), "nothing suggested " + result);
    });
    static void LocalEndpoints()
    {
        Check(LocalServices.Endpoint("studio", new Dictionary<string,
            string?> { ["PILOTO_STUDIO_PORT"] = "8181" }) == "http://127.0.0.1:8181", "port override");
        foreach (var port in new[] { "0", "65536", "080", "8080@host", "8443/path" })
        {
            Exception? error = null;
            try
            {
                LocalServices.Endpoint("studio", new Dictionary<string, string?> { ["PILOTO_STUDIO_PORT"] = port });
            }
            catch (Exception e) { error = e; }
            Check(error?.Message.Contains("Invalid local port") == true, "invalid port " + port);
        }
        Exception? unknown = null;
        try { LocalServices.Endpoint("__proto__"); } catch (Exception e) { unknown = e; }
        Check(unknown?.Message.Contains("Unknown local service") == true, "unknown service");
    }
    static Task LocalIdentify() => Serial(async () =>
    {
        LocalServices Replying(string json) => LocalServices.With(Fetching((_, _, _, _, _, _) => Task.FromResult(OkNode(json))));
        await Rejects(() => Replying("""{"data":[{"id":"other"}]}""").StudioModel(default), "MonstarX");
        await Rejects(() => LocalServices.With(Fetching((_, _, _, _, _, _) => Task.FromResult(StudioInfo(false)))).StudioModel(default),
            "10 GB");
        await Rejects(() => LocalServices.With(Fetching((_, _, _, _, _, _) => throw new InvalidOperationException("no request")))
            .VerifyOllama("vision:cloud", default), "installed");
        await Rejects(() => Replying("""{"remote_model":"hosted","capabilities":["vision"]}""").VerifyOllama("alias", default), "cloud");
        await Rejects(() => Replying("""{"capabilities":["tools"]}""").VerifyOllama("text", default), "vision");
        await Rejects(() => Replying("""{"status":"ok","engine":"other"}""").Ready("minicpm", default), "loopback");
        var requests = new List<string>();
        var result = await LocalServices.With(Fetching((url, _, _, _, redirect, _) =>
        {
            requests.Add(url);
            Check(redirect == "error", "no redirect");
            return Task.FromResult(OkNode($$"""{"status":"ok","engine":"comni"}"""));
        })).Discover("minicpm", default);
        Check(requests.SequenceEqual(["http://127.0.0.1:9060/health"]) && result.Speech, "MiniCPM discovery");
    });
    static Task LocalStudioPoint() => Serial(async () =>
    {
        foreach (var content in new[] { "[50,600]", "[(50, 600)]", "[1001,0]", "[2,3] click",
            """{"answer":"","steps":[{"action":"click"}]}""" })
        {
            var events = new List<object>();
            var client = new LocalVision(new ChatCallbacks
            {
                Provider = "studio", Model = "Qwen 4+test", Preferences = "",
                Frame = () => Task.FromResult<string?>("data:image/jpeg;base64,YWJj"),
                Act = (s, _) => { events.Add(s); return Task.FromResult(""); },
                Done = events.Add, Error = events.Add,
            }, Fetching(async (url, _, headers, body, redirect, _) =>
            {
                Check(redirect == "error", "no redirect");
                if (url.EndsWith("/v1/models", StringComparison.Ordinal)) return StudioInfo();
                Check(url == "http://127.0.0.1:8080/v1/chat/completions" && headers?.ContainsKey("Authorization") != true, "studio chat");
                var sent = await BodyOf(body);
                Check((string?)sent["model"] == "Qwen 4+test"
                    && (string?)sent["messages"]![0]!["content"]![0]!["image_url"]!["url"] == "data:image/jpeg;base64,YWJj"
                    && (bool?)sent["chat_template_kwargs"]!["enable_thinking"] == false, "request");
                return Ok(new { choices = new[] { new { message = new { content } } } });
            }));
            await client.Ask("Highlight the Export button");
            if (content.Contains("600")) Check(events.Count == 2 && events[0] is Step[] s
                && s.SequenceEqual([new Step("label", "Export button", 50, 600)]) && Equals(events[1], "Marked · Export button"),
                "label " + content);
            else Check(events.Count == 1 && events[0] is string m && System.Text.RegularExpressions.Regex.IsMatch(m, "position|locate"),
                "rejected " + content + ": " + events[0]);
            client.Close();
        }
    });
    static Task LocalDiscoveryStop() => Serial(async () =>
    {
        foreach (var stop in new[] { true, false })
        {
            var events = new List<object>();
            int frames = 0;
            var client = new LocalVision(new ChatCallbacks
            {
                Provider = "studio", Model = "old", Preferences = "",
                Frame = () => { frames++; return Task.FromResult<string?>(null); },
                Act = (s, _) => { events.Add(s); return Task.FromResult(""); },
                Done = events.Add, Error = events.Add,
            }, Fetching((_, _, _, _, _, _) => Task.FromResult(StudioInfo())));
            var turn = client.Ask("describe");
            if (stop) client.Close();
            await turn;
            Check(frames == 0, "no capture " + stop);
            if (stop) Check(events.Count == 0, "stopped quietly");
            else Check(events[0] is string m && m.Contains("changed"), "model changed");
        }
    });
    static Task LocalSpeechBuiltin() => Serial(async () =>
    {
        var events = new List<object>();
        var requests = new List<string>();
        var client = new LocalVision(new ChatCallbacks
        {
            Provider = "studio", Model = "Qwen 4+test", Preferences = "",
            Frame = () => throw new InvalidOperationException("unexpected frame"),
            Act = (s, _) => { events.Add(s); return Task.FromResult(""); },
            Done = events.Add, Error = events.Add,
        }, Fetching(async (url, _, _, body, redirect, _) =>
        {
            requests.Add(url);
            Check(redirect == "error", "no redirect");
            byte[]? bytes = null;
            if (body is MultipartFormDataContent form)
                foreach (var part in form) if (part.Headers.ContentDisposition?.Name?.Trim('"') == "file") bytes =
                    await part.ReadAsByteArrayAsync(CancellationToken.None);
            Check(bytes != null && Encoding.ASCII.GetString(bytes, 0, 4) == "RIFF" && BitConverter.ToUInt32(bytes, 24) == 16000
                && BitConverter.ToUInt32(bytes, 40) == 10 * 640, "WAV of ten blocks");
            return OkNode("""{"text":" Scroll down. "}""");
        }));
        for (int i = 0; i < 4; i++) client.Audio(Enumerable.Repeat((byte)10, 640).ToArray());
        for (int i = 0; i < 12; i++) client.Audio(new byte[640]);
        await Ticks();
        Check(requests.SequenceEqual(["http://127.0.0.1:8178/inference"]) && events.Count == 0, "early request only");
        client.Audio(new byte[640]);
        await Ticks();
        Check(requests.SequenceEqual(["http://127.0.0.1:8178/inference"]) && events.Count == 2 && events[0] is Step[] s
            && s.SequenceEqual([new Step("scroll", dy: 600)]) && Equals(events[1], "Done · Scroll down"),
            "built-in after the pause: " + string.Join(" | ", events.Select(e => e.ToString())));
        client.Close();
    });

    // LocalVision routes Whisper shortcuts without requesting a screen or a model.
    static Task LvWhisperShortcuts() => Serial(async () =>
    {
        var lines = new Queue<string>(["Scroll down.", "A little more.", "Next tab."]);
        var steps = new List<Step>();
        var whisper = LocalServices.Endpoint("whisper");
        var client = new LocalVision(new ChatCallbacks
        {
            Error = e => throw new InvalidOperationException(e),
            Frame = () => throw new InvalidOperationException("frame"),
            Act = (batch, localOnly) =>
            {
                Check(localOnly && batch.Length == 1, "one local step");
                steps.Add(batch[0]);
                return Task.FromResult("");
            },
        }, Fetching((url, _, _, _, _, _) =>
        {
            Check(url == whisper + "/inference", "only Whisper");
            return Task.FromResult(OkNode(JsonSerializer.Serialize(new { text = lines.Dequeue() })));
        }));
        for (int turn = 0; turn < 3; turn++) await client.Ask(null, Clip, null);
        Check(steps.SequenceEqual([new Step("scroll", dy: 600), new Step("scroll", dy: 200), new Step("press", "ctrl+tab")]),
            "steps " + string.Join(",", steps));
    });
    // The 120 s timer reads as a timeout, and the Studio schema is JSON.stringify text.
    static Task LvTimeoutAndSchema() => Serial(async () =>
    {
        var timeout = LocalVision.RequestTimeout;
        LocalVision.RequestTimeout = TimeSpan.FromMilliseconds(150);
        try
        {
            string? system = null;
            var (client, errors, _, _) = LvClient(Fetching(async (url, _, _, body, _, ct) =>
            {
                if (url.EndsWith("/v1/models", StringComparison.Ordinal)) return StudioInfo();
                system = (string?)(await BodyOf(body))["messages"]![0]!["content"];
                await Task.Delay(Timeout.Infinite, ct);
                throw new InvalidOperationException("unreachable");
            }));
            await client.Ask("describe");
            Check(errors.SequenceEqual(["The operation was aborted due to timeout"]), "the timer expires: " + string.Join(";", errors));
            var schema = JsonNode.Parse(system![(system!.IndexOf("Follow this schema: ", StringComparison.Ordinal)
                + 20)..system.IndexOf(" Preferences: ", StringComparison.Ordinal)])!;
            Check(!system.Contains("\\u") && system.Contains("1–15")
                && JsonNode.DeepEquals(schema["required"], new JsonArray("answer", "steps"))
                && (int?)schema["properties"]!["steps"]!["minItems"] == 0 && (bool?)schema["additionalProperties"] == false, "schema text");
            // Stop during the request stays quiet.
            var stopped = LvClient(Fetching(async (url, _, _, _, _, ct) =>
            {
                if (url.EndsWith("/v1/models", StringComparison.Ordinal)) return StudioInfo();
                await Task.Delay(Timeout.Infinite, ct);
                throw new InvalidOperationException("unreachable");
            }));
            var asking = stopped.Client.Ask("describe");
            await Ticks();
            stopped.Client.Close();
            await asking;
            Check(stopped.Errors.Count == 0, "Stop is quiet");
        }
        finally { LocalVision.RequestTimeout = timeout; }
    });
}