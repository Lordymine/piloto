// A client of one MCP server over stdio: newline-delimited JSON-RPC on its input and output.
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
namespace Piloto.Infrastructure;

/// <summary>
/// The MCP server answered 401: it needs an OAuth login (the challenge, when it says, names the authorization server).
/// </summary>
internal sealed class McpUnauthorizedException(string url, string? challenge)
    : Exception("MCP server returned 401 (authorization needed)")
{
    /// <summary>The server address that asked for authorization.</summary>
    internal string Url { get; } = url;
    /// <summary>Its WWW-Authenticate header, when it sent one.</summary>
    internal string? Challenge { get; } = challenge;
}

/// <summary>A tool an MCP server offers: its name, description and the JSON schema of its arguments.</summary>
internal sealed record McpTool(string Name, string Description, JsonObject Schema);

/// <summary>What an MCP tool returned: whether the server marked it as an error, and its text.</summary>
internal sealed record McpResult(bool IsError, string Text);

/// <summary>A document or file an MCP server exposes as a resource (its URI is what reads it).</summary>
internal sealed record McpResource(string Uri, string Name, string Description, string MimeType);

/// <summary>A prompt template an MCP server offers: its name, description and the arguments it takes (as the server declared them).</summary>
internal sealed record McpPrompt(string Name, string Description, JsonArray Arguments);

/// <summary>
/// One MCP server (Model Context Protocol): initialize, list its tools and call them, over stdio (a local
/// process) or Streamable HTTP (a remote address). Requests are sequential (one in flight at a time), as the
/// executor runs steps one by one; notifications from the server are skipped and its own requests are answered.
/// </summary>
internal sealed class McpServer : IDisposable
{
    readonly Link link;
    int next;

    /// <summary>A server on two streams (the tests use in-memory pipes); nothing is closed by <see cref="Dispose"/> here.</summary>
    internal McpServer(Stream input, Stream output) : this(new StdioLink(input, output)) { }

    McpServer(Link link) => this.link = link;

    /// <summary>Starts a server process and speaks to its standard input and output (its errors are drained, not read).</summary>
    internal static McpServer Start(string command, IEnumerable<string> arguments,
        IReadOnlyDictionary<string, string>? env = null, string? cwd = null) => new(StdioLink.Start(command, arguments, env, cwd));

    /// <summary>A server reached at an http(s) address (Streamable HTTP), with the headers the user configured.</summary>
    internal static McpServer Connect(string url, IReadOnlyDictionary<string, string>? headers) => new(new HttpLink(url, headers));

    /// <summary>The server's own name and version (from the initialize answer; null before it).</summary>
    internal string? Name { get; private set; }
    /// <summary>The server's version (from the initialize answer; null before it).</summary>
    internal string? Version { get; private set; }
    /// <summary>What the server says about using its tools (its instructions in the initialize answer; null if none).</summary>
    internal string? Instructions { get; private set; }

    /// <summary>The handshake: the protocol version we speak, our capabilities, and the initialized notification.</summary>
    internal async Task Initialize(CancellationToken ct)
    {
        var result = await Request("initialize", new JsonObject
        {
            ["protocolVersion"] = HttpLink.Protocol,
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "Piloto", ["version"] = "1.0" },
        }, ct);
        Name = (string?)result["serverInfo"]?["name"];
        Version = (string?)result["serverInfo"]?["version"];
        Instructions = (string?)result["instructions"];
        await link.Send(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" }, ct);
    }

    /// <summary>The tools the server offers (an empty list when it has none).</summary>
    internal async Task<McpTool[]> Tools(CancellationToken ct)
    {
        var result = await Request("tools/list", new JsonObject(), ct);
        return (result["tools"] as JsonArray)?.OfType<JsonObject>()
            .Select(t => new McpTool((string?)t["name"] ?? "", (string?)t["description"] ?? "",
                t["inputSchema"] as JsonObject ?? new JsonObject { ["type"] = "object" }))
            .Where(t => t.Name.Length > 0).ToArray() ?? [];
    }

