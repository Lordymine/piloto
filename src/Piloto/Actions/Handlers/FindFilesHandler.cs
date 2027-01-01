// find_files: the files of a folder tree matching a name pattern.
using System.Text.Json.Nodes;
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>find_files</c>: lists files under a folder (recursively) whose name matches a glob from
/// {"path":"...","pattern":"*.cs"}. Reviewed (the names may be private) and not mutating: it reads names only, skipping folders
/// it cannot open.
/// </summary>
internal sealed class FindFilesHandler : StepHandler
{
    /// <summary>The most results returned and the most files visited (a big tree stays bounded).</summary>
    internal const int MaxResults = 200, MaxVisited = 20000;

    /// <inheritdoc/>
    internal override string Action => "find_files";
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

    /// <summary>The folder and the name pattern of the step, or "find_files needs ..." when the JSON or the path is not usable.</summary>
    internal static (string Root, string Pattern) Parse(string? text)
    {
        JsonObject? json = null;
        try { json = JsonNode.Parse(text ?? "") as JsonObject; } catch (System.Text.Json.JsonException) { }
        string? Field(string name) => json?[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        var path = Field("path");
        var pattern = Field("pattern") ?? "*";
        if (path == null) throw new InvalidDataException("find_files needs {\"path\":\"...\",\"pattern\":\"*.cs\"}");
        if (!System.IO.Path.IsPathFullyQualified(path)) throw new InvalidDataException("find_files needs the full path of a folder");
        if (pattern.Length == 0 || pattern.Length > 100 || pattern.IndexOfAny(['\\', '/']) >= 0)
            throw new InvalidDataException("The pattern is a file name pattern like *.cs");
        return (System.IO.Path.GetFullPath(path), pattern);
    }

    /// <inheritdoc/>
    internal override Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        var (root, pattern) = Parse(step.text);
        if (!Directory.Exists(root)) throw new InvalidDataException("Folder not found: " + root);
        context.Append(Format(root, Find(root, pattern)));
        return Task.FromResult(true);
    }

    /// <summary>The matching files, relative to the root and sorted; folders that cannot be opened are skipped.</summary>
    internal static string[] Find(string root, string pattern, int maxResults = MaxResults, int maxVisited = MaxVisited)
    {
        var stack = new Stack<string>([root]);
        var found = new List<string>();
        // Every folder taken or queued counts, so a tree without matches cannot run forever.
        int visited = 0;
        while (stack.Count > 0 && found.Count < maxResults && visited < maxVisited)
        {
            var folder = stack.Pop();
            visited++;
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(folder))
                {
                    if (visited >= maxVisited) break;
                    stack.Push(sub);
                    visited++;
                }
                foreach (var file in Directory.EnumerateFiles(folder, pattern))
                {
                    found.Add(System.IO.Path.GetRelativePath(root, file));
                    if (found.Count >= maxResults) break;
                }
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException) { }
        }
        found.Sort(StringComparer.OrdinalIgnoreCase);
        return [.. found];
    }

    /// <summary>The result text: one relative path per line, or a sentence when there are none.</summary>
    internal static string Format(string root, IEnumerable<string> files)
    {
        var list = files.ToArray();
        return list.Length == 0 ? "No files found in " + root + "." : string.Join("\n", list);
    }
}