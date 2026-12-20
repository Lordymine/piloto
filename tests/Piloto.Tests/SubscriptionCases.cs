// Subscription and Codex protocol: the ChatGPT client over a mock Codex transport.
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Models;
namespace Piloto.Tests;
/// <summary>
/// Subscription and Codex protocol: the ChatGPT client over a fake Codex transport.
/// </summary>
internal static partial class Scenarios
{
    /// <summary>
    /// Fake Codex transport: records requests and messages and answers model/list, thread/start and turn/start. Subclasses change the
    /// account; Piloto.DesktopTests (LiveUiTests) derives from it too.
    /// </summary>
    internal class MockCodex : ICodexTransport
    {
        /// <summary>The requests (method and p) and messages the client sent, in order.</summary>
        public readonly List<JsonObject> Messages = [];
        /// <summary>The ids returned by thread/start and turn/start.</summary>
        public string Thread = "test", TurnId = "turn";
        /// <summary>Adjusts the model/list response before returning it (for example, image only or with a fast tier).</summary>
        public Action<JsonObject>? ModelList;
        /// <summary>Whether there is a ChatGPT account; true by default.</summary>
        public virtual Task<bool> Account() => Task.FromResult(true);
        /// <summary>Records the request in Messages and returns the method's scripted response (null for the others).</summary>
        public virtual Task<JsonNode?> Request(string method, object? parameters = null)
        {
            Messages.Add(new JsonObject { ["method"] = method, ["p"] = parameters == null ? null : parameters as JsonNode
                ?? JsonSerializer.SerializeToNode(parameters) });
            JsonNode? result = method switch
            {
                "model/list" => new JsonObject { ["data"] =
                    new JsonArray(new JsonObject { ["model"] = "mock", ["inputModalities"] = new JsonArray("audio", "image") }) },
                "thread/start" => new JsonObject { ["thread"] = new JsonObject { ["id"] = Thread } },
                "turn/start" => new JsonObject { ["turn"] = new JsonObject { ["id"] = TurnId } },
                _ => null,
            };
            if (method == "model/list") ModelList?.Invoke((JsonObject)result!);
            return Task.FromResult(result);
        }
        /// <summary>Records the message in Messages.</summary>
        public void Send(object message) => Messages.Add(message as JsonObject ?? JsonSerializer.SerializeToNode(message)!.AsObject());
        /// <summary>Does nothing: the fake transport has no process.</summary>
        public void Close(string? message = null) { }
        /// <summary>The error callback installed by the client; the blocks don't raise it.</summary>
        public Action<string>? OnError { get; set; }
        /// <summary>The event callback installed by the client; the blocks don't raise it.</summary>
        public Action<JsonObject>? OnEvent { get; set; }
    }
    sealed class NoAccount : MockCodex { public override Task<bool> Account() => Task.FromResult(false); }
    // A server that no longer has the kept thread.
    sealed class NoResume : MockCodex
    {
        public override Task<JsonNode?> Request(string method, object? parameters = null) =>
            method == "thread/resume"
                ? Task.FromException<JsonNode?>(new System.IO.IOException("no such thread"))
                : base.Request(method, parameters);
    }
    static MockCodex VisionOnly() => new() { ModelList = r => r["data"]![0]!["inputModalities"] = new JsonArray("image") };
    static MockCodex Fast() => new() { ModelList = r => r["data"]![0]!["serviceTiers"] =
        new JsonArray(new JsonObject { ["id"] = "priority", ["name"] = "Fast" }) };

