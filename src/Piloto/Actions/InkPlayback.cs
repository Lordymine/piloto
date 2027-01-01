using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Piloto.Actions;

/// <summary>One stroke sampled by distance in physical pixels. Finished marks use the original renderer.</summary>
internal sealed class InkStroke
{
    internal readonly InkMark Mark;
    readonly PointF[] points;
    readonly float[] distances;
    readonly InkPacing? pacing;
    readonly CharacterRange[]? letters;
    InkWriting.Flow? flow;
    RectangleF? background;
    readonly bool continuing;
    internal readonly double Seconds;
    readonly Size canvas, offset;
    readonly int first;
    readonly float angle;
    internal static void Rotate(Graphics g, Size canvas, float angle)
    {
        if (angle == 0) return;
        g.TranslateTransform(canvas.Width / 2f, canvas.Height / 2f);
        g.RotateTransform(angle);
        g.TranslateTransform(-canvas.Width / 2f, -canvas.Height / 2f);
    }

    PointF Desktop(PointF local)
    {
        if (angle == 0) return local + offset;
        var (sin, cos) = MathF.SinCos(angle * MathF.PI / 180);
        float x = local.X - canvas.Width / 2f, y = local.Y - canvas.Height / 2f;
        return new PointF(x * cos - y * sin + canvas.Width / 2f, x * sin + y * cos + canvas.Height / 2f) + offset;
    }

    internal PointF Start => Desktop(points[first]);
    internal void MeasureStart(Graphics g)
    {
        if (letters != null) points[0] = Write(g, canvas, 0, true);
    }

    internal InkStroke(InkMark mark, Size bounds, Size offset = default, int confirmed = 0, float angle = 0)
    {
        canvas = bounds;
        this.offset = offset;
        this.angle = angle;
        Mark = mark;
        if (mark.action is "text" or "label")
        {
            continuing = confirmed > 0;
            string text = mark.text!;
            letters = InkWriting.Ranges(text, confirmed);
            Seconds = Math.Clamp(.15 + letters.Length * .045, .32, 3.5) / (mark.speed ?? 1);
            points = [new PointF(mark.x!.Value * bounds.Width / 1000, mark.y!.Value * bounds.Height / 1000 + mark.size)];
            distances = [0];
            return;
        }
        using var path = new GraphicsPath();
        mark.Trace(path, bounds);
        path.Flatten(null, .35f);
        var samples = path.PointCount == 0 ? [PointF.Empty] : path.PathPoints;
        points = path.PointCount > 0 && (path.PathTypes[^1] & (byte)PathPointType.CloseSubpath) != 0
            ? [.. samples, samples[0]] : samples;
        distances = new float[points.Length];
        for (int i = 1; i < points.Length; i++)
        {
            var d = PointF.Subtract(points[i], new SizeF(points[i - 1]));
            distances[i] = distances[i - 1] + MathF.Sqrt(d.X * d.X + d.Y * d.Y);
        }
        if (mark.action == "polyline" && confirmed > 1 && points.Length == mark.points!.Length)
            first = confirmed - 1;
        pacing = new InkPacing(points, distances, first);
        Seconds = Math.Clamp(.16 + pacing.Length / 1050, .32, 2.5) / (mark.speed ?? 1);
    }

    internal PointF End(Graphics g) => Desktop(letters == null ? points[^1] : Write(g, canvas, 1, true));

    // Sprite artwork uses its own scale and clip. Restore desktop coordinates for the pen.
    internal PointF Paint(Graphics g, float? progress = null)
    {
        var saved = g.Save();
        g.TranslateTransform(offset.Width, offset.Height);
        Rotate(g, canvas, angle);
        g.SetClip(new Rectangle(Point.Empty, canvas));
        PointF tip;
        if (progress is float fraction) tip = Draw(g, canvas, fraction);
        else
        {
            Mark.Paint(g, canvas);
            tip = letters == null ? points[^1] : Write(g, canvas, 1, true);
        }
        g.Restore(saved);
        return Desktop(tip);
    }

