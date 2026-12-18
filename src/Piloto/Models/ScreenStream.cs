// The screen video of Gemini Live (ScreenStream).
using System.Diagnostics;
using Piloto.Compat;
namespace Piloto.Models;

/// <summary>
/// The Gemini Live screen video: one capture at a time, at most one per second, skipping identical background frames.
/// A tool result can never be paired with a frame taken before the action.
/// </summary>
/// <remarks>
/// The primary constructor receives the capture source (the bool asks for a background capture), the sending of a base64 JPEG and the
/// error handling of the continuous captures.
/// </remarks>
internal sealed class ScreenStream(Func<bool, Task<string?>> source, Action<string> send, Action<Exception> error) : IDisposable
{
    /// <summary>The data URL prefix every sent capture must have.</summary>
    internal const string Jpeg = "data:image/jpeg;base64,";
    const int FrameInterval = 1000;
    /// <summary>When the last frame was sent (ms of Now); -infinity before the first.</summary>
    internal double LastSent = double.NegativeInfinity;
    readonly CancellationTokenSource controller = new();
    CancellationTokenSource? timer;
    /// <summary>The last capture sent or attached (data URL); null after Close.</summary>
    internal string? Previous;
    /// <summary>Whether the captures repeat on their own every second (on when the microphone starts streaming).</summary>
    internal bool Continuous;
    /// <summary>The capture in progress, awaited by whoever calls Update next; null when there is none.</summary>
    internal Task<string?>? Reading;
    /// <summary>Whether a next background capture is scheduled and not yet cancelled.</summary>
    internal bool Scheduled => timer is { IsCancellationRequested: false };
    /// <summary>Whether a background capture has ever been scheduled (the tests read this).</summary>
    internal bool EverScheduled => timer != null;
    /// <summary>The monotonic clock in ms (Stopwatch).</summary>
    internal static double Now() => Stopwatch.GetTimestamp() * 1000d / Stopwatch.Frequency;
    /// <summary>Stops the captures: cancels the schedule and the stream and forgets the last capture.</summary>
    internal void Close()
    {
        timer?.Cancel();
        controller.Cancel();
        Previous = null;
    }
    /// <summary>
    /// The same as Close: both sources are only stop signals (no CancelAfter, no wait handle), and a pending Later
    /// can still read the stream after closing, so cancelling them is their release.
    /// </summary>
    public void Dispose() => Close();
    /// <summary>
    /// Takes a capture after the previous one. With <c>inline</c> it returns the base64 JPEG to go along with the request or the
    /// result; otherwise it sends the frame if it changed and returns null. In continuous mode it schedules the next one.
    /// </summary>
    internal async Task<string?> Update(bool inline = false)
    {
        var signal = controller.Token;
        while (Reading is { } reading) await reading;
        if (signal.IsCancellationRequested) return null;
        timer?.Cancel();
        Reading = Capture(inline, signal);
        try { return await Reading; }
        finally
        {
            Reading = null;
            if (!signal.IsCancellationRequested && Continuous)
            {
                var next = timer = new CancellationTokenSource();
                _ = Later(next.Token);
            }
        }
    }
    async Task Later(CancellationToken ct)
    {
        try { await Task.Delay(FrameInterval, ct); } catch (OperationCanceledException) { return; }
        try { await Update(); } catch (Exception e) { error(e); }
    }
    async Task<string?> Capture(bool inline, CancellationToken signal)
    {
        // await this.frame() resumes in a later microtask even when the frame is ready (or rejected): audio sent in the
        // same call goes first.
        var shot = await Js.Await(frame_(Continuous));
        // Gemini's ordered content and tool responses accept an inline image.
        // This keeps a new observation tied to the exact request that needs it.
        if (inline && !signal.IsCancellationRequested)
        {
            if (shot?.StartsWith(Jpeg, StringComparison.Ordinal) != true) throw new InvalidDataException(
                "Missing Gemini Live screen frame.");
            Previous = shot;
            return shot[Jpeg.Length..];
        }
        if (signal.IsCancellationRequested || string.IsNullOrEmpty(shot) || Previous == shot) return null;
        var wait = LastSent + FrameInterval - Now();
        if (wait > 0)
        {
            // A just-completed action may still have the same view. In that case we already returned above, without holding up the tool
            // response.
            try { await Task.Delay((int)Math.Ceiling(wait), signal); } catch (OperationCanceledException) { }
            if (signal.IsCancellationRequested) return null;
            shot = await Js.Await(frame_(Continuous));
        }
        if (signal.IsCancellationRequested || string.IsNullOrEmpty(shot) || Previous == shot) return null;
        if (!shot.StartsWith(Jpeg, StringComparison.Ordinal)) throw new InvalidDataException("Gemini Live needs a JPEG screen frame.");
        send(shot[Jpeg.Length..]);
        LastSent = Now();
        Previous = shot;
        return null;
    }
    readonly Func<bool, Task<string?>> frame_ = source;
}
