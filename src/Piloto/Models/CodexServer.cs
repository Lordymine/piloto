// The Codex app-server. JSON lines on the private child process pipes.
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Piloto.Infrastructure;
using Piloto.Compat;
namespace Piloto.Models;

/// <summary>The transport a Subscription talks to: CodexServer in production, a mock in the tests.</summary>
internal interface ICodexTransport
{
    /// <summary>Initializes the protocol and reads the account; true when the login is a ChatGPT account.</summary>
    Task<bool> Account();
    /// <summary>A JSON-RPC request; completes with the response's <c>result</c> or fails with the error message.</summary>
    Task<JsonNode?> Request(string method, object? parameters = null);
    /// <summary>Sends a JSON message (notification or response) without waiting for a reply.</summary>
    void Send(object message);
    /// <summary>Closes the transport; with a non-null <c>message</c>, rejects the pending requests and reports the error in OnError.</summary>
    void Close(string? message = null);
    /// <summary>Receives the error message when the transport drops or is closed with a reason.</summary>
    Action<string>? OnError { get; set; }
    /// <summary>Receives each server notification (a message with <c>method</c>), on the UI thread.</summary>
    Action<JsonObject>? OnEvent { get; set; }
}

/// <summary>
/// The Codex CLI app-server as a child process: JSON lines over stdin/stdout, requests with
/// an id and a 30 s timeout, notifications in <c>OnEvent</c>. The child's lines and events return to the creator's context.
/// </summary>
internal sealed class CodexServer : ICodexTransport, IDisposable
{
    readonly Process? child;
    readonly Action<string> write;
    readonly object gate = new();
    readonly Dictionary<int, Action<JsonObject>> pending = [];
    // Node delivers lines and child events on its loop; here they return to the creator's context.
    readonly SynchronizationContext? context = SynchronizationContext.Current;
    int seq;
    System.Threading.Channels.ChannelWriter<string>? writers;
    /// <summary>True after <c>Close</c>; the server ignores input and fails new requests.</summary>
    internal bool Closed { get; private set; }
    /// <inheritdoc/>
    public Action<string>? OnError { get; set; }
    /// <inheritdoc/>
    public Action<JsonObject>? OnEvent { get; set; }