    sealed record Bot(Subscription Client, MockCodex Server, List<object> Events, ChatCallbacks Callbacks);
    static Bot SubClient(MockCodex? transport = null, Action<ChatCallbacks>? overrides = null)
    {
        var server = transport ?? new MockCodex();
        var events = new List<object>();
        var cb = new ChatCallbacks
        {
            Preferences = "",
            Frame = () => { events.Add("frame"); return Task.FromResult<string?>("sample"); },
            Act = (steps, _) => { events.Add(steps); return Task.FromResult(""); },
            Done = events.Add,
            Error = events.Add,
        };
        overrides?.Invoke(cb);
        return new(new Subscription(cb, () => server), server, events, cb);
    }
    static JsonObject ToolCall(int id = 1, JsonNode? steps = null) => new()
    {
        ["id"] = id,
        ["method"] = "item/tool/call",
        ["params"] = new JsonObject
        {
            ["threadId"] = "test", ["turnId"] = "turn", ["tool"] = "desktop",
            ["arguments"] = new JsonObject { ["steps"] = steps ?? JsonNode.Parse("""[{"action":"label","x":123,"y":456,"text":"Hi"}]""") },
        },
    };
    static readonly Step[] LabelSteps = [new("label", "Hi", 123, 456)];
    static JsonObject Completed(string thread = "test") => new()
    {
        ["method"] = "turn/completed",
        ["params"] = new JsonObject { ["threadId"] = thread, ["turn"] = new JsonObject { ["id"] = "turn", ["status"] = "completed" } },
    };
    static string Fixture(string name) => "data:image/jpeg;base64,"
        + Convert.ToBase64String(File.ReadAllBytes(Path.Combine(TestEnvironment.RepoRoot, "tests", "fixtures", "images", name + ".jpg")));
    static JsonNode? Last(MockCodex server) => server.Messages[^1];
    static bool StepsEqual(object e, Step[] steps) => e is Step[] s && s.SequenceEqual(steps);
    static async Task Ticks()
    {
        for (int i = 0; i < 6; i++) await Task.Yield();
        await Task.Delay(30);
        for (int i = 0; i < 6; i++) await Task.Yield();
    }
    static async Task Rejects(Func<Task> body, string pattern)
    {
        Exception? error = null;
        try { await body(); } catch (Exception e) { error = e; }
        Check(error != null, "accepted, expected a rejection");
        Check(System.Text.RegularExpressions.Regex.IsMatch(error!.Message, pattern), pattern + ": " + error.Message);
    }
    // SerialContext.Run finishes the body on this thread before returning.
    static Task Serial(Func<Task> body)
    {
        SerialContext.Run(async () => { await body(); return 0; });
        return Task.CompletedTask;
    }

    static Task SubNoAccount() => Serial(async () =>
    {
        var (bot, _, events, _) = SubClient(new NoAccount());
        await Rejects(() => bot.Ask("hello"), "Sign in");
        Check(!events.Contains("frame") && bot.Closed, "no capture, closed");
    });
    static Task SubEphemeral() => Serial(async () =>
    {
        var (bot, server, events, _) = SubClient();
        await bot.Ask("hello");
        var msgs = server.Messages;
        Check((bool?)msgs[1]["p"]!["ephemeral"] == true && (string?)msgs[1]["p"]!["approvalPolicy"] == "never", "ephemeral thread");
        Check(JsonNode.DeepEquals(msgs[2]["p"]!["input"]![0], JsonNode.Parse("""{"type":"image","url":"sample"}""")), "image first");
        Check((string?)msgs[2]["p"]!["effort"] == "low", "low effort by default");
        await bot.Receive(ToolCall());
        Check(events.Count == 3 && Equals(events[0], "frame") && StepsEqual(events[1], LabelSteps) && Equals(events[2], "frame"),
            "frame, steps, frame");
        Check((string?)Last(server)!["result"]!["contentItems"]![1]!["imageUrl"] == "sample", "fresh image");
        await bot.Receive(Completed());
        await bot.Ask(null, "audio");
        Check((string?)Last(server)!["p"]!["input"]![1]!["type"] == "audio", "audio input");
        Check(msgs.Count(m => (string?)m["method"] == "thread/start") == 1, "one thread");
    });
    static Task SubHints() => Serial(async () =>
    {
        var frames = new Queue<string>(["before", "after"]);
        var (bot, server, _, _) = SubClient(null, cb =>
        {
            cb.Frame = () => Task.FromResult<string?>(frames.Dequeue());
            cb.Observe = frame => Task.FromResult("controls for " + frame);
            cb.Act = (_, _) => Task.FromResult("Marked");
        });
        await bot.Ask("show me");
        Check(JsonNode.DeepEquals(Last(server)!["p"]!["input"],
            JsonNode.Parse(
            """[{"type":"image","url":"before"},{"type":"text","text":"controls for before","text_elements":[]},{"type":"text","text":"show me","text_elements":[]}]""")), "input pairs");
        await bot.Receive(ToolCall());
        Check(JsonNode.DeepEquals(Last(server)!["result"]!["contentItems"],
            JsonNode.Parse("""[{"type":"inputText","text":"Marked\ncontrols for after"},{"type":"inputImage","imageUrl":"after"}]""")),
            "tool result");
        await Rejects(() => bot.Receive(ToolCall()), "Duplicate");
    });
    static readonly string Version = Piloto.Infrastructure.AppVersion.Current;
    static Task SubPersistentResume() => Serial(async () =>
    {
        KeptThread? saved = new("mock", "kept-thread", Version);
        var (bot, server, _, _) = SubClient(null, cb =>
        {
            cb.PersistentThread = true;
            cb.LoadThread = () => saved;
            cb.SaveThread = value => saved = value;
        });
        await bot.Ask("hello");
        var resume = server.Messages.First(m => (string?)m["method"] == "thread/resume");
        Check((string?)resume["p"]!["threadId"] == "kept-thread", "resumes the kept thread");
        Check(server.Messages.All(m => (string?)m["method"] != "thread/start"), "no new thread");
        Check(saved is { Model: "mock", Id: "kept-thread" }, "the thread stays kept");
    });
    static Task SubPersistentStart() => Serial(async () =>
    {
        KeptThread? saved = null;
        var (bot, server, _, _) = SubClient(null, cb =>
        {
            cb.PersistentThread = true;
            cb.LoadThread = () => saved;
            cb.SaveThread = value => saved = value;
        });
        await bot.Ask("hello");
        var start = server.Messages.First(m => (string?)m["method"] == "thread/start");
        Check((bool?)start["p"]!["ephemeral"] == false, "a kept thread is not ephemeral");
        Check(saved is { Model: "mock", Id: "test", Version: var v } && v == Version, "the new thread is saved: " + saved);
    });
    static Task SubPersistentOldVersion() => Serial(async () =>
    {
        // A thread of another app version keeps that version's tools: it is dropped.
        KeptThread? saved = new("mock", "old-thread", "0.0.0-old");
        var (bot, server, _, _) = SubClient(null, cb =>
        {
            cb.PersistentThread = true;
            cb.LoadThread = () => saved;
            cb.SaveThread = value => saved = value;
        });
        await bot.Ask("hello");
        Check(server.Messages.All(m => (string?)m["method"] != "thread/resume"), "an old thread is not resumed");
        Check(server.Messages.Any(m => (string?)m["method"] == "thread/start"), "a new thread is started");
        Check(saved is { Id: "test", Version: var v } && v == Version, "the old thread is replaced: " + saved);
    });
    static Task SubPersistentFallback() => Serial(async () =>
    {
        KeptThread? saved = new("mock", "gone", Version);
        var (bot, server, _, _) = SubClient(new NoResume(), cb =>
        {
            cb.PersistentThread = true;
            cb.LoadThread = () => saved;
            cb.SaveThread = value => saved = value;
        });
        await bot.Ask("hello");
        Check(server.Messages.Any(m => (string?)m["method"] == "thread/start"), "a new thread is started");
        Check(saved is { Model: "mock", Id: "test" }, "the refused thread is replaced: " + saved);
    });

