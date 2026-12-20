// render: reads a page with a hidden browser, so its JavaScript runs.
using System.Diagnostics;
using System.Text;
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>render</c>: opens an http(s) address in a headless Chrome/Edge and returns the readable text of the
/// rendered page (its scripts have run), unlike <c>fetch</c>, which reads the raw response. Nothing appears on
/// screen. Only public addresses are rendered; the browser uses a throwaway profile.
/// </summary>
internal sealed class RenderHandler : StepHandler
{
    /// <summary>The most characters returned to the model and bytes kept from the browser.</summary>
    internal const int MaxChars = 20000, MaxBytes = 2 * 1024 * 1024;
    /// <summary>How long the page has to render, in seconds.</summary>
    internal const int TimeoutSeconds = 25;
    /// <summary>The browser launch (tests replace it): executable, URL, cancellation; returns the dumped DOM.</summary>
    internal static Func<string, string, CancellationToken, Task<string>> Run = Dump;

    /// <inheritdoc/>
    internal override string Action => "render";
    /// <inheritdoc/>
    protected override bool RequiresText => true;
    /// <summary>No pointer or keyboard input: nothing to take over.</summary>
    internal override bool ChecksControlFirst => false;

    /// <inheritdoc/>
    protected override void ValidateBefore(StepInput input) => FetchHandler.Parse(input.Text);

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        var browser = Browser() ?? throw new InvalidDataException("No Chrome or Edge found to render the page.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(context.Token);
        limit.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));
        try { context.Append(await Page(step.text, browser, limit.Token)); }
        // Stop cancels too: only the deadline itself is a timeout.
        catch (OperationCanceledException) when (!context.Token.IsCancellationRequested)
        {
            throw new TimeoutException("The page did not render in time.");
        }
        return true;
    }

    /// <summary>
    /// The readable text of the rendered page: the address must be a public http(s) URL, the browser is run once and
    /// the HTML is reduced to text, cut at <see cref="MaxChars"/>.
    /// </summary>
    internal static async Task<string> Page(string? text, string browser, CancellationToken ct)
    {
        var url = FetchHandler.Parse(text, "Render");
        if (await FetchHandler.Private(url, ct)) throw new InvalidDataException("Render only reaches public addresses");
        var html = await Run(browser, url.AbsoluteUri, ct);
        var readable = FetchHandler.Readable(html, "text/html");
        return readable.Length > MaxChars ? readable[..MaxChars] + "…" : readable;
    }

    /// <summary>
    /// The browser: PILOTO_BROWSER when it names an existing file, otherwise the first install of Chrome then
    /// Edge found under Program Files, Program Files (x86) and LocalAppData; null when none.
    /// </summary>
    internal static string? Browser()
    {
        if (Environment.GetEnvironmentVariable("PILOTO_BROWSER") is { Length: > 0 } chosen) return File.Exists(chosen) ? chosen : null;
        string[] folders = [Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)];
        string[] relative = [@"Google\Chrome\Application\chrome.exe", @"Microsoft\Edge\Application\msedge.exe"];
        // Chrome first, then Edge, wherever they are installed.
        return relative.SelectMany(r => folders.Select(f => System.IO.Path.Combine(f, r))).FirstOrDefault(File.Exists);
    }

    /// <summary>The arguments of a one-shot render: a throwaway profile, no first-run, the DOM on stdout, the URL.</summary>
    internal static string[] Arguments(string profile, string url) =>
        ["--headless=new", "--disable-gpu", "--no-first-run", "--no-default-browser-check",
            "--user-data-dir=" + profile, "--virtual-time-budget=5000", "--dump-dom", url];

    // Runs the browser once and returns its stdout (the DOM), bounded; the profile is always deleted.
    static async Task<string> Dump(string exe, string url, CancellationToken ct)
    {
        var profile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "piloto-render-" + Guid.NewGuid().ToString("N"));
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
        };
        foreach (var a in Arguments(profile, url)) info.ArgumentList.Add(a);
        Process? process = null;
        try
        {
            process = Process.Start(info) ?? throw new InvalidDataException("Could not start the browser.");
            var stderr = process.StandardError.ReadToEndAsync(ct);
            var output = new StringBuilder();
            var buffer = new char[8192];
            int read;
            // Keeps draining after the limit so the browser never blocks on a full pipe.
            while ((read = await process.StandardOutput.ReadAsync(buffer, ct)) > 0)
                if (output.Length < MaxBytes) output.Append(buffer, 0, read);
            await process.WaitForExitAsync(ct);
            _ = await stderr;
            return output.ToString();
        }
        finally
        {
            if (process != null)
            {
                try { if (!process.HasExited) process.Kill(true); } catch (Exception) { }
                process.Dispose();
            }
            try { Directory.Delete(profile, true); } catch (Exception) { }
        }
    }
}