    /// <summary>
    /// The Codex command on Windows: the standalone CLI, the npm shim or the npm package run by Node. Looks in
    /// ~/.local/bin, the .codex standalone, the APPDATA npm and the PATH; throws if Codex is not found.
    /// </summary>
    internal static (string Program, string[] Args) Command(IReadOnlyDictionary<string, string?>? env = null, Func<string,
        bool>? exists = null)
    {
        env ??= Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
            .ToDictionary(e => (string)e.Key, e => (string?)e.Value, StringComparer.OrdinalIgnoreCase);
        exists ??= File.Exists;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var folders = new List<string?>
        {
            Path.Combine(home, ".local", "bin"),
            Path.Combine(home, ".codex", "packages", "standalone", "current", "bin"),
            Path.Combine(env.GetValueOrDefault("APPDATA") is { Length: > 0 } appData ? appData : home, "npm"),
        };
        folders.AddRange((env.GetValueOrDefault("PATH") ?? "").Split(Path.PathSeparator));
        foreach (var dir in folders.Where(d => !string.IsNullOrEmpty(d)))
        {
            var file = Path.Combine(dir!, "codex.exe");
            if (exists(file))
            {
                string real;
                try { real = RealPath(file); } catch (IOException) { real = file; }
                if (!real.EndsWith(".js", StringComparison.Ordinal)) return (file, []);
                var node = Path.Combine(Path.GetDirectoryName(file)!, "node");
                return (exists(node) ? node : "node", [real]);
            }
            var js = Path.Combine(dir!, "node_modules", "@openai", "codex", "bin", "codex.js");
            if (exists(js)) return ("node.exe", [js]);
        }
        throw new InvalidOperationException("Install Codex CLI, then reopen Settings and sign in with ChatGPT.");
    }
    // realpathSync: every symbolic link along the path is resolved.
    static string RealPath(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full)!;
        var current = root;
        foreach (var part in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (info.LinkTarget != null) current = info.ResolveLinkTarget(true)?.FullName ?? current;
        }
        return current;
    }
    /// <summary>Starts the child process; the tests replace it so that nothing runs.</summary>
    internal static Func<ProcessStartInfo, Process?> Spawn = Process.Start;

    /// <summary>A transport whose stdin is a callback: the tests feed stdout lines with <c>Receive</c>.</summary>
    internal CodexServer(Action<string> sink) => write = sink;
    /// <summary>The child's pipes: production after the spawn, and tests that write stdout lines.</summary>
    internal CodexServer(TextWriter stdin, TextReader stdout)
    {
        write = Writer(stdin);
        _ = Read(stdout);
    }
    // child.stdin.write(): queued, so a stalled child never blocks the caller.
    Action<string> Writer(TextWriter stdin)
    {
        var queue = System.Threading.Channels.Channel.CreateUnbounded<string>();
        writers = queue.Writer;
        _ = Task.Run(async () =>
        {
            try
            {
                await foreach (var line in queue.Reader.ReadAllAsync())
                {
                    if (Closed) break;
                    await stdin.WriteAsync(line + "\n");
                    await stdin.FlushAsync();
                }
            }
            catch (Exception) { Post(() => Close("Lost the connection to Codex.")); }
        });
        return line => queue.Writer.TryWrite(line);
    }
    /// <summary>
    /// Launches <c>codex app-server --stdio</c> with the filtered environment (CodexEnvironment) and without shell/apps tools.
    /// A spawn failure is reported by <c>Close</c> after the caller has set OnError.
    /// </summary>
    internal CodexServer()
    {
        var (program, args) = Command();
        var info = new ProcessStartInfo(program)
        {
            WorkingDirectory = Path.TrimEndingDirectorySeparator(Path.GetTempPath()),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            // stdio "ignore" for stderr: drained and discarded.
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var arg in args.Concat(["app-server", "--stdio", "-c", "model_provider=\"openai\"", "-c",
            "web_search=\"disabled\"", "-c", "features.shell_tool=false", "-c", "features.apps=false"]))
            info.ArgumentList.Add(arg);
        CodexEnvironment.Filter(info);
        try { child = Spawn(info); }
        // child.once("error"): reported after the caller has set onError.
        catch (Exception) { write = _ => { }; _ = Later(() => Close("Could not launch Codex. Check the CLI installation.")); return; }
        if (child == null) { write = _ => { }; return; }
        write = Writer(child.StandardInput);
        _ = child.StandardError.BaseStream.CopyToAsync(Stream.Null);
        child.Exited += (_, _) => Post(() => Close("Codex stopped. Update the Codex CLI and retry."));
        child.EnableRaisingEvents = true;
        _ = Read(child.StandardOutput);
    }
    async Task Later(Action action) { await Task.Yield(); Post(action); }
    void Post(Action action) { if (context != null) context.Post(_ => action(), null); else action(); }
    async Task Read(TextReader reader)
    {
        try
        {
            // readline also ends a line at U+2028 and U+2029.
            while (await reader.ReadLineAsync().ConfigureAwait(false) is string line)
                foreach (var part in line.Split([(char)0x2028, (char)0x2029])) Post(() => Receive(part));
        }
        catch (Exception) { }
    }
    /// <summary>
    /// Handles a stdout line: notifications go to <c>OnEvent</c> (server requests that are not item/tool/call receive
    /// -32601) and responses resolve the pending request with the same id. Lines that are not JSON are ignored.
    /// </summary>
    internal void Receive(string line)
    {
        if (Closed) return;
        JsonObject? msg;
        try { msg = Js.Parse(line) as JsonObject; }
        catch (JsonException) { return; }
        if (msg == null) return;
        if (LocalServices.Truthy(msg["method"]))
        {
            if (msg["id"] != null && !(msg["method"] is JsonValue m && m.TryGetValue<string>(out var name) && name == "item/tool/call"))
            {
                Send(new JsonObject { ["id"] = msg["id"]!.DeepClone(),
                    ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Unsupported request" } });
                return;
            }
            OnEvent?.Invoke(msg);
        }
        else if (msg["id"] is JsonValue id && id.TryGetValue<double>(out var number) && number == Math.Floor(number)
            && number is >= 1 and <= int.MaxValue)
        {
            Action<JsonObject>? handler;
            lock (gate) pending.TryGetValue((int)number, out handler);
            handler?.Invoke(msg);
        }
    }
    /// <inheritdoc/>
    public void Send(object message)
    {
        if (!Closed) write(Js.Stringify(message));
    }
    /// <inheritdoc/>
    public Task<JsonNode?> Request(string method, object? parameters = null)
    {
        if (Closed) return Task.FromException<JsonNode?>(new IOException("Codex disconnected."));
        // Inline continuations: the caller installs its state before the next stdout line is handled.
        var reply = new TaskCompletionSource<JsonNode?>();
        int id;
        System.Threading.Timer? timer = null;
        lock (gate)
        {
            id = ++seq;
            pending[id] = msg =>
            {
                timer?.Dispose();
                lock (gate) pending.Remove(id);
                if (LocalServices.Truthy(msg["error"]))
                {
                    var text = (msg["error"] as JsonObject)?["message"];
                    reply.TrySetException(new IOException(LocalServices.Truthy(text)
                        ? (text is JsonValue v && v.TryGetValue<string>(out var s) ? s : text!.ToJsonString()) : "Codex request failed."));
                }
                else reply.TrySetResult(msg["result"]?.DeepClone());
            };
        }
        timer = new System.Threading.Timer(_ => Post(() =>
        {
            Action<JsonObject>? handler;
            lock (gate) pending.TryGetValue(id, out handler);
            handler?.Invoke(new JsonObject { ["error"] = new JsonObject { ["message"] = "Codex timed out during " + method } });
        }), null, 30000, Timeout.Infinite);
        Send(new { id, method, @params = parameters ?? new { } });
        return reply.Task;
    }
    /// <inheritdoc/>
    public async Task<bool> Account()
    {
        await Request("initialize", new
        {
            clientInfo = new { name = "piloto", title = "Piloto", version = AppVersion.Current },
            capabilities = new { experimentalApi = true },
        });
        Send(new { method = "initialized", @params = new { } });
        var res = await Request("account/read", new { refreshToken = false });
        return ((res as JsonObject)?["account"] as JsonObject)?["type"] is JsonValue type && type.TryGetValue<string>(out var t)
            && t == "chatgpt";
    }
    /// <inheritdoc/>
    public void Close(string? message = null)
    {
        Action<JsonObject>[] waiting;
        lock (gate)
        {
            if (Closed) return;
            Closed = true;
            waiting = [.. pending.Values];
        }
        writers?.TryComplete();
        foreach (var reject in waiting) reject(new JsonObject { ["error"] = new JsonObject { ["message"] = message ?? "Cancelled" } });
        if (child != null)
        {
            try { child.StandardInput.Close(); } catch (Exception) { }
            try { if (!child.HasExited) child.Kill(true); } catch (Exception) { }
        }
        if (message != null) OnError?.Invoke(message);
    }
    /// <summary>Closes the server (ends the child process) and releases the Process.</summary>
    public void Dispose() { Close(); child?.Dispose(); }
}
