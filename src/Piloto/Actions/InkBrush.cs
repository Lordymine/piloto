using System.Drawing.Drawing2D;

namespace Piloto.Actions;

/// <summary>Stroke profiles shared by drawing playback and manual ink. Distances are in pixels.</summary>
internal static class InkBrush
{
    internal static readonly string[] Names = ["Caneta", "Marca-texto", "Pincel", "Lápis", "Caligrafia", "Néon", "Pontilhado"];

    internal static void Paint(Graphics g, InkMark mark, PointF[] points, int count, PointF tip, float partial)
    {
        // count includes all completed vertices. The last sample can be partway along a segment.
        var path = new PointF[count + (count < points.Length ? 1 : 0)];
        Array.Copy(points, path, count);
        if (count < points.Length) path[^1] = tip;
        if (path.Length < 2) return;
        var c = mark.Tint;
        float width = mark.width;
        if (mark.tool == "pen2")
        {
            using var marker = new Pen(Color.FromArgb(96, c), width * 2.8f) { LineJoin = LineJoin.Round };
            g.DrawLines(marker, path);
            return;
        }
        if (mark.tool == "pen7")
        {
            using var dots = new Pen(c, width) { DashStyle = DashStyle.Dot, DashCap = DashCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(dots, path);
            return;
        }
        if (mark.tool == "pen6")
        {
            for (int i = 4; i >= 1; i--)
            {
                using var glow = new Pen(Color.FromArgb(i == 1 ? 230 : 62, c), width * i)
                    { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawLines(glow, path);
            }
            using var light = new Pen(Color.White, width * .45f) { LineJoin = LineJoin.Round };
            g.DrawLines(light, path);
            return;
        }
        float Pressure(int i)
        {
            if (mark.pressure is { } input)
                return i == count ? input[i - 1] + partial * (input[i] - input[i - 1]) : input[i];
            return 1;
        }
        using var brush = new SolidBrush(Color.FromArgb(mark.tool == "pen4" ? 168 : 255, c));
        for (int i = 1; i < path.Length; i++)
        {
            var a = path[i - 1];
            var b = path[i];
            float dx = b.X - a.X, dy = b.Y - a.Y;
            float length = MathF.Sqrt(dx * dx + dy * dy);
            if (length < .001f) continue;
            float diameter = mark.tool switch
            {
                "pen5" => width * (.32f + 1.5f * Math.Abs((dy + dx) / (length * 1.414214f))),
                "pen3" => width * 1.65f,
                "pen4" => width * .65f,
                _ => width
            };
            float ra = Math.Max(.35f, diameter * Pressure(i - 1) / 2);
            float rb = Math.Max(.35f, diameter * Pressure(i) / 2);
            var u = new SizeF(-dy / length, dx / length);
            var left = new SizeF(u.Width * ra, u.Height * ra);
            var right = new SizeF(u.Width * rb, u.Height * rb);
            g.FillPolygon(brush, new PointF[] { a + left, b + right, b - right, a - left });
            g.FillEllipse(brush, a.X - ra, a.Y - ra, 2 * ra, 2 * ra);
            g.FillEllipse(brush, b.X - rb, b.Y - rb, 2 * rb, 2 * rb);
        }
    }
}
