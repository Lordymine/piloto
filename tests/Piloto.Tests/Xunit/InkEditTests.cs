using Piloto.Actions;
using Xunit;

namespace Piloto.Tests;

/// <summary>Editing operations and stroke profiles on declarative scenes.</summary>
public sealed class InkEditTests
{
    /// <summary>Nearby labels stay with their object even after the two objects are moved together.</summary>
    [Fact]
    public void IndependentRegions()
    {
        List<InkMark> marks = [
            new("ellipse", x: 100, y: 100, w: 175, h: 200),
            new("text", x: 110, y: 380, text: "Lua"),
            new("ellipse", x: 650, y: 100, w: 175, h: 200),
            new("text", x: 660, y: 380, text: "Sol")];
        var size = new Size(1440, 900);
        InkRegions.Resolve(size, marks);
        Assert.NotNull(marks[0].group);
        Assert.Equal(marks[0].group, marks[1].group);
        Assert.Equal(marks[2].group, marks[3].group);
        Assert.NotEqual(marks[0].group, marks[2].group);
        marks[2] = marks[2] with { x = 100 };
        InkRegions.Resolve(size, marks);
        Assert.NotEqual(marks[0].group, marks[2].group);
        var changed = InkTarget.Apply(marks, [marks[0] with { id = "#1", group = null }]);
        Assert.Equal(marks[0].group, changed[^1].group);
    }

    /// <summary>Connected diagrams stay together and explicit assignments take priority.</summary>
    [Fact]
    public void DiagramRegions()
    {
        List<InkMark> marks = [
            new("box", x: 50, y: 100, w: 180, h: 120),
            new("arrow", x: 240, y: 160, x2: 750, y2: 160),
            new("box", x: 760, y: 100, w: 180, h: 120)];
        var size = new Size(1000, 700);
        InkRegions.Resolve(size, marks);
        Assert.Single(marks.Select(m => m.group).Distinct());
        marks[1] = marks[1] with { group = null };
        marks[0] = marks[0] with { group = "region-1" };
        marks[2] = marks[2] with { group = "end" };
        marks.Add(new("text", x: 400, y: 820, text: "Nota"));
        InkRegions.Resolve(size, marks);
        Assert.Equal("region-1", marks[0].group);
        Assert.Equal("end", marks[2].group);
        Assert.Equal("region-2", marks[3].group);
        Assert.False((marks[0] with { group = " " }).Valid());
    }

    /// <summary>Text alone also has removable regions.</summary>
    [Fact]
    public void TextRegions()
    {
        List<InkMark> marks = [new("text", x: 60, y: 150, text: "A"), new("text", x: 700, y: 150, text: "B")];
        InkRegions.Resolve(new Size(1280, 720), marks);
        Assert.NotEqual(marks[0].group, marks[1].group);
    }

    /// <summary>Manual grouping overrides even fully overlapping geometry and supports undo and paste.</summary>
    [Fact]
    public void ManualRegions()
    {
        var size = new Size(1000, 800);
        var mark = new InkMark("ellipse", x: 320, y: 240, w: 180, h: 180);
        var doc = new InkDocument(size, [mark, mark, mark]);
        doc.Select(0, true);
        doc.Select(1, true);
        doc.GroupSelection(false);
        InkRegions.Resolve(size, doc.Marks);
        Assert.Equal(doc.Marks[0].group, doc.Marks[1].group);
        Assert.NotEqual(doc.Marks[0].group, doc.Marks[2].group);
        doc.GroupSelection(true);
        Assert.Equal(3, doc.Marks.Select(m => m.group).Distinct().Count());
        doc.Restore(false);
        Assert.Equal(doc.Marks[0].group, doc.Marks[1].group);
        doc.Select(0, true);
        doc.Select(1, true);
        doc.Copy();
        doc.Paste();
        Assert.Equal(doc.Marks[3].group, doc.Marks[4].group);
        Assert.NotEqual(doc.Marks[0].group, doc.Marks[3].group);
    }

    /// <summary>One movable object holds the text, its ink contrast and its plate through undo and file round trips.</summary>
    [Fact]
    public void CaptionBackground()
    {
        var size = new Size(900, 600);
        var note = new InkMark("text", "note", "Pausa", 200, 250, color: "#FFFEDD", size: 36);
        var other = note with { id = "other", y = 600 };
        var doc = new InkDocument(size, [note, other]);
        var glyphs = doc.Bounds(0);
        doc.Select(0, true);
        doc.SetBacking("#FFFEDD");
        var plate = doc.Bounds(0);
        Assert.True(plate.Contains(glyphs));
        Assert.Same(other, doc.Marks[1]);
        Assert.Equal(Color.Black, doc.Marks[0].Tint);
        var edge = new Point((int)plate.Left + 4, (int)(plate.Top + plate.Height / 2));
        Assert.Equal(0, doc.Hit(edge));
        doc.Restore(false);
        Assert.False(doc.Marks[0].Backed);
        doc.Restore(true);
        var label = doc.Marks[0];
        Assert.False((label with { backing = "red" }).Valid());
        Assert.False((Stroke("pen") with { backing = "system" }).Valid());
        Assert.Equal(label.backing, InkTarget.Apply(doc.Marks, [note with { id = "#1" }])[^1].backing);
        Assert.False(InkMark.Update(doc.Marks, [note with { backing = "off" }])[^1].Backed);
        using var playback = new InkPlayback(size, [label], 0);
        var beginning = playback.At(.01).GetPixel(edge.X, edge.Y).A;
        var middle = playback.At(playback.Duration * .6).GetPixel(edge.X, edge.Y).A;
        Assert.True(beginning < middle);
        using var rendered = InkMark.Render(size, [label]);
        Assert.Equal(rendered.GetPixel(edge.X, edge.Y), playback.At(playback.Duration).GetPixel(edge.X, edge.Y));
        var file = Path.GetTempFileName();
        try
        {
            new InkArchive(1, "Lembrete", 0, 0, [label]).Write(file);
            Assert.Equal(label, InkArchive.Read(file).Marks.Single());
        }
        finally { File.Delete(file); }
    }

