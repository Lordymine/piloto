// write_file: writes a small text file, with the user's confirmation.
using System.Text;
using System.Text.Json.Nodes;
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>write_file</c>: writes (or replaces) a small text file from {"path":"...","content":"..."} in text.
/// Reviewed: it changes the user's disk, so it waits for approval when confirmations are on. The screen does not change,
/// so it is untargeted (an unchanged screen is not a failed input).
/// </summary>
internal sealed class WriteFileHandler : StepHandler
{
    /// <summary>The most characters of content (the tool's text field is limited to 5000).</summary>
    internal const int MaxContent = 4000;

    /// <inheritdoc/>
    internal override string Action => "write_file";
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

    /// <summary>The path and content of the step, or "write_file needs ..." when the JSON or the path is not usable.</summary>
    internal static (string Path, string Content) Parse(string? text)
    {
        JsonObject? json = null;
        try { json = JsonNode.Parse(text ?? "") as JsonObject; } catch (System.Text.Json.JsonException) { }
        var path = json?["path"] is JsonValue p && p.TryGetValue<string>(out var s) ? s : null;
        var content = json?["content"] is JsonValue c && c.TryGetValue<string>(out var t) ? t : null;
        if (path == null || content == null)
            throw new InvalidDataException("write_file needs {\"path\":\"...\",\"content\":\"...\"}");
        if (!System.IO.Path.IsPathFullyQualified(path)) throw new InvalidDataException("write_file needs the full path of a file");
        if (content.Length > MaxContent) throw new InvalidDataException("write_file content is too long");
        return (System.IO.Path.GetFullPath(path), content);
    }

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        var (path, content) = Parse(step.text);
        await Save(path, content, context.Token);
        context.Append("Written: " + path);
        return true;
    }

    /// <summary>Writes the file atomically (a .tmp file, then a swap), creating the folder when it is missing.</summary>
    internal static async Task Save(string path, string content, CancellationToken ct)
    {
        var folder = System.IO.Path.GetDirectoryName(path);
        if (folder == null) throw new InvalidDataException("write_file needs the full path of a file");
        // The folder is part of the requested path (and shown in the confirmation): create it when missing.
        Directory.CreateDirectory(folder);
        var temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, content, new UTF8Encoding(false), ct);
        File.Move(temp, path, overwrite: true);
    }
}