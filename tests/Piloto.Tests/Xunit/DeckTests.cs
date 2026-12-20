using Piloto.Actions;
using Xunit;

namespace Piloto.Tests;

/// <summary>Local draws for interactive scenes.</summary>
public sealed class DeckTests
{
    /// <summary>Ordering does not create another deck. Refills avoid consecutive duplicates.</summary>
    [Fact]
    public void DrawWithoutReplacement()
    {
        var decks = new Decks();
        int? previous = null;
        for (int cycle = 0; cycle < 20; cycle++)
        {
            var seen = new HashSet<int>();
            for (int turn = 0; turn < 3; turn++)
            {
                int chosen = decks.Resolve(null, turn == 1 ? [23, 0, 5] : [0, 5, 23])!.Value;
                Assert.NotEqual(previous, chosen);
                Assert.True(seen.Add(chosen));
                previous = chosen;
            }
            Assert.True(seen.SetEquals([0, 5, 23]));
        }
        Assert.Equal(1, decks.Resolve(1, [0, 5, 23]));
        Assert.Equal(0, Assert.Single(decks.Save()!).Remaining);
        decks.Clear();
        Assert.Null(decks.Save());
    }

    const string Scene = """{"marks":[{"action":"text","text":"Sortear","x":50,"y":50}],"targets":[{"id":"Sortear","x":10,"y":10,"w":100,"h":100,"deal":[0,1]}]}""";
    static Interaction[] Parse(string first) => Interaction.Parse("interact:[" + first + "," + Scene + "]")!;

    /// <summary>Validation includes every timeout edge and the complete panel-local state list.</summary>
    [Fact]
    public void InvalidBranches()
    {
        foreach (string invalid in new[] { "[0]", "[1,1]", "[-1,0]", "[1,2]", "[0,1],\"next\":0" })
            Assert.Throws<InvalidDataException>(() => Parse(Scene.Replace("[0,1]", invalid)));
        Assert.Throws<InvalidDataException>(() => Parse(Scene[..^1] + ""","after":{"ms":1000,"deal":[0,1]}}"""));
        Assert.Throws<InvalidDataException>(() => Interaction.Parse("interact:[" +
            Scene.Replace("{\"marks\"", "{\"panel\":\"A\",\"marks\"") + "]"));
    }

    /// <summary>Saved games keep the remaining cards and reject tampered draws.</summary>
    [Fact]
    public void SaveRound()
    {
        var decks = new Decks();
        int first = decks.Resolve(null, [0, 1])!.Value;
        var game = new InteractionArchive(1, Parse(Scene), first, 2, 0, false, ["Sortear"], null,
            0, 0, null, Size.Empty, Draws: decks.Save());
        var path = Path.GetTempFileName();
        try
        {
            game.Write(path);
            var saved = InteractionArchive.Read(path);
            var restored = new Decks();
            restored.Restore(saved.Draws);
            Assert.Equal(1 - first, restored.Resolve(null, [1, 0]));
            var draw = Assert.Single(saved.Draws!);
            foreach (var invalid in new Decks.Draw[][] { [draw, draw], [draw with { Last = -1 }],
                [draw with { Set = 7 }], [draw with { Remaining = 3 }], [draw with { Remaining = 4 }] })
                Assert.Throws<InvalidDataException>(() => (saved with { Draws = invalid }).Write(path));
        }
        finally { File.Delete(path); }
    }
}
