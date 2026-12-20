using System.Numerics;
using Piloto.Actions;
using Xunit;

namespace Piloto.Tests;

/// <summary>Deterministic motion, independent of Windows message scheduling.</summary>
public sealed class MotionTests
{
    /// <summary>Holding adds acceleration over time. Lifting preserves velocity.</summary>
    [Fact]
    public void DriveAndCoast()
    {
        var world = World(Ball("a", 300), Ball("b", 800));
        var a = world.Discs[0];
        world.Drive(new("a", 1000, -500), true);
        Assert.True(world.Holding);
        Assert.Throws<InvalidOperationException>(() => world.Save());
        world.Advance(.1);
        Assert.InRange(a.Velocity.X, 99.99f, 100.01f);
        Assert.InRange(a.Velocity.Y, -50.01f, -49.99f);
        var velocity = a.Velocity;
        world.Drive(null);
        world.Advance(.1);
        Assert.False(world.Holding);
        Assert.Equal(velocity, a.Velocity);
        Assert.Equal(Vector2.Zero, world.Discs[1].Velocity);
        world.Drive(new("a", -1000));
        for (int i = 0; i < 4; i++) world.Advance(.05);
        Assert.InRange(a.Velocity.X, -50.01f, -49.99f);
    }

    /// <summary>Controls can trigger a goal without a separate drag.</summary>
    [Fact]
    public void DrivenZone()
    {
        var arena = new Motion(0, 0, 1000, 1000, [Ball("a", 300)], [new("goal", "a", 320, 400, 10, 200)]);
        var world = new MotionWorld(arena, new Size(1000, 1000));
        world.Drive(new("a", 5000), true);
        world.Advance(.1);
        Assert.Equal("goal", world.Hit?.id);
    }

    /// <summary>Inputs must refer to a movable body and leave a way to exit.</summary>
    [Fact]
    public void DriveValidation()
    {
        var right = new Interaction.Target("go", 10, 10, 100, 50, drive: new("a", 1000));
        var finish = new Interaction.Target("finish", 200, 10, 100, 50);
        var ball = Ball("a", 400);
        Interaction[]? Read(Interaction.Target t, Motion.Body body, bool exit = true) =>
            Interaction.Parse("interact:" + System.Text.Json.JsonSerializer.Serialize(new[] {
                new Interaction([new("text", text: "Go", x: 20, y: 10)], exit ? [t, finish] : [t],
                    new Motion(0, 100, 1000, 900, [body])) }));
        Assert.NotNull(Read(right, ball));
        Assert.Throws<InvalidDataException>(() => Read(right, ball, false));
        Assert.Throws<InvalidDataException>(() => Read(right with { next = 0 }, ball));
        Assert.Throws<InvalidDataException>(() => Read(right with { drive = new("b", 1) }, ball));
        Assert.Throws<InvalidDataException>(() => Read(right with { drive = new("a", 5001) }, ball));
        Assert.Throws<InvalidDataException>(() => Read(right with { drive = new("a") }, ball));
        Assert.Throws<InvalidDataException>(() => Read(right, ball with { tap = new() }));
    }

    /// <summary>Closed loops, one-way animations and reversing paths use the same fixed clock.</summary>
    [Theory]
    [InlineData("loop", 200)]
    [InlineData("alternate", 800)]
    [InlineData("once", 800)]
    public void Waypoints(string mode, int final)
    {
        var body = Ball("kite", 200) with { track = new Motion.Track([[500, 200], [800, 500]], 900, mode) };
        var world = World(body);
        var disc = world.Discs.Single();
        for (int i = 0; i < 9; i++) world.Advance(.1);
        Assert.InRange(disc.Position.X, final - .01f, final + .01f);
        world.Advance(.1);
        if (mode == "alternate") Assert.True(disc.Position.X < 800);
    }

