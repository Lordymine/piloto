using System.Text.Json;

namespace Piloto.Actions;

/// <summary>Local strokes in pad pixels. Only an explicit submit exports shape samples.</summary>
internal sealed class Sketch(Size size)
{
    internal const int Limit = 32;
    readonly List<List<Point>> strokes = [];
    internal IReadOnlyList<List<Point>> Strokes => strokes;
    internal bool Drawing { get; private set; }

    internal void Begin(Point p)
    {
        if (Drawing || strokes.Count == Limit || !new Rectangle(Point.Empty, size).Contains(p)) return;
        Drawing = true;
        strokes.Add([p]);
    }

    internal void Move(Point p, bool finish = false)
    {
        if (!Drawing) return;
        var path = strokes[^1];
        var point = new Point(Math.Clamp(p.X, 0, size.Width - 1), Math.Clamp(p.Y, 0, size.Height - 1));
        if (point != path[^1])
        {
            if (path.Count >= 512) strokes[^1] = path = Simplify(path, 256);
            path.Add(point);
        }
        if (finish) Drawing = false;
    }

    internal void Undo(bool all = false)
    {
        Drawing = false;
        if (all) strokes.Clear();
        else if (strokes.Count > 0) strokes.RemoveAt(strokes.Count - 1);
    }

    // Keep endpoints and bends when reducing a long pen movement to a small model observation.
    static List<Point> Simplify(List<Point> input, int limit)
    {
        if (input.Count <= limit) return input;
        var path = input.ToList();
        while (path.Count > limit)
        {
            int remove = 1;
            double best = double.MaxValue;
            for (int i = 1; i < path.Count - 1; i++)
            {
                var a = path[i - 1];
                var b = path[i];
                var c = path[i + 1];
                var dx = (double)c.X - a.X;
                var dy = (double)c.Y - a.Y;
                var t = Math.Clamp(((b.X - a.X) * dx + (b.Y - a.Y) * dy) / Math.Max(1, dx * dx + dy * dy), 0, 1);
                double error = Math.Pow(b.X - a.X - t * dx, 2) + Math.Pow(b.Y - a.Y - t * dy, 2);
                if (error < best) { best = error; remove = i; }
            }
            path.RemoveAt(remove);
        }
        return path;
    }

    internal string Export(Rectangle bounds, Size board)
    {
        if (Drawing || strokes.Count == 0) throw new InvalidOperationException("Finish drawing before submitting.");
        int limit = Math.Min(96, 512 / strokes.Count);
        int X(int x) => (int)Math.Round(x * 1000d / board.Width);
        int Y(int y) => (int)Math.Round(y * 1000d / board.Height);
        var paths = strokes.Select(line => Simplify(line, limit)
            .Select(p => new[] { X(bounds.Left + p.X), Y(bounds.Top + p.Y) }));
        return " The user has finished drawing and submitted these strokes. The drawing turn is over. Use the following geometry to answer the original request now, even if the screenshot lacks the overlay. Do not prompt for submission again. Sketch data only (board coordinates 0-1000, [x,y] paths): " +
            JsonSerializer.Serialize(new { paths });
    }
}
