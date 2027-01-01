using Piloto.Actions;
using Xunit;

namespace Piloto.Tests;

/// <summary>Timed transitions in declarative boards.</summary>
public sealed class DeadlineTests
{
    const string State = """{"marks":[{"action":"text","x":100,"y":200,"text":"{seconds} s • {score}"}],"targets":[{"id":"Pular","x":100,"y":200,"w":100,"h":60}],"after":""";
    static Interaction[] Read(string timer) => Interaction.Parse("interact:[" + State + timer + "}]")!;

    /// <summary>A timeout is never a click. Saved games retain their actual remaining time.</summary>
    [Fact]
    public void RestoreClock()
    {
        var scenes = Read("""{"ms":10000,"points":-2}""");
        var progress = new InteractionProgress();
        progress.Observe(scenes);
        Assert.True(progress.Scored);
        Assert.Equal("5 s • 0", progress.Format(scenes[0].marks, 5).Single().text);
        var saved = new InteractionArchive(1, scenes, 0, 1, 0, true, [], null, 0, 0, null, Size.Empty, RemainingMs: 4100);
        var path = Path.GetTempFileName();
        try
        {
            saved.Write(path);
            Assert.Throws<InvalidDataException>(() => (saved with { RemainingMs = -1 }).Write(path));
            Assert.Throws<InvalidDataException>(() => (saved with { RemainingMs = 10001 }).Write(path));
            Assert.Equal(4100, InteractionArchive.Read(path).RemainingMs);
        }
        finally { File.Delete(path); }
    }

    /// <summary>Automatic state advances cannot loop without a gesture.</summary>
    [Fact]
    public void Bounded()
    {
        foreach (var bad in new[] { """{"ms":249}""", """{"ms":600001}""", """{"ms":500,"points":-1001}""",
            """{"ms":500,"next":0}""", """{"ms":500,"next":1}""", """{"ms":500,"next":-1}""" })
            Assert.Throws<InvalidDataException>(() => Read(bad));
        string a = State + """{"ms":250,"next":1}}""";
        string b = State + """{"ms":500,"next":0}}""";
        Assert.Throws<InvalidDataException>(() => Interaction.Parse("interact:[" + a + "," + b + "]"));
        Assert.Equal(2, Interaction.Parse("interact:[" + a + "," + b.Replace("\"next\":0", "\"next\":null") + "]")!.Length);
    }
}
