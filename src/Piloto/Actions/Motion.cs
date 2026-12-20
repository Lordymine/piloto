using System.Numerics;

namespace Piloto.Actions;

/// <summary>Stage bounds in desktop coordinates. Dynamics in pixels and seconds, independent of the display cadence.</summary>
internal sealed record Motion(int x, int y, int w, int h, Motion.Body[] bodies, Motion.Zone[]? zones = null, bool resume = false)
{
    internal sealed record Body(string id, int x, int y, int size, InkMark[] marks,
        float vx = 0, float vy = 0, float gravity = 0, float spring = 0, float damping = 0, float bounce = .8f,
        Track? track = null, Tap? tap = null);

    internal sealed record Drive(string body, int ax = 0, int ay = 0);

    internal sealed record Tap(int? next = null, int points = 0, int[]? deal = null);

    internal sealed record Track(int[][] points, int ms, string mode = "loop", bool ease = false, float? facing = null, int turns = 0)
    {
        internal int Period => mode == "alternate" ? 2 * ms : ms;
    }

    internal sealed record Zone(string id, string body, int x, int y, int w, int h, int? next = null, int points = 0, int[]? deal = null);

    internal void Validate(int stateCount = 24)
    {
        if (x is < 0 or > 999 || y is < 0 or > 999 || w is < 1 or > 1000 || h is < 1 or > 1000 ||
            x + w > 1000 || y + h > 1000 || bodies is not { Length: >= 1 and <= 12 })
            throw new InvalidDataException("Invalid motion area or body count.");
        var ids = new HashSet<string>();
        foreach (var body in bodies)
            if (body == null || string.IsNullOrWhiteSpace(body.id) || body.id.Length > 64 || body.id.Any(char.IsControl) ||
                !ids.Add(body.id) || body.x < x || body.x > x + w || body.y < y || body.y > y + h ||
                body.size is < 20 or > 320 || !(Math.Abs(body.vx) <= 1500 && Math.Abs(body.vy) <= 1500 &&
                Math.Abs(body.gravity) <= 5000 && body.spring is >= 0 and <= 500 && body.damping is >= 0 and <= 60 &&
                body.bounce is >= 0 and <= 1) || body.marks is not { Length: >= 1 and <= 16 } ||
                body.tap is { } tap && (tap.next < 0 || tap.next >= stateCount || tap.points is < -1000 or > 1000) ||
                body.track is { } path && (path.points is not { Length: >= 1 and <= 128 } ||
                    path.facing is not (null or >= -360 and <= 360) || path.turns is < -12 or > 12 ||
                    path.ms is < 250 or > 120000 || path.mode is not ("loop" or "once" or "alternate") ||
                    path.points.Any(p => p is not { Length: 2 } || p[0] < x || p[0] > x + w || p[1] < y || p[1] > y + h) ||
                    body.vx != 0 || body.vy != 0 || body.spring != 0 || body.gravity != 0 || body.damping != 0) ||
                body.marks.Any(m => m == null || m.action == "erase" || !m.Valid()))
                throw new InvalidDataException("Check motion body id, center, size, drawing and physics parameters.");
        foreach (var body in bodies) Decks.Validate(body.tap?.deal, body.tap?.next, stateCount);
        if (zones == null) return;
        if (zones.Length > 24) throw new InvalidDataException("At most 24 motion zones.");
        var names = new HashSet<string>();
        foreach (var z in zones)
            if (z == null || string.IsNullOrWhiteSpace(z.id) || z.id.Length > 64 || z.id.Any(char.IsControl) ||
                !names.Add(z.id) || !bodies.Any(b => b.id == z.body && b.track == null && b.tap == null) || z.x < x || z.y < y ||
                z.w is < 1 or > 1000 || z.h is < 1 or > 1000 || z.x > x + w - z.w || z.y > y + h - z.h ||
                z.next < 0 || z.next >= stateCount || z.points is < -1000 or > 1000)
                throw new InvalidDataException("Check zone id, body, bounds, points and next index.");
        foreach (var zone in zones) Decks.Validate(zone.deal, zone.next, stateCount);
    }
}

