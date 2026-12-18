// A clip goes to a cloud transcriber only when it holds enough speech. Each upload costs one
// Gemini request (300 a day) or at least 10 s of the Groq hourly quota, so a "hm", a cough or steady noise stays here.
// Speech is the 20 ms blocks louder than the NoiseGate rule: 380 RMS in silence, or 4x the power of the quietest block of
// the clip (every clip ends with the pause that closed it, so that block is the room's noise). Local Whisper is free
// and still gets every clip.
using System.Globalization;
using Piloto.Infrastructure;
namespace Piloto.Voice;

/// <summary>
/// Decides whether a clip holds enough speech to go to a cloud transcriber (each upload spends quota); the rule is in the file
/// header. Used by VoiceInput and by VoiceService.CloudTranscriber.
/// </summary>
internal static class CloudGate
{
    /// <summary>Minimum speech, in seconds, to upload to the cloud: 0.5 s for direct voice, 0.8 s on the wake-word path.</summary>
    internal const double Minimum = 0.5, WakeMinimum = 0.8;
    /// <summary>Thrown instead of the upload; the voice session drops the clip without showing an error.</summary>
    internal sealed class Dropped(double seconds) : Exception("Clip dropped.")
    {
        /// <summary>The speech measured in the clip, in seconds.</summary>
        internal double Seconds { get; } = seconds;
    }
    /// <summary>
    /// Seconds of speech in the clip (16-bit mono PCM, rate in Hz): 20 ms blocks above 380 RMS or above 4x the power of the quietest block.
    /// </summary>
    internal static double SpeechSeconds(byte[] pcm, int rate = 16000)
    {
        int block = rate / 50 * 2;
        int count = pcm.Length / block;
        if (count == 0) return 0;
        var powers = new double[count];
        for (int b = 0; b < count; b++)
        {
            double power = 0;
            for (int i = b * block; i + 1 < (b + 1) * block; i += 2) { double v = BitConverter.ToInt16(pcm, i); power += v * v; }
            powers[b] = power / (block / 2);
        }
        double threshold = Math.Max(380.0 * 380.0, powers.Min() * 4);
        return powers.Count(p => p > threshold) * 0.02;
    }
    /// <summary>
    /// The route's minimum: 0.8 s with the wake word (all speech would be uploaded just to look for "Piloto"), otherwise 0.5 s. seconds
    /// returns the measured speech.
    /// </summary>
    internal static bool Worth(byte[] pcm, bool wakeWord, out double seconds, int rate = 16000)
    {
        seconds = SpeechSeconds(pcm, rate);
        return seconds >= (wakeWord ? WakeMinimum : Minimum) - 1e-9;
    }
    /// <summary>The log line, without content: "cloud: clip dropped (0.3 s)".</summary>
    internal static string Line(double seconds) =>
        string.Format(CultureInfo.InvariantCulture, "cloud: clip dropped ({0:0.0} s)", seconds);
    /// <summary>
    /// Checks a clip before an upload: true when it may go; otherwise logs the drop (to log, or to the DiagnosticLog when null).
    /// </summary>
    internal static bool Admit(byte[] pcm, bool wakeWord, Action<string>? log = null)
    {
        if (Worth(pcm, wakeWord, out var seconds)) return true;
        (log ?? DiagnosticLog.Write)(Line(seconds));
        return false;
    }
}
