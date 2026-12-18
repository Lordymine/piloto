// The contract of the three bases (LiveClientBase, WebSocketTransport, CloudSpeechProvider). The lifecycle every
// derived class shares behaves the same in all of them: closing twice, failing after closing, a refusal of the cloud.
// No real network: the clients get the fake sockets and requests of the scenarios, the transports a WebSocket server
// on loopback, the transcribers a scripted HttpMessageHandler. The classes run alone (not in parallel with the scenario
// blocks), because the clients read process-wide settings.
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Piloto.Connection;
using Piloto.Conversation;
using Piloto.Models;
using Piloto.Voice;
using Xunit;
using static Piloto.Tests.HierarchyToken;

namespace Piloto.Tests;

/// <summary>Shortcut to the test's own cancellation (xUnit1051).</summary>
static class HierarchyToken
{
    /// <summary>The cancellation token of the current test.</summary>
    internal static CancellationToken Token => TestContext.Current.CancellationToken;
}

/// <summary>A collection without parallelism for the hierarchy classes: the clients read process-wide settings.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class HierarchyGroup
{
    /// <summary>The collection name.</summary>
    internal const string Name = "hierarchies";
}

/// <summary>
/// The LiveClientBase contract: closing twice, failing after closing and failing only once behave the same in every derived live
/// client.
/// </summary>
[Collection(HierarchyGroup.Name)]
public sealed class LiveClientBaseTests
{
    /// <summary>Applies the scenario isolation before each test.</summary>
    public LiveClientBaseTests() => TestEnvironment.IsolateScenarios();

    /// <summary>The derived live clients, by name, as theory data.</summary>
    public static TheoryData<string> Clients() =>
        ["ChatClient", "OpenRouterClient", "VercelClient", "CustomGatewayClient", "Subscription", "Gemini", "RealtimeLive",
            "LocalVision", "MiniCPM", "LiveConversation"];

