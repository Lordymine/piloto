// download: saves an http(s) file to the disk, with the user's confirmation.
using System.Text.Json.Nodes;
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>download</c>: saves a public http(s) address to a file from {"url":"...","path":"..."} in text (the folder is
/// created when missing, the file replaced). Reviewed: it changes the user's disk, so it waits for approval when
/// confirmations are on. The screen does not change, so it is untargeted.
/// </summary>
internal sealed class DownloadHandler : StepHandler
{
    /// <summary>The most bytes saved (a larger answer is refused and nothing is kept).</summary>
    internal const long MaxBytes = 64L * 1024 * 1024;

    /// <inheritdoc/>
    internal override string Action => "download";
    /// <inheritdoc/>
    protected override bool RequiresText => true;
    /// <inheritdoc/>
    internal override bool NeedsReview(Step step) => true;
    /// <summary>Writes to the disk, not to the screen: no repetition refusal and no "no visible effect" stop.</summary>
    internal override bool Untargeted(Step step) => true;
    /// <summary>No pointer or keyboard input: nothing to take over.</summary>
    internal override bool ChecksControlFirst => false;

    /// <inheritdoc/>
    protected override void ValidateBefore(StepInput input) => Parse(input.Text);

    /// <summary>The address and full path of the step, or "download needs ..." when the JSON is not usable.</summary>
    internal static (Uri Url, string Path) Parse(string? text)
    {
        JsonObject? json = null;
        try { json = JsonNode.Parse(text ?? "") as JsonObject; } catch (System.Text.Json.JsonException) { }
        var url = json?["url"] is JsonValue u && u.TryGetValue<string>(out var raw) ? raw : null;
        var path = json?["path"] is JsonValue p && p.TryGetValue<string>(out var s) ? s : null;
        if (url == null || path == null) throw new InvalidDataException("download needs {\"url\":\"...\",\"path\":\"...\"}");
        if (!System.IO.Path.IsPathFullyQualified(path)) throw new InvalidDataException("download needs the full path of a file");
        return (FetchHandler.Parse(url, "Download"), System.IO.Path.GetFullPath(path));
    }

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        var (url, path) = Parse(step.text);
        var (total, media) = await Save(url, path, context.Token);
        context.Append($"Saved {path} ({total} bytes{(media.Length > 0 ? ", " + media : "")}).");
        return true;
    }

    /// <summary>Downloads the address to the path (the folder is created, a partial file is deleted); returns the size and media type.</summary>
    internal static async Task<(long Bytes, string Media)> Save(Uri url, string path, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(FetchHandler.TimeoutSeconds));
        using var response = await FetchHandler.Get(url, limit.Token);
        if (!response.IsSuccessStatusCode) throw new InvalidDataException("Download returned " + (int)response.StatusCode);
        if (response.Content.Headers.ContentLength is long size && size > MaxBytes)
            throw new InvalidDataException("The file is too large (at most 64 MB).");
        var folder = System.IO.Path.GetDirectoryName(path);
        if (folder == null) throw new InvalidDataException("download needs the full path of a file");
        Directory.CreateDirectory(folder);
        // A partial file never replaces the target: it is written beside it and moved only when complete.
        var temp = path + ".part";
        long total = 0;
        try
        {
            await using (var source = await response.Content.ReadAsStreamAsync(limit.Token))
            await using (var target = File.Create(temp))
            {
                var buffer = new byte[81920];
                int n;
                while ((n = await source.ReadAsync(buffer, limit.Token)) > 0)
                {
                    total += n;
                    if (total > MaxBytes) throw new InvalidDataException("The file is too large (at most 64 MB).");
                    await target.WriteAsync(buffer.AsMemory(0, n), limit.Token);
                }
            }
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
        var media = response.Content.Headers.ContentType?.MediaType ?? "";
        return (total, media);
    }
}