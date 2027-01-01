// The ChatGPT threads left behind: a short list kept in the preferences so an earlier conversation can be resumed.
using System.Text.Json.Nodes;
namespace Piloto.Models;

/// <summary>
/// The thread history stored in the preferences (<c>threadHistory</c>): each entry is the model, id, app version and
/// date of a thread that was replaced or deliberately forgotten. Newest first, at most <see cref="Limit"/>.
/// </summary>
internal static class ThreadHistory
{
    /// <summary>How many earlier threads are kept.</summary>
    internal const int Limit = 8;

    static JsonObject Entry(KeptThread thread, DateTimeOffset at) => new()
    {
        ["model"] = thread.Model, ["id"] = thread.Id, ["version"] = thread.Version,
        ["at"] = at.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
    };

    /// <summary>The history with the thread at the front (an older entry of the same id is dropped; the oldest fall off).</summary>
    internal static JsonArray Add(JsonArray? history, KeptThread thread, DateTimeOffset at)
    {
        var list = new JsonArray { Entry(thread, at) };
        foreach (var item in history ?? [])
            if (item is JsonObject entry && (string?)entry["id"] is string id && id != thread.Id && list.Count < Limit)
                list.Add(entry.DeepClone());
        return list;
    }

    /// <summary>The history without the thread with the given id.</summary>
    internal static JsonArray Remove(JsonArray? history, string id) => new((history ?? [])
        .Where(item => (string?)item?["id"] is not string other || other != id)
        .Take(Limit).Select(item => item!.DeepClone()).ToArray());

    /// <summary>The thread at the position (the order of <see cref="Entries"/>), or null for an invalid entry.</summary>
    internal static KeptThread? Get(JsonArray? history, int index) =>
        Entries(history).ElementAtOrDefault(index).Thread;

    /// <summary>The valid entries with their position, newest first, labeled for the settings list.</summary>
    internal static IEnumerable<(int Index, string Label, KeptThread Thread)> Entries(JsonArray? history)
    {
        var list = history ?? [];
        for (int index = 0; index < list.Count; index++)
            if (list[index] is JsonObject entry && (string?)entry["id"] is string id && id.Length > 0
                && (string?)entry["model"] is string model)
                yield return (index, Describe(entry, model), new KeptThread(model, id, (string?)entry["version"] ?? ""));
    }

    // "2026-12-19 20:15 · gpt-5.2" (the date in local time when it parses).
    static string Describe(JsonObject entry, string model) =>
        DateTimeOffset.TryParse((string?)entry["at"], System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var at)
            ? at.LocalDateTime.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.CurrentCulture) + " · " + model
            : model;
}