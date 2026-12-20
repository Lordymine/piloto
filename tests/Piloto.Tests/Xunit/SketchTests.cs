using Piloto.Actions;
using Xunit;

namespace Piloto.Tests;

/// <summary>Only explicit submit can return a sketch. Direct gestures remain local until then.</summary>
public sealed class SketchTests
{
    /// <summary>A typed response has no automatic transitions or aliases.</summary>
    [Fact]
    public void TypedAnswer()
    {
        const string input = """
            interact:[{"marks":[{"action":"text","text":"Pergunta","x":120,"y":300}],
            "targets":[{"kind":"input","id":"resposta","x":100,"y":400,"w":400,"h":120}]}]
            """;
        var scene = Assert.Single(Interaction.Parse(input)!);
        Assert.Equal(-1, Piloto.Local.BoardReply.Scene("resposta", scene, scene.marks, new Size(1200, 900)));
        Assert.True(Piloto.Local.LocalCommands.InteractsLive("Crie um campo de resposta na tela"));
        foreach (string extra in new[] { "next", "points", "deal" })
            Assert.Throws<InvalidDataException>(() => Interaction.Parse(input.Replace("\"h\":120",
                "\"h\":120,\"" + extra + "\":" + (extra == "deal" ? "[0,1]" : extra == "points" ? "1" : "0"))));
        Assert.Throws<InvalidDataException>(() => Interaction.Parse(input.Replace("120}", "60}")));
        Assert.Throws<InvalidDataException>(() => Interaction.Parse(input.Replace("\"targets\"", "\"after\":{\"ms\":1000},\"targets\"")));
    }

    /// <summary>Inputs share one explicit submission and cannot be mixed with hidden actions.</summary>
    [Fact]
    public void FormValidation()
    {
        string Page(int count)
        {
            var targets = Enumerable.Range(0, count).Select(i =>
                new Interaction.Target("item" + i, 100, i * 160, 350, 110, kind: "input")).ToArray();
            return "interact:" + System.Text.Json.JsonSerializer.Serialize(new Interaction[]
            {
                new([new InkMark("text", text: "Escolha", x: 10, y: 10)], targets)
            });
        }
        var valid = Page(4);
        var page = Assert.Single(Interaction.Parse(valid)!);
        Assert.Equal(4, page.targets.Length);
        Assert.True(Piloto.Local.LocalCommands.InteractsLive("Crie dois campos de resposta na tela"));
        Assert.Throws<InvalidDataException>(() => Interaction.Parse(Page(5)));
        Assert.Throws<InvalidDataException>(() => Interaction.Parse(valid.Replace("item2", "item1")));
        Assert.Throws<InvalidDataException>(() => Interaction.Parse(valid.Replace("\"y\":160", "\"y\":30")));
        var mixed = page with { targets = [page.targets[0], page.targets[1] with { kind = null }] };
        Assert.Throws<InvalidDataException>(() => Interaction.Parse("interact:" + System.Text.Json.JsonSerializer.Serialize(new[] { mixed })));
    }

    const string Scene = """
        interact:[{"marks":[{"action":"text","text":"Enviar","x":120,"y":750}],
        "targets":[{"id":"desenho","kind":"sketch","x":100,"y":100,"w":600,"h":500},
        {"id":"enviar","kind":"submit","x":100,"y":750,"w":150,"h":50}]}]
        """;

    /// <summary>No automatic submission or invisible fallback transition.</summary>
    [Theory]
    [InlineData("submit","clear")]
    [InlineData("sketch","line")]
    [InlineData("600","95")]
    [InlineData("submit\"", "submit\",\"next\":0")]
    [InlineData("submit", "sketch")]
    public void RejectsInvalidSketch(string before, string after)
    {
        Assert.NotNull(Interaction.Parse(Scene));
        Assert.Throws<InvalidDataException>(() => Interaction.Parse(Scene.Replace(before, after)));
    }

    /// <summary>Ignore outside starts and bound a captured drag to the pad, preserving board offsets.</summary>
    [Fact]
    public void ConfinesDrawing()
    {
        var sketch = new Sketch(new Size(100, 100));
        var box = new Rectangle(100, 200, 100, 100);
        var board = new Size(500, 500);
        sketch.Begin(new Point(-1, 10));
        Assert.Empty(sketch.Strokes);
        sketch.Begin(new Point(10, 20));
        Assert.Throws<InvalidOperationException>(() => sketch.Export(box, board));
        sketch.Move(new Point(500, -50), true);
        Assert.Contains("[[220,440],[398,400]]", sketch.Export(box, board));
        sketch.Undo();
        Assert.Throws<InvalidOperationException>(() => sketch.Export(box, board));
    }

    /// <summary>Bound work and feedback size while retaining the corners of a long trace.</summary>
    [Fact]
    public void KeepsCorners()
    {
        var box = new Rectangle(0, 0, 1000, 1000);
        var sketch = new Sketch(box.Size);
        sketch.Begin(Point.Empty);
        for (int i = 1; i <= 900; i++) sketch.Move(new Point(i, 0));
        sketch.Move(new Point(900, 900), true);
        Assert.Contains("[900,0],[900,900]", sketch.Export(box, box.Size));
        for (int i = 0; i < 40; i++)
        {
            sketch.Begin(Point.Empty);
            for (int j = 0; j < 100; j++) sketch.Move(new Point(j, j));
            sketch.Move(new Point(200, 300), true);
        }
        Assert.Equal(Sketch.Limit, sketch.Strokes.Count);
        Assert.True(sketch.Export(box, box.Size).Length < 6500);
    }
}
