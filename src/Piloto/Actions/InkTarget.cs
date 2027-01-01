using System.Globalization;

namespace Piloto.Actions;

/// <summary>A frame-specific address. Numeric references never expose a user's filename, text or object IDs.</summary>
internal readonly record struct InkTarget(int Number, int Revision)
{
    public override string ToString() => FormattableString.Invariant($"{Number}.{Revision}");

    internal static InkTarget? Parse(string text)
    {
        if (!text.StartsWith("add@", StringComparison.Ordinal)) return null;
        int colon = text.IndexOf(':');
        var parts = colon is > 4 and <= 25 ? text[4..colon].Split('.') : [];
        if (parts.Length != 2 || !Positive(parts[0], out int number) || !Positive(parts[1], out int revision))
            throw new InvalidDataException("Invalid drawing address. Observe the current screen again.");
        return new InkTarget(number, revision);
    }

    static bool Positive(string s, out int n) =>
        int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out n) && n > 0;

    // References always refer to the original snapshot, even after another object is erased in this batch.
    internal static List<InkMark> Apply(IReadOnlyList<InkMark> previous, InkMark[] changes,
        Dictionary<int, InkMark>? replacements = null)
    {
        HashSet<int> consumed = [];
        List<InkMark> additions = [];
        foreach (var mark in changes)
        {
            if (mark.id is { } id && id.StartsWith('#'))
            {
                if (!Positive(id[1..], out int index) || index > previous.Count || !consumed.Add(index - 1))
                    throw new InvalidDataException("Unknown or repeated drawing object. Observe the screen again.");
                if (mark.action == "erase") continue;
                var replacement = mark.Inherit(previous[index - 1]) with { id = previous[index - 1].id };
                additions.Add(replacement);
                if (replacements != null) replacements[index - 1] = replacement;
            }
            else additions.Add(mark);
        }
        return InkMark.Update(previous.Where((_, i) => !consumed.Contains(i)), additions);
    }

    internal static string Describe(List<InkMark> marks, Size size, Size offset)
    {
        var doc = new InkDocument(size, marks);
        int X(float value) => (int)Math.Round(value * 1000 / size.Width);
        int Y(float value) => (int)Math.Round(value * 1000 / size.Height);
        var objects = Enumerable.Range(0, Math.Min(32, marks.Count)).Select(i =>
        {
            var b = doc.Bounds(i);
            return FormattableString.Invariant($"#{i + 1} {marks[i].action} {X(b.X)},{Y(b.Y)},{X(b.Width)},{Y(b.Height)}");
        });
        return FormattableString.Invariant($"offset={X(offset.Width)},{Y(offset.Height)} count={marks.Count} ") +
            string.Join(" | ", objects) + (marks.Count > 32 ? " …" : "");
    }
}