    static Task SubEffort() => Serial(async () =>
    {
        var (bot, server, _, _) = SubClient(null, cb => cb.Effort = "high");
        await bot.Ask("think hard");
        Check((string?)Last(server)!["p"]!["effort"] == "high", "the chosen effort goes to the turn");
    });

    static Task SubQuietReuse() => Serial(async () =>
    {
        int frames = 0;
        var (bot, server, _, _) = SubClient(null, cb =>
        {
            cb.Frame = () => { frames++; return Task.FromResult<string?>("sample"); };
            cb.Act = (_, _) => Task.FromResult("fetched");
        });
        await bot.Ask("read the page");
        Check(frames == 1, "one capture before the request");
        await bot.Receive(ToolCall(1, JsonNode.Parse("""[{"action":"fetch","text":"https://example.com"}]""")));
        Check(frames == 1, "a quiet batch reuses the capture");
        var items = Last(server)!["result"]!["contentItems"]!.AsArray();
        Check(items.Count == 1 && (string?)items[0]!["type"] == "inputText"
            && ((string?)items[0]!["text"])!.Contains("No new screenshot"), "text only, no new capture said");
        Check(server.Messages.All(m => (string?)m["method"] != "turn/steer"), "no steer without an image");
    });
    static Task SubAgentRetry() => Serial(async () =>
    {
        var acts = new List<Step[]>();
        var (bot, server, _, _) = SubClient(null, cb =>
        {
            cb.AgentPrompt = "agent mode";
            cb.Act = (steps, _) => { acts.Add(steps); return Task.FromResult(""); };
        });
        await bot.Ask("do it");
        await bot.Receive(ToolCall(1, JsonNode.Parse("""[{"action":"fly"}]""")));
        var first = Last(server)!["result"]!;
        Check((bool?)first["success"] == false
            && ((string?)first["contentItems"]![0]!["text"])!.Contains("This batch was not run"), "invalid batch: " + first.ToJsonString());
        Check(acts.Count == 0, "nothing ran");
        await bot.Receive(ToolCall(1, JsonNode.Parse("""[{"action":"label","x":10,"y":10,"text":"Hi"}]""")));
        Check(acts.Count == 1 && acts[0][0].action == "label", "the corrected batch with the same id ran");
    });

