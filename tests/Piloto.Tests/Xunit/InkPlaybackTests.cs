using Piloto.Actions;
using Xunit;

namespace Piloto.Tests;

/// <summary>Deterministic samples of the actual progressive renderer.</summary>
public sealed class InkPlaybackTests
{
    static readonly Size Canvas = new(400, 200);

    /// <summary>A partially drawn highlight has no fill, and does not expose the end of the line.</summary>
    [Fact]
    public void TemporaryHighlight()
    {
        using var frame = new Bitmap(400, 200);
        var line = new Step("line", null, 100, 100, 800, 800);
        var box = new Step("box", null, 100, 100, 800, 800);
        Annotation.PaintSteps(frame, [line], null, line, .5f);
        Assert.True(frame.GetPixel(120, 60).A > 0);
        Assert.Equal(0, frame.GetPixel(320, 160).A);
        Annotation.PaintSteps(frame, [box], null, box, .25f);
        Assert.True(frame.GetPixel(110, 20).A > 0);
        Assert.Equal(0, frame.GetPixel(200, 100).A);
        Annotation.PaintSteps(frame, [box], null, box, 1);
        Assert.Equal(24, frame.GetPixel(200, 100).A);
    }

    /// <summary>The OCR caption stays untouched throughout the drawing on either side of it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ArrowAvoidsCaption(bool below)
    {
        using var frame = new Bitmap(400, 200);
        var label = new Step("label", "Atlas.pdf", 500, 500);
        for (int i = 0; i <= 40; i++)
        {
            Annotation.PaintSteps(frame, [label], below, label, i / 40f);
            for (int x = 100; x < 300; x++)
                Assert.Equal(0, frame.GetPixel(x, below ? 95 : 105).A);
            if (i == 15) Assert.Equal(0, frame.GetPixel(200, 100).A);
        }
        Assert.True(frame.GetPixel(200, below ? 105 : 95).A > 0);
    }

    /// <summary>Only the requested controls catch clicks throughout the animation.</summary>
    [Fact]
    public void TransparentTargets()
    {
        using var player = new InkPlayback(Canvas, [new("line", x: 100, y: 500, x2: 900, y2: 500)],
            0, [new Rectangle(10, 10, 100, 150)]);
        foreach (double time in new[] { 0, player.Duration / 2, player.Duration })
        {
            var image = player.At(time);
            Assert.Equal(1, image.GetPixel(20, 20).A);
            Assert.Equal(0, image.GetPixel(130, 20).A);
        }
        Assert.True(player.At(player.Duration).GetPixel(65, 100).A > 1);
    }

    /// <summary>A packet boundary keeps the tip visible without baking it into the saved line.</summary>
    [Fact]
    public void ContinuousTip()
    {
        InkMark[] a = [new("polyline", points: [[100, 500], [500, 500]])];
        InkMark[] b = [new("polyline", points: [[100, 500], [500, 500], [900, 500]])];
        using var first = new InkPlayback(Canvas, a, 0, stream: true);
        var before = first.At(first.Duration);
        var pixel = before.GetPixel(213, 85);
        Assert.True(pixel.A > 0);
        using var second = new InkPlayback(Canvas, b, 0, previous: a, stream: true, incoming: first.Tail);
        var after = second.At(0);
        Assert.Equal(pixel, after.GetPixel(213, 85));
        Assert.Equal(new PointF(200, 100), second.Tip);
        Assert.Equal(1f, InkPlayback.FadeAfter(300));
        Assert.Equal(.5f, InkPlayback.FadeAfter(420));
        Assert.InRange(first.Rest(.5f).GetPixel(213, 85).A, 1, pixel.A - 1);
        var clean = first.Rest(InkPlayback.FadeAfter(500));
        Assert.Equal(0, clean.GetPixel(213, 85).A);
        Assert.True(clean.GetPixel(180, 100).A > 0);
        Assert.Null(first.Tail);
    }

    /// <summary>Between distinct marks the pen travels above the screen without leaving a line.</summary>
    [Fact]
    public void AcrossPackets()
    {
        InkMark[] marks = [new("line", x: 750, y: 500, x2: 900, y2: 500)];
        using var next = new InkPlayback(Canvas, marks, 0, stream: true, incoming: new(new PointF(100, 100), 1));
        using var alone = new InkPlayback(Canvas, marks, 0);
        var image = next.At((next.Duration - alone.Duration) / 2);
        Assert.InRange(next.Tip.X, 199, 201);
        Assert.Equal(0, image.GetPixel(150, 100).A);
    }

