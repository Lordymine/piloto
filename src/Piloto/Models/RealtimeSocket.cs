// The Realtime socket: no deflate, 10 s handshake, defaults otherwise. WebSocketTransport carries the
// transport (bytes until the end of a message, 100 MiB, no proxy, events on the creator's context).
namespace Piloto.Models;

/// <summary>
/// The OpenAI Realtime WebSocket: <see cref="WebSocketTransport"/> with the events as <see cref="IRealtimeSocket"/>
/// exposes them. Without an "unexpected-response" listener, ws reports a refused upgrade as an error, and its
/// close event carries no code here.
/// </summary>
internal sealed class RealtimeSocket : WebSocketTransport, IRealtimeSocket
{
    /// <summary>The connection opened.</summary>
    public event Action? Opened;
    /// <summary>A complete text message received from the server.</summary>
    public event Action<string>? Message;
    /// <summary>An error with the message as ws would give it (includes "Unexpected server response: status" on a refused upgrade).</summary>
    public event Action<string>? Errored;
    /// <summary>The connection ended (no code).</summary>
    public event Action? Closed;

    /// <summary>Opens the socket at <c>url</c> with the given headers, a 10 s handshake and messages of up to 100 MiB.</summary>
    internal RealtimeSocket(string url, IReadOnlyDictionary<string, string> headers) : base(url, headers, 10000, 100L * 1024 * 1024) { }

    /// <inheritdoc/>
    protected override void OnOpened() => Opened?.Invoke();
    /// <inheritdoc/>
    protected override void OnMessage(string message) => Message?.Invoke(message);
    /// <summary>Without an "unexpected-response" listener, ws reports the status as an error.</summary>
    protected override void OnRefused(int status) => Errored?.Invoke("Unexpected server response: " + status);
    /// <inheritdoc/>
    protected override void OnFailed(Exception error) => Errored?.Invoke(error.Message);
    /// <inheritdoc/>
    protected override void OnEnded(int code) => Closed?.Invoke();
}