    /// <summary>Track phase survives a saved turn, a frame-rate change and a local transition.</summary>
    [Fact]
    public void TrackPhase()
    {
        var body = Ball("kite", 200) with { track = new Motion.Track([[800, 500]], 1000, "alternate", true) };
        var world = World(body);
        for (int i = 0; i < 5; i++) world.Advance(.05);
        Assert.InRange(world.Discs[0].Position.X, 293.74f, 293.76f);
        var saved = world.Save();
        var motion = new Motion(0, 80, 1000, 920, [body]);
        var archive = new InteractionArchive(1, [new Interaction([new("text", text: "Fim", x: 20, y: 10)],
            [new("Fim", 10, 0, 100, 60)], motion)], 0, 1, 0, false, [], null, 0, 0, null, Size.Empty, saved);
        string file = Path.GetTempFileName();
        MotionWorld copy;
        try
        {
            archive.Write(file);
            var loaded = InteractionArchive.Read(file);
            copy = MotionWorld.Restore(loaded.Scenes[0].motion!, new Size(1000, 1000), loaded.Physics!);
        }
        finally { File.Delete(file); }
        var resumed = World(body);
        Assert.True(resumed.ResumeFrom(world));
        for (int i = 0; i < 25; i++) world.Advance(.04);
        for (int i = 0; i < 10; i++) { copy.Advance(.1); resumed.Advance(.1); }
        Assert.Equal(world.Save().Bodies, copy.Save().Bodies);
        Assert.Equal(world.Save().Bodies, resumed.Save().Bodies);
        Assert.InRange(world.Discs[0].Position.X, 706.24f, 706.26f);
        Assert.Throws<InvalidDataException>(() => World(body with { gravity = 10 }));
        Assert.Throws<InvalidDataException>(() => World(body with { track = new Motion.Track([[1001, 50]], 300) }));
        Assert.Throws<InvalidDataException>(() => World(body with { track = new Motion.Track([], 300) }));
        Assert.Throws<InvalidDataException>(() => World(body with { track = new Motion.Track([[10, 10]], 0) }));
    }

    /// <summary>The tip and the sprite share the same center, direction and pixel dimensions.</summary>
    [Fact]
    public void RotatedPenHandoff()
    {
        var mark = new InkMark("line", x: 500, y: 500, x2: 880, y2: 500, width: 5);
        var body = Ball("needle", 400) with { size = 100, marks = [mark],
            track = new Motion.Track([[400, 800]], 1000, "once", facing: 0) };
        var world = World(body);
        var disc = world.Discs.Single();
        Assert.Equal(90f, disc.Angle, 3);
        using var sprite = disc.Render();
        using var playback = new InkPlayback(new Size(1000, 1000), [], 0, world: world);
        var final = playback.At(playback.Duration);
        using var g = Graphics.FromImage(sprite);
        var stroke = new InkStroke(mark, new Size(100, 100), disc.Offset, angle: disc.Angle);
        Assert.Equal(new PointF(400, 500), stroke.Start);
        Assert.Equal(new PointF(400, 538), stroke.End(g));
        Assert.True(final.GetPixel(400, 534).A > 200);
        for (int i = 0; i < sprite.Height; i++)
            Assert.Equal(final.GetPixel(400, disc.FrameOffset.Height + i), sprite.GetPixel(sprite.Width / 2, i));
    }

    /// <summary>Crossing the negative horizontal axis must never send a vehicle spinning the long way around.</summary>
    [Fact]
    public void CurveAndSpin()
    {
        var body = Ball("arrow", 800) with { track = new Motion.Track([[500, 510], [200, 500]], 1000, "once", facing: 0) };
        var world = World(body);
        for (int i = 0; i < 5; i++) world.Advance(.1);
        Assert.InRange(Math.Abs(world.Discs[0].Angle), 179.9f, 180.1f);
        var saved = world.Save();
        var restored = MotionWorld.Restore(new Motion(0, 0, 1000, 1000, [body]), new Size(1000, 1000), saved);
        Assert.Equal(world.Discs[0].Angle, restored.Discs[0].Angle);
        var rotor = World(body with { track = new Motion.Track([[800, 500]], 1000, turns: -1) });
        rotor.Advance(.1);
        Assert.Equal(-36f, rotor.Discs.Single().Angle, 3);
        Assert.Throws<InvalidDataException>(() => World(body with { track = body.track! with { facing = float.NaN } }));
        Assert.Throws<InvalidDataException>(() => World(body with { track = body.track! with { turns = 13 } }));
    }

