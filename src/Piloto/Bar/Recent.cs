// The quick suggestions of the bar are the last three requests that finished, kept in
// preferences.json under "recent" (the request text only, never a reply). No history means no suggestion.
using System.Text.Json.Nodes;
using Piloto.Compat;
namespace Piloto.Bar;

/// <summary>
/// The quick suggestions are the last three requests that finished, kept in
/// preferences.json under "recent" (the request text only, never a reply). Pure functions over the JSON.
/// </summary>
internal static class Recent
{
    /// <summary>How many requests are kept and the maximum length of each one (characters; the rest becomes "…").</summary>
    internal const int Limit = 3, MaxLength = 160;
    /// <summary>The saved list, newest to oldest, cleaned (texts only, trimmed, no repeats, at most three).</summary>
    internal static string[] Read(JsonNode? node) =>
        (node as JsonArray ?? []).Select(n => n is JsonValue v && v.TryGetValue<string>(out var s) ? Clean(s) : "")
            .Where(s => s.Length > 0).DistinctBy(Key).Take(Limit).ToArray();
    /// <summary>The list after a request finished: the text goes first; an earlier equal entry (ignoring case and
    /// spaces) is removed.</summary>
    internal static string[] Add(JsonNode? node, string request)
    {
        var text = Clean(request);
        var list = Read(node);
        if (text.Length == 0) return list;
        return new[] { text }.Concat(list.Where(s => Key(s) != Key(text))).Take(Limit).ToArray();
    }
    /// <summary>The list as a JSON array, to save under "recent".</summary>
    internal static JsonArray ToJson(IEnumerable<string> list) => new(list.Select(s => (JsonNode)JsonValue.Create(s)!).ToArray());
    static string Clean(string text)
    {
        var line = string.Join(' ', Js.Trim(text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length > MaxLength ? line[..MaxLength].TrimEnd() + "…" : line;
    }
    static string Key(string text) => text.ToLowerInvariant();
}
