using System.Drawing.Drawing2D;

namespace Piloto.Actions;

/// <summary>Place the visible glyphs, including accents and descenders, before scheduling pen strokes.</summary>
internal static class ButtonLabels
{
    internal static InkMark Center(InkMark label, Size canvas, RectangleF button)
    {
        using var family = new FontFamily("Segoe UI");
        using var format = new StringFormat(StringFormat.GenericTypographic);
        using var path = new GraphicsPath();
        float size = label.size;
        float width = Math.Max(1, button.Width - Math.Min(16, button.Width * .14f));
        float height = Math.Max(1, button.Height - Math.Min(10, button.Height * .22f));
        RectangleF bounds;
        for (int pass = 0; ; pass++)
        {
            path.Reset();
            path.AddString(label.text!, family, (int)FontStyle.Bold, size, PointF.Empty, format);
            if (path.PointCount == 0) return label;
            bounds = path.GetBounds();
            float fit = Math.Min(width / bounds.Width, height / bounds.Height);
            if (fit >= 1 || size <= 10 || pass == 3) break;
            size = Math.Max(10, size * fit);
        }
        // Prefer legible centered lines over squeezing a sentence into a single row.
        bool wrap = label.text!.Contains('\n') || size < Math.Min(16, label.size) || bounds.Width > width;
        bool trim = false;
        if (wrap)
        {
            format.Alignment = StringAlignment.Center;
            float low = 10, high = label.size;
            RectangleF Measure(float candidate)
            {
                path.Reset();
                path.AddString(label.text, family, (int)FontStyle.Bold, candidate,
                    new RectangleF(0, 0, width, trim ? height : 100000), format);
                return path.GetBounds();
            }
            for (int pass = 0; pass < 9; pass++)
            {
                float candidate = (low + high) * .5f;
                var measured = Measure(candidate);
                if (measured.Height <= height && measured.Width <= width) low = candidate;
                else high = candidate;
            }
            size = low;
            bounds = Measure(size);
            if (bounds.Height > height)
            {
                trim = true;
                format.Trimming = StringTrimming.EllipsisCharacter;
                bounds = Measure(size);
            }
        }
        float left = button.Left + (button.Width - bounds.Width) / 2 - bounds.Left;
        float top = button.Top + (button.Height - bounds.Height) / 2 - bounds.Top;
        return label with { x = Math.Clamp(left * 1000 / canvas.Width, 0, 1000),
            y = Math.Clamp(top * 1000 / canvas.Height, 0, 1000), size = size,
            w = wrap ? width * 1000 / canvas.Width : null, h = trim ? height * 1000 / canvas.Height : null };
    }

    // Preserve side-by-side captions and illustrated cards. Stack only distinct rows
    // on a compact button, using the actual outlines to center the whole block.
    static bool Stack(Size canvas, RectangleF box, InkMark[] marks, int[] rows, InkMark[] result)
    {
        if (rows.Length > 4 || box.Height > canvas.Height * .18f || box.Width < box.Height) return false;
        Array.Sort(rows, (a, b) => Nullable.Compare(marks[a].y, marks[b].y));
        for (int i = 1; i < rows.Length; i++)
            if ((marks[rows[i]].y - marks[rows[i - 1]].y) * canvas.Height / 1000f < 5) return false;

        float gap = Math.Clamp(box.Height * .10f, 4, 12);
        float room = box.Height - 8 - gap * (rows.Length - 1);
        if (room < rows.Length * 12) return false;
        float weight = rows.Sum(i => marks[i].size);
        float remaining = room - rows.Length * 12;
        var fitted = new List<(int Index, InkMark Mark, RectangleF Bounds)>();
        foreach (int i in rows)
        {
            float height = 12 + remaining * marks[i].size / weight;
            var band = new RectangleF(box.Left, box.Top, box.Width, height);
            var label = Center(marks[i], canvas, band);
            using var path = new GraphicsPath();
            label.Trace(path, canvas);
            var bounds = path.GetBounds();
            if (bounds.IsEmpty || bounds.Height > height || bounds.Width > box.Width) return false;
            fitted.Add((i, label, bounds));
        }
        float block = fitted.Sum(item => item.Bounds.Height) + gap * (rows.Length - 1);
        float y = box.Top + (box.Height - block) / 2;
        foreach (var (i, label, bounds) in fitted)
        {
            result[i] = label with { y = Math.Clamp(label.y!.Value + (y - bounds.Top) * 1000 / canvas.Height, 0, 1000) };
            y += bounds.Height + gap;
        }
        return true;
    }

    static bool Face(InkMark mark) => mark.action is "box" or "rect" or "fill" or "platter";
    static RectangleF Box(Size size, InkMark mark) => new(mark.x!.Value * size.Width / 1000,
        mark.y!.Value * size.Height / 1000, mark.w!.Value * size.Width / 1000, mark.h!.Value * size.Height / 1000);

    internal static List<InkMark> Compose(Size size, List<InkMark> previous, InkMark[] changes, bool addressed)
    {
        Dictionary<int, InkMark> replacements = [];
        var next = addressed ? InkTarget.Apply(previous, changes, replacements) : InkMark.Update(previous, changes);
        var retained = new HashSet<InkMark>(previous, ReferenceEqualityComparer.Instance);
        if (changes.Any(Face) && previous.Any(Face))
        {
            int Resolve(int index)
            {
                var mark = replacements.GetValueOrDefault(index, previous[index]);
                return next.FindIndex(m => ReferenceEquals(m, mark) || mark.id != null && mark.id == m.id);
            }
            Reflow(size, previous, size, next, Resolve);
        }
        // A caption can arrive later than its button. Leave unrelated manual edits intact.
        if (!changes.Any(m => m.action is "text" or "label")) return next;
        return [.. Layout(size, [.. next], retained: retained)];
    }