    /// <summary>Right angles slow the tip without rounding the corner or relying on vertex density.</summary>
    [Fact]
    public void BendSpeed()
    {
        var path = new InkPacing([new(0, 0), new(150, 0), new(150, 150)], [0, 150, 300], 0);
        var dense = new InkPacing([new(0, 0), new(80, 0), new(150, 0), new(150, 0), new(150, 150)],
            [0, 80, 150, 150, 300], 0);
        Assert.Equal(path.Length, dense.Length);
        Assert.Equal(150, path.Distance(.5f), 3);
        float cornerStep = path.Distance(.51f) - path.Distance(.49f);
        float straightStep = path.Distance(.21f) - path.Distance(.19f);
        Assert.True(cornerStep < straightStep * .55f);
        float previous = 0;
        for (int i = 1; i <= 100; ++i)
        {
            float d = path.Distance(i / 100f);
            Assert.True(d > previous);
            Assert.Equal(dense.Distance(i / 100f), d);
            previous = d;
        }
        Assert.Equal(300, previous);
        var continuation = new InkPacing([new(0, 0), new(150, 0), new(150, 150)], [0, 150, 300], 1);
        Assert.Equal(150, continuation.Distance(0));
        Assert.InRange(continuation.Distance(.05f), 151, 156);
        Assert.Equal(300, continuation.Distance(1));
    }

    /// <summary>Speed is validated and changes time only, including streamed extensions.</summary>
    [Fact]
    public void StrokeSpeed()
    {
        var line = InkMark.Parse("""draw:[{"action":"line","x":100,"y":500,"x2":900,"y2":500,"speed":0.5}]""")!.Single();
        var faster = line with { speed = 2 };
        using var slow = new InkPlayback(Canvas, [line], 0);
        using var fast = new InkPlayback(Canvas, [faster], 0);
        Assert.Equal(4 * fast.Duration, slow.Duration);
        Assert.True(InkPlayback.SameArtwork(line, faster));
        using var retained = new InkPlayback(Canvas, [faster], 0, previous: [line]);
        Assert.Equal(0, retained.Duration);
        var text = new InkMark("text", x: 50, y: 20, text: "Olá!");
        Assert.Equal(new InkStroke(text, Canvas).Seconds / 2, new InkStroke(text with { speed = 2 }, Canvas).Seconds);
        foreach (float invalid in new[] { .24f, 4.1f, float.NaN, float.PositiveInfinity })
            Assert.False((line with { speed = invalid }).Valid());
    }

    /// <summary>Length is measured across segments, not by the number of control points.</summary>
    [Fact]
    public void PartialStroke()
    {
        InkMark[] scene = [new("polyline", points: [[100, 500], [125, 500], [900, 500]])];
        using var player = new InkPlayback(Canvas, scene, 0);
        var first = player.At(player.Duration / 2);
        Assert.InRange(player.Tip.X, 199, 201);
        Assert.Equal(100, player.Tip.Y);
        Assert.True(first.GetPixel(80, 100).A > 0);
        Assert.Equal(0, first.GetPixel(320, 100).A);
        Assert.False(player.Finished);
        Assert.True(player.At(player.Duration).GetPixel(320, 100).A > 0);
        Assert.True(player.Finished);
    }

    /// <summary>A replacement behind a retained mark cannot cover it, even for one frame.</summary>
    [Fact]
    public void DeltaPreservesDepth()
    {
        InkMark[] old = [new("line", x: 0, y: 150, x2: 1000, y2: 150),
            new("fill", x: 200, y: 300, w: 200, h: 350, color: "#77CC55"),
            new("polyline", points: [[100, 850], [500, 850]], tool: "pen3", pressure: [.5f, .9f])];
        var line = new InkMark("line", x: 50, y: 500, x2: 950, y2: 500, color: "#CC0088");
        InkMark[] next = [line, old[1] with { id = "new" }, old[2] with
            { points = [[100, 850], [500, 850]], pressure = [.5f, .9f] }];
        using var player = new InkPlayback(Canvas, next, 0, previous: old);
        using var single = new InkPlayback(Canvas, [line], 0);
        Assert.Equal(single.Duration, player.Duration);
        var first = player.At(0);
        Assert.Equal(0, first.GetPixel(100, 30).A);
        Assert.True(first.GetPixel(100, 170).A > 0);
        Assert.Equal(Color.FromArgb(119,204,85), player.At(player.Duration * .7).GetPixel(120,100));
        var final = player.At(player.Duration);
        using var expected = InkMark.Render(Canvas, next);
        for (int y = 0; y < Canvas.Height; y++)
            for (int x = 0; x < Canvas.Width; x++)
                Assert.Equal(expected.GetPixel(x, y), final.GetPixel(x, y));
    }

