// The screen recording and the copy of a screen region.
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Piloto.Actions;
using Piloto.App;
namespace Piloto.Desktop;

/// <summary>
/// The screen recording (the "record" step) and the copy of a screen region (the "copy_region" step). The recording is a 24 fps WebM of
/// the primary screen, saved in Videos as Piloto-&lt;ms&gt;.webm only if the request is still the current one; the capture gives up after
/// 25 s. The tests record into a folder of their own (<see cref="TestDirectory"/>).
/// </summary>
/// <remarks>Uses ffmpeg.exe (from the PATH) with a minimal environment; the temporary file in %TEMP% is always deleted.</remarks>
internal sealed class RecordingService : PilotService
{
    /// <summary>Creates the recording service.</summary>
    internal RecordingService(PilotServices services) : base(services) { }

    /// <summary>Where the test recordings go (inspected and then removed by the test); created on first use.</summary>
    internal string? TestDirectory { get; set; }

    /// <summary>Records the primary screen for 1 to 15 seconds and returns the recorded file (in the user's Videos folder).</summary>
    internal async Task<string> Record(int seconds, CancellationToken ct, bool test = false, bool realScreen = false)
    {
        if (seconds < 1 || seconds > 15) throw new InvalidOperationException("Use entre 1 e 15 segundos.");
        var dir = test ? (TestDirectory ??= Directory.CreateTempSubdirectory("piloto-record-").FullName)
            : Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        if (!Directory.Exists(dir)) throw new DirectoryNotFoundException("Pasta Vídeos indisponível.");
        string temp = Path.Combine(Path.GetTempPath(), $"piloto-recording-{Guid.NewGuid():N}.webm");
        bool synthetic = test && !realScreen;
        var size = synthetic ? new Size(320, 240) : Screen.PrimaryScreen!.Bounds.Size;
        var info = FfmpegStart(size, temp);
        try
        {
            await Encode(info, size, seconds, synthetic, test, temp, ct);
            ct.ThrowIfCancellationRequested();
            return await Publish(dir, temp, test, ct);
        }
        finally
        {
            // A killed FFmpeg may hold the file for a moment.
            for (int i = 0; i < 20 && File.Exists(temp); i++)
            {
                try { File.Delete(temp); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(50); }
            }
        }
    }