    /// <summary>A moving choice must have a unique spoken id and a valid bounded transition.</summary>
    [Fact]
    public void MovingChoice()
    {
        var item = Ball("Azul", 400) with { tap = new Motion.Tap(0, 3) };
        var spec = new Motion(0, 100, 1000, 900, [item]);
        static Interaction[] Parse(Motion motion)
        {
            Interaction page = new([new("text", text: "Fim", x: 0, y: 10)], [new("Fim", 0, 0, 100, 80)], motion);
            return Interaction.Parse("interact:" + System.Text.Json.JsonSerializer.Serialize(new[] { page }))!;
        }
        var progress = new InteractionProgress();
        progress.Observe(Parse(spec));
        Assert.True(progress.Scored);
        foreach (var bad in new[] { item with { id = "fim" }, item with { tap = new Motion.Tap(1) },
            item with { tap = new Motion.Tap(points: -1001) } })
            Assert.Throws<InvalidDataException>(() => Parse(spec with { bodies = [bad] }));
        Assert.Throws<InvalidDataException>(() => Parse(spec with { bodies = [item, item with { id = "azul" }] }));
        Assert.Throws<InvalidDataException>(() => Parse(spec with { zones = [new("fim", "Azul", 100, 200, 100, 200)] }));
    }

    static Motion.Body Ball(string id, int x, float vx = 0) => new(id, x, 500, 40,
        [new InkMark("ellipse", x: 10, y: 10, w: 980, h: 980, fill: "#5BDFFF")], vx, bounce: 1);
    static MotionWorld World(params Motion.Body[] discs) => new(new Motion(0, 0, 1000, 1000, discs), new Size(1000, 1000));

    /// <summary>After a disk round trip, the next collision and spring trajectory match the uninterrupted run.</summary>
    [Fact]
    public void SaveInFlight()
    {
        var motion = new Motion(0, 100, 1000, 900,
            [Ball("left", 420, 230) with { spring = 3, gravity = 85 }, Ball("right", 530, -190)]);
        var canvas = new Size(1000, 1000);
        var world = new MotionWorld(motion, canvas);
        world.Advance(.083);
        var saved = new InteractionArchive(1, [new Interaction([new("text", text: "Fim", x: 20, y: 10)],
            [new("Fim", 10, 0, 100, 60)], motion)],
            0, 1, 0, false, [], null, 0, 0, null, Size.Empty, world.Save());
        string file = Path.GetTempFileName();
        try
        {
            saved.Write(file);
            var loaded = InteractionArchive.Read(file);
            var next = MotionWorld.Restore(loaded.Scenes[0].motion!, canvas, loaded.Physics!);
            Assert.NotEqual(next.Discs[0].Anchor, next.Discs[0].Position);
            foreach (var dt in new[] { .001, .024, .08, .071, .05 })
            {
                world.Advance(dt);
                next.Advance(dt);
                Assert.Equal(world.Save().Bodies, next.Save().Bodies);
                Assert.Equal(world.Save().Remainder, next.Save().Remainder);
            }
            var a = loaded.Physics!.Bodies[0];
            foreach (var invalid in new[] { loaded.Physics with { Remainder = .5 },
                loaded.Physics with { Canvas = Size.Empty }, loaded.Physics with { Bodies = [a, a] },
                loaded.Physics with { Bodies = [a with { X = float.NaN }, loaded.Physics.Bodies[1]] } })
                Assert.Throws<InvalidDataException>(() => (saved with { Physics = invalid }).Write(file));
        }
        finally { File.Delete(file); }
    }

    /// <summary>A saved throw changes display without arming a zone or preserving pointer capture.</summary>
    [Fact]
    public void RestoredZones()
    {
        var motion = new Motion(0, 0, 1000, 1000, [Ball("A", 90)],
            [new Motion.Zone("goal", "A", 700, 200, 200, 500, points: 5)]);
        var world = new MotionWorld(motion, new Size(1000, 1000));
        var disc = world.Discs[0];
        world.Grab(disc, new Vector2(750, 500));
        Assert.Throws<InvalidOperationException>(() => world.Save());
        MotionWorld.Release(disc, new Vector2(100, 0));
        var next = MotionWorld.Restore(motion, new Size(500, 800), world.Save());
        var restored = next.Discs[0];
        Assert.Equal(new Vector2(375, 400), restored.Position);
        Assert.Equal(new Vector2(100, 0), restored.Velocity);
        next.Advance(.05);
        Assert.Null(next.Hit);
        next.Grab(restored, restored.Position);
        MotionWorld.Release(restored, Vector2.Zero);
        next.Advance(.01);
        Assert.Equal("goal", next.Hit?.id);
    }

