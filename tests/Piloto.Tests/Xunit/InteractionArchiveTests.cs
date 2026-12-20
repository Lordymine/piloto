using Piloto.Actions;
using Xunit;

namespace Piloto.Tests;

/// <summary>Save only a bounded, declarative interaction and its local progress.</summary>
public sealed class InteractionArchiveTests
{
    static InteractionArchive Sample()
    {
        var states = Interaction.Parse("""interact:[{"marks":[{"action":"text","text":"Vez {turn}","x":90,"y":120}],"targets":[{"id":"Área","kind":"sketch","x":100,"y":250,"w":400,"h":400},{"id":"Enviar","kind":"submit","x":600,"y":700,"w":130,"h":90}]}]""")!;
        return new(1, states, 0, 2, -3, true, ["A"], "Desenhe", .1f, -.1f, [[new(1, 1), new(5, 8)]], new(100, 100));
    }

    /// <summary>A malformed replacement must not destroy the user's previous save.</summary>
    [Fact]
    public void RoundTrip()
    {
        string path = Path.GetTempFileName();
        try
        {
            var sample = Sample();
            sample.Write(path);
            foreach (var invalid in new[] { sample with { Index = 2 }, sample with { History = [] },
                sample with { Turn = 0 }, sample with { Score = 2000 }, sample with { Version = 2 },
                sample with { PadSize = Size.Empty }, sample with { OffsetX = float.NaN },
                sample with { Sketch = [[new Point(-1, 0)]] } })
                Assert.Throws<InvalidDataException>(() => invalid.Write(path));
            var saved = InteractionArchive.Read(path);
            var progress = InteractionProgress.Restore(saved);
            Assert.Equal(-3, progress.Score);
            Assert.Equal(2, progress.Turn);
            Assert.Equal("A", Assert.Single(progress.History));
            Assert.Equal(new Point(5, 8), saved.Sketch![0][1]);
            Assert.DoesNotContain("Sketch", saved.Context());
            Assert.Equal("Vez 2", progress.Format(saved.Scenes[0].marks)[0].text);
            var json = File.ReadAllText(path);
            File.WriteAllText(path, json.Replace("\"action\":\"text\"", "\"action\":\"click\""));
            Assert.Throws<InvalidDataException>(() => InteractionArchive.Read(path));
            File.WriteAllText(path, json.Insert(1, "\"run\":true,"));
            Assert.Throws<InvalidDataException>(() => InteractionArchive.Read(path));
        }
        finally { File.Delete(path); }
    }
}
