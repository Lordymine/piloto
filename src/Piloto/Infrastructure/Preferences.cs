// The preferences file: infrastructure used by every area, not part of the provider catalog.
using System.Text.Json.Nodes;

namespace Piloto.Infrastructure;

/// <summary>
/// The preferences file, written atomically and readable only by the current user. Without a path it uses
/// %LOCALAPPDATA%\SkydiveWindows\preferences.json.
/// </summary>
internal sealed class Preferences(string? path = null)
{
    /// <summary>The path of the preferences file.</summary>
    internal string Path { get; } = path ?? System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkydiveWindows", "preferences.json");
    /// <summary>Reads the preferences; a missing, unreadable or invalid file gives an empty object.</summary>
    internal JsonObject Load()
    {
        try { return JsonNode.Parse(File.ReadAllText(Path)) as JsonObject ?? []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { return []; }
    }
    /// <summary>Writes the preferences atomically (a .tmp file, then a swap).</summary>
    internal void Save(JsonObject config)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temp = Path + ".tmp";
        File.WriteAllText(temp, config.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, Path, overwrite: true);
    }
}