    /// <summary>Calls one tool; the text parts of its content are joined (other kinds are named in brackets).</summary>
    internal async Task<McpResult> Call(string tool, JsonObject arguments, CancellationToken ct)
    {
        var result = await Request("tools/call",
            new JsonObject { ["name"] = tool, ["arguments"] = arguments.DeepClone() }, ct);
        var text = string.Join("\n", (result["content"] as JsonArray)?.OfType<JsonObject>().Select(part =>
            (string?)part["type"] == "text" ? (string?)part["text"] ?? ""
                : "[" + ((string?)part["type"] ?? "content") + "]") ?? []);
        var error = result["isError"] is JsonValue flag && flag.TryGetValue<bool>(out var isError) && isError;
        return new McpResult(error, text);
    }

    /// <summary>The resources the server offers (an empty list when it has none).</summary>
    internal async Task<McpResource[]> Resources(CancellationToken ct)
    {
        var result = await Request("resources/list", new JsonObject(), ct);
        return (result["resources"] as JsonArray)?.OfType<JsonObject>()
            .Select(r => new McpResource((string?)r["uri"] ?? "", (string?)r["name"] ?? "", (string?)r["description"] ?? "",
                (string?)r["mimeType"] ?? ""))
            .Where(r => r.Uri.Length > 0).ToArray() ?? [];
    }

    /// <summary>Reads one resource: its text contents joined (a binary one is noted with its size, never decoded).</summary>
    internal async Task<string> ReadResource(string uri, CancellationToken ct)
    {
        var result = await Request("resources/read", new JsonObject { ["uri"] = uri }, ct);
        var parts = new List<string>();
        foreach (var content in (result["contents"] as JsonArray)?.OfType<JsonObject>() ?? [])
        {
            if ((string?)content["text"] is { } text) parts.Add(text);
            else if ((string?)content["blob"] is { } blob)
                parts.Add("[" + ((string?)content["mimeType"] ?? "binary") + ", " + blob.Length + " base64 characters]");
        }
        return string.Join("\n", parts);
    }

    /// <summary>The prompts the server offers (an empty list when it has none).</summary>
    internal async Task<McpPrompt[]> Prompts(CancellationToken ct)
    {
        var result = await Request("prompts/list", new JsonObject(), ct);
        return (result["prompts"] as JsonArray)?.OfType<JsonObject>()
            .Select(p => new McpPrompt((string?)p["name"] ?? "", (string?)p["description"] ?? "",
                p["arguments"] as JsonArray ?? new JsonArray()))
            .Where(p => p.Name.Length > 0).ToArray() ?? [];
    }

    /// <summary>Fills one prompt: the text of its messages joined (a non-text part is named in brackets).</summary>
    internal async Task<string> GetPrompt(string name, JsonObject arguments, CancellationToken ct)
    {
        var result = await Request("prompts/get",
            new JsonObject { ["name"] = name, ["arguments"] = arguments.DeepClone() }, ct);
        return string.Join("\n", (result["messages"] as JsonArray)?.OfType<JsonObject>().Select(message =>
        {
            var content = message["content"];
            if ((string?)content?["text"] is { } text) return text;
            if ((string?)content?["type"] is { } type) return "[" + type + "]";
            return content is JsonValue v && v.TryGetValue<string>(out var plain) ? plain : "";
        }).Where(s => s.Length > 0) ?? []);
    }