    /// <summary>Each original covers one copy only. Geometry and pressure changes require a new stroke.</summary>
    [Fact]
    public void DeltaMatchesOnce()
    {
        InkMark stroke = new("polyline", points: [[100, 850], [500, 850]], tool: "pen3", pressure: [.5f, .9f]);
        using var same = new InkPlayback(Canvas, [stroke], 0, previous: [stroke]);
        Assert.True(same.Finished);
        foreach (InkMark[] next in new InkMark[][] { [stroke, stroke], [stroke with { pressure = [.4f, .9f] }],
            [stroke with { points = [[100, 850], [501, 850]] }] })
        {
            using var player = new InkPlayback(Canvas, next, 0, previous: [stroke]);
            Assert.False(player.Finished);
        }
    }

    /// <summary>Appending keeps previous ink and a late tick settles all shapes without a leftover pointer.</summary>
    [Fact]
    public void FinalMatchesStatic()
    {
        InkMark[] scene = [new("line", x: 30, y: 60, x2: 600, y2: 60), new("box", x: 500, y: 200, w: 320, h: 200),
            new("ellipse", x: 100, y: 200, w: 250, h: 150, fill: "#aabbcc"),
            new("arc", x: 500, y: 450, w: 170, h: 220, sweep: -250),
            new("arrow", x: 350, y: 360, x2: 620, y2: 700), new("text", text: "Céu e mar", x: 100, y: 700)];
        using var player = new InkPlayback(Canvas, scene, 1);
        var first = player.At(0);
        Assert.True(first.GetPixel(90, 12).A > 0);
        Assert.Equal(0, first.GetPixel(90, 55).A);
        player.At(player.Duration - .15);
        var final = player.At(player.Duration + 3);
        using var expected = InkMark.Render(Canvas, scene);
        for (int y = 0; y < Canvas.Height; y++)
            for (int x = 0; x < Canvas.Width; x++)
                Assert.Equal(expected.GetPixel(x, y), final.GetPixel(x, y));
    }

    /// <summary>Skipping a frame cannot change the lift trajectory.</summary>
    [Fact]
    public void LiftStartsAtActualEnd()
    {
        InkMark[] scene = [new("line", x: 100, y: 500, x2: 300, y2: 500),
            new("line", x: 700, y: 500, x2: 900, y2: 500)];
        using var player = new InkPlayback(Canvas, scene, 0);
        player.At(player.Duration / 2);
        Assert.InRange(player.Tip.X, 199, 201);
        Assert.Equal(100, player.Tip.Y);
    }

    /// <summary>Longer pen travel takes more time and leaves the gap transparent.</summary>
    [Fact]
    public void PenTravel()
    {
        var first = new InkMark("line", x: 100, y: 500, x2: 300, y2: 500);
        using var near = new InkPlayback(Canvas, [first, first with { x = 310, x2 = 510 }], 0);
        using var far = new InkPlayback(Canvas, [first, first with { x = 700, x2 = 900 }], 0);
        using var single = new InkPlayback(Canvas, [first], 0);
        Assert.True(far.Duration > near.Duration);
        far.At(single.Duration + (far.Duration - 2 * single.Duration) / 4);
        Assert.InRange(far.Tip.X, 144, 146);
        Assert.Equal(0, far.At(far.Duration).GetPixel(200, 100).A);
    }

    static int InkIn(Bitmap frame, Rectangle bounds)
    {
        int count = 0;
        for (int y = bounds.Top; y < bounds.Bottom; y++)
            for (int x = bounds.Left; x < bounds.Right; x++)
                if (frame.GetPixel(x, y).A > 0) count++;
        return count;
    }

    /// <summary>The first line stays painted and only the new sentence consumes writing time.</summary>
    [Fact]
    public void ContinueWriting()
    {
        var old = new InkMark("text", id: "a", text: "Revisar o relatório", x: 50, y: 100);
        var extended = old with { text = old.text + "\r\nEnviar" };
        using var next = new InkPlayback(Canvas, [extended], 0, previous: [old]);
        using var fresh = new InkPlayback(Canvas, [extended], 0);
        using var word = new InkPlayback(Canvas, [old with { text = "Enviar" }], 0);
        Assert.Equal(word.Duration, next.Duration);
        Assert.True(fresh.Duration > next.Duration);
        var top = new Rectangle(22, 22, 225, 26);
        var bottom = new Rectangle(20, 54, 220, 27);
        var start = next.At(0);
        Assert.True(InkIn(start, top) > 100);
        Assert.Equal(0, InkIn(start, bottom));
        Assert.InRange(next.Tip.Y, 60, 83);
        var final = next.At(next.Duration);
        Assert.True(InkIn(final, bottom) > 100);
        using var reset = new InkPlayback(Canvas, [extended with { size = 32 }], 0, previous: [old]);
        Assert.Equal(fresh.Duration, reset.Duration);
    }

