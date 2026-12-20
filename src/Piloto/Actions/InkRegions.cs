namespace Piloto.Actions;

/// <summary>Recover regions from completed desktop ink. Never infer groups on a partial stroke or a playable scene.</summary>
internal static class InkRegions
{
    internal static void Resolve(Size size, List<InkMark> marks)
    {
        if (marks.Count < 2 || marks.All(m => m.group != null)) return;
        var document = new InkDocument(size, marks);
        int[] indices = Enumerable.Range(0, marks.Count).ToArray();
        var bounds = indices.Select(document.Bounds).ToArray();
        var names = marks.Select(m => m.group).ToArray();
        var parent = indices.ToArray();
        int Root(int i)
        {
            while (parent[i] != i) i = parent[i];
            return i;
        }
        bool Caption(int i) => marks[i].action is "text" or "label";
        float Gap(int i, int j)
        {
            var a = bounds[i];
            var b = bounds[j];
            float dx = Math.Max(0, Math.Max(a.Left, b.Left) - Math.Min(a.Right, b.Right));
            float dy = Math.Max(0, Math.Max(a.Top, b.Top) - Math.Min(a.Bottom, b.Bottom));
            return MathF.Sqrt(dx * dx + dy * dy);
        }
        void Join(int i, int j)
        {
            i = Root(i);
            j = Root(j);
            if (i == j || names[i] != null && names[j] != null && names[i] != names[j]) return;
            parent[j] = i;
            names[i] ??= names[j];
        }

        float unit = Math.Min(size.Width, size.Height);
        // Connect neighboring strokes in distance order, including chains of boxes and arrows.
        var edges = new List<(float gap, int i, int j)>();
        for (int i = 0; i < marks.Count; i++)
            for (int j = 0; j < i; j++)
            {
                if (Caption(i) != Caption(j)) continue;
                float distance = Gap(i, j);
                if (distance <= Math.Max(20, unit * .06f)) edges.Add((distance, i, j));
            }
        edges.Sort();
        foreach (var edge in edges) Join(edge.i, edge.j);

        // A caption may span two pictures. Attach it only to the closest one.
        var shapes = indices.Where(i => !Caption(i)).ToArray();
        foreach (var labels in indices.Where(Caption).GroupBy(Root).ToArray())
        {
            var nearest = (from i in labels from j in shapes
                           where names[Root(i)] == null || names[Root(j)] == null || names[Root(i)] == names[Root(j)]
                           select (gap: Gap(i, j), i, j)).DefaultIfEmpty((gap: float.PositiveInfinity, i: 0, j: 0)).MinBy(pair => pair.gap);
            if (nearest.gap <= Math.Max(30, unit * .12f))
                Join(nearest.j, nearest.i);
        }

        // Freeze the inferred membership so moving two objects together never merges them.
        var taken = names.ToHashSet();
        int serial = 0;
        foreach (int i in indices)
        {
            if (marks[i].group != null) continue;
            int root = Root(i);
            if (names[root] == null)
            {
                string id;
                do { id = $"region-{++serial}"; } while (!taken.Add(id));
                names[root] = id;
            }
            marks[i] = marks[i] with { group = names[root] };
        }
    }
}
