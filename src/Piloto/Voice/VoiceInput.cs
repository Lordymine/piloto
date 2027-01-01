using NAudio.Wave;
using Whisper.net;
using System.Text;
namespace Piloto.Voice;

/// <summary>
/// The transcribing microphone (wake-word path): records 16 kHz mono with NAudio, segments with Speech and transcribes each utterance
/// through the SpeechRouter (cloud with fallback) or local Whisper, handing the text to received. Created by VoiceService.Listen.
/// </summary>
sealed class VoiceInput : IDisposable
{
    readonly WaveInEvent mic = new() { WaveFormat = new WaveFormat(16000, 16, 1), BufferMilliseconds = 20 };
    readonly string lang; readonly Piloto.Models.LocalServices? server; readonly bool cloud; readonly Piloto.Voice.Audio audio = new(16000);
    // The chosen cloud transcriber ("groq" or "gemini") and the fallback order of SpeechRouter.
    readonly string provider;
    /// <summary>The fallback order of the transcribers (SpeechRouter.Shared; the tests replace it).</summary>
    internal SpeechRouter Router = SpeechRouter.Shared;
    /// <summary>
    /// This session transcribes the wake-word path, so a clip for the cloud needs 0.8 s of speech.
    /// </summary>
    internal bool WakeWord = true;
    /// <summary>Where the dropped-clip line goes; null uses the DiagnosticLog.</summary>
    internal Action<string>? Log { get; set; }
    readonly Piloto.Voice.Speech speech;
    readonly object gate = new();
    readonly SemaphoreSlim serial = new(1);
    readonly Action<string, int> received;
    readonly Action<string> error;
    /// <summary>
    /// A recognition failure with the review generation it belongs to; the UI checks again before acting. Null sends the failure
    /// to the error callback.
    /// </summary>
    public Action<string, int>? ClipError;
    readonly CancellationTokenSource stop = new();
    /// <summary>
    /// The review generation in which a clip was captured (odd while a review is open). Segmentation starts over
    /// when it changes; a review clip is transcribed locally; nothing is sent, delivered or reported after it changed.
    /// </summary>
    public Func<int> Review = () => 0;
    int review;
    // Cancelled when the review generation advances: queued, speculative and in-flight recognition of the old one ends.
    CancellationTokenSource generation = new();
    /// <summary>
    /// The review generation changed: cancels the queued, early or in-flight recognition of the previous one and restarts segmentation.
    /// Called by VoiceService.ReviewChanged.
    /// </summary>
    public void Advance()
    {
        lock (gate)
        {
            var old = generation;
            generation = new();
            old.Cancel();
            speech.Reset();
            audio.Reset();
            review = Review();
        }
    }
    int busy;
    /// <summary>The microphone level, from 0 to 100, for the bar (written on the NAudio thread).</summary>
    public volatile int Level;
    /// <summary>A clip is being transcribed (queued or in progress).</summary>
    public bool Busy => Volatile.Read(ref busy) != 0;
    static readonly Lazy<WhisperFactory> model = new(() => WhisperFactory.FromPath(
    Piloto.Settings.SetupGuide.WhisperPath));
    /// <summary>
    /// Transcribes 16 kHz float samples with local Whisper (model at SetupGuide.WhisperPath, loaded once); code is Whisper's language
    /// token. Heavy: run it off the UI thread.
    /// </summary>
    public static async Task<string> Decode(float[] audio, CancellationToken token, string code = "pt", string? prompt = null)
    {
        var builder = model.Value.CreateBuilder().WithLanguage(code).WithNoContext();
        if (prompt != null) builder.WithPrompt(prompt);
        using var processor = builder.Build();
        var text = new StringBuilder();
        await foreach (var part in processor.ProcessAsync(audio, token)) text.Append(part.Text);
        return Piloto.Compat.Js.Trim(text.ToString());
    }
    /// <summary>
    /// Lowercase, without accents, only letters, digits and spaces: the compared form of the wake word and of spoken commands.
    /// </summary>
    public static string Normalize(string text) => new string(Piloto.Compat.Js.Normalize(text.ToLowerInvariant(), NormalizationForm.FormD)
    .Where(c => char.IsLetterOrDigit(c) || c == ' ').ToArray()).Trim();
    /// <summary>
    /// Prepares the microphone without recording (device -1 is the Windows default); remote turns on cloudProvider's cloud. received
    /// gets (text, generation); error, the microphone dropping. Throws if the language has no Whisper.
    /// </summary>
    public VoiceInput(Action<string, int> received, Action<string> error, int device = -1, bool remote = false, string language = "pt-BR",
        Piloto.Models.LocalServices? service = null, string cloudProvider = "groq")
    {
        lang = language; server = service; if (Piloto.Infrastructure.Languages.Token(lang) == null) throw new InvalidOperationException(
            "O idioma selecionado não é suportado pelo Whisper."); cloud = remote; provider = cloudProvider;
        speech = new(16000, stop.Token, remote ? null : Recognize); mic.DeviceNumber = device; this.received = received; this.error = error;
        mic.DataAvailable += Capture;
        mic.RecordingStopped += (_, e) => { if (!stop.IsCancellationRequested) error(e.Exception?.Message ?? "Microfone desconectado."); };
    }
    /// <summary>Delivers bytes as if they came from the microphone (tests).</summary>
    public void Feed(byte[] bytes) => Capture(null, new WaveInEventArgs(bytes, bytes.Length));
    /// <summary>Starts recording; the blocks arrive on the NAudio thread.</summary>
    public void Start() => mic.StartRecording();
    // The speculative recognition of Speech: bound to the generation it started in, like the final one.
    async Task<string> Recognize(byte[] pcm, CancellationToken token)
    {
        int captured = review;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, generation.Token);
        return await Recognize(pcm, captured, linked.Token).ConfigureAwait(false);
    }
    async Task<string> Recognize(byte[] pcm, int captured, CancellationToken token)
    {
        bool localOnly = (captured & 1) == 1;
        await serial.WaitAsync(token).ConfigureAwait(false);
        try
        {
            // A clip whose review state changed while it waited is never sent anywhere, checked again where it leaves.
            if (captured != Review()) throw new OperationCanceledException();
            if (server != null) return await server.Transcribe(Piloto.Voice.Audio.Wave(pcm, 16000), lang, token).ConfigureAwait(false);
            var samples = Piloto.Voice.Audio.Floats(pcm);
            bool remote = cloud && !localOnly;
            // A clip without enough speech never leaves for the cloud (local Whisper still gets every clip).
            if (remote && !Piloto.Voice.CloudGate.Worth(pcm, WakeWord, out var spoken))
            {
                (Log ?? Piloto.Infrastructure.DiagnosticLog.Write)(Piloto.Voice.CloudGate.Line(spoken));
                throw new Piloto.Voice.CloudGate.Dropped(spoken);
            }
            // Local Whisper is the last fallback when its model is here.
            var token2 = Piloto.Infrastructure.Languages.Token(lang)!;
            Func<float[], CancellationToken, Task<string>>? local = File.Exists(Piloto.Settings.SetupGuide.WhisperPath)
                ? (s, t) => Decode(s, t, token2) : null;
            return await Task.Run(() =>
            {
                if (captured != Review()) throw new OperationCanceledException();
                return remote ? Router.Transcribe(samples, lang, provider, local, token) : Decode(samples, token, token2);
            }, token).ConfigureAwait(false);
        }
        finally { serial.Release(); }
    }
    void Capture(object? sender, WaveInEventArgs e)
    {
        // The review generation when the device handed the bytes over, before waiting for the lock.
        int entry = Review();
        lock (gate)
        {
            if (stop.IsCancellationRequested) return;
            if (entry != Review()) { speech.Reset(); audio.Reset(); review = Review(); return; }
            audio.Push(e.Buffer.AsSpan(0, e.BytesRecorded), block =>
            {
                int current = Review();
                if (current != review) { speech.Reset(); review = current; }
                Level = (int)Math.Min(100, Piloto.Voice.Speech.Rms(block) * 1500 / 32768);
                if (speech.Push(block) is not Piloto.Voice.Speech.Turn turn) return;
                var linked = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, generation.Token);
                int captured = review;
                Interlocked.Increment(ref busy);
                _ = Submit(turn, captured, linked);
            });
        }
    }
    async Task Submit(Piloto.Voice.Speech.Turn turn, int captured, CancellationTokenSource linked)
    {
        var token = linked.Token;
        try
        {
            var text = await turn.Transcript((pcm, t) => Recognize(pcm, captured, t), token).ConfigureAwait(false);
            if (captured != Review()) return;
            if (!token.IsCancellationRequested) received(text, captured);
        }
        // A late failure of a stale clip stays quiet: it never ends the session that is current now.
        // A review clip that cannot be transcribed is only dropped: it never cancels the review.
        // A clip kept off the cloud is no error.
        catch (Piloto.Voice.CloudGate.Dropped) { }
        catch (OperationCanceledException)
        {
            if (!token.IsCancellationRequested && captured == Review() && (captured & 1) == 0) Report("Transcrição demorou demais.",
                captured);
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested && captured == Review() && (captured & 1) == 0) Report(ex.Message, captured);
        }
        finally { Interlocked.Decrement(ref busy); linked.Dispose(); }
    }
    void Report(string message, int captured) { if (ClipError != null) ClipError(message, captured); else error(message); }
    /// <summary>Stops the session and releases the microphone; clips in progress are cancelled without reporting an error.</summary>
    public void Dispose() { lock (gate) { stop.Cancel(); speech.Reset(); } mic.Dispose(); }
}