internal sealed class MotionWorld
{
    internal sealed class Disc(Motion.Body spec, Vector2 anchor)
    {
        internal readonly Motion.Body Spec = spec;
        internal readonly Vector2 Anchor = anchor;
        internal Vector2 Position = anchor;
        internal Vector2 Velocity = new(spec.vx, spec.vy);
        internal float Radius => Spec.size * .5f;
        internal Size Offset => new((int)Math.Round(Position.X - Radius), (int)Math.Round(Position.Y - Radius));
        internal bool Held, Released;
        internal Vector2 Previous;
        internal Vector2[] Route = [];
        internal double Phase;
        internal float Angle { get; private set; }
        internal int Padding => Spec.track is { } track && (track.facing != null || track.turns != 0)
            ? (int)Math.Ceiling(Radius * (Math.Sqrt(2) - 1)) : 0;
        internal Size FrameSize => new(Spec.size + 2 * Padding, Spec.size + 2 * Padding);
        internal Size FrameOffset => Offset - new Size(Padding, Padding);

        internal Bitmap Render()
        {
            if (Padding == 0) return InkMark.Render(FrameSize, Spec.marks);
            var image = new Bitmap(FrameSize.Width, FrameSize.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            try
            {
                using var g = Graphics.FromImage(image);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.TranslateTransform(Padding, Padding);
                var size = new Size(Spec.size, Spec.size);
                InkStroke.Rotate(g, size, Angle);
                g.SetClip(new Rectangle(Point.Empty, size));
                foreach (var mark in Spec.marks) mark.Paint(g, size);
                return image;
            }
            catch { image.Dispose(); throw; }
        }

        // Blend headings across each waypoint on the shortest arc. Phase alone determines
        // orientation, including the seam and return leg, so restoring needs no extra state.
        float Heading(double cursor, string mode)
        {
            int count = Route.Length - 1;
            Vector2 Direction(int segment)
            {
                if (mode == "once") segment = Math.Clamp(segment, 0, count - 1);
                int cycle = mode == "alternate" ? count * 2 : count;
                segment = (segment + cycle) % cycle;
                bool back = segment >= count;
                int i = back ? cycle - segment - 1 : segment;
                var delta = Route[i + 1] - Route[i];
                return back ? -delta : delta;
            }
            int vertex = (int)Math.Round(cursor);
            var a = Direction(vertex - 1);
            var b = Direction(vertex);
            if (a == Vector2.Zero) a = b;
            if (b == Vector2.Zero) b = a;
            float start = MathF.Atan2(a.Y, a.X);
            float change = MathF.IEEERemainder(MathF.Atan2(b.Y, b.X) - start, 2 * MathF.PI);
            float u = Math.Clamp((float)(cursor - vertex) * 2 + .5f, 0, 1);
            return (start + change * u * u * (3 - 2 * u)) * (180 / MathF.PI);
        }
        internal void Follow(double elapsed)
        {
            var track = Spec.track!;
            Phase += elapsed * 1000;
            Phase = track.mode == "once" ? Math.Min(Phase, track.ms) : Phase % track.Period;
            double cursor = (Phase > track.ms ? track.Period - Phase : Phase) / track.ms * (Route.Length - 1);
            int index = Math.Min((int)cursor, Route.Length - 2);
            float t = (float)(cursor - index);
            if (track.ease) t = t * t * (3 - 2 * t);
            Position = Vector2.Lerp(Route[index], Route[index + 1], t);
            Angle = track.turns * 360 * (float)(cursor / (Route.Length - 1));
            if (track.facing is float facing)
                Angle += Heading(Phase / track.ms * (Route.Length - 1), track.mode) - facing;
        }
    }

    const double Step = 1d / 240;
    readonly Size canvas;
    readonly Vector2 min, max;
    readonly (Motion.Zone Zone, Disc Disc, Vector2 Min, Vector2 Max)[] sensors;
    internal Motion.Zone? Hit { get; private set; }
    double remainder;
    internal readonly Disc[] Discs;

    internal MotionWorld(Motion motion, Size size)
    {
        canvas = size;
        motion.Validate();
        Vector2 Pixels(int x, int y) => new(x * size.Width / 1000f, y * size.Height / 1000f);
        min = Pixels(motion.x, motion.y);
        max = Pixels(motion.x + motion.w, motion.y + motion.h);
        Discs = motion.bodies.Select(b =>
        {
            if (max.X - min.X < b.size || max.Y - min.Y < b.size)
                throw new InvalidDataException("Motion body exceeds its area on this display.");
            var radius = new Vector2(b.size / 2f);
            Vector2 Center(int x, int y) => Vector2.Clamp(Pixels(x, y), min + radius, max - radius);
            var disc = new Disc(b, Center(b.x, b.y));
            if (b.track is { } path)
            {
                var points = path.points.Select(p => Center(p[0], p[1])).Prepend(disc.Anchor).ToList();
                if (path.mode == "loop" && points[^1] != disc.Anchor) points.Add(disc.Anchor);
                disc.Route = [.. points];
                disc.Follow(0);
            }
            return disc;
        }).ToArray();
        sensors = (motion.zones ?? []).Select(z => (z, Discs.Single(d => d.Spec.id == z.body),
            Pixels(z.x, z.y), Pixels(z.x + z.w, z.y + z.h))).ToArray();
    }

