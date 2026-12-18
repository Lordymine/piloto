// The Gemini Live socket: handshake timeout 10 s, no redirects, events on the creator's context. The transport
// itself is WebSocketTransport; this class only names its events as IGeminiSocket does.
namespace Piloto.Models;

/// <summary>The WebSocket events Gemini listens to (GeminiSocket in production, a fake in the tests).</summary>
internal interface IGeminiSocket
{
    /// <summary>ws readyState: 0 connecting, 1 open, 2 closing, 3 closed.</summary>
    int ReadyState { get; }
    /// <summary>ws bufferedAmount: bytes sent and not yet written (used to detect a stalled upload).</summary>
    long BufferedAmount { get; }
    /// <summary>The connection opened.</summary>
    event Action? Opened;
    /// <summary>A network or handshake error.</summary>
    event Action<Exception>? Errored;
    /// <summary>The server refused the upgrade with this HTTP status.</summary>
    event Action<int>? Refused;
    /// <summary>The connection ended, with the close code.</summary>
    event Action<int>? Closed;
    /// <summary>A complete text message from the server.</summary>
    event Action<string>? Message;
    /// <summary>Sends a text message (ignored if the socket is not open).</summary>
    void Send(string json);
    /// <summary>Closes the connection with the closing handshake.</summary>
    void Close();
}

/// <summary>
/// The WebSocket of Gemini Live, the live conversation and MiniCPM: <see cref="WebSocketTransport"/> with the ws events
/// as <see cref="IGeminiSocket"/> exposes them (open, error, unexpected-response, close with the code, message).
/// </summary>
internal sealed class GeminiSocket : WebSocketTransport, IGeminiSocket
{
    /// <summary>The connection opened (ws open event).</summary>
    public event Action? Opened;
    /// <summary>A network or handshake error (ws error event).</summary>
    public event Action<Exception>? Errored;
    /// <summary>The server refused the upgrade with this HTTP status (ws unexpected-response event).</summary>
    public event Action<int>? Refused;
    /// <summary>The connection ended, with the WebSocket close code (ws close event).</summary>
    public event Action<int>? Closed;
    /// <summary>A complete text message received from the server.</summary>
    public event Action<string>? Message;

    /// <summary>Opens the socket at <c>url</c>; ws defaults: a 10 s handshake and a 100 MiB maxPayload (MiniCPM asks for 1 MiB).</summary>
    internal GeminiSocket(string url, IReadOnlyDictionary<string, string>? headers, int handshake = 10000,
        long maxPayload = 100L * 1024 * 1024)
        : base(url, headers, handshake, maxPayload) { }

    /// <inheritdoc/>
    protected override void OnOpened() => Opened?.Invoke();
    /// <inheritdoc/>
    protected override void OnMessage(string message) => Message?.Invoke(message);
    /// <inheritdoc/>
    protected override void OnRefused(int status) => Refused?.Invoke(status);
    /// <inheritdoc/>
    protected override void OnFailed(Exception error) => Errored?.Invoke(error);
    /// <inheritdoc/>
    protected override void OnEnded(int code) => Closed?.Invoke(code);
}
