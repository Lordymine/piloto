// --cloud-measure and --gemini-test: diagnostic tools.
using System.Diagnostics;
using System.Globalization;
using Piloto.Voice;
namespace Piloto.Tests;
/// <summary>
/// The Scenarios part with the --cloud-measure and --gemini-test diagnostic tools.
/// </summary>
internal static partial class Scenarios
{
    /// <summary>
    /// --cloud-measure: the clips the cloud path would send from the recorded files and from synthetic sounds, before and after the
    /// filter, printed per source. Nothing is sent; always returns 0.
    /// </summary>
    internal static int CloudMeasure()
    {
        var culture = CultureInfo.InvariantCulture;
        var sources = new List<(string Name, byte[] Pcm)>();
        foreach (var file in new[] { "obj/wake.wav", "obj/voice.wav", "obj/stt-fish/frase1.wav", "obj/stt-fish/frase2.wav",
            "obj/stt-fish/frase3.wav", "obj/stt-fish/frase4.wav" })
        {
            if (!File.Exists(file)) continue;
            using var reader = new NAudio.Wave.AudioFileReader(file);
            var resampled = new NAudio.Wave.SampleProviders.WdlResamplingSampleProvider(reader.WaveFormat.Channels == 1 ? reader
                : new NAudio.Wave.SampleProviders.StereoToMonoSampleProvider(reader), 16000);
            var samples = new List<float>(); var buffer = new float[16000]; int n;
            while ((n = resampled.Read(buffer, 0, buffer.Length)) > 0) samples.AddRange(buffer.Take(n));
            sources.Add((Path.GetFileName(file), Audio.Pcm(samples.ToArray())));
        }
        var random = new Random(3);
        byte[] Burst(double seconds, double amplitude) => Pcm(("silence", 1))
            .Concat(Audio.Pcm(Enumerable.Range(0, (int)(seconds * 16000)).Select(_ => (float)((random.NextDouble() * 2 - 1) * amplitude))
            .ToArray())).Concat(Pcm(("silence", 1))).ToArray();
        sources.Add(("cough 0.25 s", Burst(0.25, 0.5)));
        sources.Add(("“yes” 0.4 s", Pcm(("silence", 1), ("speech", 0.4), ("silence", 1))));
        sources.Add(("door 0.15 s", Burst(0.15, 0.9)));
        sources.Add(("room noise 20 s", Pcm(("noise", 20))));
        sources.Add(("fan + speech 1.5 s", Pcm(("noise", 6), ("noisy speech", 1.5), ("noise", 3))));
        int sent = 0, kept = 0, keptWake = 0; double seconds = 0, groqBilled = 0;
        foreach (var (name, pcm) in sources)
        {
            var speech = new Speech(16000, CancellationToken.None);
            var turns = new List<byte[]>();
            var padded = pcm.Concat(new byte[16000]).ToArray();
            for (int i = 0; i + 640 <= padded.Length; i += 640) if (speech.Push(padded[i..(i + 640)]) is Speech.Turn t) turns.Add(t.Clip);
            foreach (var clip in turns)
            {
                double length = clip.Length / 32000.0, spoken = CloudGate.SpeechSeconds(clip);
                bool direct = CloudGate.Worth(clip, false, out _), wake = CloudGate.Worth(clip, true, out _);
                sent++; seconds += length; groqBilled += Math.Max(10, length);
                if (direct) kept++; if (wake) keptWake++;
                Console.WriteLine(string.Format(culture,
                    "{0,-26} clip {1,5:0.00} s · speech {2,5:0.00} s · today: sends · without wake word: {3} · with wake word: {4}", name,
                    length, spoken, direct ? "sends" : "drops", wake ? "sends" : "drops"));
            }
            if (turns.Count == 0) Console.WriteLine($"{name,-26} no clip (the segmenter didn't open speech)");
        }
        Console.WriteLine(string.Format(culture,
            "Total: {0} uploads today ({1:0.0} s of audio, {2:0} s billed by Groq) · with the filter: {3} without wake word, {4} with wake word",
            sent, seconds, groqBilled, kept, keptWake));
        return 0;
    }

    /// <summary>
    /// --gemini-test: one real request per file with GEMINI_API_KEY (never printed); prints text and time per file. Returns 2 without a
    /// key, 1 if any file fails, otherwise 0.
    /// </summary>
    internal static async Task<int> GeminiSmoke(string[] files)
    {
        var key = Environment.GetEnvironmentVariable("GEMINI_API_KEY")
            ?? Environment.GetEnvironmentVariable("GEMINI_API_KEY", EnvironmentVariableTarget.User) ?? "";
        if (!CloudSpeech.Usable(key)) { Console.WriteLine("GEMINI_API_KEY missing."); return 2; }
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        var gemini = new GeminiSpeech(http, () => key);
        int failed = 0;
        foreach (var file in files)
        {
            using var reader = new NAudio.Wave.AudioFileReader(file);
            var resampled = new NAudio.Wave.SampleProviders.WdlResamplingSampleProvider(reader.WaveFormat.Channels == 1 ? reader
                : new NAudio.Wave.SampleProviders.StereoToMonoSampleProvider(reader), 16000);
            var samples = new List<float>(); var buffer = new float[16000]; int n;
            while ((n = resampled.Read(buffer, 0, buffer.Length)) > 0) samples.AddRange(buffer.Take(n));
            var watch = Stopwatch.StartNew();
            try
            {
                var text = await gemini.Transcribe(samples.ToArray(), "pt-BR", CancellationToken.None);
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0} · {1:0.0} s of audio · {2} ms · {3}",
                    Path.GetFileName(file), samples.Count / 16000.0, watch.ElapsedMilliseconds, text));
            }
            catch (Exception e)
            {
                failed++;
                Console.WriteLine($"{Path.GetFileName(file)} · {watch.ElapsedMilliseconds} ms · FAIL {e.GetType().Name}: {e.Message}");
            }
        }
        return failed == 0 ? 0 : 1;
    }
}
