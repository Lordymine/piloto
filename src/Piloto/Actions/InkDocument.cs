using System.Drawing.Drawing2D;

namespace Piloto.Actions;

/// <summary>Vector selection and per-board history. Clipboard contents never leave this document.</summary>
internal sealed class InkDocument(Size size, List<InkMark> initial)
{
    readonly List<List<InkMark>> undo = [], redo = [];
    readonly HashSet<int> selected = [];
    List<InkMark> clipboard = [];
    internal List<InkMark> Marks { get; private set; } = initial;
    internal IReadOnlySet<int> Selected => selected;
    internal bool CanPaste => clipboard.Count > 0 && clipboard.Count + Marks.Count <= 128 &&
        clipboard.Concat(Marks).Sum(m => m.text?.Length ?? 0) <= 16000;
    internal bool CanUndo => undo.Count > 0;
    internal bool CanRedo => redo.Count > 0;

    internal RectangleF Bounds(int index)
    {
        using var path = new GraphicsPath();
        Marks[index].Trace(path, size);
        return Marks[index].Backed ? Marks[index].BackingBox(path.GetBounds()) : path.GetBounds();
    }

    internal int Hit(Point point)
    {
        for (int i = Marks.Count - 1; i >= 0; i--)
        {
            var mark = Marks[i];
            using var path = new GraphicsPath();
            mark.Trace(path, size);
            if (mark.Backed)
            {
                using var plate = LabelLayout.Rounded(mark.BackingBox(path.GetBounds()), (int)mark.radius);
                if (plate.IsVisible(point)) return i;
            }
            using var pen = new Pen(Color.Black, Math.Max(12, mark.width * (mark.tool == "pen2" ? 3 : 1) + 5));
            if (path.IsOutlineVisible(point, pen) ||
                (mark.fill != null || mark.action is "text" or "label" or "fill" or "platter") && path.IsVisible(point))
                return i;
        }
        return -1;
    }

    internal void Select(int index, bool toggle)
    {
        if (index < 0) { selected.Clear(); return; }
        if (!toggle && !selected.Contains(index)) selected.Clear();
        if (!selected.Add(index) && toggle) selected.Remove(index);
    }

    internal void SelectArea(Rectangle area)
    {
        selected.Clear();
        for (int i = 0; i < Marks.Count; i++)
            if (area.IntersectsWith(Rectangle.Ceiling(Bounds(i)))) selected.Add(i);
    }

    static InkMark Offset(InkMark mark, float dx, float dy) => mark with
    {
        x = mark.x + dx, y = mark.y + dy, x2 = mark.x2 + dx, y2 = mark.y2 + dy,
        points = mark.points?.Select(p => new float[] { p[0] + dx, p[1] + dy }).ToArray()
    };

    internal List<InkMark> Preview(Size delta)
    {
        float dx = delta.Width * 1000f / size.Width, dy = delta.Height * 1000f / size.Height;
        var result = Marks.Select((m, i) => selected.Contains(i) ? Offset(m, dx, dy) : m).ToList();
        return result.All(m => m.Valid()) ? result : Marks;
    }

    internal void Move(Size delta)
    {
        if (delta.IsEmpty || selected.Count == 0) return;
        var result = Preview(delta);
        if (result != Marks) Commit(result);
    }

    internal bool Scale(float factor)
    {
        if (Marks.Count == 0 || !(factor > 0)) return false;
        var indices = Enumerable.Range(0, Marks.Count).Where(i => selected.Count == 0 || selected.Contains(i)).ToArray();
        var box = indices.Select(Bounds).Aggregate(RectangleF.Union);
        float cx = (box.Left + box.Width / 2) * 1000 / size.Width;
        float cy = (box.Top + box.Height / 2) * 1000 / size.Height;
        float X(float v) => cx + (v - cx) * factor;
        float Y(float v) => cy + (v - cy) * factor;
        var result = Marks.ToList();
        foreach (int index in indices)
        {
            var m = Marks[index];
            result[index] = m with
            {
                x = m.x.HasValue ? X(m.x.Value) : null, y = m.y.HasValue ? Y(m.y.Value) : null,
                w = m.w * factor, h = m.h * factor,
                x2 = m.x2.HasValue ? X(m.x2.Value) : null, y2 = m.y2.HasValue ? Y(m.y2.Value) : null,
                points = m.points?.Select(p => new[] { X(p[0]), Y(p[1]) }).ToArray(),
                size = Math.Clamp(m.size * factor, 10, 120),
                width = Math.Clamp(m.width * factor, 1, 25), radius = Math.Clamp(m.radius * factor, 0, 200)
            };
            if (!result[index].Valid()) return false;
        }
        Commit(result);
        return true;
    }

    // Pin unselected ink too, otherwise proximity could immediately undo a manual split.
    internal void GroupSelection(bool separate)
    {
        if (selected.Count == 0) return;
        string common = Guid.NewGuid().ToString("N"), remaining = Guid.NewGuid().ToString("N");
        Commit(Marks.Select((m, i) => selected.Contains(i)
            ? m with { group = separate ? Guid.NewGuid().ToString("N") : common }
            : m.group == null ? m with { group = remaining } : m).ToList());
    }

    internal bool HasLabels => Marks.Where((_, i) => selected.Count == 0 || selected.Contains(i))
        .Any(m => m.action is "text" or "label");

    internal void SetBacking(string value)
    {
        var next = Marks.Select((m, i) => (selected.Count == 0 || selected.Contains(i)) && m.action is "text" or "label"
            ? m with { backing = value } : m).ToList();
        if (!Marks.SequenceEqual(next) && next.All(m => m.Valid())) Commit(next);
    }

    internal void Copy() => clipboard = Marks.Where((_, i) => selected.Contains(i)).ToList();

    internal void Paste()
    {
        if (!CanPaste) return;
        var added = clipboard.Select(m => Offset(m, 12, 18) with { id = null }).ToList();
        if (!added.All(m => m.Valid())) added = clipboard.Select(m => m with { id = null }).ToList();
        int start = Marks.Count;
        // Copies receive independent close handles even while overlapping the original.
        var groups = added.Select(m => m.group ?? "").Distinct().ToDictionary(key => key, _ => Guid.NewGuid().ToString("N"));
        string original = Guid.NewGuid().ToString("N");
        Commit([.. Marks.Select(m => m.group == null ? m with { group = original } : m),
            .. added.Select(m => m with { group = groups[m.group ?? ""] })]);
        selected.Clear();
        for (int i = start; i < Marks.Count; i++) selected.Add(i);
        clipboard = added;
    }

    internal void Delete()
    {
        if (selected.Count == 0) return;
        Commit(Marks.Where((_, i) => !selected.Contains(i)).ToList());
        selected.Clear();
    }

    internal void Append(InkMark mark)
    {
        if (Marks.Count >= 128 || !mark.Valid()) return;
        Commit([.. Marks, mark]);
        selected.Clear();
    }

    void Commit(List<InkMark> next)
    {
        undo.Add(Marks);
        if (undo.Count > 32) undo.RemoveAt(0);
        redo.Clear();
        Marks = next;
    }

    internal void Restore(bool forward)
    {
        var source = forward ? redo : undo;
        if (source.Count == 0) return;
        (forward ? undo : redo).Add(Marks);
        Marks = source[^1];
        source.RemoveAt(source.Count - 1);
        selected.Clear();
    }
}
