// search_text: finds a text inside the files of a folder tree.
using System.Text;
using System.Text.Json.Nodes;
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>search_text</c>: walks a folder and returns the lines containing a text, from
/// {"path":"...","query":"...","pattern":"*.cs"}. Reviewed (the lines may be private) and not mutating: it only reads.
/// Binary files, huge files and folders it cannot open are skipped.
/// </summary>
internal sealed class SearchTextHandler : StepHandler
{
    /// <summary>The most matches returned, the most files read and the most bytes of one file.</summary>
    internal const int MaxMatches = 200, MaxFiles = 5000, MaxBytes = 2 * 1024 * 1024;

    /// <inheritdoc/>
    internal override string Action => "search_text";
    /// <summary>The content goes to the model, and from there it could reach a web address: it waits for approval.</summary>
    internal override bool NeedsReview(Step step) => true;
    /// <summary>It does not depend on the screen.</summary>
    internal override bool ChecksFrame => false;
    /// <inheritdoc/>
    protected override bool RequiresText => true;
    /// <summary>No pointer or keyboard input: nothing to take over.</summary>
    internal override bool ChecksControlFirst => false;

    /// <inheritdoc/>
    protected override void ValidateBefore(StepInput input) => Parse(input.Text);

    /// <summary>The folder, the text and the name pattern of the step; throws \"search_text needs ...\" when the JSON is not usable.</summary>
    internal static (string Root, string Query, string Pattern) Parse(string? text)
    {
        JsonObject? json = null;
        try { json = JsonNode.Parse(text ?? "") as JsonObject; } catch (System.Text.Json.JsonException) { }
        string? Field(string name) => json?[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        var path = Field("path");
        var query = Field("query");
        var pattern = Field("pattern") ?? "*";
        if (path == null || string.IsNullOrWhiteSpace(query))
            throw new InvalidDataException("search_text needs {\"path\":\"...\",\"query\":\"...\"}");
        if (!System.IO.Path.IsPathFullyQualified(path)) throw new InvalidDataException("search_text needs the full path of a folder");
        if (query.Length > 200 || query.Any(char.IsControl))
            throw new InvalidDataException("The query is one short line of text");
        if (pattern.Length == 0 || pattern.Length > 100 || pattern.IndexOfAny(['\\', '/']) >= 0)
            throw new InvalidDataException("The pattern is a file name pattern like *.cs");
        return (System.IO.Path.GetFullPath(path), query, pattern);
    }

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        var (root, query, pattern) = Parse(step.text);
        if (!Directory.Exists(root)) throw new InvalidDataException("Folder not found: " + root);
        var matches = await Search(root, query, pattern, context.Token);
        context.Append(matches.Length == 0 ? "No matches in " + root + "."
            : string.Join("\n", matches) + (matches.Length >= MaxMatches ? "\n…" : ""));
        return true;
    }

    /// <summary>The matching lines (relative path, line number and text), bounded by <see cref="MaxMatches"/> and <see cref="MaxFiles"/>.</summary>
    internal static async Task<string[]> Search(string root, string query, string pattern, CancellationToken ct)
    {
        var found = new List<string>();
        int files = 0;
        foreach (var file in Files(root, pattern))
        {
            if (found.Count >= MaxMatches || files++ >= MaxFiles) break;
            ct.ThrowIfCancellationRequested();
            string text;
            try
            {
                if (new FileInfo(file).Length > MaxBytes) continue;
                var bytes = await File.ReadAllBytesAsync(file, ct);
                if (bytes.AsSpan().IndexOf((byte)0) >= 0) continue;
                text = new UTF8Encoding(false).GetString(bytes);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            var relative = System.IO.Path.GetRelativePath(root, file);
            int lineNumber = 0;
            foreach (var line in text.Split('\n'))
            {
                lineNumber++;
                if (line.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    var shown = line.TrimEnd('\r');
                    found.Add(relative + ":" + lineNumber + ": " + (shown.Length > 300 ? shown[..300] + "…" : shown.Trim()));
                    if (found.Count >= MaxMatches) break;
                }
            }
        }
        return [.. found];
    }

    // The files under the root matching the pattern, sorted; unreadable folders are skipped and the walk stops
    // after MaxFiles folders (a tree without matches cannot run forever).
    static IEnumerable<string> Files(string root, string pattern)
    {
        var stack = new Stack<string>([root]);
        int folders = 0;
        while (stack.Count > 0 && folders++ < MaxFiles)
        {
            var folder = stack.Pop();
            string[] subs, files;
            try { subs = Directory.GetDirectories(folder); files = Directory.GetFiles(folder, pattern); }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException) { continue; }
            foreach (var sub in subs.OrderDescending(StringComparer.OrdinalIgnoreCase)) stack.Push(sub);
            foreach (var file in files.Order(StringComparer.OrdinalIgnoreCase)) yield return file;
        }
    }
}