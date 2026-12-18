// The speech segmenter used by the chat clients.
using Piloto.Voice;
namespace Piloto.Models;

/// <summary>
/// 20 ms PCM16 blocks at the provider's rate; one turn per pause. Detects the start of speech (noise
/// gate), waits for the final pause and delivers the turn as a WAV data URL; with local Whisper it can transcribe early.
/// </summary>
/// <remarks>
/// The primary constructor receives: <c>start</c> (speech started; the clients interrupt the current turn), <c>submit</c>
/// (turn ready: audio and early transcription), <c>prepare</c> (near the end of speech) and the rate in Hz.
/// </remarks>
internal sealed class SpeechSegmenter(Action start, Action<string, SpeechSegmenter.Pending?> submit, Action? prepare = null,
    int rate = 24000)
{
    /// <summary>An early transcription in progress: its cancellation and the text (null if it failed); the submitted turn becomes its owner.</summary>
    internal sealed record Pending(CancellationTokenSource Controller, Task<string?> Result);
    /// <summary>The audio rate in Hz; a valid block has Rate/25 bytes (20 ms of PCM16 mono).</summary>
    internal readonly int Rate = rate;
    /// <summary>How many silent (20 ms) blocks end the turn: 18 by default, 13 with local transcription or the fast tier.</summary>
    internal int PauseBlocks = 18;
    /// <summary>The transcription function (WAV data URL → text); null when the audio goes straight to the model.</summary>
    internal Func<string, CancellationToken, Task<string>>? Recognize;
    /// <summary>
    /// Early (speculative) recognition during the pause; off for a cloud transcriber with a request
    /// quota (Groq), so that each utterance costs one request.
    /// </summary>
    internal bool Early = true;
    Pending? pending;
    int attempts, loud, quiet;
    readonly List<byte[]> parts = [];
    readonly NoiseGate gate = new();
    bool active;
    /// <summary>The PCM16 mono bytes as a base64 WAV data URL (data:audio/wav;base64,…), at the given rate.</summary>
    internal static string Wave(byte[] data, int rate = 24000) => "data:audio/wav;base64," + Convert.ToBase64String(Audio.Wave(data, rate));
    /// <summary>Whether the PCM16 block has average energy above the fixed threshold (RMS 380).</summary>
    internal static bool IsLoud(byte[] data)
    {
        long power = 0;
        for (int i = 0; i + 1 < data.Length; i += 2) { long v = BitConverter.ToInt16(data, i); power += v * v; }
        return power > data.Length / 2 * 380L * 380L;
    }
    /// <summary>Turns on local transcription: uses <c>recognize</c> and shortens the final pause to 13 blocks.</summary>
    internal void UseLocalTranscription(Func<string, CancellationToken, Task<string>> recognize)
    {
        PauseBlocks = 13;
        Recognize = recognize;
    }
    /// <summary>Cancels and discards the early transcription in progress (speech resumed).</summary>
    internal void DiscardTranscript() { pending?.Controller.Cancel(); pending = null; }
    /// <summary>
    /// The turn's text: uses the early transcription of <c>turn</c> when it produced text; otherwise transcribes <c>audio</c>
    /// now. Throws OperationCanceledException if <c>signal</c> was cancelled.
    /// </summary>
    internal async Task<string> Transcript(string audio, Pending? turn, CancellationToken signal)
    {
        if (turn != null)
        {
            var text = await turn.Result;
            await Task.Yield();
            signal.ThrowIfCancellationRequested();
            if (!string.IsNullOrEmpty(text)) return text;
        }
        var heard = await Recognize!(audio, signal);
        await Task.Yield();
        return heard;
    }
    /// <summary>Returns to the waiting state: discards the early transcription, the collected audio and the counters.</summary>
    internal void Reset() { DiscardTranscript(); attempts = 0; parts.Clear(); loud = 0; quiet = 0; active = false; }
    /// <summary>
    /// Receives a 20 ms block from the microphone (other sizes are ignored): detects the start of speech, calls
    /// <c>prepare</c> near the end and delivers the turn to <c>submit</c> after the pause or 30 s of audio.
    /// </summary>
    internal void Push(byte[] data)
    {
        if (data.Length != Rate / 25) return;
        bool isLoud = gate.Loud(data);
        parts.Add(data.ToArray());
        if (!active)
        {
            if (parts.Count > 14) parts.RemoveAt(0);
            loud = isLoud ? loud + 1 : 0;
            if (loud >= 4) { var prefix = parts.ToList(); start(); parts.Clear(); parts.AddRange(prefix); active = true; }
            return;
        }
        if (isLoud && pending != null) DiscardTranscript();
        quiet = isLoud ? 0 : quiet + 1;
        // Hide the bar while waiting for the end of speech. Only Whisper can start early;
        // every action, screenshot and remote request stays behind the end of speech.
        if (quiet == PauseBlocks - 7)
        {
            prepare?.Invoke();
            if (Recognize != null && Early && parts.Count <= 150 && attempts < 2)
            {
                attempts++;
                var controller = new CancellationTokenSource();
                var clip = Wave(parts.SelectMany(p => p).ToArray(), Rate);
                async Task<string?> Run() { try { return await Recognize(clip, controller.Token); } catch (Exception) { return null; } }
                pending = new Pending(controller, Run());
            }
        }
        if (quiet >= PauseBlocks || parts.Count >= 1500)
        {
            // The submitted turn now owns cancellation of the local request.
            var owned = pending;
            pending = null;
            var audio = Wave(parts.SelectMany(p => p).ToArray(), Rate);
            Reset();
            submit(audio, owned);
        }
    }
}