    /// <summary>While writing one extension, another pending caption remains in front of earlier art.</summary>
    [Fact]
    public void PendingCaption()
    {
        var first = new InkMark("text", id: "a", text: "Título", x: 50, y: 100);
        var second = first with { id = "b", text = "Item", y = 600 };
        using var next = new InkPlayback(Canvas,
            [first with { text = "Título da lista" }, second with { text = "Item 2" }], 0, previous: [first, second]);
        using var original = InkMark.Render(Canvas, [second]);
        var box = new Rectangle(0, 110, 200, 60);
        int prior = InkIn(original, box);
        Assert.True(prior > 0);
        Assert.Equal(prior, InkIn(next.At(.1), box));
        Assert.True(InkIn(next.At(next.Duration), box) > prior);
    }

    /// <summary>Traverse the Hebrew run from its right edge and keep the next line hidden.</summary>
    [Fact]
    public void ReadingOrder()
    {
        var mark = new InkMark("text", text: "שלום\nABCD", x: 50, y: 100, size: 32);
        var stroke = new InkStroke(mark, Canvas);
        using var frame = new Bitmap(Canvas.Width, Canvas.Height);
        using var g = Graphics.FromImage(frame);
        var first = stroke.Paint(g, .05f);
        var later = stroke.Paint(g, .36f);
        Assert.True(first.X > later.X);
        Assert.True(InkIn(frame, new Rectangle(20, 20, 150, 40)) > 30);
        Assert.Equal(0, InkIn(frame, new Rectangle(20, 65, 150, 45)));
        var newline = stroke.Paint(g, .5f);
        Assert.True(newline.Y > later.Y);
        var latin = stroke.Paint(g, .8f);
        Assert.True(latin.X > newline.X);
    }

    /// <summary>A combining mark attached to the preceding letter is written as part of that letter.</summary>
    [Fact]
    public void CombiningAccent()
    {
        var text = new InkMark("text", text: "Cafe\u0301 e pa\u0303o", x: 50, y: 100);
        var plain = new InkStroke(text with { text = "Café e pão" }, Canvas);
        var decomposed = new InkStroke(text, Canvas);
        Assert.Equal(plain.Seconds, decomposed.Seconds);
    }

    /// <summary>During a line return only the cursor travels, no ink crosses the gap.</summary>
    [Fact]
    public void LineReturn()
    {
        var mark = new InkMark("text", text: "Montanha\nMontanha", x: 50, y: 100, size: 28);
        var stroke = new InkStroke(mark, Canvas);
        using var frame = new Bitmap(Canvas.Width, Canvas.Height);
        using var g = Graphics.FromImage(frame);
        var left = stroke.Paint(g, .46f);
        int pixels = InkIn(frame, new Rectangle(Point.Empty, Canvas));
        g.Clear(Color.Transparent);
        var right = stroke.Paint(g, .54f);
        Assert.True(left.X > right.X + 30 && left.Y < right.Y);
        Assert.Equal(pixels, InkIn(frame, new Rectangle(Point.Empty, Canvas)));
        Assert.Equal(0, InkIn(frame, new Rectangle(20, 65, 250, 30)));
    }

    /// <summary>Wrapped text uses its final line positions from the first frame.</summary>
    [Fact]
    public void WrappedWriting()
    {
        var mark = new InkMark("text", text: "Primeira segunda terceira", x: 660, y: 40, size: 25);
        var stroke = new InkStroke(mark, Canvas);
        using var frame = new Bitmap(Canvas.Width, Canvas.Height);
        using var g = Graphics.FromImage(frame);
        var first = stroke.Paint(g, .14f);
        Assert.Equal(0, InkIn(frame, new Rectangle(260, 50, 140, 145)));
        var last = stroke.Paint(g, .92f);
        Assert.True(last.Y > first.Y + 35);
        Assert.True(InkIn(frame, new Rectangle(260, 50, 140, 145)) > 100);
    }

    /// <summary>Closed outlines follow their perimeter and return to the start.</summary>
    [Fact]
    public void Perimeter()
    {
        using var player = new InkPlayback(Canvas, [new("box", x: 250, y: 250, w: 500, h: 500)], 0);
        player.At(player.Duration * .90);
        Assert.InRange(player.Tip.X, 99, 101);
        Assert.InRange(player.Tip.Y, 51, 149);
    }
}
