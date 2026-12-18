// MiniCPM over a fake socket.
using System.Text.Json;
using System.Text.Json.Nodes;
using Piloto.Models;
namespace Piloto.Tests;
/// <summary>O MiniCPM sobre um socket falso.</summary>
internal static partial class Scenarios
{
    sealed class FakeMiniSocket : IGeminiSocket
    {
        public readonly List<JsonObject> Sent = [];
        public bool IsClosed;
        public int ReadyState => IsClosed ? 3 : 1;
        public long BufferedAmount { get; set; }
        public event Action? Opened;
        public event Action<Exception>? Errored;
        public event Action<int>? Refused;
        public event Action<int>? Closed;
        public event Action<string>? Message;
        public void Open() => Opened?.Invoke();
        public void Send(string json) => Sent.Add(JsonNode.Parse(json)!.AsObject());
        public void Close() { IsClosed = true; Closed?.Invoke(1000); }
        public void Receive(object value) => Message?.Invoke(JsonSerializer.Serialize(value));
        public void Raw(string text) => Message?.Invoke(text);
        public void Fail(Exception? error = null) => Errored?.Invoke(error ?? new IOException("error"));
        public void Refuse(int status) => Refused?.Invoke(status);
    }
    sealed record MiniSetup(MiniCPM Client, FakeMiniSocket Ws, List<object> Events, List<string> Errors, List<string> Done);
    static readonly ChatRequest LiveHealth =
        Fetching((_, _, _, _, _, _) => Task.FromResult(OkNode($$"""{"status":"ok","engine":"comni"}""")));
    static async Task<MiniSetup> MiniConnected(Func<bool, Task<string?>> frame)
    {
        var events = new List<object>();
        var errors = new List<string>();
        var done = new List<string>();
        FakeMiniSocket? ws = null;
        var client = new MiniCPM(new ChatCallbacks
        {
            Provider = "studio", Model = "Qwen 4+test", Preferences = "",
            FrameWith = frame,
            Act = (s, _) => { events.Add(s); return Task.FromResult(""); },
            Done = t => { done.Add(t); events.Add(t); },
            Error = e => { errors.Add(e); events.Add(e); },
        }, _ => ws = new FakeMiniSocket(), LiveHealth);
        var ready = client.VoiceReady();
        await Ticks();
        ws = (FakeMiniSocket)client.Ws!;
        ws.Open();
        Check((string?)ws.Sent[0]["payload"]!["mode"] == "full_duplex", "session.init");
        ws.Receive(new { type = "session.created", mode = "full_duplex" });
        await ready;
        return new(client, ws, events, errors, done);
    }
    // MiniCPM streams
    static Task MiniStreams() => Serial(async () =>
    {
        var (client, ws, events, _, _) = await MiniConnected(background =>
            { Check(background, "background frame"); return Task.FromResult<string?>("data:image/jpeg;base64,YWJj"); });
        try
        {
            for (int i = 0; i < 49; i++) client.Audio(new byte[640]);
            Check(ws.Sent.Count == 1, "one second per input");
            client.Audio(new byte[640]);
            await Ticks();
            Check(ws.Sent[1]["input"]!["video_frames"]!.ToJsonString() == "[\"YWJj\"]", "one frame");
            Check(Convert.FromBase64String((string)ws.Sent[1]["input"]!["audio"]!).SequenceEqual(new byte[16000 * 4]),
                "1 s of float32 silence");
            var text = """{"action":"click"}""";
            ws.Receive(new { response_id = "a", text, type = "response.output.delta" });
            ws.Receive(new { response_id = "a", text, type = "response.done" });
            Check(events.Count == 1 && Equals(events[0], text), "captions only, never actions");
        }
        finally { client.Close(); }
        Check(ws.IsClosed, "socket closed");
    });
    static Task MiniStopCapture() => Serial(async () =>
    {
        var paused = new TaskCompletionSource<string?>();
        var (client, ws, events, _, _) = await MiniConnected(_ => paused.Task);
        for (int i = 0; i < 50; i++) client.Audio(new byte[640]);
        client.Close();
        paused.SetResult("data:image/jpeg;base64,YWJj");
        ws.Receive(new { type = "response.done", text = "late" });
        await Ticks();
        Check(ws.Sent.Count == 1 && events.Count == 0, "nothing after Stop");
    });
    // MiniCPM replies
    static Task MiniNonObject() => Serial(async () =>
    {
        foreach (var payload in new[] { "null", "42" })
        {
            var (client, ws, _, errors, _) = await MiniConnected(_ => Task.FromResult<string?>("data:image/jpeg;base64,YWJj"));
            ws.Raw(payload);
            Check(errors.Count == 1 && errors[0].Contains("Unexpected MiniCPM reply") && ws.IsClosed, "clean error for " + payload);
            client.Close();
        }
    });
    static Task MiniTurns() => Serial(async () =>
    {
        var (client, ws, _, errors, done) = await MiniConnected(_ => Task.FromResult<string?>("data:image/jpeg;base64,YWJj"));
        try
        {
            ws.Receive(new { type = "response.done", text = "First answer." });
            ws.Receive(new { type = "response.done", kind = "listen" });
            ws.Receive(new { type = "response.done", text = "Second answer." });
            ws.Receive(new { type = "response.done", text = " Third." });
            ws.Receive(new { type = "response.done", kind = "listen" });
            ws.Receive(new { type = "response.output.delta", response_id = "r1", text = "Chunked" });
            ws.Receive(new { type = "response.done", response_id = "r1", text = "Chunked" });
            ws.Receive(new { type = "response.done", kind = "listen" });
            ws.Receive(new { type = "response.done", response_id = "r1", text = "Next turn" });
            Check(done.SequenceEqual(["First answer.", "Second answer.", "Second answer. Third.", "Chunked", "Next turn"])
                && errors.Count == 0, "turns " + string.Join(" | ", done));
        }
        finally { client.Close(); }
    });
}