    // FFmpeg reading raw BGRA frames at 24 fps from stdin and writing a VP8 WebM to temp, with a minimal environment.
    static ProcessStartInfo FfmpegStart(Size size, string temp)
    {
        var info = new ProcessStartInfo("ffmpeg.exe") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true,
            RedirectStandardError = true };
        Piloto.Models.HelperEnvironment.Minimal(info);
        foreach (var a in new[] { "-loglevel", "error", "-f", "rawvideo", "-pixel_format", "bgra",
            "-video_size", $"{size.Width}x{size.Height}", "-framerate", "24", "-i", "pipe:0", "-c:v", "libvpx", "-deadline", "realtime",
            "-cpu-used", "8", "-b:v", "2.5M", "-pix_fmt", "yuv420p", "-f", "webm", "-n", temp }) info.ArgumentList.Add(a);
        return info;
    }

    // Runs FFmpeg until the clip is written to temp; the 25 s deadline becomes a TimeoutException and Stop a cancellation.
    async Task Encode(ProcessStartInfo info, Size size, int seconds, bool synthetic, bool test, string temp, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(25000);
        using var proc = Process.Start(info)!;
        var errors = proc.StandardError.ReadToEndAsync(CancellationToken.None);
        // The deadline and Stop end FFmpeg itself, so a blocked pipe write returns at once.
        using var killer = limit.Token.Register(() => { try { proc.Kill(); } catch (Exception) { } });
        try { await WriteFrames(proc, size, seconds, synthetic, test, temp, limit.Token); }
        catch (Exception) when (limit.IsCancellationRequested
            && !ct.IsCancellationRequested) { throw new TimeoutException("Screen capture timed out."); }
        catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        finally
        {
            if (!proc.HasExited)
            {
                try { proc.Kill(); } catch (Exception) { }
                try { await proc.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None); }
                catch (TimeoutException) { }
            }
        }
    }

    // Samples the screen during the requested period and feeds FFmpeg one frame per 1/24 s slot.
    async Task WriteFrames(Process proc, Size size, int seconds, bool synthetic, bool test, string temp, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        // The last valid frame is kept apart from the one being acquired; acquisition runs off the UI thread and a
        // sample finished after the requested period is discarded (the last valid frame fills the rest).
        byte[] last = new byte[checked(size.Width * size.Height * 4)], next = new byte[last.Length];
        int written = 0, total = seconds * 24;
        long period = seconds * 1000L;
        bool sampled = false;
        var input = proc.StandardInput.BaseStream;
        async Task Fill(int upTo) { while (written < Math.Min(upTo, total)) { await input.WriteAsync(last, token); written++; } }
        while (written < total)
        {
            token.ThrowIfCancellationRequested();
            if (clock.ElapsedMilliseconds >= period) break;
            if (!test) Status = Piloto.Infrastructure.I18n.Tr("Recording primary monitor • {seconds} s • Esc to stop",
                new Dictionary<string, string> { ["seconds"] = $"{seconds - written / 24}" });
            var target = next;
            // A capture that hangs still meets the deadline (the capture gives up after 25 s).
            // The worker reports when its pixels were taken: the UI resuming later does not move the sample.
            double taken = await Task.Run(() => TakeFrame(clock, period, synthetic, size, target), token).WaitAsync(token);
            if (taken < 0) break;
            double acquired = taken;
            if (acquired >= period) break;
            sampled = true;
            // Slots that passed while this sample was taken keep the previous image, never the newer one.
            // Every slot before this image was acquired keeps the previous one.
            // (the first slot shown at or after the acquisition is the first with the new image)
            if (written > 0) await Fill((int)Math.Ceiling(acquired * 24 / 1000));
            (last, next) = (next, last);
            await Fill((int)(acquired * 24 / 1000) + 1);
            await Task.Delay(Math.Max(1, (int)(written * 1000L / 24 - clock.ElapsedMilliseconds)), token);
        }
        // Without one valid sample there is nothing to publish.
        if (!sampled) throw new IOException("Recording failed");
        await Fill(total);
        proc.StandardInput.Close(); await proc.WaitForExitAsync(token);
        token.ThrowIfCancellationRequested();
        if (proc.ExitCode != 0 || new FileInfo(temp).Length == 0) throw new IOException("Recording failed");
    }

    // Copies one screen frame into target and returns when its pixels were taken (ms on the clock), or -1 past the period.
    static double TakeFrame(Stopwatch clock, long period, bool synthetic, Size size, byte[] target)
    {
        // A queued capture that would start after the period never touches the screen.
        if (clock.ElapsedMilliseconds >= period) return -1d;
        using var frame = synthetic ? new Bitmap(size.Width, size.Height) : Capture.Screen();
        if (frame.Size != size) throw new InvalidOperationException("Resolução alterada.");
        var data = frame.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        double at = clock.Elapsed.TotalMilliseconds;
        try { Marshal.Copy(data.Scan0, target, 0, target.Length); } finally { frame.UnlockBits(data); }
        return at;
    }

    // After the epoch check, write Videos/Piloto-<ms>.webm.
    async Task<string> Publish(string dir, string temp, bool test, CancellationToken ct)
    {
        string file = Path.Combine(dir, $"Piloto-{DateTimeOffset.Now.ToUnixTimeMilliseconds()}.webm");
        // Like writeFile after the epoch check: not cancellable once started. It goes to a hidden name beside the
        // target and is renamed only when complete, so Videos never shows a partial file.
        // A name of its own (GUID) with the Hidden attribute; only a file this call created is ever removed.
        string partial = Path.Combine(dir, $".piloto-{Guid.NewGuid():N}.part");
        bool created = false;
        try
        {
            await using (var from = new FileStream(temp, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true))
            await using (var to = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                created = true;
                File.SetAttributes(partial, FileAttributes.Hidden);
                await from.CopyToAsync(to, CancellationToken.None);
            }
            File.SetAttributes(partial, FileAttributes.Normal);
            File.Move(partial, file);
            created = false;
        }
        finally { if (created) try { File.Delete(partial); } catch (IOException) { } }
        // The result belongs to the request: after Stop the bar is not told "saved" (the file stays whole).
        if (!test && !ct.IsCancellationRequested) Status = Tr("Recording saved to ") + file;
        return file;
    }

    /// <summary>
    /// The PNG of a screen region, at the region's size on the primary screen (step coordinates in thousandths).
    /// </summary>
    internal static Task<byte[]> CropPng(Step step)
    {
        using var frame = Capture.Screen();
        int w = frame.Width, h = frame.Height;
        static int Round(double v) => (int)Math.Floor(v + .5);
        // The canvas is round(w·r.w/1000) × round(h·r.h/1000) (at least 1) and drawImage
        // samples the fractional source rectangle; the part outside the screen stays transparent.
        int width = Math.Max(1, Round(w * step.w!.Value / 1000.0)), height = Math.Max(1, Round(h * step.h!.Value / 1000.0));
        var source = new RectangleF((float)(w * step.x!.Value / 1000.0), (float)(h * step.y!.Value / 1000.0),
            (float)(w * step.w.Value / 1000.0), (float)(h * step.h.Value / 1000.0));
        using var region = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var visible = RectangleF.Intersect(source, new RectangleF(0, 0, w, h));
        if (visible.Width > 0 && visible.Height > 0 && source.Width > 0 && source.Height > 0)
        {
            float sx = width / source.Width, sy = height / source.Height;
            var target = new RectangleF((visible.X - source.X) * sx, (visible.Y - source.Y) * sy, visible.Width * sx, visible.Height * sy);
            using var g = Graphics.FromImage(region);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            using var attributes = new ImageAttributes();
            attributes.SetWrapMode(System.Drawing.Drawing2D.WrapMode.TileFlipXY);
            g.DrawImage(frame, Rectangle.Round(target), visible.X, visible.Y, visible.Width, visible.Height, GraphicsUnit.Pixel,
                attributes);
        }
        using var png = new MemoryStream();
        region.Save(png, ImageFormat.Png);
        return Task.FromResult(png.ToArray());
    }

    /// <summary>Puts a PNG on the clipboard as an image (replaces the current content; UI thread).</summary>
    internal static void CopyPng(byte[] png)
    {
        using var stream = new MemoryStream(png);
        using var image = Image.FromStream(stream);
        Clipboard.SetImage(image);
    }
}
