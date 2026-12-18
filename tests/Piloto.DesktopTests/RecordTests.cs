// --record-test: the screen recording — a 24 fps WebM written only after a current request.
using System.Diagnostics;
namespace Piloto.DesktopTests;
/// <summary>The --record-test part: screen recording to WebM.</summary>
partial class TestPilot
{
    /// <summary>
    /// On Shown, records 1 s (checks WebM, VP8, 24 frames with ffprobe), 10 s of the real screen and a canceled recording, in a temporary
    /// folder deleted on every path.
    /// </summary>
    public void TestRecord()
    {
        Shown += async (_, _) =>
        {
            // The test owns its directory from the start, so even a failed first recording leaves nothing behind.
            string? dir = Services.Recording.TestDirectory = Directory.CreateTempSubdirectory("piloto-record-").FullName;
            try
            {
                var file = await Services.Recording.Record(1, CancellationToken.None, true);
                dir = Path.GetDirectoryName(file)!;
                if (!Path.GetFileName(file).StartsWith("Piloto-", StringComparison.Ordinal)
                    || !file.EndsWith(".webm", StringComparison.Ordinal)) throw new TestFailureException("name: " + file);
                // The media itself: WebM container, VP8 video, 24 fps, about one second.
                var probe = new ProcessStartInfo("ffprobe.exe") { RedirectStandardOutput = true, UseShellExecute = false,
                    CreateNoWindow = true }; Piloto.Models.HelperEnvironment.Minimal(probe);
                foreach (var a in new[] { "-v", "error", "-select_streams", "v:0", "-count_frames", "-show_entries",
                    "format=format_name,duration:stream=codec_name,r_frame_rate,nb_read_frames", "-of", "default=nw=1", file
                    }) probe.ArgumentList.Add(a);
                using (var p = Process.Start(probe)!)
                {
                    var info = await p.StandardOutput.ReadToEndAsync();
                    await p.WaitForExitAsync();
                    var fields = info.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim().Split('=', 2))
                        .Where(f => f.Length == 2).ToDictionary(f => f[0], f => f[1]);
                    if (fields.GetValueOrDefault("codec_name") != "vp8" || fields.GetValueOrDefault("r_frame_rate") != "24/1"
                        || !fields.GetValueOrDefault("format_name", "").Contains("webm")
                        || fields.GetValueOrDefault("nb_read_frames") != "24")
                        throw new TestFailureException("media: " + info.Replace("\n", " "));
                }
                File.Delete(file);
                // The real screen for 10 s stays inside media()'s 25 s and keeps 24 fps.
                var clock = Stopwatch.StartNew();
                var real = await Services.Recording.Record(10, CancellationToken.None, true, realScreen: true);
                var spent = clock.Elapsed.TotalSeconds;
                long frames = 0;
                var count = new ProcessStartInfo("ffprobe.exe") { RedirectStandardOutput = true, UseShellExecute = false,
                    CreateNoWindow = true }; Piloto.Models.HelperEnvironment.Minimal(count);
                foreach (var a in new[] { "-v", "error", "-select_streams", "v:0", "-count_frames", "-show_entries",
                    "stream=nb_read_frames", "-of", "csv=p=0", real }) count.ArgumentList.Add(a);
                using (var p = Process.Start(count)!)
                {
                    frames =
                        long.Parse((await p.StandardOutput.ReadToEndAsync()).Trim(), System.Globalization.CultureInfo.InvariantCulture);
                    await p.WaitForExitAsync();
                }
                Console.WriteLine($"real screen {Screen.PrimaryScreen!.Bounds.Size}: 10 s in {spent:0.0} s, {frames} frames");
                if (spent > 25 || frames != 240) throw new TestFailureException($"real screen recording: {spent:0.0} s, {frames} frames");
                File.Delete(real);
                // Stop during the recording publishes nothing and leaves nothing behind.
                using var cancel = new CancellationTokenSource(300);
                try
                {
                    await Services.Recording.Record(2, cancel.Token, true);
                    throw new TestFailureException("cancelled recording published");
                }
                catch (OperationCanceledException) { }
                if (Directory.GetFiles(dir).Length != 0) throw new TestFailureException("leftover: "
                    + string.Join(",", Directory.GetFiles(dir)));
                Directory.Delete(dir);
                Console.WriteLine("OK record • WebM VP8 24 fps (24 frames in 1 s), published after success, nothing left after Stop");
            }
            catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
            // The test directory goes away on every path, real recordings included.
            finally { try { if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, true); } catch (IOException) { } Close(); }
        };
    }
}