    /// <summary>Local sprite coordinates, including wall clamping, survive the handoff to physics.</summary>
    [Fact]
    public void DrawBeforeMoving()
    {
        Size screen = new(600, 300);
        var body = Ball("A", 1000, -120) with { size = 71 };
        var world = new MotionWorld(new Motion(0, 0, 1000, 1000, [body]), screen);
        var disc = world.Discs[0];
        var initial = disc.Position;
        var offset = disc.Offset;
        InkMark[] background = [new("line", x: 20, y: 150, x2: 300, y2: 150)];
        using var stage = new InkPlayback(screen, background, 0);
        using var preview = new InkPlayback(screen, background, 0, world: world);
        Assert.True(preview.Duration > stage.Duration);
        Assert.Equal(0, preview.At(stage.Duration).GetPixel(565, 150).A);
        preview.At((stage.Duration + preview.Duration) / 2);
        Assert.InRange(preview.Tip.X, offset.Width, screen.Width);
        Assert.InRange(preview.Tip.Y, offset.Height, offset.Height + body.size);
        Assert.Equal(initial, disc.Position);
        var frame = preview.At(preview.Duration);
        using var sprite = InkMark.Render(new Size(body.size, body.size), body.marks);
        for (int y = 0; y < body.size; y++)
            for (int x = 0; x < body.size; x++)
                Assert.Equal(sprite.GetPixel(x, y), frame.GetPixel(offset.Width + x, offset.Height + y));
        Assert.True(frame.GetPixel(40, 45).A > 0);
        world.Advance(.05);
        Assert.True(disc.Position.X < initial.X);
    }

    /// <summary>Resume follows identities across reordering and applies new forces without replaying a release.</summary>
    [Fact]
    public void ResumeMotion()
    {
        var old = World(Ball("A", 100), Ball("B", 800, 30));
        old.Grab(old.Discs[0], new Vector2(350, 480));
        MotionWorld.Release(old.Discs[0], new Vector2(200, 0));
        var spec = new Motion(0, 0, 1000, 1000, [Ball("B", 900), Ball("A", 200) with { gravity = 700 }],
            [new Motion.Zone("goal", "A", 320, 400, 200, 180, points: 5)], resume: true);
        var next = new MotionWorld(spec, new Size(1000, 1000));
        Assert.True(next.ResumeFrom(old));
        Assert.Equal(old.Discs[0].Position, next.Discs[1].Position);
        Assert.Equal(old.Discs[1].Velocity, next.Discs[0].Velocity);
        next.Advance(.05);
        Assert.Null(next.Hit);
        Assert.InRange(next.Discs[1].Position.X, 359, 361);
        Assert.True(next.Discs[1].Velocity.Y > 0);
        next.Grab(next.Discs[1], new Vector2(350, 480));
        MotionWorld.Release(next.Discs[1], Vector2.Zero);
        next.Advance(.02);
        Assert.Equal("goal", next.Hit?.id);
        var other = World(Ball("A", 210), Ball("B", 600) with { size = 52 });
        Assert.False(other.ResumeFrom(old));
        Assert.Equal(other.Discs[0].Anchor, other.Discs[0].Position);
        Assert.False(World(Ball("A", 500)).ResumeFrom(old));
    }

    /// <summary>Sixty and thirty UI frames cover the same simulated second.</summary>
    [Fact]
    public void FrameRate()
    {
        var body = Ball("A", 300, 120) with { gravity = 400 };
        var a = World(body);
        var b = World(body);
        for (int i = 0; i < 60; i++) a.Advance(1d / 60);
        for (int i = 0; i < 30; i++) b.Advance(1d / 30);
        Assert.Equal(a.Discs[0].Position, b.Discs[0].Position);
        Assert.InRange(a.Discs[0].Position.Y, 699, 702);
        Assert.InRange(a.Discs[0].Position.X, 419, 421);
        a.Advance(90);
        Assert.InRange(a.Discs[0].Position.X, 431, 433);
    }