    // One request and its answer: the server's notifications are skipped and its requests are refused at once.
    async Task<JsonObject> Request(string method, JsonObject parameters, CancellationToken ct)
    {
        int id = ++next;
        await link.Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters }, ct);
        while (await link.Receive(ct) is { } message)
        {
            if (message["id"] is JsonValue answer && answer.TryGetValue<int>(out var got) && got == id)
            {
                if (message["error"] is JsonObject error)
                    throw new InvalidDataException("MCP error: " + ((string?)error["message"] ?? "unknown"));
                return message["result"] as JsonObject ?? new JsonObject();
            }
            if (message["method"] is JsonValue && message["id"] is not null) await link.Send(ServerRequest(message), ct);
        }
        throw new InvalidDataException("The MCP server closed the connection.");
    }

    /// <summary>
    /// The answer to a request from the server: <c>ping</c> is acknowledged, <c>roots/list</c> says there is no
    /// workspace root, and anything else (sampling, elicitation) is refused as unsupported.
    /// </summary>
    internal static JsonObject ServerRequest(JsonObject request)
    {
        var id = request["id"]?.DeepClone();
        return ((string?)request["method"]) switch
        {
            "ping" => new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = new JsonObject() },
            "roots/list" => new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id,
                ["result"] = new JsonObject { ["roots"] = new JsonArray() } },
            var method => new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id,
                ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Method not found: " + method } },
        };
    }

    /// <summary>Ends the transport (a local process is killed; a remote one has nothing to close).</summary>
    public void Dispose() => link.Dispose();

    // How the messages travel: one line per message on stdio, one HTTP exchange on Streamable HTTP.
    abstract class Link : IDisposable
    {
        internal abstract Task Send(JsonObject message, CancellationToken ct);
        internal abstract Task<JsonObject?> Receive(CancellationToken ct);
        public abstract void Dispose();
    }

    sealed class StdioLink : Link
    {
        readonly StreamReader input;
        readonly StreamWriter output;
        readonly Process? process;

        internal StdioLink(Stream input, Stream output)
            : this(new StreamReader(input, Encoding.UTF8, false, 4096, leaveOpen: true),
                new StreamWriter(output, new UTF8Encoding(false), 4096, leaveOpen: true), null) { }

        StdioLink(StreamReader input, StreamWriter output, Process? process)
        {
            (this.input, this.output, this.process) = (input, output, process);
            output.NewLine = "\n";
            output.AutoFlush = true;
        }

        internal static StdioLink Start(string command, IEnumerable<string> arguments,
            IReadOnlyDictionary<string, string>? env = null, string? cwd = null)
        {
            var info = new ProcessStartInfo(command)
            {
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
                RedirectStandardError = true, CreateNoWindow = true,
            };
            if (cwd != null) info.WorkingDirectory = cwd;
            // The server inherits the app's environment; the configured values are added (or replace one).
            foreach (var (name, value) in env ?? new Dictionary<string, string>()) info.Environment[name] = value;
            foreach (var argument in arguments) info.ArgumentList.Add(argument);
            var process = Process.Start(info) ?? throw new InvalidDataException("Could not start the MCP server: " + command);
            // Drained so a chatty server never blocks on a full pipe.
            _ = process.StandardError.ReadToEndAsync();
            return new StdioLink(process.StandardOutput, process.StandardInput, process);
        }

        internal override async Task Send(JsonObject message, CancellationToken ct)
        {
            await output.WriteLineAsync(message.ToJsonString().AsMemory(), ct);
            await output.FlushAsync(ct);
        }

        internal override async Task<JsonObject?> Receive(CancellationToken ct)
        {
            while (await input.ReadLineAsync(ct) is { } line)
            {
                if (line.Length == 0) continue;
                try { if (JsonNode.Parse(line) is JsonObject message) return message; }
                catch (System.Text.Json.JsonException) { }
            }
            return null;
        }

        public override void Dispose()
        {
            try { output.Dispose(); } catch (Exception) { }
            if (process == null) return;
            try { input.Dispose(); } catch (Exception) { }
            try { if (!process.HasExited) process.Kill(true); } catch (Exception) { }
            try { process.Dispose(); } catch (Exception) { }
        }
    }

    sealed class HttpLink(string url, IReadOnlyDictionary<string, string>? headers) : Link
    {
        /// <summary>The MCP protocol version this client speaks.</summary>
        internal const string Protocol = "2025-06-18";
        static readonly HttpClient Client = new(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false })
            { Timeout = Timeout.InfiniteTimeSpan };
        readonly Queue<JsonObject> pending = new();
        string? session;

        internal override async Task Send(JsonObject message, CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(message.ToJsonString(), Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
            foreach (var (name, value) in headers ?? new Dictionary<string, string>())
                request.Headers.TryAddWithoutValidation(name, value);
            if (session != null)
            {
                request.Headers.TryAddWithoutValidation("Mcp-Session-Id", session);
                request.Headers.TryAddWithoutValidation("MCP-Protocol-Version", Protocol);
            }
            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.Headers.TryGetValues("Mcp-Session-Id", out var ids) && ids.FirstOrDefault() is { Length: > 0 } id)
                session = id;
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                throw new McpUnauthorizedException(url, response.Headers.TryGetValues("WWW-Authenticate", out var values)
                    ? values.FirstOrDefault() : null);
            if (!response.IsSuccessStatusCode)
                throw new InvalidDataException("MCP server returned " + (int)response.StatusCode);
            var text = await response.Content.ReadAsStringAsync(ct);
            // A notification is answered with 202 and no body.
            if (text.Length == 0) return;
            var media = response.Content.Headers.ContentType?.MediaType ?? "";
            foreach (var part in media.Contains("event-stream", StringComparison.OrdinalIgnoreCase) ? Events(text) : [text])
            {
                JsonNode? parsed;
                try { parsed = JsonNode.Parse(part); } catch (System.Text.Json.JsonException) { continue; }
                if (parsed is JsonArray batch) foreach (var one in batch.OfType<JsonObject>()) pending.Enqueue(one);
                else if (parsed is JsonObject one) pending.Enqueue(one);
            }
        }

        internal override Task<JsonObject?> Receive(CancellationToken _) =>
            Task.FromResult(pending.Count > 0 ? pending.Dequeue() : null);

        // SSE: one JSON per data line (other fields and blank lines are ignored).
        static IEnumerable<string> Events(string text) => text.Replace("\r", "").Split('\n')
            .Where(l => l.StartsWith("data:", StringComparison.Ordinal)).Select(l => l[5..].Trim())
            .Where(data => data.Length > 0);

        public override void Dispose() { }
    }
}

