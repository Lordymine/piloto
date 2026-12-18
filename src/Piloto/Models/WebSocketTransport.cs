// The WebSocket transport the live clients use (Gemini, Realtime, MiniCPM): handshake with a time limit, no
// redirects, no system proxy, no deflate, text frames until the end of a message (bounded by maxPayload), writes in
// order, and every event raised on the creator's context.
using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
namespace Piloto.Models;

/// <summary>
/// A client WebSocket connection with the behavior of Node's ws: connects on construction, raises open, message,
/// refused (an HTTP status instead of the upgrade), error and close, and closes with the closing handshake.
/// </summary>
/// <remarks>
/// <para>
/// Lifecycle: the constructor starts the connection (handshake limited to <c>handshake</c> ms).
/// <see cref="ReadyState"/> goes from 0 (connecting) → 1 (open, <see cref="OnOpened"/>) → 2 (closing, after
/// <see cref="Close"/>) → 3 (closed). The connection ends exactly once with <see cref="OnEnded"/> (1000 after
/// <see cref="Close"/>, the server's code, or 1006 when it dropped); nothing is raised after that. A handshake that
/// fails raises <see cref="OnRefused"/> (the server answered with an HTTP status) or <see cref="OnFailed"/> (anything
/// else) and no close. <see cref="Close"/> can be called again: the connection still ends once.
/// <see cref="Dispose()"/> drops the connection at once without raising anything.
/// </para>
/// <para>
/// The subclass only turns these five events into the events its client listens to: <see cref="GeminiSocket"/>
/// (Gemini Live, the live conversation, MiniCPM) and <see cref="RealtimeSocket"/> (OpenAI Realtime). The events run on the
/// <see cref="SynchronizationContext"/> of the thread that created the transport (the bar's UI thread), or
/// inline when there is none.
/// </para>
/// </remarks>
internal abstract class WebSocketTransport : IDisposable
{
    readonly ClientWebSocket socket = new();
    // ws in Node uses no system proxy and follows no redirect.
    readonly HttpMessageInvoker http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false });
    readonly Channel<byte[]> outbound = Channel.CreateUnbounded<byte[]>();
    readonly CancellationTokenSource life = new();
    readonly SynchronizationContext? context = SynchronizationContext.Current;
    long buffered;
    int closed, disposed;
    Task pumping = Task.CompletedTask;

    static readonly UTF8Encoding Strict = new(false, true);
    readonly int handshake;
    readonly long maxPayload;

    /// <summary>Starts connecting to <paramref name="url"/>.</summary>
    /// <param name="url">The ws:// or wss:// address.</param>
    /// <param name="headers">Extra headers of the upgrade request (an API key), or null.</param>
    /// <param name="handshake">The handshake time limit, in ms (ws handshakeTimeout).</param>
    /// <param name="maxPayload">The largest accepted message, in bytes (ws maxPayload).</param>
    protected WebSocketTransport(string url, IReadOnlyDictionary<string, string>? headers, int handshake, long maxPayload)
    {
        this.handshake = handshake;
        this.maxPayload = maxPayload;
        socket.Options.CollectHttpResponseDetails = true;
        // perMessageDeflate: false
        socket.Options.DangerousDeflateOptions = null;
        foreach (var (k, v) in headers ?? new Dictionary<string, string>()) socket.Options.SetRequestHeader(k, v);
        _ = Run(new Uri(url));
    }

    /// <summary>ws readyState: 0 connecting, 1 open, 2 closing, 3 closed.</summary>
    public int ReadyState { get; private set; }

    /// <summary>ws bufferedAmount: the bytes handed to <see cref="Send"/> and not yet written.</summary>
    public long BufferedAmount => Interlocked.Read(ref buffered);

    /// <summary>The handshake completed ("open").</summary>
    protected abstract void OnOpened();

    /// <summary>A complete text message arrived ("message").</summary>
    protected abstract void OnMessage(string message);

    /// <summary>The server answered the upgrade with this HTTP status ("unexpected-response").</summary>
    protected abstract void OnRefused(int status);

    /// <summary>The connection failed ("error"): a handshake without a status, or a protocol error.</summary>
    protected abstract void OnFailed(Exception error);

    /// <summary>The connection ended with this close code ("close"); raised once.</summary>
    protected abstract void OnEnded(int code);

    void Post(Action action) { if (context != null) context.Post(_ => action(), null); else action(); }
    async Task Run(Uri url)
    {
        try
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(life.Token))
            {
                limit.CancelAfter(this.handshake);
                await socket.ConnectAsync(url, http, limit.Token);
            }
        }
        catch (Exception)
        {
            if (life.IsCancellationRequested) return;
            int status = (int)socket.HttpStatusCode;
            // "unexpected-response" carries the HTTP status; anything else is an "error".
            var error = new IOException("WebSocket connection failed");
            Post(() => { if (status is > 0 and not 101) OnRefused(status); else OnFailed(error); });
            return;
        }
        Post(() => { if (ReadyState == 0) { ReadyState = 1; OnOpened(); } });
        pumping = Pump();
        var buffer = new byte[64 * 1024];
        var text = new MemoryStream();
        try
        {
            while (!life.IsCancellationRequested)
            {
                var result = await socket.ReceiveAsync(buffer, life.Token);
                if (result.MessageType == WebSocketMessageType.Close) break;
                if (text.Length + result.Count > maxPayload) throw new InvalidDataException("Max payload size exceeded");
                text.Write(buffer, 0, result.Count);
                if (!result.EndOfMessage) continue;
                // ws rejects a text frame that is not valid UTF-8 as a protocol error.
                var message = Strict.GetString(text.GetBuffer(), 0, (int)text.Length);
                text.SetLength(0);
                Post(() => OnMessage(message));
            }
        }
        catch (Exception e) when (!life.IsCancellationRequested && (e is InvalidDataException or DecoderFallbackException
            || e is WebSocketException { WebSocketErrorCode: not (WebSocketError.ConnectionClosedPrematurely or WebSocketError.Faulted
                or WebSocketError.Success) })) { Post(() => OnFailed(e)); }
        catch (Exception) { }
        int code = (int?)socket.CloseStatus ?? 1006;
        Post(() => Ended(code));
    }
    async Task Pump()
    {
        try
        {
            await foreach (var data in outbound.Reader.ReadAllAsync(life.Token))
            {
                await socket.SendAsync(data, WebSocketMessageType.Text, true, life.Token);
                Interlocked.Add(ref buffered, -data.Length);
            }
        }
        catch (Exception e) when (!life.IsCancellationRequested)
        {
            // ws: a failed write destroys the socket without an "error" event; only close 1006 follows.
            _ = e;
            Post(() => Ended(1006));
        }
        catch (Exception) { }
    }
    void Ended(int code)
    {
        if (Interlocked.Exchange(ref closed, 1) != 0) return;
        ReadyState = 3;
        outbound.Writer.TryComplete();
        life.Cancel();
        try { socket.Abort(); } catch (Exception) { }
        try { http.Dispose(); } catch (Exception) { }
        OnEnded(code);
    }

    /// <summary>ws send(): queues a text message while open; ignored in any other state.</summary>
    public void Send(string json)
    {
        if (ReadyState != 1) return;
        var data = Encoding.UTF8.GetBytes(json);
        Interlocked.Add(ref buffered, data.Length);
        outbound.Writer.TryWrite(data);
    }

    /// <summary>ws close(): writes what is queued, then the closing handshake (at most 30 s), and ends with 1000.</summary>
    public void Close()
    {
        if (ReadyState == 3) return;
        ReadyState = 2;
        outbound.Writer.TryComplete();
        _ = Shutdown();
    }
    async Task Shutdown()
    {
        try
        {
            // ws closeTimeout: 30 s for the queued frames and the closing handshake.
            using var limit = new CancellationTokenSource(30000);
            await pumping.WaitAsync(limit.Token);
            if (socket.State == WebSocketState.Open) await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, limit.Token);
        }
        catch (Exception) { }
        life.Cancel();
        socket.Abort();
        http.Dispose();
        Post(() => Ended(1000));
    }

    /// <summary>Drops the connection at once (no closing handshake) and raises nothing afterwards.</summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases the socket and its HTTP handler; <paramref name="disposing"/> is false only from a finalizer.</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (!disposing || Interlocked.Exchange(ref disposed, 1) != 0) return;
        // Counts as ended: a close already on its way raises nothing.
        Interlocked.Exchange(ref closed, 1);
        ReadyState = 3;
        outbound.Writer.TryComplete();
        life.Cancel();
        try { socket.Abort(); } catch (Exception) { }
        socket.Dispose();
        http.Dispose();
    }
}
