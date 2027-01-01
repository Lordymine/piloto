namespace Piloto.Actions;

/// <summary>Time along a fixed path. A turn changes the pen speed without moving a vertex.</summary>
internal sealed class InkPacing
{
    readonly float start, span;
    readonly double[]? clock;
    internal double Length => clock?[^1] ?? span;

    internal InkPacing(PointF[] points, float[] distances, int first)
    {
        start = distances[first];
        span = distances[^1] - start;
        if (points.Length < 3 || span < 1) return;

        // Integrate local slowdown per physical pixel, not per input vertex. The cap bounds
        // both memory and work on very long paths. Include the incoming tangent of a continuation.
        int steps = Math.Clamp((int)Math.Ceiling(span / 3), 8, 4096);
        double spacing = (double)span / steps;
        const double reach = 32;
        SizeF prior = default;
        for (int i = 1; i < points.Length; i++)
        {
            float dx = points[i].X - points[i - 1].X, dy = points[i].Y - points[i - 1].Y;
            float norm = MathF.Sqrt(dx * dx + dy * dy);
            if (norm < .001f) continue;
            var direction = new SizeF(dx / norm, dy / norm);
            double bend = prior.IsEmpty ? 0 : 1 - Math.Clamp(prior.Width * direction.Width + prior.Height * direction.Height, -1f, 1f);
            prior = direction;
            if (i <= first || bend < .0001) continue;
            double vertex = distances[i - 1] - start;
            int left = Math.Max(0, (int)Math.Floor((vertex - reach) / spacing));
            int right = Math.Min(steps, (int)Math.Ceiling((vertex + reach) / spacing));
            clock ??= new double[steps + 1];
            for (int j = left; j < right; j++)
            {
                double u = ((j + .5) * spacing - vertex) / reach;
                double weight = Math.Max(0, 1 - u * u);
                clock[j + 1] = Math.Min(2.4, clock[j + 1] + 1.3 * bend * weight * weight);
            }
        }
        if (clock != null)
            for (int i = 1; i <= steps; i++) clock[i] = clock[i - 1] + spacing * (1 + clock[i]);
    }

    internal float Distance(float fraction)
    {
        if (clock == null || fraction is <= 0 or >= 1) return start + fraction * span;
        double t = fraction * Length;
        int index = Array.BinarySearch(clock, t);
        if (index < 0) index = ~index;
        double part = (t - clock[index - 1]) / (clock[index] - clock[index - 1]);
        return start + (float)(span * (index - 1 + part) / (clock.Length - 1));
    }
}