/// <summary>
/// One entry of mcp.json: the server's name and either the command that starts it (a local server) or its http(s)
/// address (a remote one), with optional headers for the remote case.
/// </summary>
internal sealed record McpConfig(string Name, string Command, string[] Args, string? Url = null,
    IReadOnlyDictionary<string, string>? Headers = null, IReadOnlyDictionary<string, string>? Env = null, string? Cwd = null);

/// <summary>
/// The MCP servers the user configured in mcp.json (beside memory.json): starts one on demand, lists its tools and
/// calls them. Servers stay up between calls (one per name, shared by the app) and close when unused for
/// <see cref="IdleSeconds"/> or at exit; calls are sequential, as the executor runs steps one by one.
/// </summary>
internal sealed class McpServers(string path)
{
    /// <summary>The default file: %LOCALAPPDATA%\SkydiveWindows\mcp.json, written by the user.</summary>
    internal static readonly string File = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkydiveWindows", "mcp.json");

    // The running servers by name, the gate that protects them, and the idle timer that ends them.
    static readonly Dictionary<string, (McpConfig Config, McpServer Server)> Running = new(StringComparer.OrdinalIgnoreCase);
    static readonly SemaphoreSlim Gate = new(1, 1);
    static System.Threading.Timer? idle;
    static long lastUse;
    static bool exitHooked;

    /// <summary>How long an unused server stays up, in seconds (the tests shorten it).</summary>
    internal static int IdleSeconds = 600;

    /// <summary>The configured servers (an empty list without the file; invalid JSON is an error with the file path).</summary>
    internal McpConfig[] Configured()
    {
        if (!System.IO.File.Exists(path)) return [];
        JsonObject? json;
        try { json = JsonNode.Parse(System.IO.File.ReadAllText(path)) as JsonObject; }
        catch (System.Text.Json.JsonException) { json = null; }
        if (json == null) throw new InvalidDataException("mcp.json is not a JSON object: " + path);
        return (json["servers"] as JsonArray)?.OfType<JsonObject>().Select(s => new McpConfig(
                (string?)s["name"] ?? "", (string?)s["command"] ?? "",
                (s["args"] as JsonArray)?.Select(a => (string?)a ?? "").ToArray() ?? [],
                (string?)s["url"],
                (s["headers"] as JsonObject)?.ToDictionary(h => h.Key, h => Expand((string?)h.Value ?? "")),
                (s["env"] as JsonObject)?.ToDictionary(e => e.Key, e => Expand((string?)e.Value ?? "")),
                (string?)s["cwd"]))
            // A server needs a name and a way to reach it: a command (local) or an http(s) address (remote).
            .Where(s => s.Name.Length > 0 && (s.Command.Length > 0
                || s.Url is { } address && (address.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                    || address.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))).ToArray() ?? [];
    }