    // Only move captions that were visually centered on their old face. An intentionally
    // offset label, illustration or independent note must keep the user's placement.
    internal static void Reflow(Size source, IReadOnlyList<InkMark> before, Size canvas, List<InkMark> next,
        Func<int, int> resolve)
    {
        var doc = new InkDocument(source, [.. before]);
        var indices = Enumerable.Range(0, before.Count).ToArray();
        var labels = indices.Where(i => before[i].action is "text" or "label").ToArray();
        if (labels.Length == 0) return;
        var bounds = labels.ToDictionary(i => i, doc.Bounds);
        HashSet<int> used = [];
        List<(InkMark Face, InkMark[] Captions)> reorder = [];
        foreach (int f in indices.Where(i => Face(before[i])).OrderBy(i => before[i].w * before[i].h))
        {
            int current = resolve(f);
            if (current < 0 || !Face(next[current]) || ReferenceEquals(before[f], next[current])) continue;
            var old = Box(source, before[f]);
            if (old.Height > source.Height * .18f || old.Width < old.Height) continue;
            var candidates = labels.Where(i => !used.Contains(i) && old.Contains(bounds[i].Left + bounds[i].Width / 2,
                bounds[i].Top + bounds[i].Height / 2)).ToArray();
            if (candidates.Length is < 1 or > 4) continue;
            var block = candidates.Select(i => bounds[i]).Aggregate(RectangleF.Union);
            if (Math.Abs(block.Top + block.Height / 2 - old.Top - old.Height / 2) > 1.5f ||
                candidates.Any(i => Math.Abs(bounds[i].Left + bounds[i].Width / 2 - old.Left - old.Width / 2) > 1.5f))
                continue;
            var rows = candidates.Select(resolve).ToArray();
            if (rows.Any(i => i < 0 || next[i].action is not ("text" or "label"))) continue;
            var box = Box(canvas, next[current]);
            var marks = next.ToArray();
            if (rows.Length == 1) marks[rows[0]] = Center(marks[rows[0]], canvas, box);
            else if (!Stack(canvas, box, marks, rows, marks)) continue;
            foreach (int row in rows) next[row] = marks[row];
            used.UnionWith(candidates);
            if (rows.Any(i => i < current))
                reorder.Add((next[current], rows.Select(i => next[i]).ToArray()));
        }
        // Replacing a background normally appends it above the text. Put it immediately
        // below the first caption, after all indexes from the original batch have been used.
        foreach (var (face, captions) in reorder)
        {
            next.RemoveAt(next.FindIndex(m => ReferenceEquals(m, face)));
            next.Insert(next.FindIndex(m => captions.Any(c => ReferenceEquals(c, m))), face);
        }
    }

    // Preview arrives before hit targets. Use compact button backgrounds until the scene is complete.
    internal static InkMark[] Layout(Size canvas, InkMark[] marks, Interaction.Target[]? targets = null,
        HashSet<InkMark>? retained = null)
    {
        float sx = canvas.Width / 1000f, sy = canvas.Height / 1000f;
        var result = marks.ToArray();
        var labels = Enumerable.Range(0, marks.Length).Where(i => marks[i].action is "text" or "label").ToArray();
        if (labels.Length == 0) return result;
        var shapes = marks.Where(Face).Select(m => Box(canvas, m))
            .OrderBy(b => b.Width * b.Height).ToArray();
        bool Inside(RectangleF box, int i) => box.Contains(marks[i].x!.Value * sx, marks[i].y!.Value * sy);
        var used = new HashSet<int>();
        void Place(RectangleF box, string? id)
        {
            var candidates = labels.Where(i => Inside(box, i)).ToArray();
            if (candidates.Length == 0 && id != null)
                candidates = labels.Where(i => string.Equals(marks[i].text, id, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (retained != null && candidates.All(i => retained.Contains(marks[i]))) return;
            if (candidates.Length > 1)
            {
                if (!candidates.Any(used.Contains) && Stack(canvas, box, marks, candidates, result))
                    used.UnionWith(candidates);
                return;
            }
            if (candidates.Length == 0 || !used.Add(candidates[0])) return;
            int index = candidates[0];
            var label = marks[index];
            // A caption below an illustration belongs in the lower part of the card.
            if (label.y * sy > box.Top + box.Height * .62f && box.Height > label.size * 3 &&
                marks.Any(m => m.action is not ("text" or "label") && m.x * sx >= box.Left && m.x * sx < box.Right &&
                    m.y * sy > box.Top && m.y * sy < label.y * sy))
            {
                float band = Math.Min(box.Height, 2 * (box.Bottom - label.y!.Value * sy - label.size * .6f));
                band = Math.Clamp(band, Math.Min(label.size * 1.4f, box.Height), box.Height);
                box = new RectangleF(box.Left, box.Bottom - band, box.Width, band);
            }
            result[index] = Center(label, canvas, box);
        }
        if (targets == null)
        {
            foreach (var shape in shapes)
                if (shape.Height <= canvas.Height * .18f && shape.Width >= shape.Height)
                    Place(shape, null);
        }
        else foreach (var target in targets)
        {
            if (target.kind is "sketch" or "input" || target.drops != null || target.carry != null) continue;
            RectangleF hit = target.Bounds(canvas);
            // Prefer the painted border when the clickable area includes a little extra padding.
            var face = shapes.FirstOrDefault(s =>
            {
                var overlap = RectangleF.Intersect(s, hit);
                return overlap.Width >= .75f * Math.Max(hit.Width, s.Width) &&
                    overlap.Height >= .75f * Math.Max(hit.Height, s.Height);
            });
            Place(face.IsEmpty ? hit : face, target.id);
        }
        return result;
    }
}
