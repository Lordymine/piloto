// --voice-app <wav>: the real app path for a spoken request. The real ChatGPT client (Codex app-server) gets the WAV
// in 20 ms blocks as from the microphone; its actions run through the app's own Execute (Chrome really opens). Logs
// statuses, bar hide/show and the result.
using Piloto.Models;
namespace Piloto.DesktopTests;
/// <summary>The --voice-app part: a spoken request with the real ChatGPT.</summary>
partial class TestPilot
{
    /// <summary>
    /// Checks that the bar doesn't appear in the captures, sends the WAV to the real ChatGPT client in 20 ms blocks, declines the review and
    /// passes (exit code 0) if one more Chrome window opened with the bar visible; 3 otherwise, 1 on error.
    /// </summary>
    public void TestVoiceApp(string wav)
    {
        LiveFactory = cb => new Subscription(cb, () => new CodexServer());
        Context.Config["provider"] = "chatgpt";
        liveProvider = "chatgpt";
        // PILOTO_LOCALVOICE=1: the ChatGPT route with local Whisper (16 kHz WAV), the fast path for simple commands.
        if (Environment.GetEnvironmentVariable("PILOTO_LOCALVOICE") == "1") Context.Config["localVoice"] = true;
        Shown += async (_, _) =>
        {
            var started = DateTime.Now;
            void Log(string text) => Console.WriteLine($"{(DateTime.Now - started).TotalSeconds,6:0.00}s {text}");
            status.TextChanged += (_, _) => Log("status: " + status.Text);
            VisibleChanged += (_, _) => Log(Visible ? "bar visible" : "bar hidden");
            int windowsBefore = ChromeWindows();
            try
            {
                await Task.Delay(300);
                // The bar never appears in a screenshot: the same region with the bar shown and hidden matches.
                {
                    var area = RectangleToScreen(ClientRectangle);
                    using var shown = Piloto.Desktop.Capture.Screen(); Hide(); await Task.Delay(400);
                    using var hidden = Piloto.Desktop.Capture.Screen(); Show(); await Task.Delay(200);
                    int differ = 0, total = 0;
                    var origin = Screen.PrimaryScreen!.Bounds.Location;
                    for (int y = area.Top; y < area.Bottom; y += 4) for (int x = area.Left; x < area.Right; x += 4)
                    {
                        int px = x - origin.X, py = y - origin.Y;
                        if (px < 0 || py < 0 || px >= shown.Width || py >= shown.Height) continue;
                        total++;
                        var a1 = shown.GetPixel(px, py); var b1 = hidden.GetPixel(px, py);
                        if (Math.Abs(a1.R - b1.R) + Math.Abs(a1.G - b1.G) + Math.Abs(a1.B - b1.B) > 60) differ++;
                    }
                    Log($"capture exclusion: excluded={excluded} differing pixels in the bar area {differ}/{total}");
                }
                var bytes = File.ReadAllBytes(wav);
                int data = 12;
                while (data + 8 <= bytes.Length && System.Text.Encoding.ASCII.GetString(bytes, data, 4) != "data") data += 8
                    + BitConverter.ToInt32(bytes, data + 4);
                var pcm = bytes[(data + 8)..];
                var client = Connect();
                await client.VoiceReady();
                // The same start as StartClientVoice: remember the previous app and give the focus back to it.
                Track(); Freeze();
                await Release(CancellationToken.None);
                Log("voiceReady; foreground is bar=" + (GetForegroundWindow() == Handle));
                int block = client.Rate / 25;
                var silence = new byte[block];
                for (int i = 0; i < 15; i++) client.Audio(silence);
                for (int i = 0; i + block <= pcm.Length; i += block) { client.Audio(pcm[i..(i + block)]); await Task.Delay(20); }
                for (int i = 0; i < 75; i++) { client.Audio(silence); await Task.Delay(20); }
                // Up to 90 s for the turn to finish.
                bool reviewed = false;
                for (int i = 0; i < 900 && (chatBusy || source != null || plan != null); i++)
                {
                    await Task.Delay(100);
                    if (approval != null && !reviewed)
                    {
                        reviewed = true;
                        await Task.Delay(800);
                        // A diagnostic never approves a real model action on its own: it records the review and declines.
                        Log($"review open: panel visible={reviewPanel?.Visible} topmost={reviewPanel?.TopMost} bar " +
                            $"visible={Visible} plan={plan}");
                        approval?.TrySetResult(false);
                        Log("review declined by the test (it never approves on its own)");
                    }
                }
                await Task.Delay(1500);
                int windowsAfter = ChromeWindows();
                Console.WriteLine($"RESULT status={status.Text} visible={Visible} chromeWindows {windowsBefore}->{windowsAfter}");
                Environment.ExitCode = windowsAfter > windowsBefore && Visible ? 0 : 3;
            }
            catch (Exception e) { Console.WriteLine("FAIL " + e); Environment.ExitCode = 1; }
            finally { LiveFactory = null; StopAll(); Close(); }
        };
    }
    static int ChromeWindows()
    {
        int count = 0;
        foreach (var p in System.Diagnostics.Process.GetProcessesByName("chrome")) using (p) if (p.MainWindowHandle != 0) count++;
        return count;
    }
}
