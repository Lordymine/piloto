// edit_file: replaces one exact piece of a text file.
using System.Text;
using System.Text.Json.Nodes;
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>edit_file</c>: replaces one exact occurrence in a file from {"path":"...","old":"...","new":"..."}.
/// Reviewed (it changes the disk) and untargeted (the screen does not change). The old text must appear exactly once.
/// </summary>
internal sealed class EditFileHandler : StepHandler
{
    /// <summary>The most bytes of file read for an edit.</summary>
    internal const int MaxBytes = 1024 * 1024;

    /// <inheritdoc/>
    internal override string Action => "edit_file";
    /// <inheritdoc/>
    protected override bool RequiresText => true;
    /// <inheritdoc/>
    internal override bool NeedsReview(Step step) => true;
    /// <summary>Writes to the disk, not to the screen: an unchanged screen is not a failed input.</summary>
    internal override bool Untargeted(Step step) => true;
    /// <summary>No pointer or keyboard input: nothing to take over.</summary>
    internal override bool ChecksControlFirst => false;

    /// <inheritdoc/>
    protected override void ValidateBefore(StepInput input) => Parse(input.Text);

    /// <summary>The path, old and new text of the step, or "edit_file needs ..." when the JSON or the path is not usable.</summary>
    internal static (string Path, string Old, string New) Parse(string? text)
    {
        JsonObject? json = null;
        try { json = JsonNode.Parse(text ?? "") as JsonObject; } catch (System.Text.Json.JsonException) { }
        string? Field(string name) => json?[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        var path = Field("path");
        var oldText = Field("old");
        var newText = Field("new");
        if (path == null || string.IsNullOrEmpty(oldText) || newText == null)
            throw new InvalidDataException("edit_file needs {\"path\":\"...\",\"old\":\"...\",\"new\":\"...\"}");
        if (!System.IO.Path.IsPathFullyQualified(path)) throw new InvalidDataException("edit_file needs the full path of a file");
        return (System.IO.Path.GetFullPath(path), oldText, newText);
    }

    /// <summary>
    /// The UTF-8 text of the file and whether it had a BOM (kept on write); UTF-16 is refused instead of being
    /// corrupted by an edit.
    /// </summary>
    internal static (string Text, bool Bom) Decode(byte[] bytes)
    {
        var span = bytes.AsSpan();
        if (span.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) || span.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
            throw new InvalidDataException("edit_file only edits UTF-8 text files.");
        bool bom = span.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]);
        return (new UTF8Encoding(false).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0)), bom);
    }

    /// <summary>The text with the single occurrence replaced; throws when it is absent or appears more than once.</summary>
    internal static string Replace(string text, string oldText, string newText)
    {
        int at = text.IndexOf(oldText, StringComparison.Ordinal);
        if (at < 0) throw new InvalidDataException("The old text was not found.");
        if (text.IndexOf(oldText, at + oldText.Length, StringComparison.Ordinal) >= 0)
            throw new InvalidDataException("The old text appears more than once; be more specific.");
        return string.Concat(text.AsSpan(0, at), newText, text.AsSpan(at + oldText.Length));
    }

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        var (path, oldText, newText) = Parse(step.text);
        if (!File.Exists(path)) throw new InvalidDataException("File not found: " + path);
        if (new FileInfo(path).Length > MaxBytes) throw new InvalidDataException("File is too large to edit.");
        var bytes = await File.ReadAllBytesAsync(path, context.Token);
        var (text, bom) = Decode(bytes);
        var edited = Replace(text, oldText, newText);
        var temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, edited, new UTF8Encoding(bom), context.Token);
        File.Move(temp, path, overwrite: true);
        context.Append("Edited: " + path);
        return true;
    }
}