    PointF Draw(Graphics g, Size size, float fraction)
    {
        if (letters != null) return Write(g, size, fraction);
        float end = pacing!.Distance(fraction);
        int i = first + 1;
        while (i < points.Length && distances[i] <= end) i++;
        PointF tip = points[i - 1];
        if (i < points.Length)
            tip = Between(tip, points[i], (end - distances[i - 1]) / (distances[i] - distances[i - 1]));
        if (Mark.tool != null || Mark.pressure != null)
        {
            InkBrush.Paint(g, Mark, points, i, tip, i < points.Length ?
                (end - distances[i - 1]) / (distances[i] - distances[i - 1]) : 1);
            return tip;
        }
        using var path = new GraphicsPath();
        if (i > 1) path.AddLines(points[..i]);
        path.AddLine(points[i - 1], tip);
        using var edge = new Pen(Color.FromArgb(150, Color.Black), Mark.width + 2) { LineJoin = LineJoin.Round };
        using var pen = new Pen(Mark.Tint, Mark.width)
            { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawPath(edge, path);
        g.DrawPath(pen, path);
        return tip;
    }

    PointF Write(Graphics g, Size size, float fraction, bool measureOnly = false)
    {
        string text = Mark.text!;
        using var font = new Font("Segoe UI", Mark.size, FontStyle.Bold, GraphicsUnit.Pixel);
        using var format = new StringFormat(StringFormat.GenericTypographic);
        var layout = Mark.TextLayout(size, format);
        flow ??= new InkWriting.Flow(g, text, letters!, layout, font, format);
        if (!measureOnly && Mark.Backed)
        {
            if (background == null)
            {
                using var path = new GraphicsPath();
                Mark.Trace(path, size);
                background = path.GetBounds();
            }
            Mark.PaintBacking(g, background.Value, continuing ? 1 : fraction * 6);
        }
        var tip = InkWriting.Clip(g, text, letters!, layout, font, format, fraction, measureOnly, flow);
        if (!measureOnly) Mark.Paint(g, size, includeBacking: false);
        return tip;
    }

    internal static PointF Between(PointF a, PointF b, float t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
}

/// <summary>Forward-only clock with a cached prefix and a transient pen layer.</summary>
internal sealed class InkPlayback : IDisposable
{
    readonly InkStroke[] strokes;
    // Retain unchanged marks at their original depth, even above a stroke still in progress.
    // Earlier text stays on its own layer until the pen reaches that particular extension.
    readonly List<(int After, InkMark Mark, bool Prefix)> layers = [];

    internal static bool SameArtwork(InkMark a, InkMark b)
    {
        if (ReferenceEquals(a, b)) return true;
        if ((a with { id = b.id, group = b.group, speed = b.speed, points = b.points, pressure = b.pressure }) != b ||
            !a.pressure.AsSpan().SequenceEqual(b.pressure) || a.points?.Length != b.points?.Length) return false;
        if (a.points != null)
            for (int i = 0; i < a.points.Length; i++)
                if (!a.points[i].AsSpan().SequenceEqual(b.points![i])) return false;
        return true;
    }
    readonly Bitmap settled, frame;
    readonly double scale;
    readonly double[] lifts;
    int index;
    double elapsed;
    PointF last;
    readonly float arrival;
    readonly bool stream;
    internal readonly record struct Cursor(PointF Position, float Opacity);
    internal Cursor? Tail { get; private set; }
    internal int RetainedCount => layers.Count(item => !item.Prefix);
    internal double Duration { get; }
    internal PointF Tip { get; private set; }
    internal bool Finished => index == strokes.Length;

    internal InkPlayback(Size size, IReadOnlyList<InkMark> marks, int keep, Rectangle[]? targets = null,
        MotionWorld? world = null, IReadOnlyList<InkMark>? previous = null,
        bool stream = false, Cursor? incoming = null)
    {
        this.stream = stream;
        last = incoming?.Position ?? default;
        arrival = incoming?.Opacity ?? 0;
        var remaining = previous?.ToList();
        var changed = new List<InkStroke>();
        foreach (var mark in marks.Skip(keep))
        {
            int match = remaining?.FindIndex(old => SameArtwork(old, mark)) ?? -1;
            if (match >= 0)
            {
                layers.Add((changed.Count, mark, false));
                remaining!.RemoveAt(match);
                continue;
            }
            int confirmed = 0;
            if (remaining != null && mark.action is "text" or "label")
            {
                int prior = remaining.FindIndex(old => old.id == mark.id && old.text is { Length: > 0 } prefix &&
                    mark.text!.Length > prefix.Length && mark.text.StartsWith(prefix, StringComparison.Ordinal) &&
                    SameArtwork(old, mark with { text = prefix }));
                if (prior >= 0)
                {
                    confirmed = remaining[prior].text!.Length;
                    layers.Add((changed.Count, remaining[prior], true));
                    remaining.RemoveAt(prior);
                }
            }
            if (remaining != null && mark.action == "polyline")
            {
                int prior = remaining.FindIndex(old => old.action == "polyline" && old.id == mark.id &&
                    old.points!.Length < mark.points!.Length &&
                    SameArtwork(old, mark with { points = mark.points[..old.points.Length],
                        pressure = mark.pressure?[..old.points.Length] }));
                if (prior >= 0)
                {
                    confirmed = remaining[prior].points!.Length;
                    layers.Add((changed.Count, remaining[prior], true));
                    remaining.RemoveAt(prior);
                }
            }
            changed.Add(new InkStroke(mark, size, confirmed: confirmed));
        }
        IEnumerable<InkStroke> sequence = changed;
        if (world != null)
            sequence = sequence.Concat(world.Discs.SelectMany(d => d.Spec.marks.Select(m =>
                new InkStroke(m, new Size(d.Spec.size, d.Spec.size), d.Offset, angle: d.Angle))));
        strokes = sequence.ToArray();
        settled = InkMark.Render(size, marks.Take(keep).Concat(layers.Where(r => !r.Prefix && r.After == 0).Select(r => r.Mark)));
        lifts = new double[strokes.Length];
        using (var measure = Graphics.FromImage(settled))
        {
            for (int i = incoming.HasValue ? 0 : 1; i < strokes.Length; i++)
            {
                var from = i == 0 ? last : strokes[i - 1].End(measure);
                strokes[i].MeasureStart(measure);
                var to = strokes[i].Start;
                var distance = double.Hypot(to.X - from.X, to.Y - from.Y);
                if (i == 0 && distance < 1) continue;
                lifts[i] = Math.Clamp(.065 + distance / 3200, .075, .42);
            }
        }
        double raw = strokes.Sum(s => s.Seconds) + lifts.Sum();
        Duration = Math.Min(15, raw);
        scale = raw > 0 ? raw / Duration : 1;
        if (targets != null)
        {
            // A virtually transparent pixel reserves just the controls during a turn.
            using var g = Graphics.FromImage(settled);
            using var hit = new SolidBrush(Color.FromArgb(1, Color.Black));
            foreach (var target in targets) g.FillRectangle(hit, target);
        }
        frame = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
    }

    // Returned bitmaps belong to this playback and are reused on the next call.
    internal Bitmap At(double seconds)
    {
        double now = seconds * scale;
        while (!Finished)
        {
            var stroke = strokes[index];
            double start = elapsed + lifts[index];
            if (seconds < Duration && now < start + stroke.Seconds)
            {
                using var g = Graphics.FromImage(frame);
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImageUnscaled(settled, 0, 0);
                g.CompositingMode = CompositingMode.SourceOver;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float t = (float)Math.Clamp((now - start) / stroke.Seconds, 0, 1);
                if (now < start && lifts[index] > 0)
                {
                    float u = (float)Math.Clamp((now - elapsed) / lifts[index], 0, 1);
                    Tip = InkStroke.Between(last, stroke.Start, u * u * (3 - 2 * u));
                }
                else Tip = stroke.Paint(g, t * (.65f + t * (1.05f - .7f * t)));
                foreach (var item in layers)
                    if (item.After > index || item.Prefix && item.After == index && now < start)
                        item.Mark.Paint(g, frame.Size);
                float opacity = (float)Math.Clamp(Math.Min(arrival + seconds / .085,
                    stream ? 1 : (Duration - seconds) / .12), 0, 1);
                PenTip(g, Tip, stroke.Mark.Tint, opacity);
                return frame;
            }
            using (var g = Graphics.FromImage(settled))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                last = stroke.Paint(g);
                foreach (var item in layers)
                    if (!item.Prefix && item.After == index + 1) item.Mark.Paint(g, settled.Size);
            }
            elapsed = start + stroke.Seconds;
            index++;
        }
        if (stream && strokes.Length != 0) return Rest(1);
        return settled;
    }

    // The last cursor is transient. Never burn it into retained ink or saved artwork.
    internal const int HoldMs = 340;
    internal static float FadeAfter(double milliseconds) => (float)Math.Clamp(1 - (milliseconds - HoldMs) / 160, 0, 1);

    internal Bitmap Rest(float opacity)
    {
        if (opacity <= 0)
        {
            Tail = null;
            return settled;
        }
        Tip = last;
        Tail = new(last, opacity);
        using var g = Graphics.FromImage(frame);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImageUnscaled(settled, 0, 0);
        g.CompositingMode = CompositingMode.SourceOver;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        PenTip(g, last, strokes[^1].Mark.Tint, opacity);
        return frame;
    }

    internal static void PenTip(Graphics g, PointF tip, Color tint, float opacity, bool? below = null)
    {
        if (opacity <= 0) return;
        Color Fade(Color c) => Color.FromArgb((int)(c.A * opacity), c);
        using var shaft = new SolidBrush(Fade(Color.WhiteSmoke));
        g.TranslateTransform(tip.X, tip.Y);
        g.RotateTransform((below ?? tip.Y < 40) ? 138 : 42);
        using var halo = new SolidBrush(Fade(Color.FromArgb(65, tint)));
        g.FillEllipse(halo, -9, -9, 18, 18);
        using var body = LabelLayout.Rounded(new Rectangle(-5, -36, 10, 29), 4);
        using var rim = new Pen(Fade(Color.FromArgb(222, 21, 25, 35)), 2);
        using var color = new SolidBrush(Fade(tint));
        PointF[] point = [new(-5, -9), new(5, -9), new(0, 0)];
        g.FillPath(shaft, body);
        g.DrawPath(rim, body);
        g.FillPolygon(color, point);
        g.DrawPolygon(rim, point);
        g.FillRectangle(color, -4, -28, 8, 4);
        g.FillEllipse(color, -2, -2, 4, 4);
    }

    public void Dispose() { settled.Dispose(); frame.Dispose(); }
}