    // Every derived client, built as the app builds it, with fakes in place of the network.
    static (LiveClientBase Client, List<string> Errors) Make(string name)
    {
        var errors = new List<string>();
        ChatCallbacks Chat(string provider = "", string model = "") =>
            new() { Provider = provider, Model = model, BaseUrl = "http://127.0.0.1:9/v1", Error = errors.Add };
        ChatRequest offline = (_, _, _, _, _, _) => throw new HttpRequestException("fetch failed");
        LiveClientBase client = name switch
        {
            "ChatClient" => new ChatClient("key", Chat(), offline),
            "OpenRouterClient" => new OpenRouterClient("key", Chat(), offline),
            "VercelClient" => new VercelClient("key", Chat(), offline),
            "CustomGatewayClient" => new CustomGatewayClient("key", Chat(), offline),
            "Subscription" => new Subscription(Chat(), () => new Scenarios.MockCodex()),
            "Gemini" => new Gemini("google-test", Chat("gemini", Providers.Defaults["gemini"]),
                (url, headers) => new Scenarios.FakeGeminiSocket(url, headers)),
            "RealtimeLive" => new RealtimeLive("fake", new RealtimeCallbacks { Error = errors.Add },
                (_, _) => new Scenarios.FakeRealtimeSocket()),
            "LocalVision" => new LocalVision(Chat("ollama", "model"), offline),
            "MiniCPM" => new MiniCPM(Chat("studio", "model"), url => new Scenarios.FakeGeminiSocket(url, null), offline),
            "LiveConversation" => new LiveConversation("google-test", "gemini-4-live", new ConversationCallbacks { Error = errors.Add },
                (url, headers) => new Scenarios.FakeGeminiSocket(url, headers)),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
        return (client, errors);
    }

    /// <summary>Close() twice leaves the client closed, without an error.</summary>
    [Theory]
    [MemberData(nameof(Clients))]
    public void CloseTwice(string name)
    {
        var (client, errors) = Make(name);
        Assert.False(client.Closed);
        client.Close();
        Assert.True(client.Closed);
        client.Close();
        Assert.True(client.Closed);
        Assert.Empty(errors);
    }

    /// <summary>Fail() after Close() reports no error.</summary>
    [Theory]
    [MemberData(nameof(Clients))]
    public void FailAfterClosed(string name)
    {
        var (client, errors) = Make(name);
        client.Close();
        client.Fail("too late");
        Assert.True(client.Closed);
        Assert.Empty(errors);
    }

    /// <summary>The first Fail() closes the client and only it is reported; another Fail() and a Close() afterwards report nothing.</summary>
    [Theory]
    [MemberData(nameof(Clients))]
    public void FailClosesOnce(string name)
    {
        var (client, errors) = Make(name);
        client.Fail("first error");
        Assert.True(client.Closed);
        client.Fail("second error");
        client.Close();
        Assert.Equal(["first error"], errors);
    }

    /// <summary>Contract 2: every live client of the app derives from the base, and none declares its own Closed, Close or Fail.</summary>
    [Fact]
    public void NoDerivedClientReimplementsTheLifecycle()
    {
        var app = typeof(LiveClientBase).Assembly;
        var clients = app.GetTypes().Where(t => !t.IsAbstract && !t.IsInterface && typeof(ILiveClient).IsAssignableFrom(t)).ToArray();
        Assert.True(clients.Length >= 10, "clients found: " + clients.Length);
        Assert.All(clients, t => Assert.True(t.IsSubclassOf(typeof(LiveClientBase)), t.Name));
        const BindingFlags declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (var type in app.GetTypes().Where(t => t.IsSubclassOf(typeof(LiveClientBase))))
        {
            var own = type.GetMembers(declared).Select(m => m.Name).ToHashSet();
            Assert.False(own.Overlaps(["Closed", "Close", "Fail"]), type.Name + " reimplements Closed/Close/Fail");
        }
    }
}

/// <summary>The WebSocketTransport contract for GeminiSocket and RealtimeSocket, against a WebSocket server on loopback.</summary>
[Collection(HierarchyGroup.Name)]
public sealed class WebSocketTransportTests
{
    static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    // A WebSocket server on loopback: one connection, upgraded (or refused with a status) when the test says so.
    sealed class Loopback : IDisposable
    {
        readonly TcpListener listener = new(IPAddress.Loopback, 0);
        TcpClient? peer;
        internal Loopback() => listener.Start();
        internal string Url => "ws://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/";
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5350",
            Justification = "RFC 6455 fixes SHA-1 for Sec-WebSocket-Accept; it protects nothing here.")]
        internal async Task<WebSocket?> Accept(Task go, int? refuse = null)
        {
            peer = await listener.AcceptTcpClientAsync(Token);
            var stream = peer.GetStream();
            var request = new StringBuilder();
            var one = new byte[1];
            while (!request.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal)
                && await stream.ReadAsync(one, Token) == 1) request.Append((char)one[0]);
            await go;
            if (refuse is int status)
            {
                await stream.WriteAsync(
                    Encoding.ASCII.GetBytes($"HTTP/1.1 {status} Refused\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), Token);
                return null;
            }
            var key = request.ToString().Split("\r\n")
                .First(l => l.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase))[18..].Trim();
            var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            await stream.WriteAsync(
                Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: " +
                $"Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"), Token);
            return WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true });
        }
        // Answers the closing handshake; returns the messages received.
        internal static async Task<List<string>> Serve(WebSocket ws)
        {
            var received = new List<string>();
            var buffer = new byte[4096];
            try
            {
                while (true)
                {
                    var result = await ws.ReceiveAsync(buffer, Token);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, Token);
                        return received;
                    }
                    received.Add(Encoding.UTF8.GetString(buffer, 0, result.Count));
                }
            }
            catch (WebSocketException) { return received; }
        }
        internal void Drop()
        {
            var dropped = peer;
            peer = null;
            dropped?.Client.Close(0);
            dropped?.Dispose();
        }
        public void Dispose() { Drop(); listener.Stop(); listener.Dispose(); }
    }

    // The two derived transports, with their events turned into one list of words.
    sealed class Probe
    {
        internal readonly ConcurrentQueue<string> Events = new();
        internal readonly TaskCompletionSource Opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource<string> Message = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource<string> Failed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal WebSocketTransport Transport = null!;
        void Add(string e) => Events.Enqueue(e);
        internal static Probe Create(string kind, string url)
        {
            var p = new Probe();
            if (kind == "GeminiSocket")
            {
                var ws = new GeminiSocket(url, null);
                ws.Opened += () => { p.Add("open"); p.Opened.TrySetResult(); };
                ws.Message += m => { p.Add("message " + m); p.Message.TrySetResult(m); };
                ws.Errored += e => { p.Add("error"); p.Failed.TrySetResult("error"); };
                ws.Refused += s => { p.Add("refused " + s); p.Failed.TrySetResult("refused " + s); };
                ws.Closed += c => { p.Add("close " + c); p.Ended.TrySetResult(); };
                p.Transport = ws;
            }
            else
            {
                var ws = new RealtimeSocket(url, new Dictionary<string, string> { ["Authorization"] = "Bearer test" });
                ws.Opened += () => { p.Add("open"); p.Opened.TrySetResult(); };
                ws.Message += m => { p.Add("message " + m); p.Message.TrySetResult(m); };
                ws.Errored += e => { p.Add("error " + e); p.Failed.TrySetResult("error " + e); };
                ws.Closed += () => { p.Add("close"); p.Ended.TrySetResult(); };
                p.Transport = ws;
            }
            return p;
        }
    }

    /// <summary>The two derived transports, as theory data.</summary>
    public static TheoryData<string> Kinds() => ["GeminiSocket", "RealtimeSocket"];

    static string Close(string kind) => kind == "GeminiSocket" ? "close 1000" : "close";

    /// <summary>
    /// Opens, receives, sends and closes twice; after the end, another close, a send and a lost connection raise nothing.
    /// </summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task OpensSendsAndClosesTwice(string kind)
    {
        using var server = new Loopback();
        var go = new TaskCompletionSource();
        var accepted = server.Accept(go.Task);
        var probe = Probe.Create(kind, server.Url);
        using var transport = probe.Transport;
        go.SetResult();
        var peer = (await accepted.WaitAsync(Limit, Token))!;
        await probe.Opened.Task.WaitAsync(Limit, Token);
        Assert.Equal(1, transport.ReadyState);
        await peer.SendAsync(Encoding.UTF8.GetBytes("{\"ola\":1}"), WebSocketMessageType.Text, true, Token);
        Assert.Equal("{\"ola\":1}", await probe.Message.Task.WaitAsync(Limit, Token));
        var serving = Loopback.Serve(peer);
        transport.Send("{\"pedido\":1}");
        transport.Close();
        transport.Close();
        await probe.Ended.Task.WaitAsync(Limit, Token);
        Assert.Equal(["{\"pedido\":1}"], await serving.WaitAsync(Limit, Token));
        // After the end: another close, a send and a lost connection raise nothing.
        transport.Close();
        transport.Send("tarde");
        server.Drop();
        await Task.Delay(300, Token);
        Assert.Equal(3, transport.ReadyState);
        Assert.Equal(["open", "message {\"ola\":1}", Close(kind)], probe.Events.ToArray());
    }

    /// <summary>Closing before the connection is accepted ends only once, with a single close event.</summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task CloseWhileConnectingEndsOnce(string kind)
    {
        using var server = new Loopback();
        var never = new TaskCompletionSource();
        _ = server.Accept(never.Task);
        var probe = Probe.Create(kind, server.Url);
        using var transport = probe.Transport;
        transport.Close();
        transport.Close();
        await probe.Ended.Task.WaitAsync(Limit, Token);
        await Task.Delay(300, Token);
        Assert.Equal([Close(kind)], probe.Events.ToArray());
    }

    /// <summary>An HTTP 503 refusal becomes a single failure event with the status, in each transport's format.</summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task RefusalWithStatus(string kind)
    {
        using var server = new Loopback();
        var accepted = server.Accept(Task.CompletedTask, refuse: 503);
        var probe = Probe.Create(kind, server.Url);
        using var transport = probe.Transport;
        var failure = await probe.Failed.Task.WaitAsync(Limit, Token);
        Assert.Equal(kind == "GeminiSocket" ? "refused 503" : "error Unexpected server response: 503", failure);
        await Task.Delay(300, Token);
        Assert.Equal([failure], probe.Events.ToArray());
    }

    /// <summary>Dispose twice closes the transport; a lost connection and Close() after it raise no events.</summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task DisposeRaisesNothing(string kind)
    {
        using var server = new Loopback();
        var go = new TaskCompletionSource();
        var accepted = server.Accept(go.Task);
        var probe = Probe.Create(kind, server.Url);
        go.SetResult();
        _ = (await accepted.WaitAsync(Limit, Token))!;
        await probe.Opened.Task.WaitAsync(Limit, Token);
        probe.Transport.Dispose();
        probe.Transport.Dispose();
        Assert.Equal(3, probe.Transport.ReadyState);
        // A connection lost after Dispose, and a close asked after it, raise nothing.
        server.Drop();
        probe.Transport.Close();
        await Task.Delay(300, Token);
        Assert.Equal(["open"], probe.Events.ToArray());
    }
}

