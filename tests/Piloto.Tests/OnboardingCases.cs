// Onboarding: permission states, OpenRouter audio and voice preparation.
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Infrastructure;
using Piloto.Models;
namespace Piloto.Tests;
/// <summary>
/// Onboarding (permission states, voice on OpenRouter, voice preparation) and the lines of the Codex protocol server.
/// </summary>
internal static partial class Scenarios
{
    sealed class MacSystem : Permissions.ISystem
    {
        public bool IsTrustedAccessibilityClient(bool prompt) => false;
        public string GetMediaAccessStatus(string kind) => kind == "screen" ? "granted" : "denied";
    }
    static void PermissionStates()
    {
        var mac = Permissions.Of("darwin", new MacSystem());
        Check((mac.Input, mac.Screen, mac.Mic) == ("allow", "ready", "settings"), "mac");
        var win = Permissions.Of("win32");
        Check((win.Input, win.Screen, win.Mic) == ("ready", "test", "test"), "windows");
        Check(Permissions.Of("linux", null, true, new Dictionary<string, string?>(), bin => bin != "wlrctl").Detail.Contains("wlrctl"),
            "missing Omarchy tool");
        Check(Permissions.Of("linux", null, false, new Dictionary<string, string?> { ["WAYLAND_DISPLAY"] = "wayland-1" }, _ => true)
            .Input == "help", "Wayland without Hyprland");
    }
    static async Task OpenRouterVoice()
    {
        var calls = new List<JsonNode>();
        var events = new List<object>();
        var bot = new OpenRouterClient("demo", new ChatCallbacks
        {
            Model = "vision", Preferences = "", AudioEnabled = true,
            Frame = () => Task.FromResult<string?>("data:image/jpeg;base64,AA=="),
            Act = (steps, _) => { events.Add(steps); return Task.FromResult(""); },
            Done = events.Add, Error = e => throw new InvalidOperationException(e),
        }, async (url, _, headers, body, redirect, _) =>
        {
            Check(url == "https://openrouter.ai/api/v1/chat/completions" && redirect == "error"
                && headers?["Authorization"] == "Bearer demo", "request");
            calls.Add(JsonNode.Parse(await body!.ReadAsStringAsync(CancellationToken.None))!);
            object message = calls.Count == 1
                ? new { role = "assistant", tool_calls = new[] {
                    new { id = "test", function = new { name = "desktop",
                    arguments = JsonSerializer.Serialize(new { steps = new[] { new { action = "scroll", dy = 50 } } }) } } } }
                : new { role = "assistant", content = "Finished" };
            // A mock without headers: plain JSON.
            return new HttpResponseMessage { Content =
                new ByteArrayContent(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { choices = new[] { new { message } } }))) };
        });
        await bot.VoiceReady();
        await bot.Ask(null, "data:audio/wav;base64,AAA=");
        var last = calls[0]["messages"]!.AsArray()[^1]!["content"]!;
        Check((string?)calls[0]["model"] == "vision" && (string?)last[0]!["input_audio"]!["data"] == "AAA="
            && (string?)last[1]!["type"] == "image_url", "audio and image");
        Check((string?)calls[1]["messages"]!.AsArray()[^2]!["tool_call_id"] == "test", "tool result");
        Check(events.Count == 2 && events[0] is Step[] { Length: 1 } s && s[0] == new Step("scroll", dy: 50)
            && Equals(events[1], "Finished"), "events");
        Check(!JsonSerializer.Serialize(bot.History.Select(h => h.ToJsonString())).Contains("base64"), "history without audio");
    }
    static void VoicePreparation()
    {
        var events = new List<string>();
        var speech = new SpeechSegmenter(() => events.Add("start"), (_, _) => events.Add("submit"), () => events.Add("prepare"));
        void Push(int count, byte level) { for (int i = 0; i < count; i++) speech.Push(Enumerable.Repeat(level, 960).ToArray()); }
        Push(12, 40);
        Push(11, 0);
        Check(events.SequenceEqual(["start", "prepare"]), "start and prepare " + string.Join(",", events));
        Push(5, 40);
        Push(17, 0);
        Check(!events.Contains("submit"), "no partial submit");
        Push(1, 0);
        Check(events[^1] == "submit", "submit after the pause");
    }
    // Codex protocol: lines written to the child's stdout reach the Server's reader.
    static Task CodexLines() => Serial(async () =>
    {
        var stdout = new System.IO.Pipelines.Pipe();
        var stdin = new StringWriter();
        var server = new CodexServer(stdin, new StreamReader(stdout.Reader.AsStream()));
        async Task Write(string line) { await stdout.Writer.WriteAsync(Encoding.UTF8.GetBytes(line)); await Ticks(); }
        try
        {
            var request = server.Request("demo/call");
            await Write("null\n");
            await Write("123\n");
            await Write("{\"id\":1,\"error\":{\"code\":-32000}}\n");
            await Rejects(() => request, "Codex request failed");
            var account = server.Account();
            await Ticks();
            await Write("{\"id\":2,\"result\":{}}\n");
            await Ticks();
            await Write("{\"id\":3,\"result\":null}\n");
            Check(await account == false, "null account");
        }
        finally { server.Close(); stdout.Writer.Complete(); }
    });
    // One stdout chunk carries turn/start's reply and the turn's first event; the turn is installed first.
    static Task CodexPipeOrder() => Serial(async () =>
    {
        var stdout = new System.IO.Pipelines.Pipe();
        // The writer runs on another thread: the test reads a concurrent queue.
        var sent = new System.Collections.Concurrent.ConcurrentQueue<JsonObject>();
        var stdin = new LineWriter(line => sent.Enqueue(JsonNode.Parse(line)!.AsObject()));
        var server = new CodexServer(stdin, new StreamReader(stdout.Reader.AsStream()));
        async Task Write(string text) { await stdout.Writer.WriteAsync(Encoding.UTF8.GetBytes(text)); await Ticks(); }
        var done = new List<string>();
        var errors = new List<string>();
        var bot = new Subscription(new ChatCallbacks { Preferences = "",
            Frame = () => Task.FromResult<string?>("data:image/jpeg;base64,AA=="), Done = done.Add, Error = errors.Add }, () => server);
        async Task<int> Id(string method)
        {
            for (int i = 0; i < 100 && !sent.ToArray().Any(m => (string?)m["method"] == method); i++) await Ticks();
            return (int)sent.ToArray().Last(m => (string?)m["method"] == method)["id"]!;
        }
        for (int i = 0; i < 40 && !sent.ToArray().Any(m => (string?)m["method"] == "initialize"); i++) await Ticks();
        await Write("{\"id\":" + (await Id("initialize")) + ",\"result\":{}}\n");
        await Write("{\"id\":" + (await Id("account/read")) + ",\"result\":{\"account\":{\"type\":\"chatgpt\"}}}\n");
        await Write("{\"id\":" + (await Id("model/list"))
            + ",\"result\":{\"data\":[{\"model\":\"m\",\"inputModalities\":[\"image\"]}]}}\n");
        await Write("{\"id\":" + (await Id("thread/start")) + ",\"result\":{\"thread\":{\"id\":\"t\"}}}\n");
        await bot.Ready;
        var asking = bot.Ask("hello");
        await Ticks();
        await Write("{\"id\":" + (await Id("turn/start"))
            + ",\"result\":{\"turn\":{\"id\":\"u\"}}}\n{\"method\":\"turn/completed\",\"params\":{\"threadId\":\"t\"," +
            "\"turn\":{\"id\":\"u\",\"status\":\"completed\"}}}\n");
        await asking;
        await Ticks();
        Check(done.SequenceEqual(["Done"]) && errors.Count == 0, "event after the reply in the same read: " + string.Join(";", errors));
        // A scalar error uses the default message.
        var request = server.Request("demo/scalar");
        for (int i = 0; i < 20 && !sent.ToArray().Any(m => (string?)m["method"] == "demo/scalar"); i++) await Ticks();
        await Write("{\"id\":" + (await Id("demo/scalar")) + ",\"error\":\"bad\"}\n");
        await Rejects(() => request, "Codex request failed");
        bot.Close();
        stdout.Writer.Complete();
        // A write failure closes the transport with its message.
        string? lost = null;
        var broken = new CodexServer(new LineWriter(_ => throw new IOException("pipe")), new StringReader(""));
        broken.OnError = m => lost = m;
        broken.Send(new { method = "x" });
        for (int i = 0; i < 20 && lost == null; i++) await Ticks();
        Check(lost == "Lost the connection to Codex.", "write failure: " + lost);
    });
    sealed class LineWriter(Action<string> line) : TextWriter
    {
        readonly StringBuilder pending = new();
        public override Encoding Encoding => Encoding.UTF8;
        public override void Write(char value)
        {
            if (value == '\n') { line(pending.ToString()); pending.Clear(); } else pending.Append(value);
        }
        public override void Write(string? value) { foreach (var c in value ?? "") Write(c); }
        public override Task WriteAsync(string? value) { Write(value); return Task.CompletedTask; }
        public override Task FlushAsync() => Task.CompletedTask;
    }
}