    internal sealed record BodyState(string Id, float X, float Y, float Vx, float Vy, double Phase = 0);

    internal sealed record Snapshot(Size Canvas, double Remainder, BodyState[] Bodies)
    {
        internal void Validate(Motion? motion)
        {
            if (motion == null || Canvas.Width is < 1 or > 100000 || Canvas.Height is < 1 or > 100000 ||
                !(Remainder >= -1e-12 && Remainder < Step) || Bodies == null || Bodies.Length != motion.bodies.Length ||
                Bodies.Any(b => b == null || !(b.X >= 0 && b.X <= Canvas.Width && b.Y >= 0 && b.Y <= Canvas.Height &&
                    Math.Abs(b.Vx) <= 6000 && Math.Abs(b.Vy) <= 6000)) ||
                motion.bodies.Any(spec => Bodies.Count(b => b.Id == spec.id && b.Phase >= 0 && b.Phase <= (spec.track?.Period ?? 0)) != 1))
                throw new InvalidDataException("Movimento salvo incompatível com a cena.");
        }
    }

    Disc? driven;
    Vector2 thrust;
    int pulse;
    internal bool Holding => driven != null && pulse < 0 || Discs.Any(d => d.Held);

    internal void Drive(Motion.Drive? force, bool held = false)
    {
        driven = force == null ? null : Discs.Single(d => d.Spec.id == force.body);
        if (driven == null || force == null) return;
        thrust = new Vector2(force.ax, force.ay);
        pulse = held ? -1 : 36; // 150 ms for a spoken or typed button.
    }

    internal Snapshot Save()
    {
        if (Hit != null || Holding) throw new InvalidOperationException("Aguarde o fim da jogada.");
        return new(canvas, remainder, Discs.Select(d => new BodyState(d.Spec.id, d.Position.X, d.Position.Y,
            d.Velocity.X, d.Velocity.Y, d.Phase)).ToArray());
    }

    // Preserve subpixel positions and the partial integration step. Only the center scales on
    // a different display. Springs still point at their declared anchors and velocities are px/s.
    internal static MotionWorld Restore(Motion motion, Size size, Snapshot saved)
    {
        var world = new MotionWorld(motion, size);
        saved.Validate(motion);
        world.remainder = saved.Remainder;
        var scale = new Vector2((float)size.Width / saved.Canvas.Width, (float)size.Height / saved.Canvas.Height);
        foreach (var disc in world.Discs)
        {
            var b = saved.Bodies.Single(item => item.Id == disc.Spec.id);
            var radius = new Vector2(disc.Radius);
            disc.Position = Vector2.Clamp(new Vector2(b.X, b.Y) * scale, world.min + radius, world.max - radius);
            disc.Velocity = new(b.Vx, b.Vy);
            disc.Phase = b.Phase;
            if (disc.Spec.track != null) disc.Follow(0);
            // Never synthesize a release or replay a score from a saved file.
        }
        return world;
    }

    // Reuse a complete set only. A new state may change forces, artwork, zones and bounds.
    // A release belongs to the turn where it occurred. Never carry a score trigger forward.
    internal bool ResumeFrom(MotionWorld previous)
    {
        if (Discs.Length != previous.Discs.Length) return false;
        var sources = Discs.Select(d => Array.Find(previous.Discs,
            old => old.Spec.id == d.Spec.id && old.Spec.size == d.Spec.size && old.Padding == d.Padding && (old.Spec.tap == null) == (d.Spec.tap == null) && (old.Spec.track == null) == (d.Spec.track == null))).ToArray();
        if (sources.Any(source => source == null)) return false;
        for (int i = 0; i < Discs.Length; i++)
        {
            var disc = Discs[i];
            var old = sources[i]!;
            var radius = new Vector2(disc.Radius);
            disc.Position = Vector2.Clamp(old.Position, min + radius, max - radius);
            disc.Velocity = old.Velocity;
            if (disc.Spec.track is { } track)
            {
                disc.Phase = old.Phase / old.Spec.track!.Period * track.Period;
                disc.Follow(0);
            }
        }
        return true;
    }