    /// <summary>
    /// Expands ${NAME} in a configured value (an env value or a header) with the environment variable, so a token
    /// need not be written in mcp.json; a missing variable keeps the placeholder. <paramref name="variable"/> reads
    /// the values in the tests instead of the process environment.
    /// </summary>
    internal static string Expand(string text, Func<string, string?>? variable = null)
    {
        var lookup = variable ?? Environment.GetEnvironmentVariable;
        return System.Text.RegularExpressions.Regex.Replace(text, @"\$\{([A-Za-z_][A-Za-z0-9_]*)\}",
            m => lookup(m.Groups[1].Value) ?? m.Value);
    }

    /// <summary>What the user configured, as the model sees it (no server is started).</summary>
    internal string Names()
    {
        var list = Configured();
        var auth = new McpAuth(AuthFile);
        return list.Length == 0 ? "No MCP servers are configured (add them to mcp.json)."
            : "Configured MCP servers: " + string.Join(", ", list.Select(s => s.Name
                + (auth.Token(s.Name) != null ? " (signed in)" : ""))) + ".";
    }

    // The same server: same name, command, arguments, address and headers (a changed entry restarts it).
    static bool Same(McpConfig a, McpConfig b) => a.Name == b.Name && a.Command == b.Command
        && a.Args.SequenceEqual(b.Args) && a.Url == b.Url && a.Cwd == b.Cwd && Pairs(a.Headers).SequenceEqual(Pairs(b.Headers))
        && Pairs(a.Env).SequenceEqual(Pairs(b.Env));
    static IEnumerable<KeyValuePair<string, string>> Pairs(IReadOnlyDictionary<string, string>? values) =>
        (values ?? new Dictionary<string, string>()).OrderBy(h => h.Key, StringComparer.Ordinal);

    McpConfig Find(string name) => Configured().FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidDataException("No MCP server named " + name + ". " + Names());

