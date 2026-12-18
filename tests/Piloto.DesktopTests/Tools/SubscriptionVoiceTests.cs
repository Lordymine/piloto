// --voice-test <wav>: a spoken request (24 kHz PCM16 mono) reaches the ChatGPT client in 20 ms blocks, like the
// microphone, followed by silence. Logs every status, each bar park (prepare), the requested actions and the reply.
using Piloto.Models;
namespace Piloto.Tests;
/// <summary>
/// The Scenarios part with the --voice-test tool: a spoken request (WAV PCM16 mono 24 kHz) reaches the ChatGPT client in 20 ms blocks,
/// as from the microphone, followed by silence.
/// </summary>
internal static partial class Scenarios
{
    /// <summary>
    /// Runs the turn in the serial context logging status, each bar park, the requested actions (only logged) and the answer;
    /// returns 0 if the model asked to open Chrome, 3 if not, 1 on error.
    /// </summary>
    internal static Task<int> SubscriptionVoice(string wav) => Task.FromResult(SerialContext.Run(() => SubscriptionVoiceTurn(wav)));
    static async Task<int> SubscriptionVoiceTurn(string wav)
    {
        var bytes = File.ReadAllBytes(wav);
        int data = 12;
        while (data + 8 <= bytes.Length && System.Text.Encoding.ASCII.GetString(bytes, data, 4) != "data") data += 8
            + BitConverter.ToInt32(bytes, data + 4);
        var pcm = bytes[(data + 8)..];
        int parks = 0, frames = 0;
        var acts = new List<string>();
        var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = DateTime.Now;
        void Log(string text) => Console.WriteLine($"{(DateTime.Now - started).TotalSeconds,6:0.00}s {text}");
        var cb = new ChatCallbacks
        {
            Preferences = "",
            Model = Environment.GetEnvironmentVariable("PILOTO_CHATGPT_MODEL") ?? "",
            Prepare = () => { parks++; Log("prepare (bar hidden)"); },
            Status = text => Log("status: " + text),
            Frame = () =>
            {
                frames++;
                using var bmp = new Bitmap(800, 480);
                using var g = Graphics.FromImage(bmp);
                g.Clear(Color.White);
                return Task.FromResult<string?>(Piloto.Desktop.Capture.JpegDataUrl(bmp));
            },
            Act = (steps, localOnly) =>
            {
                var line = string.Join(", ", steps.Select(s => s.action + (s.text != null ? " " + s.text : "")));
                acts.Add(line);
                Log($"act{(localOnly ? " (local)" : "")}: {line}");
                return Task.FromResult("Opened. Do not call desktop again.");
            },
            Done = text => { Log("done: " + text); answer.TrySetResult(text); },
            Error = message => { Log("error: " + message); answer.TrySetException(new InvalidOperationException(message)); },
            Cancel = () => Log("cancel"),
            Arm = () => { },
            Selected = model => Log("model=" + model),
        };
        var session = new Subscription(cb, () => new CodexServer());
        try
        {
            await session.VoiceReady();
            Log("voiceReady; rate=" + ((ILiveClient)session).Rate);
            int block = ((ILiveClient)session).Rate / 25;
            var silence = new byte[block];
            // 300 ms of silence, the request, then 1.5 s of silence (end of speech).
            for (int i = 0; i < 15; i++) session.Audio(silence);
            for (int i = 0; i + block <= pcm.Length; i += block) { session.Audio(pcm[i..(i + block)]); await Task.Delay(20); }
            for (int i = 0; i < 75; i++) { session.Audio(silence); await Task.Delay(20); }
            var reply = await answer.Task.WaitAsync(TimeSpan.FromMinutes(2));
            Console.WriteLine($"RESULT parks={parks} frames={frames} acts=[{string.Join(" | ", acts)}] " +
                $"reply={reply[..Math.Min(160, reply.Length)]}");
            return acts.Any(a => a.Contains("open", StringComparison.Ordinal) && a.Contains("chrome", StringComparison.OrdinalIgnoreCase))
                ? 0 : 3;
        }
        catch (Exception e)
        {
            Console.WriteLine($"FAIL {e.GetType().Name} {e.Message} parks={parks} frames={frames} acts=[{string.Join(" | ", acts)}]");
            return 1;
        }
        finally { session.Close(); }
    }
}
