// A hidden browser page kept open between steps, driven by the Chrome DevTools Protocol.
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
namespace Piloto.Desktop;

/// <summary>
/// A hidden Chrome/Edge page reused by the following steps: the first call opens it, later calls act on the same page
/// (and can open another address), and it closes on request or after <see cref="IdleSeconds"/> without use. The browser
/// is reached over the DevTools Protocol on a loopback port it chooses itself, with a throwaway profile.
/// </summary>
internal static class HeadlessBrowser
{
    internal sealed record Input(string Selector, string? Insert);

    /// <summary>A script error in the page: the browser and the page are still usable, so it does not close them.</summary>
    internal sealed class ScriptException(string message) : Exception(message);

    /// <summary>The most characters returned to the model.</summary>
    internal const int MaxChars = 20000;
    /// <summary>The largest message accepted from the browser, in bytes.</summary>
    internal const int MaxMessage = 8 * 1024 * 1024;
    /// <summary>How long an unused page stays open, in seconds (the tests shorten it).</summary>
    internal static int IdleSeconds = 120;

    // One page at a time, and the browser process behind it.
    static readonly SemaphoreSlim Gate = new(1, 1);
    static Live? live;
    static long lastUse;
    static System.Threading.Timer? idle;
    static bool exitHooked;

    /// <summary>
    /// Opens <paramref name="url"/> (when given) in the shared page of <paramref name="exe"/>, runs <paramref name="script"/>
    /// (or reads the page text when it is null) and returns the result as text, cut at <see cref="MaxChars"/>. Without a url it
    /// reuses the open page. A script error keeps it (the page is still usable); any other failure closes it, since the
    /// page state is then unknown.
    /// </summary>
    internal static async Task<string> Run(string exe, string? url, string? script, CancellationToken ct, Input? input = null)
    {
        await Gate.WaitAsync(ct);
        try
        {
            if (live != null && live.Exe != exe) Close();
            if (live == null && url == null) throw new InvalidDataException("No page is open: give the url again.");
            live ??= await Start(exe, ct);
            Volatile.Write(ref lastUse, Environment.TickCount64);
            if (url != null) await live.Cdp.Navigate(url, ct);
            if (input != null) await live.Cdp.Interact(input, ct);
            var result = await live.Cdp.Read(script, ct);
            Volatile.Write(ref lastUse, Environment.TickCount64);
            return result;
        }
        catch (ScriptException) { throw; }
        catch
        {
            Close();
            throw;
        }
        finally { Gate.Release(); }
    }

    /// <summary>Closes the page and its browser now (also called by the idle timer and on exit).</summary>
    internal static void Close()
    {
        var closing = live;
        live = null;
        idle?.Dispose();
        idle = null;
        if (closing == null) return;
        try { closing.Socket.Dispose(); } catch (Exception) { }
        try { if (!closing.Process.HasExited) closing.Process.Kill(true); } catch (Exception) { }
        try { closing.Process.Dispose(); } catch (Exception) { }
        try { Directory.Delete(closing.Profile, true); } catch (Exception) { }
    }

    // The idle timer: closes the page when nothing used it for IdleSeconds (skipped while a call runs).
    static void Expire()
    {
        if (Environment.TickCount64 - Volatile.Read(ref lastUse) < IdleSeconds * 1000L) return;
        if (!Gate.Wait(0)) return;
        try { Close(); } finally { Gate.Release(); }
    }

