// Local diagnostics (16/12/2026, user request): what each request did and why it stopped, in
// %LOCALAPPDATA%\SkydiveWindows\logs. A "target changed" event also keeps the two compared crops (what the model saw and
// the screen at the click). Files older than 7 days are deleted. Tests and tools (Isolated) write nothing.
namespace Piloto.Infrastructure;

/// <summary>
/// Local diagnostic log (16/12/2026, user request): what each request did and why it stopped, in
/// %LOCALAPPDATA%\SkydiveWindows\logs\piloto-YYYYMMDD.log (one line per event, with the time).
/// </summary>
/// <remarks>
/// A "target changed" event also keeps the two compared crops (PNG next to the log). Files older than 7 days are deleted (once
/// a day). Tests and tools (Isolation.Active) write nothing. API keys, model answers, transcribed speech and the text of "type"
/// steps (only their lengths) never go to the log; the request typed in the bar, the batch's steps and the reason for stopping do.
/// </remarks>
internal static class DiagnosticLog
{
    static readonly object Gate = new();
    static DateTime cleaned;
    /// <summary>Turns the log on or off (the tests turn it off); false makes Write and Save write nothing.</summary>
    internal static bool Enabled = true;
    /// <summary>The folder of the log and the images: %LOCALAPPDATA%\SkydiveWindows\logs.</summary>
    internal static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SkydiveWindows", "logs");
    static void Prepare()
    {
        Directory.CreateDirectory(Folder);
        // Once per day, also while the app stays open for days.
        if (cleaned == DateTime.Today) return;
        cleaned = DateTime.Today;
        foreach (var file in Directory.EnumerateFiles(Folder))
            try
            {
                if (File.GetLastWriteTime(file) < DateTime.Now.AddDays(-7)) File.Delete(file);
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
    /// <summary>
    /// Appends a line with the time (HH:mm:ss.fff) to the day's log; disk failures are ignored. Can be called from any thread (internal
    /// lock).
    /// </summary>
    internal static void Write(string line)
    {
        if (!Enabled || Isolation.Active) return;
        try
        {
            lock (Gate)
            {
                Prepare();
                File.AppendAllText(
                    Path.Combine(
                    Folder, $"piloto-{DateTime.Now:yyyyMMdd}.log"), $"{DateTime.Now:HH:mm:ss.fff} {line}{Environment.NewLine}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    /// <summary>Saves a PNG image next to the log and returns the file name ("" when nothing was written).</summary>
    internal static string Save(Bitmap image, string label)
    {
        if (!Enabled || Isolation.Active) return "";
        try
        {
            lock (Gate)
            {
                Prepare();
                string name = $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-{label}.png";
                image.Save(Path.Combine(Folder, name), System.Drawing.Imaging.ImageFormat.Png);
                return name;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
        {
            return "";
        }
    }
}