/// <summary>The CloudSpeechProvider contract for Groq and Gemini, with the scripted server of CloudSpeechFakes.</summary>
[Collection(HierarchyGroup.Name)]
public sealed class CloudSpeechProviderTests
{
    /// <summary>The two providers, as theory data.</summary>
    public static TheoryData<string> Providers() => ["groq", "gemini"];

    static CloudSpeechProvider Make(string id, HttpClient http, string key = "dummy") =>
        id == "gemini" ? new GeminiSpeech(http, () => key) : new GroqSpeech(http, () => key);

    static string Success(string id, string text) => id == "gemini"
        ? "{\"steps\":[{\"content\":[{\"text\":\"" + text + "\",\"type\":\"text\"}]}]}"
        : "{\"text\":\"" + text + "\"}";

    static readonly float[] Clip = new float[16000];

    /// <summary>Without a key no request goes out, and the failure is of kind Other.</summary>
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task NoKeySendsNothing(string id)
    {
        var fake = new CloudSpeechFakes.Fake((_, _) => throw new InvalidOperationException("should not send"));
        using var http = new HttpClient(fake);
        var e = await Assert.ThrowsAsync<SpeechException>(() => Make(id, http, " ").Transcribe(Clip, "pt-BR", Token));
        Assert.Equal((SpeechFailure.Other, 0, 0), (e.Kind, e.Status, fake.Calls));
    }

