// The ChatGPT thread history kept in the preferences.
using System.Text.Json.Nodes;
using Piloto.Models;
using Xunit;
namespace Piloto.Tests;
/// <summary>Adding, removing and reading the kept threads.</summary>
public sealed class ThreadHistoryTests
{
    static KeptThread Thread(int n) => new("model-" + n, "id-" + n, "1.0");

    /// <summary>A thread goes to the front, a repeated id replaces the old entry, and the list is capped.</summary>
    [Fact]
    public void AddsNewestFirstWithoutRepeats()
    {
        JsonArray list = [];
        for (int n = 1; n <= ThreadHistory.Limit + 2; n++) list = ThreadHistory.Add(list, Thread(n), DateTimeOffset.Now);
        Assert.Equal(ThreadHistory.Limit, list.Count);
        Assert.Equal("id-" + (ThreadHistory.Limit + 2), (string?)list[0]!["id"]);
        list = ThreadHistory.Add(list, Thread(5), DateTimeOffset.Now);
        Assert.Equal(ThreadHistory.Limit, list.Count);
        Assert.Single(list, e => (string?)e!["id"] == "id-5");
        Assert.Equal("id-5", (string?)list[0]!["id"]);
    }

    /// <summary>Removing takes one entry out; the position reads the remaining ones.</summary>
    [Fact]
    public void RemovesAndReadsByPosition()
    {
        var list = ThreadHistory.Add(ThreadHistory.Add(null, Thread(1), DateTimeOffset.Now), Thread(2), DateTimeOffset.Now);
        var kept = ThreadHistory.Get(list, 0);
        Assert.Equal(Thread(2), kept);
        list = ThreadHistory.Remove(list, "id-2");
        Assert.Equal(Thread(1), ThreadHistory.Get(list, 0));
        Assert.Null(ThreadHistory.Get(list, 5));
        Assert.Empty(ThreadHistory.Remove(list, "id-1"));
    }

    /// <summary>The label shows the local date and the model; an invalid entry is skipped.</summary>
    [Fact]
    public void LabelsAndSkipsInvalidEntries()
    {
        var list = new JsonArray(new JsonObject { ["id"] = "a", ["model"] = "m", ["at"] = "2026-12-19T23:15:00Z" },
            new JsonObject { ["model"] = "sem id" });
        var entry = Assert.Single(ThreadHistory.Entries(list));
        Assert.Equal(0, entry.Index);
        Assert.Equal(new KeptThread("m", "a", ""), entry.Thread);
        Assert.Contains("· m", entry.Label);
        Assert.Contains("2026-12-19", entry.Label);
    }
}