    /// <summary>Head-on collision exchanges equal masses' velocities. Walls reverse them.</summary>
    [Fact]
    public void Collision()
    {
        var world = World(Ball("A", 420, 300), Ball("B", 580, -300));
        for (int i = 0; i < 3; i++) world.Advance(.1);
        Assert.Equal(-300, world.Discs[0].Velocity.X);
        Assert.Equal(300, world.Discs[1].Velocity.X);
        var wall = World(Ball("A", 970, 300) with { bounce = .5f });
        wall.Advance(.1);
        Assert.Equal(-150, wall.Discs[0].Velocity.X);
        Assert.True(wall.Discs[0].Position.X < 980);
    }

    /// <summary>Held discs stay still. Released ones settle at their spring anchor.</summary>
    [Fact]
    public void DragAndRelease()
    {
        var world = World(Ball("A", 500) with { spring = 45, damping = 8 });
        var body = world.Discs[0];
        world.Grab(body, new(300, 420));
        world.Advance(.1);
        Assert.Equal(new Vector2(300, 420), body.Position);
        MotionWorld.Release(body, new Vector2(10000, 0));
        Assert.Equal(1500, body.Velocity.X);
        for (int i = 0; i < 40; i++) world.Advance(.1);
        Assert.True(Vector2.Distance(body.Position, body.Anchor) < .05f);
    }

    /// <summary>Only real releases count. An arbitrarily thin gate is swept in order of impact.</summary>
    [Fact]
    public void CrossesTwoGates()
    {
        var world = new MotionWorld(new Motion(0, 0, 1000, 1000, [Ball("A", 400, 1500)],
            [new("far", "A", 405, 490, 1, 20), new("near", "A", 402, 490, 1, 20)]), new Size(1000, 1000));
        var disc = world.Discs[0];
        world.Advance(.1);
        Assert.Null(world.Hit);
        world.Grab(disc, new Vector2(402, 500));
        world.Advance(.1);
        Assert.Null(world.Hit);
        MotionWorld.Release(disc, Vector2.Zero, completed: false);
        world.Advance(.1);
        Assert.Null(world.Hit);
        world.Grab(disc, new Vector2(400, 500));
        MotionWorld.Release(disc, new Vector2(1500, 0));
        world.Advance(.1);
        Assert.Equal("near", world.Hit?.id);
        Assert.Equal(402f, disc.Position.X, 3);
        world.Advance(.1);
        Assert.Equal(402f, disc.Position.X, 3);
    }

    /// <summary>Only declared bodies and reachable scene indexes are allowed.</summary>
    [Fact]
    public void ZoneBounds()
    {
        Motion.Zone zone = new("finish", "A", 600, 450, 150, 150, 0, 1);
        var spec = new Motion(0, 0, 1000, 1000, [Ball("A", 400)], [zone]);
        spec.Validate(1);
        foreach (var bad in new[] { zone with { x = int.MaxValue }, zone with { body = "B" },
            zone with { next = 1 }, zone with { points = 1001 }, zone with { h = 0 } })
            Assert.Throws<InvalidDataException>(() => (spec with { zones = [bad] }).Validate(1));
        Assert.Throws<InvalidDataException>(() => (spec with { zones = [zone, zone] }).Validate(1));
    }

    /// <summary>Reject invalid input before creating windows.</summary>
    [Fact]
    public void Limits()
    {
        Assert.Throws<InvalidDataException>(() => World(Ball("A", 350) with { damping = -1 }));
        Assert.Throws<InvalidDataException>(() => World(Ball("A", 350) with { gravity = float.PositiveInfinity }));
        Assert.Throws<InvalidDataException>(() => World(Ball("A", 350), Ball("A", 450)));
        Assert.Throws<InvalidDataException>(() => World(Ball("A", 350) with { marks = [new InkMark("click")] }));
    }
}