    static InkMark Stroke(string tool) => new("polyline", "line", points: [[50, 500], [500, 500], [950, 500]],
        width: 12, tool: tool, pressure: [.2f, 1, .1f]);

    /// <summary>The moving tip and the final material agree at the end of playback.</summary>
    [Theory]
    [InlineData("pen")]
    [InlineData("pen2")]
    [InlineData("pen3")]
    [InlineData("pen4")]
    [InlineData("pen5")]
    [InlineData("pen6")]
    [InlineData("pen7")]
    public void Draw(string tool)
    {
        var mark = Stroke(tool);
        var size = new Size(320, 100);
        using var player = new InkPlayback(size, [mark], 0);
        var middle = player.At(player.Duration / 2);
        Assert.Equal(0, middle.GetPixel(280, 50).A);
        var final = player.At(player.Duration);
        using var expected = InkMark.Render(size, [mark]);
        Assert.Contains(Enumerable.Range(200, 90), x => final.GetPixel(x, 50).A > 0);
        for (int x = 0; x < size.Width; x++)
            Assert.Equal(expected.GetPixel(x, 50), final.GetPixel(x, 50));
    }

    /// <summary>Pressure is bounded, follows the point count and changes actual brush width.</summary>
    [Fact]
    public void Pressure()
    {
        var mark = Stroke("pen3");
        Assert.True(mark.Valid());
        Assert.False((mark with { pressure = [1] }).Valid());
        Assert.False((mark with { pressure = [0, 1.1f, 1] }).Valid());
        Assert.False((mark with { tool = "script" }).Valid());
        using var image = InkMark.Render(new Size(320, 100), [mark]);
        Assert.Equal(0, image.GetPixel(22, 57).A);
        Assert.True(image.GetPixel(160, 57).A > 0);
    }

    /// <summary>Archives store only bounded drawing data and reject executable content.</summary>
    [Fact]
    public void Archive()
    {
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".pilotoquadro");
        try
        {
            var source = new InkArchive(1, "Oceano", .05f, -.025f, [Stroke("pen3")]);
            source.Write(file);
            var loaded = InkArchive.Read(file);
            Assert.Equal(source.Title, loaded.Title);
            Assert.Equal(source.OffsetY, loaded.OffsetY);
            Assert.Equal(source.Marks[0].pressure, loaded.Marks[0].pressure);
            Assert.Equal("pen3", loaded.Marks[0].tool);
            Assert.Throws<InvalidDataException>(() => (source with { Version = 2 }).Write(file));
            Assert.Throws<InvalidDataException>(() => (source with { Marks = [new InkMark("open")] }).Write(file));
            Assert.Equal(source.Title, InkArchive.Read(file).Title);
            File.WriteAllText(file, """{"Version":1,"Title":"Teste","Marks":[{"action":"click","x":20,"y":80}]}""");
            Assert.Throws<InvalidDataException>(() => InkArchive.Read(file));
        }
        finally { File.Delete(file); }
    }

    /// <summary>Scaling applies to selected geometry and can be undone.</summary>
    [Fact]
    public void ScaleSelection()
    {
        var box = new InkMark("box", "box", x: 300, y: 100, w: 150, h: 200);
        var doc = new InkDocument(new Size(1000, 1000), [box, Stroke("pen")]);
        doc.Select(0, false);
        Assert.True(doc.Scale(1.1f));
        Assert.Equal(165, doc.Marks[0].w);
        Assert.Equal(50, doc.Marks[1].points![0][0]);
        Assert.False(doc.Scale(100));
        doc.Restore(false);
        Assert.Same(box, doc.Marks[0]);
    }

    /// <summary>Undo and redo preserve original ids and selection moves are atomic.</summary>
    [Fact]
    public void Selection()
    {
        var stroke = Stroke("pen");
        var box = new InkMark("box", "box", x: 100, y: 100, w: 150, h: 200);
        var doc = new InkDocument(new Size(1000, 1000), [box, stroke]);
        Assert.Equal(0, doc.Hit(new Point(100, 200)));
        Assert.Equal(1, doc.Hit(new Point(550, 500)));
        Assert.Equal(-1, doc.Hit(new Point(150, 210)));
        doc.SelectArea(new Rectangle(50, 50, 800, 600));
        Assert.Equal(2, doc.Selected.Count);
        doc.Move(new Size(100, 0));
        Assert.False(doc.CanUndo);
        doc.Move(new Size(15, 15));
        Assert.Equal(115, doc.Marks[0].x);
        Assert.Equal(65, doc.Marks[1].points![0][0]);
        doc.Copy();
        doc.Delete();
        Assert.Empty(doc.Marks);
        doc.Restore(false);
        Assert.Equal("line", doc.Marks[1].id);
        doc.Restore(true);
        doc.Paste();
        Assert.Equal(2, doc.Marks.Count);
        Assert.All(doc.Marks, mark => Assert.Null(mark.id));
        Assert.False(doc.CanRedo);
        Assert.Equal(50, stroke.points![0][0]);
    }
}