    static async Task<Live> Start(string exe, CancellationToken ct)
    {
        var profile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "piloto-browser-" + Guid.NewGuid().ToString("N"));
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
        };
        foreach (var argument in Arguments(profile)) info.ArgumentList.Add(argument);
        var process = Process.Start(info) ?? throw new InvalidDataException("Could not start the browser.");
        try
        {
            // Drained so the browser never blocks on a full pipe; the page is read over the protocol.
            _ = process.StandardOutput.ReadToEndAsync(ct);
            _ = process.StandardError.ReadToEndAsync(ct);
            var port = await WaitForPort(profile, ct);
            var socket = new ClientWebSocket();
            try { await socket.ConnectAsync(new Uri(await PageTarget(port, ct)), ct); }
            catch { socket.Dispose(); throw; }
            var page = new Cdp(socket);
            await page.Call("Page.enable", null, ct);
            await page.Call("Runtime.enable", null, ct);
            Volatile.Write(ref lastUse, Environment.TickCount64);
            idle = new System.Threading.Timer(_ => Expire(), null, 15000, 15000);
            if (!exitHooked)
            {
                exitHooked = true;
                AppDomain.CurrentDomain.ProcessExit += (_, _) => Close();
            }
            return new Live(exe, process, socket, profile, page);
        }
        catch
        {
            try { if (!process.HasExited) process.Kill(true); } catch (Exception) { }
            process.Dispose();
            try { Directory.Delete(profile, true); } catch (Exception) { }
            throw;
        }
    }

    /// <summary>The arguments of a headless browser: a throwaway profile and a debugging port chosen by the system.</summary>
    internal static string[] Arguments(string profile) =>
        ["--headless=new", "--disable-gpu", "--disable-extensions", "--mute-audio", "--no-first-run",
            "--no-default-browser-check", "--remote-debugging-port=0", "--user-data-dir=" + profile, "about:blank"];

    // The debugging port the browser wrote in its profile (first line of DevToolsActivePort).
    static async Task<int> WaitForPort(string profile, CancellationToken ct)
    {
        var file = System.IO.Path.Combine(profile, "DevToolsActivePort");
        for (int i = 0; i < 100; i++)
        {
            try
            {
                var lines = await File.ReadAllLinesAsync(file, ct);
                if (lines.Length > 0 && int.TryParse(lines[0], System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var port) && port > 0) return port;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            await Task.Delay(100, ct);
        }
        throw new InvalidDataException("The browser did not start.");
    }

    // The WebSocket address of the first page target of the browser.
    static async Task<string> PageTarget(int port, CancellationToken ct)
    {
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false })
            { Timeout = Timeout.InfiniteTimeSpan };
        var json = JsonNode.Parse(await http.GetStringAsync("http://127.0.0.1:" + port + "/json/list", ct));
        var page = (json as JsonArray)?.OfType<JsonObject>().FirstOrDefault(t => (string?)t["type"] == "page");
        return (string?)page?["webSocketDebuggerUrl"] ?? throw new InvalidDataException("The browser has no page.");
    }

    // The running page: its browser process, socket, throwaway profile and protocol.
    sealed record Live(string Exe, Process Process, ClientWebSocket Socket, string Profile, Cdp Cdp);

    // Sequential requests and events over one WebSocket: each call waits for its own response and keeps the
    // events that arrive meanwhile for WaitEvent.
    sealed class Cdp(ClientWebSocket socket)
    {
        int next;
        readonly List<JsonObject> events = [];
        // The most events kept while waiting for one: a long-lived page fires thousands, and only the recent ones
        // can still be the event a caller waits for.
        const int MaxEvents = 200;

        /// <summary>Opens the address and waits for the load (a same-page navigation has no load event).</summary>
        internal async Task Navigate(string url, CancellationToken ct)
        {
            events.Clear();
            var navigation = await Call("Page.navigate", new JsonObject { ["url"] = url }, ct);
            if (Error(navigation) is string refused) throw new InvalidDataException("The page did not open: " + refused);
            if ((string?)navigation?["result"]?["errorText"] is { Length: > 0 } failed)
                throw new InvalidDataException("The page did not open: " + failed);
            if (navigation?["result"]?["loaderId"] == null) return;
            await WaitEvent("Page.loadEventFired", ct);
            // A short grace for content the page fetches right after the load.
            await Task.Delay(300, ct);
        }

        internal async Task Interact(Input input, CancellationToken ct)
        {
            // Only the isolated page receives these events. Recheck hit testing after hover and focus after click.
            async Task<(double X, double Y)> Locate(string phase)
            {
                string result = await Read($$"""
                    (() => {
                      const nodes = document.querySelectorAll({{System.Text.Json.JsonSerializer.Serialize(input.Selector)}});
                      if (nodes.length !== 1) return null;
                      const el = nodes[0], phase = '{{phase}}';
                      if (!el.matches('input, textarea') && {{(input.Insert != null ? "true" : "false")}}) return null;
                      if (el.matches(':disabled, input[type=password], input[type=file]')) return null;
                      if ({{(input.Insert != null ? "true" : "false")}} &&
                          (el.readOnly || !['text','textarea','email','url','tel','search'].includes(el.type))) return null;
                      if (phase === 'focus' && document.activeElement !== el) return null;
                      if (phase === 'start') el.scrollIntoView({block:'center', inline:'center', behavior:'instant'});
                      const r = el.getBoundingClientRect(), x = r.x+r.width/2, y = r.y+r.height/2;
                      return el.contains(document.elementFromPoint(x,y)) ? [x,y] : null;
                    })()
                    """, ct);
                if (result.Length == 0 || JsonNode.Parse(result) is not JsonArray { Count: 2 } xy)
                    throw new ScriptException("No unique, visible, compatible browser target.");
                return ((double)xy[0]!, (double)xy[1]!);
            }

            var point = await Locate("start");
            async Task Mouse(string type, int buttons)
            {
                bool move = type == "mouseMoved";
                var reply = await Call("Input.dispatchMouseEvent", new JsonObject {
                    ["type"] = type, ["x"] = point.X, ["y"] = point.Y, ["buttons"] = buttons,
                    ["button"] = move ? "none" : "left", ["clickCount"] = move ? 0 : 1 }, ct);
                if (Error(reply) is string error) throw new InvalidDataException(error);
            }
            await Mouse("mouseMoved", 0);
            if (point != await Locate("hover")) throw new ScriptException("Browser target moved.");
            await Mouse("mousePressed", 1);
            await Mouse("mouseReleased", 0);
            if (input.Insert is { } text)
            {
                await Locate("focus");
                var reply = await Call("Input.insertText", new JsonObject { ["text"] = text }, ct);
                if (Error(reply) is string error) throw new InvalidDataException(error);
            }
        }

        /// <summary>Runs the script (or reads the page text) and returns its value as text.</summary>
        internal async Task<string> Read(string? script, CancellationToken ct)
        {
            // The default read also says where the page is: the model needs the address and title after a redirect.
            var expression = string.IsNullOrWhiteSpace(script)
                ? "location.href + '\\n' + document.title + '\\n\\n' + (document.body ? document.body.innerText : document.documentElement.innerText)"
                : script;
            var evaluated = await Call("Runtime.evaluate", new JsonObject { ["expression"] = expression,
                ["returnByValue"] = true, ["awaitPromise"] = true }, ct);
            if (Error(evaluated) is string error) throw new InvalidDataException("The browser refused: " + error);
            var outcome = evaluated?["result"];
            if ((string?)outcome?["exceptionDetails"]?["exception"]?["description"] is { Length: > 0 } exception)
                throw new ScriptException("The script failed: " + exception);
            if ((string?)outcome?["exceptionDetails"]?["text"] is { Length: > 0 } text) throw new ScriptException("The script failed: " + text);
            var value = outcome?["result"]?["value"];
            var shown = value is JsonValue v && v.TryGetValue<string>(out var s) ? s : value?.ToJsonString() ?? "";
            return shown.Length > MaxChars ? shown[..MaxChars] + "…" : shown;
        }

        internal async Task<JsonObject?> Call(string method, JsonObject? parameters, CancellationToken ct)
        {
            int id = ++next;
            var message = new JsonObject { ["id"] = id, ["method"] = method };
            if (parameters != null) message["params"] = parameters;
            await Send(message.ToJsonString(), ct);
            while (await Receive(ct) is { } reply)
            {
                if (reply["id"] == null)
                {
                    if (events.Count >= MaxEvents) events.RemoveAt(0);
                    events.Add(reply);
                    continue;
                }
                if (reply["id"] is JsonValue v && v.TryGetValue<int>(out var got) && got == id) return reply;
            }
            throw new InvalidDataException("The browser closed the page.");
        }

        internal async Task WaitEvent(string method, CancellationToken ct)
        {
            while (true)
            {
                var known = events.FirstOrDefault(e => (string?)e["method"] == method);
                if (known != null) { events.Remove(known); return; }
                var message = await Receive(ct) ?? throw new InvalidDataException("The browser closed the page.");
                if (message["id"] == null) events.Add(message);
            }
        }

        /// <summary>The error message of a refused call, or null.</summary>
        internal static string? Error(JsonObject? reply) => reply?["error"] is JsonObject error
            ? (string?)error["message"] ?? "error" : null;

        async Task Send(string text, CancellationToken ct)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            await socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
        }

        async Task<JsonObject?> Receive(CancellationToken ct)
        {
            var buffer = new byte[64 * 1024];
            using var all = new MemoryStream();
            while (true)
            {
                var result = await socket.ReceiveAsync(buffer, ct);
                if (result.MessageType == WebSocketMessageType.Close) return null;
                if (all.Length + result.Count > MaxMessage) throw new InvalidDataException("The page is too large.");
                all.Write(buffer, 0, result.Count);
                if (!result.EndOfMessage) continue;
                return JsonNode.Parse(all.ToArray()) as JsonObject;
            }
        }
    }
}