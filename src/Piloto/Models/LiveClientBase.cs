// The base of every live client (Subscription, Gemini, RealtimeLive, ChatClient and its gateways, LocalVision,
// MiniCPM, and the live conversation). Only what is the same in every client lives here: the closed flag, fail() and
// the shape of close().
using System.Text.Json.Nodes;
namespace Piloto.Models;

/// <summary>
/// The common lifecycle of a live client: open on construction, <see cref="Close"/> to end it and
/// <see cref="Fail"/> to end it with an error shown once. Every <see cref="ILiveClient"/> of the app derives from it.
/// </summary>
/// <remarks>
/// <para>
/// Lifecycle: the client can be used from the constructor until <see cref="Close"/> (requested by the bar: stop, new
/// connection, closing the app) or <see cref="Fail"/> (an error of the client itself). Both are final: after them
/// <see cref="Closed"/> is true and the client ignores input, and a later <see cref="Fail"/> reports nothing.
/// </para>
/// <para>
/// The subclass implements the requests (<see cref="Ask"/>, <see cref="Audio"/>, <see cref="Interrupt"/>,
/// <see cref="VoiceReady"/>, <see cref="Rate"/>), its own teardown (<see cref="Release"/>, plus
/// <see cref="Closing"/> when something must happen before the flag) and where an error goes
/// (<see cref="Report"/>: the Error callback of its own callbacks object).
/// </para>
/// <para>
/// What stays in the subclasses on purpose, because it differs between them: the callbacks object (three different
/// types: <c>ChatCallbacks</c>, <c>RealtimeCallbacks</c>, <c>ConversationCallbacks</c>); the generation
/// counter (only <c>Subscription</c> and <c>RealtimeLive</c>, each with its own rules); the handling of the spoken turn
/// of the Whisper clients (<c>ChatClient</c>, <c>Subscription</c> and <c>LocalVision</c> differ in which local commands
/// run and in how a stale turn is detected); the WebSocket session of <c>Gemini</c> and <c>LiveConversation</c>
/// (different messages, timeouts and reconnection).
/// </para>
/// </remarks>
internal abstract class LiveClientBase : ILiveClient, IDisposable
{
    /// <summary>
    /// The same as <see cref="Close"/>: the client's resources (its sockets, turns and timers) end in
    /// <see cref="Release"/>. The clients' cancellation sources are only stop signals (no <c>CancelAfter</c>, no
    /// wait handle), so cancelling them is their release; continuations of the closed session can still read their
    /// tokens, so they are not disposed.
    /// </summary>
    public void Dispose()
    {
        Close();
        GC.SuppressFinalize(this);
    }

    /// <summary>True after <see cref="Close"/> ran (directly or through <see cref="Fail"/>); never goes back to false.</summary>
    internal bool Closed { get; private set; }

    /// <summary>The microphone rate the client receives in <see cref="Audio"/> (PCM16 mono, 20 ms blocks).</summary>
    public abstract int Rate { get; }

    /// <summary>A typed request (or the text of a spoken one, in the clients that transcribe first).</summary>
    public abstract Task Ask(string? text);

    /// <summary>A block of microphone audio at <see cref="Rate"/>.</summary>
    public abstract void Audio(byte[] data);

    /// <summary>Stops the current turn (the user spoke or pressed stop); the client stays open.</summary>
    public abstract void Interrupt();

    /// <summary>Completes when the client can receive voice (a session, a local server); fails with the reason.</summary>
    public abstract Task VoiceReady();

    /// <summary>
    /// Closes the client: <see cref="Closing"/>, then <see cref="Closed"/> = true, then <see cref="Release"/>.
    /// Can be called again: the clients that tolerated a second close redo the teardown;
    /// <see cref="ClosesOnce"/> makes the second call do nothing.
    /// </summary>
    public void Close()
    {
        if (Closed && ClosesOnce) return;
        Closing();
        Closed = true;
        Release();
    }

    /// <summary>
    /// The clients' fail(message): with the client open, closes it and reports the message; after
    /// <see cref="Close"/> it does nothing (a late socket or request error is never shown).
    /// </summary>
    public void Fail(string message)
    {
        if (Closed) return;
        Close();
        Report(message);
    }

    /// <summary>Whether a second <see cref="Close"/> is ignored (the live conversation logs its end only once).</summary>
    protected virtual bool ClosesOnce => false;

    /// <summary>What must happen before <see cref="Closed"/> turns true (Gemini silences its voice and its turn).</summary>
    protected virtual void Closing() { }

    /// <summary>The client's own teardown, after <see cref="Closed"/> turns true: turns, timers, sockets, history.</summary>
    protected abstract void Release();

    /// <summary>Shows an error from <see cref="Fail"/>: the Error callback the client was built with.</summary>
    protected abstract void Report(string message);

    /// <summary>A JSON string value, or null for anything else (the <c>typeof x === "string"</c> reads).</summary>
    protected static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>setTimeout(action, ms) that a cancelled token clears.</summary>
    protected static async Task After(int ms, Action action, CancellationToken ct)
    {
        try { await Task.Delay(ms, ct); } catch (OperationCanceledException) { return; }
        action();
    }
}