    /// <summary>The OAuth tokens of the servers, beside mcp.json.</summary>
    internal string AuthFile => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path) ?? "", "mcp-auth.json");

    /// <summary>The configured server (its address, command and headers), or an error naming them.</summary>
    internal McpConfig Server(string name) => Find(name);

    /// <summary>The headers with the saved OAuth token (the user's own Authorization header wins).</summary>
    internal static Dictionary<string, string> WithToken(IReadOnlyDictionary<string, string>? headers, McpToken? token)
    {
        var merged = new Dictionary<string, string>(headers ?? new Dictionary<string, string>());
        if (token is { Access.Length: > 0 } && !merged.Keys.Any(k => k.Equals("Authorization", StringComparison.OrdinalIgnoreCase)))
            merged["Authorization"] = "Bearer " + token.Access;
        return merged;
    }

    /// <summary>
    /// Starts the server and completes its handshake, or returns the one already running for the same command (its
    /// state then lasts between calls). A changed command restarts it.
    /// </summary>
    internal async Task<McpServer> Connect(string name, CancellationToken ct)
    {
        var config = Find(name);
        await Gate.WaitAsync(ct);
        try
        {
            Volatile.Write(ref lastUse, Environment.TickCount64);
            // A saved OAuth token goes with the request (refreshed first when it expired).
            if (config.Url != null && new McpAuth(AuthFile).Token(config.Name) is { } saved)
            {
                McpToken? token = saved;
                if (token.Expired(DateTimeOffset.Now))
                    token = token.Refresh is { Length: > 0 }
                        ? await new McpAuth(AuthFile).Refresh(config.Name, token, ct) : null;
                config = config with { Headers = WithToken(config.Headers, token) };
            }
            if (Running.TryGetValue(config.Name, out var open) && Same(open.Config, config)) return open.Server;
            if (open.Server != null) { open.Server.Dispose(); Running.Remove(config.Name); }
            var server = config.Url != null ? McpServer.Connect(config.Url, config.Headers)
                : McpServer.Start(config.Command, config.Args, config.Env, config.Cwd);
            try { await server.Initialize(ct); }
            catch { server.Dispose(); throw; }
            Running[config.Name] = (config, server);
            if (idle == null)
            {
                idle = new System.Threading.Timer(_ => Expire(), null, 30000, 30000);
                if (!exitHooked) { exitHooked = true; AppDomain.CurrentDomain.ProcessExit += (_, _) => Close(); }
            }
            return server;
        }
        finally { Gate.Release(); }
    }

    /// <summary>Ends every running server now (also used at exit and by the manual test after its checks).</summary>
    internal static void Close()
    {
        if (!Gate.Wait(0)) return;
        try
        {
            idle?.Dispose();
            idle = null;
            foreach (var (_, server) in Running.Values) server.Dispose();
            Running.Clear();
        }
        finally { Gate.Release(); }
    }

    // The idle timer: ends the servers when nothing used them for IdleSeconds (skipped while a start runs).
    static void Expire()
    {
        if (Environment.TickCount64 - Volatile.Read(ref lastUse) < IdleSeconds * 1000L) return;
        Close();
    }

    /// <summary>The most characters of one tool schema shown in the list.</summary>
    internal const int MaxSchema = 800;
    /// <summary>The most characters of a server's instructions shown in the tool list.</summary>
    internal const int MaxInstructions = 2000;

    /// <summary>The tools of one server, with their descriptions and argument schemas, as a list for the model.</summary>
    internal async Task<string> Tools(string name, CancellationToken ct)
    {
        var server = await Connect(name, ct);
        var tools = await server.Tools(ct);
        var instructions = server.Instructions is { Length: > 0 } said
            ? name + " instructions: " + (said.Length > MaxInstructions ? said[..MaxInstructions] + "…" : said) + "\n" : "";
        if (tools.Length == 0) return instructions + name + " offers no tools.";
        return instructions + name + " tools:\n" + string.Join("\n", tools.Select(t =>
        {
            var schema = t.Schema.ToJsonString();
            if (schema.Length > MaxSchema) schema = schema[..MaxSchema] + "…";
            return "- " + t.Name + (t.Description.Length > 0 ? ": " + t.Description : "") + "\n  arguments: " + schema;
        }));
    }

    /// <summary>Calls one tool of one server.</summary>
    internal async Task<McpResult> Call(string name, string tool, JsonObject arguments, CancellationToken ct) =>
        await (await Connect(name, ct)).Call(tool, arguments, ct);

    /// <summary>The resources of one server, as a list for the model.</summary>
    internal async Task<string> Resources(string name, CancellationToken ct)
    {
        var server = await Connect(name, ct);
        var resources = await server.Resources(ct);
        return resources.Length == 0 ? name + " offers no resources."
            : name + " resources:\n" + string.Join("\n", resources.Select(r => "- " + r.Name + " (" + r.Uri + ")"
                + (r.Description.Length > 0 ? ": " + r.Description : "")));
    }

    /// <summary>Reads one resource of one server.</summary>
    internal async Task<string> ReadResource(string name, string uri, CancellationToken ct) =>
        await (await Connect(name, ct)).ReadResource(uri, ct);

    /// <summary>The prompts of one server, with their arguments, as a list for the model.</summary>
    internal async Task<string> Prompts(string name, CancellationToken ct)
    {
        var server = await Connect(name, ct);
        var prompts = await server.Prompts(ct);
        return prompts.Length == 0 ? name + " offers no prompts."
            : name + " prompts:\n" + string.Join("\n", prompts.Select(p => "- " + p.Name
                + (p.Description.Length > 0 ? ": " + p.Description : "")
                + (p.Arguments.Count > 0 ? "\n  arguments: " + p.Arguments.ToJsonString() : "")));
    }

    /// <summary>Fills one prompt of one server (the arguments it declared).</summary>
    internal async Task<string> GetPrompt(string name, string prompt, JsonObject arguments, CancellationToken ct) =>
        await (await Connect(name, ct)).GetPrompt(prompt, arguments, ct);
}