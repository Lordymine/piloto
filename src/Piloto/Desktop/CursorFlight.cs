using System.Numerics;

namespace Piloto.Desktop;

/// <summary>Analytic, critically damped approach. Time is monotonic seconds, positions are desktop pixels.</summary>
internal sealed class CursorFlight
{
    Vector2 start, end;
    double began, duration;
    internal bool Moving => duration > 0;
    internal Vector2 Position { get; private set; }
    internal Vector2 Velocity { get; private set; }

    internal void Snap(Point point)
    {
        Position = end = new Vector2(point.X, point.Y);
        Velocity = Vector2.Zero;
        duration = 0;
    }

    internal void Aim(Point point, double now, float scale, bool reduced)
    {
        if (reduced) { Snap(point); return; }
        if (point.X == end.X && point.Y == end.Y) return;
        Sample(now);
        start = Position;
        end = new Vector2(point.X, point.Y);
        float distance = Vector2.Distance(start, end) / scale;
        if (distance < 2) { Snap(point); return; }
        began = now;
        duration = Math.Clamp(.072 + .004 * Math.Sqrt(distance), .08, .245);
        Velocity = Vector2.Zero;
    }

    internal void Sample(double now)
    {
        if (!Moving) return;
        double u = Math.Clamp((now - began) / duration, 0, 1);
        if (u >= 1)
        {
            Position = end;
            Velocity = Vector2.Zero;
            duration = 0;
            return;
        }
        // Normalize the spring response to reach the target on a finite deadline.
        const double rate = 7;
        double decay = Math.Exp(-rate * u);
        double norm = 1 - (1 + rate) * Math.Exp(-rate);
        Position = Vector2.Lerp(start, end, (float)((1 - (1 + rate * u) * decay) / norm));
        Velocity = (end - start) * (float)(rate * rate * u * decay / (duration * norm));
    }
}
