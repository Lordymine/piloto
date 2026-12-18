// The voice of the live conversation. Gemini Live answers in
// 24 kHz 16-bit mono PCM; it plays on the default output device. A barge-in (the user talks over it) empties the
// buffer at once. The echo gate keeps the speaker's own sound out of the microphone while it plays (half duplex),
// unless the user said they wear a headset.
using NAudio.Wave;
namespace Piloto.Voice;

/// <summary>
/// The voice output of the live conversation and of the Gemini Live voice: LiveSpeaker on the speaker, MemorySpeaker in tests.
/// </summary>
internal interface IVoiceOutput : IDisposable
{
    /// <summary>A chunk of 24 kHz 16-bit mono PCM, played after the previous ones.</summary>
    void Play(byte[] pcm);
    /// <summary>Drops everything not yet played (barge-in, Stop).</summary>
    void Flush();
    /// <summary>True while there is audio in the queue (the device may still sound afterwards due to its own latency).</summary>
    bool Playing { get; }
    /// <summary>Bytes received for playback since creation (diagnostics and tests).</summary>
    long Received { get; }
}

/// <summary>
/// Plays the voice on the default output device (NAudio WaveOutEvent, 150 ms latency, a 2 min buffer that drops the excess). Created by
/// ConversationService when opening the conversation or turning on the Gemini Live voice.
/// </summary>
internal sealed class LiveSpeaker : IVoiceOutput
{
    /// <summary>The rate of the Gemini Live voice, in Hz.</summary>
    internal const int Rate = 24000;
    readonly BufferedWaveProvider buffer = new(new WaveFormat(Rate, 16, 1))
    {
        // A long answer fits whole; a full buffer drops the newest audio instead of throwing.
        BufferDuration = TimeSpan.FromMinutes(2),
        DiscardOnBufferOverflow = true,
        ReadFully = true,
    };
    readonly WaveOutEvent output = new() { DesiredLatency = 150, NumberOfBuffers = 3 };
    long received;
    /// <summary>Opens the default output device and starts playing right away (silence until audio arrives).</summary>
    internal LiveSpeaker()
    {
        output.Init(buffer);
        output.Play();
    }
    /// <summary>Queues the PCM on the speaker (even bytes only); called on the thread that receives Gemini's messages.</summary>
    public void Play(byte[] pcm)
    {
        if (pcm.Length == 0) return;
        buffer.AddSamples(pcm, 0, pcm.Length - pcm.Length % 2);
        Interlocked.Add(ref received, pcm.Length);
    }
    /// <summary>Empties the buffer at once (barge-in, Stop).</summary>
    public void Flush() => buffer.ClearBuffer();
    /// <inheritdoc/>
    public bool Playing => buffer.BufferedBytes > 0;
    /// <inheritdoc/>
    public long Received => Interlocked.Read(ref received);
    /// <summary>Stops and releases the output device.</summary>
    public void Dispose()
    {
        try { output.Stop(); } catch (Exception) { }
        output.Dispose();
    }
}

/// <summary>
/// An output that never sounds: keeps the chunks in order and pretends to play them in real time (tests and the automatic acceptance
/// run, which must not play audio on the user's speakers).
/// </summary>
internal sealed class MemorySpeaker(Func<long>? clock = null) : IVoiceOutput
{
    readonly Func<long> now = clock ?? (() => Environment.TickCount64);
    /// <summary>The chunks received, in order (read with a lock on the list).</summary>
    internal readonly List<byte[]> Chunks = [];
    /// <summary>How many times Flush was called.</summary>
    internal int Flushes;
    long until, received;
    /// <summary>The time of the first chunk, in clock ms (latency measurement); 0 before any.</summary>
    internal long FirstAt;
    /// <summary>Keeps the chunk and extends the simulated end of playback by its duration.</summary>
    public void Play(byte[] pcm)
    {
        lock (Chunks)
        {
            Chunks.Add(pcm);
            received += pcm.Length;
            long start = Math.Max(now(), until);
            if (FirstAt == 0) FirstAt = now();
            until = start + pcm.Length * 1000L / (LiveSpeaker.Rate * 2);
        }
    }
    /// <summary>Resets the simulated end and counts the Flush.</summary>
    public void Flush() { lock (Chunks) { until = 0; Flushes++; } }
    /// <inheritdoc/>
    public bool Playing { get { lock (Chunks) return now() < until; } }
    /// <inheritdoc/>
    public long Received { get { lock (Chunks) return received; } }
    /// <summary>Nothing to release.</summary>
    public void Dispose() { }
}

/// <summary>
/// Half duplex by default: while the speaker plays (and 300 ms after), a microphone block only reaches Gemini if it is at least 2.5
/// times the estimated echo. The first blocks of each playback measure that echo. Once the user's voice gets through, it keeps getting
/// through for 400 ms so the sentence is not chopped. "I'm wearing a headset" turns the gate off.
/// </summary>
internal sealed class EchoGate(Func<long>? clock = null)
{
    /// <summary>
    /// Tail: ms after playback during which the gate stays active; Hold: ms during which the user's voice stays open; Calibration: blocks
    /// that measure the echo.
    /// </summary>
    internal const int Tail = 300, Hold = 400, Calibration = 5;
    /// <summary>Ratio: how many times the block must exceed the echo; Floor: the smallest echo considered, in RMS.</summary>
    internal const double Ratio = 2.5, Floor = 250;
    readonly Func<long> now = clock ?? (() => Environment.TickCount64);
    /// <summary>"I'm wearing a headset": with true the gate lets everything through (full duplex).</summary>
    internal bool Headset;
    long lastPlaying = long.MinValue / 2, openUntil;
    int measured;
    /// <summary>The estimated echo now, in RMS; 0 outside a playback.</summary>
    internal double Echo { get; private set; }
    /// <summary>
    /// True when the block may reach Gemini; false when it must be replaced by silence. playing says whether the speaker is playing now.
    /// </summary>
    internal bool Admit(byte[] block, bool playing)
    {
        if (Headset) return true;
        long t = now();
        if (playing) lastPlaying = t;
        if (t - lastPlaying > Tail) { measured = 0; Echo = 0; openUntil = 0; return true; }
        double level = Speech.Rms(block);
        if (t < openUntil) return true;
        if (measured < Calibration) { measured++; Echo = Math.Max(Echo, level); return false; }
        if (level >= Ratio * Math.Max(Floor, Echo)) { openUntil = t + Hold; return true; }
        Echo = Echo * 0.9 + level * 0.1;
        return false;
    }
}