    /// <summary>A 429 with a long wait becomes a quota failure, with the wait time and the Portuguese message.</summary>
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task LongLimitBecomesQuota(string id)
    {
        var fake = new CloudSpeechFakes.Fake((_, _) => CloudSpeechFakes.Reply(429, "{}", 30));
        using var http = new HttpClient(fake);
        var provider = Make(id, http);
        var e = await Assert.ThrowsAsync<SpeechException>(() => provider.Transcribe(Clip, "pt-BR", Token));
        Assert.Equal((SpeechFailure.Quota, 429, TimeSpan.FromSeconds(30), 1), (e.Kind, e.Status, e.Wait!.Value, fake.Calls));
        Assert.Equal($"Limite do {provider.Name} atingido. Tente de novo em 30 s.", e.Message);
    }

    /// <summary>A 429 with a short wait is waited for and retried once; a second short 429 is not waited for again.</summary>
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ShortLimitWaitsOnce(string id)
    {
        var fake = new CloudSpeechFakes.Fake((_, _) => CloudSpeechFakes.Reply(429, "{}", 0));
        var calls = 0;
        using var http = new HttpClient(new CloudSpeechFakes.Fake((_, _) => ++calls == 1 ? CloudSpeechFakes.Reply(429, "{}", 0)
            : CloudSpeechFakes.Reply(200, Success(id, " Piloto "))));
        Assert.Equal("Piloto", await Make(id, http).Transcribe(Clip, "pt-BR", Token));
        Assert.Equal(2, calls);
        // A second short 429 is not waited again.
        using var limited = new HttpClient(fake);
        var e = await Assert.ThrowsAsync<SpeechException>(() => Make(id, limited).Transcribe(Clip, "pt-BR", Token));
        Assert.Equal((SpeechFailure.Quota, 2), (e.Kind, fake.Calls));
    }

    /// <summary>Status 503, 401/403 and the others become Unavailable, Key and Other, with the transcription-refused message.</summary>
    [Theory]
    [InlineData("groq", 503, "Unavailable")]
    [InlineData("gemini", 503, "Unavailable")]
    [InlineData("groq", 401, "Key")]
    [InlineData("gemini", 403, "Key")]
    [InlineData("groq", 400, "Other")]
    [InlineData("gemini", 404, "Other")]
    public async Task RefusalClassified(string id, int status, string expected)
    {
        var kind = Enum.Parse<SpeechFailure>(expected);
        using var http = new HttpClient(new CloudSpeechFakes.Fake((_, _) => CloudSpeechFakes.Reply(status, "{}")));
        var e = await Assert.ThrowsAsync<SpeechException>(() => Make(id, http).Transcribe(Clip, "pt-BR", Token));
        Assert.Equal((kind, status), (e.Kind, e.Status));
        Assert.StartsWith($"Transcrição recusada ({status}). Verifique a chave", e.Message, StringComparison.Ordinal);
    }
}
