using System.Diagnostics;
using System.Numerics;
using Piloto.Actions;

namespace Piloto.Desktop;

/// <summary>One simulation clock. Each small layered window reuses its painted pixels as it moves.</summary>
internal sealed class MotionLayer : IDisposable
{
    readonly InteractionBoard board;
    MotionWorld world;
    readonly List<Sprite> sprites = [];
    readonly System.Windows.Forms.Timer clock = new() { Interval = 16 };
    long last;
    internal int Frames { get; private set; }
    internal bool Holding => world.Holding;
    internal MotionWorld.Snapshot Save() => world.Save();

    internal void Drive(Motion.Drive? force, bool held = false) => world.Drive(force, held);

    internal void Pause() => clock.Stop();

    internal void Unpause()
    {
        last = Stopwatch.GetTimestamp();
        clock.Start();
    }

    internal MotionLayer(InteractionBoard board, MotionWorld world)
    {
        this.board = board;
        this.world = world;
        try
        {
            foreach (var disc in world.Discs)
            {
                var sprite = new Sprite(board, world, disc);
                sprites.Add(sprite);
                sprite.PaintOnce();
            }
            board.LocationChanged += Reposition;
            clock.Tick += Tick;
            last = Stopwatch.GetTimestamp();
            clock.Start();
        }
        catch { Dispose(); throw; }
    }

    void Tick(object? sender, EventArgs e)
    {
        if (!clock.Enabled) return;
        long now = Stopwatch.GetTimestamp();
        world.Advance(Stopwatch.GetElapsedTime(last, now).TotalSeconds);
        last = now;
        Frames++;
        Reposition(sender, e);
        if (world.Hit is { } zone)
        {
            clock.Stop();
            board.HitZone(zone);
        }
    }

    void Reposition(object? sender, EventArgs e)
    {
        foreach (var sprite in sprites) sprite.Follow();
    }

    internal bool Resume(MotionWorld next)
    {
        if (!next.ResumeFrom(world)) return false;
        clock.Stop();
        world = next;
        foreach (var sprite in sprites) sprite.Rebind(next);
        last = Stopwatch.GetTimestamp();
        clock.Start();
        return true;
    }

    internal string Finish()
    {
        clock.Stop();
        foreach (var sprite in sprites) sprite.CancelDrag();
        return System.Text.Json.JsonSerializer.Serialize(world.Discs.Select(d => new
        {
            d.Spec.id,
            x = (int)Math.Round(d.Position.X * 1000 / board.Width),
            y = (int)Math.Round(d.Position.Y * 1000 / board.Height)
        }));
    }

    public void Dispose()
    {
        clock.Dispose();
        board.LocationChanged -= Reposition;
        foreach (var sprite in sprites) sprite.Dispose();
        sprites.Clear();
    }

    internal sealed class Sprite : Annotation
    {
        readonly InteractionBoard board;
        MotionWorld world;
        MotionWorld.Disc disc;
        Vector2 offset, release;
        long sample;
        Point? pressed;
        bool moved;

        internal Sprite(InteractionBoard board, MotionWorld world, MotionWorld.Disc disc)
            : base(new Rectangle(board.Location + disc.FrameOffset, disc.FrameSize))
        {
            this.board = board;
            this.world = world;
            this.disc = disc;
            if (disc.Spec.track == null || disc.Spec.tap != null) Cursor = Cursors.Hand;
            AccessibleName = disc.Spec.id;
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; if (disc?.Spec.track == null || disc.Spec.tap != null) cp.ExStyle &= ~0x20; return cp; }
        }

        internal void CancelDrag()
        {
            if (pressed != null)
            {
                pressed = null;
                disc.Held = false;
            }
            else if (disc.Held) MotionWorld.Release(disc, Vector2.Zero, completed: false);
            Capture = false;
        }

        internal void Rebind(MotionWorld next)
        {
            CancelDrag();
            var before = disc.Spec;
            world = next;
            disc = next.Discs.Single(d => d.Spec.id == before.id);
            Follow();
            if (before.marks.Length != disc.Spec.marks.Length ||
                before.marks.Where((mark, i) => !InkPlayback.SameArtwork(mark, disc.Spec.marks[i])).Any())
                PaintOnce();
        }

        float paintedAngle;
        internal void PaintOnce()
        {
            using var frame = disc.Render();
            Present(frame, false, destination: board.Location + disc.FrameOffset);
            paintedAngle = disc.Angle;
        }

        internal void Follow()
        {
            if (paintedAngle != disc.Angle) { PaintOnce(); return; }
            var point = board.Location + disc.FrameOffset;
            if (Location != point) Location = point;
        }

        Vector2 Local(Point p)
        {
            var point = board.PointToClient(PointToScreen(p));
            return new Vector2(point.X, point.Y);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || board.ReplyTurn == null) return;
            if (disc.Spec.tap != null)
            {
                pressed = e.Location;
                moved = false;
                disc.Held = true;
                Capture = true;
                return;
            }
            if (disc.Spec.track != null) return;
            offset = disc.Position - Local(e.Location);
            release = Vector2.Zero;
            sample = Stopwatch.GetTimestamp();
            world.Grab(disc, disc.Position);
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (pressed is Point start)
            {
                moved |= InkDrag.Moved(start, e.Location);
                return;
            }
            if (!disc.Held) return;
            var before = disc.Position;
            world.Grab(disc, Local(e.Location) + offset);
            if (before == disc.Position) return;
            long now = Stopwatch.GetTimestamp();
            release = (disc.Position - before) / Math.Max(.008f, (float)Stopwatch.GetElapsedTime(sample, now).TotalSeconds);
            sample = now;
            Follow();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && pressed is Point start)
            {
                bool accept = Capture && !moved && !InkDrag.Moved(start, e.Location);
                var point = board.PointToClient(PointToScreen(start));
                var body = disc.Spec;
                CancelDrag();
                base.OnMouseUp(e);
                if (accept && !IsDisposed) board.SelectBody(body, point);
                return;
            }
            if (e.Button == MouseButtons.Left && disc.Held)
            {
                MotionWorld.Release(disc, Stopwatch.GetElapsedTime(sample).TotalMilliseconds > 100 ? Vector2.Zero : release);
                Capture = false;
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (disc.Held && !Capture) CancelDrag();
        }
    }
}