    static Task SubIdentical() => Serial(async () =>
    {
        var blue = Fixture("blue");
        var red = Fixture("red");
        var frames = new Queue<string>([blue, blue, red, red, blue, blue]);
        var observed = new List<string>();
        var (bot, server, _, _) = SubClient(null, cb =>
        {
            cb.Frame = () => Task.FromResult<string?>(frames.Dequeue());
            cb.Observe = url => { observed.Add(url); return Task.FromResult("hint " + observed.Count); };
            cb.Act = (_, _) => Task.FromResult("Marked");
        });
        await bot.Ask("mark the circle");
        Check((string?)Last(server)!["p"]!["input"]![0]!["url"] == blue, "first image");
        foreach (var (id, image) in new[] { (1, (string?)null), (2, red), (3, null), (4, blue) })
        {
            await bot.Receive(ToolCall(id));
            var result = Last(server)!["result"]!;
            var items = result["contentItems"]!.AsArray();
            var text = (string)items[0]!["text"]!;
            Check((bool?)result["success"] == true && text.StartsWith("Marked\n", StringComparison.Ordinal)
                && text.EndsWith("hint " + (id + 1), StringComparison.Ordinal), "text " + id);
            if (image != null) Check(JsonNode.DeepEquals(items[1], new JsonObject { ["type"] = "inputImage", ["imageUrl"] = image })
                && !text.Contains("unchanged"), "image " + id);
            else Check(items.Count == 1 && text.Contains("Fresh screenshot is unchanged"), "unchanged " + id);
        }
        await bot.Receive(Completed());
        await bot.Ask("check again");
        Check((string?)Last(server)!["p"]!["input"]![0]!["url"] == blue && observed.SequenceEqual([blue, blue, red, red, blue, blue]),
            "new turn sends the image");
        bot.Close();
    });
    static Task SubRemoteUrls() => Serial(async () =>
    {
        foreach (var url in new[] { "https://example.invalid/frame.jpg", "data:image/jpeg;base64,", "data:image/jpeg;base64,AA=",
            "data:image/png;base64,!!!!" })
        {
            var (bot, server, _, _) = SubClient(null, cb => cb.Frame = () => Task.FromResult<string?>(url));
            await bot.Ask("mark it");
            await bot.Receive(ToolCall());
            Check((string?)Last(server)!["result"]!["contentItems"]![1]!["imageUrl"] == url, "not deduplicated " + url);
            bot.Close();
        }
    });
    static Task SubInterrupted() => Serial(async () =>
    {
        foreach (var postAction in new[] { false, true })
        {
            var late = new TaskCompletionSource<string>();
            int observations = 0;
            var blue = Fixture("blue");
            var (bot, server, events, _) = SubClient(null, cb =>
            {
                cb.Frame = () => Task.FromResult<string?>(blue);
                cb.Observe = _ => ++observations == (postAction ? 2 : 1) ? late.Task : Task.FromResult("");
            });
            if (postAction) await bot.Ask("show me");
            var work = postAction ? bot.Receive(ToolCall()) : bot.Ask("show me");
            await Ticks();
            Check(observations == (postAction ? 2 : 1), "observations " + postAction);
            if (postAction)
            {
                await Rejects(() => bot.Receive(ToolCall(2)), "overlapping");
                var actions = events.Where(e => e is Step[]).ToArray();
                Check(actions.Length == 1 && StepsEqual(actions[0], LabelSteps), "one action");
            }
            bot.Interrupt();
            int sent = server.Messages.Count;
            late.SetResult("late hint");
            await work;
            Check(server.Messages.Count == sent, "late lookup dropped");
            await bot.Ask("try again");
            Check((string?)Last(server)!["p"]!["input"]![0]!["url"] == blue, "next request");
            bot.Close();
        }
    });
    static Task SubAfterInterrupt() => Serial(async () =>
    {
        var (bot, server, events, _) = SubClient();
        await bot.Ask("hello");
        bot.Interrupt();
        await bot.Receive(ToolCall());
        Check((bool?)Last(server)!["result"]!["success"] == false && events.SequenceEqual(["frame"]), "no action");
    });
    sealed record Whisper(Subscription Client, MockCodex Server, List<object> Events, List<CancellationToken> Signals, Action<int,
        bool> Push);
    static Whisper WithWhisper(Func<int, Task<string>> recognize, MockCodex? transport = null)
    {
        var signals = new List<CancellationToken>();
        var whisper = LocalServices.Endpoint("whisper");
        var (bot, server, events, _) = SubClient(transport ?? VisionOnly(), cb =>
        {
            cb.LocalVoice = true;
            cb.Language = "en";
            cb.Request = async (url, _, _, body, redirect, ct) =>
            {
                Check(redirect == "error", "redirect error");
                if (url == whisper + "/health") return new HttpResponseMessage { Content =
                    new StringContent("""{"status":"ok"}""", Encoding.UTF8, "application/json") };
                Check(url == whisper + "/inference", "inference");
                signals.Add(ct);
                string? lang = null;
                if (body is MultipartFormDataContent form)
                    foreach (var part in form) if (part.Headers.ContentDisposition?.Name?.Trim('"') == "language") lang =
                        await part.ReadAsStringAsync(CancellationToken.None);
                Check(lang == "en", "language");
                var text = await recognize(signals.Count);
                return new HttpResponseMessage { Content =
                    new StringContent(JsonSerializer.Serialize(new { text }), Encoding.UTF8, "application/json") };
            };
        });
        void Push(int n, bool loud) { for (int i = 0; i < n; i++) bot.Audio(Enumerable.Repeat(loud ? (byte)20 : (byte)0, 640).ToArray()); }
        return new(bot, server, events, signals, Push);
    }
    static Task SubMark() => Serial(async () =>
    {
        var (bot, server, events, _, _) = WithWhisper(_ => Task.FromResult("Point to the Play button."));
        bot.Point = text => Task.FromResult(text == "Point to the Play button");
        await bot.Ask(null, "data:audio/wav;base64,AA==");
        Check(events.SequenceEqual(["Marked"]) && !server.Messages.Any(m => (string?)m["method"] == "turn/start"), "marked locally");
    });
    static Task SubVisionOnlyVoice() => Serial(async () =>
    {
        string[] lines = ["Scroll down.", "A little more.", "New tab."];
        var (bot, server, events, signals, push) = WithWhisper(n => Task.FromResult(lines[n - 1]));
        await bot.VoiceReady();
        Check(!bot.HasAudio && bot.Rate == 16000, "vision only at 16 kHz");
        for (int i = 1; i <= 3; i++)
        {
            push(10, true);
            push(12, false);
            await Ticks();
            Check(signals.Count == i && events.Count == 2 * (i - 1), "early request " + i);
            push(1, false);
            await Ticks();
        }
        var actions = events.Where(e => e is Step[]).ToArray();
        Check(actions.Length == 3 && StepsEqual(actions[0], [new("scroll", dy: 600)]) && StepsEqual(actions[1], [new("scroll", dy: 200)])
            && StepsEqual(actions[2], [new("press", "primary+t")]), "navigation");
        Check(!events.Contains("frame") && !server.Messages.Any(m => (string?)m["method"] == "turn/start"), "no frame or turn");
    });
    static Task SubOtherCommands() => Serial(async () =>
    {
        foreach (var text in new[] { "Click", "Type hello", "Press enter", "Scroll down and stop at the map" })
        {
            var (bot, server, events, _, push) = WithWhisper(_ => Task.FromResult(text), new MockCodex());
            await bot.VoiceReady();
            push(8, true);
            push(12, false);
            await Ticks();
            Check(events.Count == 0, "waits for the pause " + text);
            push(1, false);
            await Ticks();
            Check(events.SequenceEqual(["frame"]), "fresh frame " + text);
            Check(JsonNode.DeepEquals(Last(server)!["p"]!["input"],
                new JsonArray(new JsonObject { ["type"] = "image", ["url"] = "sample" },
                new JsonObject { ["type"] = "text", ["text"] = text, ["text_elements"] = new JsonArray() })), "text turn " + text);
        }
    });
    static Task SubDropped() => Serial(async () =>
    {
        foreach (var action in new[] { "close", "interrupt" })
            foreach (var quiet in new[] { 6, 13 })
            {
                var late = new TaskCompletionSource<string>();
                var (bot, server, events, signals, push) = WithWhisper(n => n == 1 ? Task.FromResult("Open Chrome.") : late.Task);
                await bot.VoiceReady();
                push(9, true);
                push(10, false);
                await Ticks();
                push(6, true);
                push(quiet, false);
                await Ticks();
                if (action == "close") bot.Close(); else bot.Interrupt();
                late.SetResult("New tab.");
                await Ticks();
                Check(signals.Count == 2 && signals.All(s => s.IsCancellationRequested), $"aborted {action} {quiet}");
                Check(events.Count == 0 && !server.Messages.Any(m => (string?)m["method"] == "turn/start"), $"dropped {action} {quiet}");
            }
    });
    static Task SubUnavailable() => Serial(async () =>
    {
        var (bot, server, events, _) = SubClient(null, cb =>
        {
            cb.LocalVoice = true;
            cb.Request = (_, _, _, _, _, _) => Task.FromResult(
                new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable) { Content = new StringContent("{}") });
        });
        await Rejects(() => bot.VoiceReady(), "whisper-server");
        await Rejects(() => bot.Ask(null, "data:audio/wav;base64,AQ=="), "speech recognition failed");
        Check(events.Count == 0 && !server.Messages.Any(m => (string?)m["method"] == "turn/start"), "no upload fallback");
        await bot.Ask("What is on my screen?");
        Check(events.SequenceEqual(["frame"]), "text still works");
    });
    static Task SubOversized() => Serial(async () =>
    {
        var (bot, server, events, _) = SubClient();
        await bot.Ask("play");
        var moves = new JsonArray(Enumerable.Range(0, 8).Select(_ => (JsonNode)new JsonObject { ["action"] = "press", ["text"] = "down" })
            .ToArray());
        var withWait = (JsonArray)moves.DeepClone();
        withWait.Add(new JsonObject { ["action"] = "wait", ["seconds"] = 0.3 });
        await bot.Receive(ToolCall(1, withWait));
        Check(events.SequenceEqual(["frame"]), "nothing ran");
        var last = Last(server)!;
        Check((int?)last["id"] == 1 && (bool?)last["result"]!["success"] == false
            && ((string)last["result"]!["contentItems"]![0]!["text"]!).Contains("at most 8 actions including waits"), "replan request");
        await bot.Receive(ToolCall(2, moves.DeepClone()));
        var downs = Enumerable.Repeat(new Step("press", "down"), 8).ToArray();
        Check(events.Count == 3 && Equals(events[0], "frame") && StepsEqual(events[1], downs) && Equals(events[2], "frame"),
            "corrected batch");
        await Rejects(() => bot.Receive(ToolCall(3, withWait.DeepClone())), "Expected 1–8");
        Check(events.Count == 3 && Equals(events[0], "frame") && StepsEqual(events[1], downs) && Equals(events[2], "frame"),
            "no second replan");
    });
    static void SubSegmentation()
    {
        var clips = new List<byte[]>();
        int starts = 0;
        var speech = new SpeechSegmenter(() => starts++, (url, _) => clips.Add(Convert.FromBase64String(url.Split(',')[1])));
        var quiet = new byte[960];
        var loud = Enumerable.Repeat((byte)20, 960).ToArray();
        speech.Push(loud);
        for (int i = 0; i < 30; i++) speech.Push(quiet);
        Check(starts == 0, "short noise");
        for (int i = 0; i < 10; i++) speech.Push(loud);
        for (int i = 0; i < 18; i++) speech.Push(quiet);
        Check(starts == 1 && clips.Count == 1, "one clip");
        Check(Encoding.ASCII.GetString(clips[0], 0, 4) == "RIFF" && BitConverter.ToUInt32(clips[0], 24) == 24000
            && BitConverter.ToUInt32(clips[0], 40) == clips[0].Length - 44, "WAV header");
    }
    static Task SubFast() => Serial(async () =>
    {
        foreach (var (transport, speed, expected) in new[] { (Fast(), "priority", (string?)"priority"), (new MockCodex(), "priority", null),
            (Fast(), "", null) })
        {
            var (bot, server, _, _) = SubClient(transport, cb => cb.Speed = speed);
            await bot.Ask("test");
            var p = Last(server)!["p"]!.AsObject();
            // undefined, not null: the property is absent unless a tier was selected.
            Check((expected == null ? !p.ContainsKey("serviceTierForTurn") : (string?)p["serviceTierForTurn"] == expected)
                && bot.Speech.PauseBlocks == (expected != null ? 13 : 18), "tier " + speed + " " + expected);
        }
    });
    static Task CodexMalformed() => Serial(async () =>
    {
        var statuses = new List<string>();
        var done = new List<string>();
        var server = new MockCodex { Thread = "t1", TurnId = "turn1" };
        var bot = new Subscription(new ChatCallbacks
        {
            Preferences = "",
            Status = statuses.Add,
            Frame = () => Task.FromResult<string?>("data:image/jpeg;base64,AA=="),
            Act = (_, _) => Task.FromResult(""),
            Done = done.Add,
        }, () => server);
        await bot.Ask("hello");
        JsonObject E(string json) => JsonNode.Parse(json)!.AsObject();
        await bot.Receive(E("""{"method":"item/agentMessage/delta","params":{"threadId":"t1","turnId":"turn1"}}"""));
        await bot.Receive(E("""{"method":"item/agentMessage/delta","params":{"threadId":"t1","turnId":"turn1","delta":"Ready."}}"""));
        await bot.Receive(E("""{"method":"item/completed","params":{"threadId":"t1","turnId":"turn1"}}"""));
        await bot.Receive(E("""{"method":"item/completed","params":{"threadId":"t1","turnId":"turn1","item":{"type":"agentMessage"}}}"""));
        await bot.Receive(E("""{"method":"turn/completed","params":{"threadId":"t1","turn":{"id":"turn1","status":"completed"}}}"""));
        Check(done.SequenceEqual(["Ready."]) && !statuses.Any(s => s.Contains("undefined")), "malformed items ignored");
        await bot.Ask("second");
        await Rejects(() => bot.Receive(E("""{"method":"turn/completed","params":{"threadId":"t1","turnId":"turn1"}}""")),
            "ChatGPT request interrupted");
        bot.Close();
    });
    static Task CodexClosed() => Serial(async () =>
    {
        var statuses = new List<string>();
        int frames = 0;
        var server = new MockCodex { Thread = "t1", TurnId = "turn1" };
        var bot = new Subscription(new ChatCallbacks
        {
            Preferences = "",
            Status = statuses.Add,
            Frame = () => { frames++; return Task.FromResult<string?>("data:image/jpeg;base64,AA=="); },
            Act = (_, _) => Task.FromResult(""),
        }, () => server);
        await bot.Ready;
        bot.Close();
        statuses.Clear();
        await bot.Ask("after close");
        for (int i = 0; i < 10; i++) bot.Audio(Enumerable.Repeat((byte)20, 960).ToArray());
        Check(frames == 0 && statuses.Count == 0, "closed client ignores input");
    });
    // A fresh frame is also steered into the active turn before the tool result.
    sealed class SteerFails : MockCodex
    {
        public int Steers;
        public override Task<JsonNode?> Request(string method, object? parameters = null)
        {
            if (method != "turn/steer") return base.Request(method, parameters);
            Steers++;
            Messages.Add(new JsonObject { ["method"] = method, ["p"] = JsonSerializer.SerializeToNode(parameters) });
            return Task.FromException<JsonNode?>(new IOException("steer refused"));
        }
    }
    sealed class SteerHeld : MockCodex
    {
        public readonly TaskCompletionSource<JsonNode?> Steer = new();
        public override Task<JsonNode?> Request(string method, object? parameters = null)
        {
            if (method != "turn/steer") return base.Request(method, parameters);
            Messages.Add(new JsonObject { ["method"] = method, ["p"] = JsonSerializer.SerializeToNode(parameters) });
            return Steer.Task;
        }
    }
    static Task SubSteer() => Serial(async () =>
    {
        // The tool result waits for the steer response.
        var held = new SteerHeld();
        var heldFrames = new Queue<string>(["data:image/jpeg;base64,AA==", "data:image/jpeg;base64,AQ=="]);
        var waiting = SubClient(held, cb => cb.Frame = () => Task.FromResult<string?>(heldFrames.Dequeue()));
        await waiting.Client.Ask("look");
        var receiving = waiting.Client.Receive(ToolCall(1));
        await Ticks();
        Check(held.Messages.Count(m => (string?)m["method"] == "turn/steer") == 1 && !held.Messages.Any(m => m["result"] != null)
            && !receiving.IsCompleted, "the result waits for the steer");
        held.Steer.SetResult(null);
        await receiving;
        Check(held.Messages.Count(m => m["result"] != null) == 1
            && (string?)Last(held)!["result"]!["contentItems"]![1]!["imageUrl"] == "data:image/jpeg;base64,AQ==",
            "then the result is sent");
        waiting.Client.Close();
        var frames = new Queue<string>(["data:image/jpeg;base64,AA==", "data:image/jpeg;base64,AQ==", "data:image/jpeg;base64,AQ=="]);
        var (bot, server, _, _) = SubClient(null, cb => cb.Frame = () => Task.FromResult<string?>(frames.Dequeue()));
        await bot.Ask("look");
        await bot.Receive(ToolCall(1));
        var steer = server.Messages.FindIndex(m => (string?)m["method"] == "turn/steer");
        Check(steer >= 0 && steer == server.Messages.Count - 2, "steer before the tool result");
        var p = server.Messages[steer]["p"]!;
        Check((string?)p["threadId"] == "test" && (string?)p["expectedTurnId"] == "turn"
            && JsonNode.DeepEquals(p["input"], JsonNode.Parse("""[{"type":"image","url":"data:image/jpeg;base64,AQ=="}]""")),
            "steer payload");
        int count = server.Messages.Count(m => (string?)m["method"] == "turn/steer");
        await bot.Receive(ToolCall(2));
        Check(server.Messages.Count(m => (string?)m["method"] == "turn/steer") == count, "unchanged frame is not steered");
        bot.Close();

        var game = SubClient(null, cb =>
        {
            cb.Frame = () => Task.FromResult<string?>("data:image/jpeg;base64,AA==");
            cb.Act = (_, _) => Task.FromResult("Selected option: Lua");
        });
        await game.Client.Ask("escolha");
        game.Callbacks.Frame = () => Task.FromResult<string?>("data:image/jpeg;base64,AQ==");
        const string scene = """interact:[{"marks":[{"action":"text","x":100,"y":100,"text":"Lua"}],"targets":[{"id":"Lua","x":100,"y":100,"w":150,"h":100}]}]""";
        await game.Client.Receive(ToolCall(1, new JsonArray(new JsonObject { ["action"] = "board", ["text"] = scene })));
        var gesture = Last(game.Server)!["result"]!["contentItems"]!.AsArray();
        Check(gesture.Count == 2 && (string?)gesture[0]!["text"] == "Selected option: Lua" &&
            (string?)gesture[1]!["imageUrl"] == "data:image/jpeg;base64,AQ==" &&
            game.Server.Messages.All(m => (string?)m["method"] != "turn/steer"), "click and image travel together");
        game.Client.Close();

        var failing = SubClient(new SteerFails(), cb => cb.Frame = () => Task.FromResult<string?>("data:image/jpeg;base64,AA=="));
        await failing.Client.Ask("look");
        var frames2 = new Queue<string>(["data:image/jpeg;base64,AQ=="]);
        failing.Callbacks.Frame = () => Task.FromResult<string?>(frames2.Dequeue());
        await failing.Client.Receive(ToolCall(1));
        var refused = (SteerFails)failing.Server;
        var refusedSteer = refused.Messages.Single(m => (string?)m["method"] == "turn/steer")["p"]!;
        Check((string?)refusedSteer["expectedTurnId"] == "turn"
            && JsonNode.DeepEquals(refusedSteer["input"], JsonNode.Parse("""[{"type":"image","url":"data:image/jpeg;base64,AQ=="}]""")),
            "refused steer payload");
        var result = Last(failing.Server)!["result"]!;
        Check(refused.Steers == 1 && (bool?)result["success"] == true && result["contentItems"]!.AsArray().Count == 2
            && (string?)result["contentItems"]![0]!["type"] == "inputText" && (string?)result["contentItems"]![1]!["type"] == "inputImage"
            && (string?)result["contentItems"]![1]!["imageUrl"] == "data:image/jpeg;base64,AQ==",
            "a refused steer still releases the tool with its image");
        failing.Client.Close();
    });
    // With callbacks that finish at once, a second call delivered before the first resumes is still overlapping.
    static Task SubOverlapImmediate() => Serial(async () =>
    {
        var acted = new List<Step[]>();
        var (bot, server, _, _) = SubClient(null, cb => cb.Act = (s, _) => { acted.Add(s); return Task.FromResult(""); });
        await bot.Ask("go");
        var first = bot.Receive(ToolCall(1));
        await Rejects(() => bot.Receive(ToolCall(2)), "overlapping");
        await first;
        var results = server.Messages.Where(m => m["result"] != null).ToArray();
        Check(acted.Count == 1 && StepsEqual(acted[0], LabelSteps) && results.Length == 1 && (int?)results[0]["id"] == 1,
            "one action, one result");
        bot.Close();
    });
}