    internal void Grab(Disc disc, Vector2 position)
    {
        if (disc == driven) Drive(null);
        disc.Held = true;
        disc.Released = false;
        disc.Velocity = Vector2.Zero;
        disc.Position = Vector2.Clamp(position, min + new Vector2(disc.Radius), max - new Vector2(disc.Radius));
    }

    internal static void Release(Disc disc, Vector2 velocity, bool completed = true)
    {
        disc.Released = completed && disc.Held;
        disc.Held = false;
        disc.Velocity = Limit(velocity);
    }

    static Vector2 Limit(Vector2 v) => v.LengthSquared() > 1500 * 1500 ? Vector2.Normalize(v) * 1500 : v;

    internal void Advance(double elapsed)
    {
        if (Hit != null) return;
        // Drop time after suspend or a long UI stall instead of replaying an unbounded backlog.
        remainder += Math.Clamp(elapsed, 0, .1);
        while (remainder + 1e-12 >= Step)
        {
            remainder -= Step;
            foreach (var d in Discs)
            {
                if (d.Held) continue;
                d.Previous = d.Position;
                if (d.Spec.track != null) { d.Follow(Step); continue; }
                var acceleration = new Vector2(0, d.Spec.gravity) + (d.Anchor - d.Position) * d.Spec.spring
                    - d.Velocity * d.Spec.damping;
                if (d == driven)
                {
                    d.Released = true;
                    acceleration += thrust;
                    if (pulse > 0 && --pulse == 0) driven = null;
                }
                d.Velocity = Limit(d.Velocity + acceleration * (float)Step);
                d.Position += d.Velocity * (float)Step;
            }
            for (int i = 0; i < Discs.Length; i++)
                for (int j = i + 1; j < Discs.Length; j++) Resolve(Discs[i], Discs[j]);
            foreach (var d in Discs)
            {
                Wall(ref d.Position.X, ref d.Velocity.X, min.X + d.Radius, max.X - d.Radius, d.Spec.bounce);
                Wall(ref d.Position.Y, ref d.Velocity.Y, min.Y + d.Radius, max.Y - d.Radius, d.Spec.bounce);
            }
            if (sensors.Length == 0) continue;
            float first = float.PositiveInfinity;
            foreach (var (zone, disc, lo, hi) in sensors)
            {
                if (!disc.Released) continue;
                float entry = Entry(disc.Previous, disc.Position, lo, hi);
                if (entry >= first) continue;
                Hit = zone;
                first = entry;
            }
            if (Hit != null)
            {
                foreach (var d in Discs)
                    if (!d.Held) d.Position = Vector2.Lerp(d.Previous, d.Position, first);
                return;
            }
        }
    }

    // Intersect the swept center with both axis slabs, including thin zones crossed in one step.
    static float Entry(Vector2 a, Vector2 b, Vector2 lo, Vector2 hi)
    {
        float start = 0, end = 1;
        bool Axis(float origin, float delta, float lower, float upper)
        {
            if (delta == 0) return origin >= lower && origin <= upper;
            float s = (lower - origin) / delta, t = (upper - origin) / delta;
            start = Math.Max(start, Math.Min(s, t));
            end = Math.Min(end, Math.Max(s, t));
            return start <= end;
        }
        return Axis(a.X, b.X - a.X, lo.X, hi.X) && Axis(a.Y, b.Y - a.Y, lo.Y, hi.Y)
            ? start : float.PositiveInfinity;
    }

    static void Wall(ref float p, ref float v, float lo, float hi, float bounce)
    {
        if ((p < lo && v < 0) || (p > hi && v > 0)) v = Math.Abs(v) < 23 ? 0 : -v * bounce;
        p = Math.Clamp(p, lo, hi);
    }

    static void Resolve(Disc a, Disc b)
    {
        if (a.Spec.track != null || b.Spec.track != null) return;
        var delta = b.Position - a.Position;
        float distance = delta.Length(), overlap = a.Radius + b.Radius - distance;
        if (overlap <= 0 || a.Held && b.Held) return;
        var normal = distance > .0001f ? delta / distance : Vector2.UnitX;
        float wa = a.Held ? 0 : b.Held ? 1 : .5f, wb = 1 - wa;
        a.Position -= normal * overlap * wa;
        b.Position += normal * overlap * wb;
        float approach = Vector2.Dot(b.Velocity - a.Velocity, normal);
        if (approach >= 0) return;
        var impulse = normal * ((1 + Math.Min(a.Spec.bounce, b.Spec.bounce)) * approach);
        a.Velocity += impulse * wa;
        b.Velocity -= impulse * wb;
    }
}
