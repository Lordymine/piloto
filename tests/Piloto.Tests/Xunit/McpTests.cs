// MCP over stdio: the handshake, the tool list and a call, against a fake server on in-memory pipes.
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using Piloto.Infrastructure;
using Xunit;
namespace Piloto.Tests;
/// <summary>The protocol of McpServer: initialize, tools/list, tools/call and error answers.</summary>
public sealed class McpTests
{
    // One direction of a pipe: bytes queued by the writer, read by an awaiter (never a blocked thread).
    sealed class Wire : Stream
    {
        readonly Queue<byte> data = new();
        readonly object gate = new();
        bool closed;
        (byte[] Buffer, int Offset, int Count, TaskCompletionSource<int> Done)? pending;
        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override void Write(byte[] buffer, int offset, int count)
        {
            lock (gate)
            {
                for (int i = 0; i < count; i++) data.Enqueue(buffer[offset + i]);
                Answer();
            }
        }
        // Completes the pending read with what arrived (called with the lock held).
        void Answer()
        {
            if (pending is not { } read) return;
            int n = 0;
            while (n < read.Count && data.Count > 0) read.Buffer[read.Offset + n++] = data.Dequeue();
            pending = null;
            read.Done.TrySetResult(n);
        }
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count, default).GetAwaiter().GetResult();
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct)
        {
            lock (gate)
            {
                if (data.Count > 0 || closed)
                {
                    int n = 0;
                    while (n < count && data.Count > 0) buffer[offset + n++] = data.Dequeue();
                    return Task.FromResult(n);
                }
                var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
                pending = (buffer, offset, count, done);
                return done.Task;
            }
        }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct) =>
            MemoryMarshal.TryGetArray<byte>(buffer, out var segment)
                ? new ValueTask<int>(ReadAsync(segment.Array!, segment.Offset, segment.Count, ct))
                : base.ReadAsync(buffer, ct);
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct)
        {
            Write(buffer, offset, count);
            return Task.CompletedTask;
        }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct)
        {
            if (MemoryMarshal.TryGetArray(buffer, out var segment)) Write(segment.Array!, segment.Offset, segment.Count);
            else foreach (var b in buffer.Span) Write([b], 0, 1);
            return default;
        }
        public void CloseWrite()
        {
            lock (gate)
            {
                closed = true;
                if (pending is { } read) { pending = null; read.Done.TrySetResult(0); }
            }
        }
        public override void Flush() { }
        public override long Length => throw new NotSupportedException();
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    // The fake server: answers by method, with a notification before every answer (the client must skip it).
    static async Task Serve(TextReader input, TextWriter output, CancellationToken ct)
    {
        while (await input.ReadLineAsync(ct) is { } line)
        {
            var message = JsonNode.Parse(line)!.AsObject();
            if (message["method"] is not JsonValue m || !m.TryGetValue<string>(out var method)) continue;
            if (message["id"] is not { } id) continue; // a notification, like notifications/initialized
            var parameters = message["params"] as JsonObject ?? new JsonObject();
            JsonObject answer = method switch
            {
                "initialize" => new JsonObject
                {
                    ["protocolVersion"] = "2025-06-18",
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = "fake", ["version"] = "1.0" },
                },
                "tools/list" => new JsonObject
                {
                    ["tools"] = new JsonArray(new JsonObject
                    {
                        ["name"] = "echo", ["description"] = "Echoes the text",
                        ["inputSchema"] = new JsonObject { ["type"] = "object" },
                    }),
                },
                "tools/call" when (string?)parameters["name"] == "echo" => new JsonObject
                {
                    ["content"] = new JsonArray(new JsonObject { ["type"] = "text",
                        ["text"] = "echo " + ((string?)parameters["arguments"]!["text"] ?? "") }),
                    ["isError"] = false,
                },
                "tools/call" => new JsonObject
                {
                    ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "falhou" }),
                    ["isError"] = true,
                },
                "resources/list" => new JsonObject
                {
                    ["resources"] = new JsonArray(new JsonObject
                    {
                        ["uri"] = "test://doc", ["name"] = "Doc", ["mimeType"] = "text/plain",
                    }),
                },
                "resources/read" when (string?)parameters["uri"] == "test://doc" => new JsonObject
                {
                    ["contents"] = new JsonArray(
                        new JsonObject { ["uri"] = "test://doc", ["mimeType"] = "text/plain", ["text"] = "conteúdo" },
                        new JsonObject { ["uri"] = "test://img", ["mimeType"] = "image/png", ["blob"] = "AAAA" }),
                },
                "prompts/list" => new JsonObject
                {
                    ["prompts"] = new JsonArray(new JsonObject
                    {
                        ["name"] = "review", ["description"] = "Revisa um código",
                        ["arguments"] = new JsonArray(new JsonObject { ["name"] = "code", ["required"] = true }),
                    }),
                },
                "prompts/get" when (string?)parameters["name"] == "review" => new JsonObject
                {
                    ["description"] = "Revisa um código",
                    ["messages"] = new JsonArray(
                        new JsonObject { ["role"] = "user", ["content"] = new JsonObject { ["type"] = "text",
                            ["text"] = "Revise: " + ((string?)parameters["arguments"]?["code"] ?? "") } },
                        new JsonObject { ["role"] = "user", ["content"] = new JsonObject { ["type"] = "image",
                            ["data"] = "AAAA" } }),
                },
                _ => throw new InvalidOperationException("unexpected method " + method),
            };
            await output.WriteLineAsync(new JsonObject { ["jsonrpc"] = "2.0",
                ["method"] = "notifications/message", ["params"] = new JsonObject { ["level"] = "info" } }.ToJsonString());
            await output.WriteLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(),
                ["result"] = answer }.ToJsonString());
        }
    }

    /// <summary>A server request is answered: ping and roots/list are supported, the others are refused.</summary>
    [Fact]
    public void AnswersServerRequests()
    {
        static JsonObject Request(string json) => JsonNode.Parse(json)!.AsObject();
        Assert.Equal("{\"jsonrpc\":\"2.0\",\"id\":7,\"result\":{}}",
            McpServer.ServerRequest(Request("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"ping\"}")).ToJsonString());
        Assert.Equal("{\"jsonrpc\":\"2.0\",\"id\":8,\"result\":{\"roots\":[]}}",
            McpServer.ServerRequest(Request("{\"jsonrpc\":\"2.0\",\"id\":8,\"method\":\"roots/list\"}")).ToJsonString());
        var refused = McpServer.ServerRequest(Request("{\"jsonrpc\":\"2.0\",\"id\":9,\"method\":\"sampling/createMessage\"}"));
        Assert.Equal(-32601, (int?)refused["error"]?["code"]);
        Assert.Contains("sampling/createMessage", (string?)refused["error"]?["message"]);
    }

    /// <summary>The handshake names the server, the tool list comes back and a call returns its text or its error flag.</summary>
    [Fact]
    public async Task InitializesListsAndCalls()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var toServer = new Wire();
        var toClient = new Wire();
        var serving = Task.Run(() => Serve(new StreamReader(toServer, Encoding.UTF8, false, 4096, leaveOpen: true),
            new StreamWriter(toClient, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" },
            limit.Token), limit.Token);
        var mcp = new McpServer(toClient, toServer);
        // Where the protocol stopped, if it does: a guard turns a hang into a failure with that place.
        var progress = "start";
        var work = Task.Run(async () =>
        {
            progress = "initialize";
            await mcp.Initialize(limit.Token);
            Assert.Equal("fake", mcp.Name);
            Assert.Equal("1.0", mcp.Version);
            progress = "tools";
            var tool = Assert.Single(await mcp.Tools(limit.Token));
            Assert.Equal("echo", tool.Name);
            Assert.Equal("Echoes the text", tool.Description);
            progress = "call echo";
            var ok = await mcp.Call("echo", new JsonObject { ["text"] = "oi" }, limit.Token);
            Assert.False(ok.IsError);
            Assert.Equal("echo oi", ok.Text);
            progress = "call fail";
            var bad = await mcp.Call("fail", new JsonObject(), limit.Token);
            Assert.True(bad.IsError);
            Assert.Equal("falhou", bad.Text);
            progress = "resources";
            var resource = Assert.Single(await mcp.Resources(limit.Token));
            Assert.Equal(("test://doc", "Doc", "text/plain"), (resource.Uri, resource.Name, resource.MimeType));
            progress = "read resource";
            // The text comes as it is; a binary part is only described, never decoded.
            Assert.Equal("conteúdo\n[image/png, 4 base64 characters]", await mcp.ReadResource("test://doc", limit.Token));
            progress = "prompts";
            var prompt = Assert.Single(await mcp.Prompts(limit.Token));
            Assert.Equal(("review", "Revisa um código", 1), (prompt.Name, prompt.Description, prompt.Arguments.Count));
            progress = "get prompt";
            // The text messages are joined; a non-text part is named, never decoded.
            Assert.Equal("Revise: x\n[image]",
                await mcp.GetPrompt("review", new JsonObject { ["code"] = "x" }, limit.Token));
            progress = "done";
        }, limit.Token);
        var finished = await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(15), limit.Token));
        Assert.True(finished == work, "the MCP protocol stopped at: " + progress);
        await work;
        mcp.Dispose();
        toServer.CloseWrite();
        await serving;
    }

    // A minimal HTTP server for the Streamable HTTP transport: one request per connection, JSON answers (or SSE
    // for a tool call), a session id after initialize.
    static int FreePort()
    {
        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        var port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    static async Task ServeHttp(System.Net.Sockets.TcpListener listener, List<(string Method, string? Session, string? Test)> seen,
        CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            System.Net.Sockets.TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(ct); } catch (Exception) { return; }
            using (client)
            {
                var stream = client.GetStream();
                var (headers, body) = await ReadHttp(stream, ct);
                var message = JsonNode.Parse(body)!.AsObject();
                var method = (string?)message["method"] ?? "";
                var id = message["id"]?.DeepClone();
                lock (seen) seen.Add((method, headers.GetValueOrDefault("Mcp-Session-Id"), headers.GetValueOrDefault("X-Test")));
                if (id == null) { await WriteHttp(stream, "202 Accepted", new Dictionary<string, string>(), "", ct); continue; }
                JsonObject result = method switch
                {
                    "initialize" => new JsonObject { ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JsonObject(),
                        ["serverInfo"] = new JsonObject { ["name"] = "httpfake", ["version"] = "2.0" } },
                    "tools/list" => new JsonObject { ["tools"] = new JsonArray(new JsonObject { ["name"] = "echo",
                        ["description"] = "Echoes", ["inputSchema"] = new JsonObject { ["type"] = "object" } }) },
                    "tools/call" => new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "text",
                        ["text"] = "echo " + ((string?)message["params"]?["arguments"]?["text"] ?? "") }), ["isError"] = false },
                    _ => throw new InvalidOperationException("unexpected " + method),
                };
                var reply = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result }.ToJsonString();
                var extra = method == "initialize" ? new Dictionary<string, string> { ["Mcp-Session-Id"] = "test-session" }
                    : new Dictionary<string, string>();
                if (method == "tools/call")
                {
                    extra["Content-Type"] = "text/event-stream";
                    await WriteHttp(stream, "200 OK", extra, "event: message\ndata: " + reply + "\n\n", ct);
                }
                else
                {
                    extra["Content-Type"] = "application/json";
                    await WriteHttp(stream, "200 OK", extra, reply, ct);
                }
            }
        }
    }

    static async Task<(Dictionary<string, string> Headers, string Body)> ReadHttp(Stream stream, CancellationToken ct)
    {
        var reader = new StreamReader(stream, Encoding.ASCII, false, 4096, leaveOpen: true);
        _ = await reader.ReadLineAsync(ct);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (await reader.ReadLineAsync(ct) is { Length: > 0 } line)
        {
            int at = line.IndexOf(':');
            if (at > 0) headers[line[..at].Trim()] = line[(at + 1)..].Trim();
        }
        int length = headers.TryGetValue("Content-Length", out var size) && int.TryParse(size, out var n) ? n : 0;
        var buffer = new char[length];
        int read = 0;
        while (read < length)
        {
            int got = await reader.ReadAsync(buffer.AsMemory(read), ct);
            if (got <= 0) break;
            read += got;
        }
        return (headers, new string(buffer, 0, read));
    }

    static async Task WriteHttp(Stream stream, string status, Dictionary<string, string> headers, string body, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var head = new StringBuilder("HTTP/1.1 ").Append(status).Append("\r\n");
        foreach (var (name, value) in headers) head.Append(name).Append(": ").Append(value).Append("\r\n");
        head.Append("Content-Length: ").Append(bytes.Length).Append("\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), ct);
        await stream.WriteAsync(bytes, ct);
        await stream.FlushAsync(ct);
    }

    /// <summary>Over Streamable HTTP: JSON answers, an SSE answer for a call, the session id after initialize and the configured header.</summary>
    [Fact]
    public async Task SpeaksStreamableHttp()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, FreePort());
        listener.Start();
        var seen = new List<(string Method, string? Session, string? Test)>();
        var serving = ServeHttp(listener, seen, limit.Token);
        try
        {
            var mcp = McpServer.Connect("http://127.0.0.1:" + ((System.Net.IPEndPoint)listener.LocalEndpoint).Port + "/mcp",
                new Dictionary<string, string> { ["X-Test"] = "1" });
            await mcp.Initialize(limit.Token);
            Assert.Equal("httpfake", mcp.Name);
            Assert.Equal("2.0", mcp.Version);
            Assert.Equal("echo", Assert.Single(await mcp.Tools(limit.Token)).Name);
            var result = await mcp.Call("echo", new JsonObject { ["text"] = "oi" }, limit.Token);
            Assert.False(result.IsError);
            Assert.Equal("echo oi", result.Text);
            mcp.Dispose();
        }
        finally
        {
            listener.Stop();
            await serving;
        }
        Assert.Contains(seen, s => s.Method == "notifications/initialized");
        Assert.Contains(seen, s => s.Method == "tools/list" && s.Session == "test-session" && s.Test == "1");
        Assert.Contains(seen, s => s.Method == "tools/call" && s.Session == "test-session");
    }
}