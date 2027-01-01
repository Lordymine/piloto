using System.Drawing.Drawing2D;
using System.Globalization;

namespace Piloto.Actions;

/// <summary>Visibility and pen location in the final layout, shared by board text and temporary labels.</summary>
internal static class InkWriting
{
    internal static CharacterRange[] Ranges(string text, int confirmed = 0)
    {
        var starts = StringInfo.ParseCombiningCharacters(text);
        var ranges = new List<CharacterRange>();
        for (int i = 0; i < starts.Length; i++)
        {
            int end = i + 1 < starts.Length ? starts[i + 1] : text.Length;
            if (end > confirmed && text[starts[i]] is not ('\n' or '\r'))
                ranges.Add(new CharacterRange(starts[i], end - starts[i]));
        }
        // Appending just a newline has no visible new glyph.
        return ranges.Count > 0 ? ranges.ToArray() : [new CharacterRange(starts[^1], text.Length - starts[^1])];
    }

    static bool RightToLeft(string text, int at) => text[at] is >= '\u0590' and <= '\u08ff' && char.IsLetter(text, at);

    /// <summary>Text remains stationary while the lifted pen crosses to the next baseline.</summary>
    internal sealed class Flow
    {
        readonly List<(int At, float Duration, PointF From, PointF To)> returns = [];
        readonly float total;

        internal Flow(Graphics g, string text, CharacterRange[] letters, RectangleF layout, Font font, StringFormat format)
        {
            total = letters.Length;
            if (letters.Length < 2) return;
            format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
            RectangleF prior = default;
            int previous = -1;
            // GDI+ measures up to 32 ranges per call. Cache only the line transitions.
            for (int offset = 0; offset < letters.Length; offset += 32)
            {
                format.SetMeasurableCharacterRanges(letters[offset..Math.Min(offset + 32, letters.Length)]);
                var regions = g.MeasureCharacterRanges(text, font, layout, format);
                try
                {
                    for (int i = 0; i < regions.Length; i++)
                    {
                        var box = regions[i].GetBounds(g);
                        if (box.IsEmpty) continue;
                        int current = offset + i;
                        if (previous >= 0 && box.Top > prior.Top + prior.Height * .5f)
                        {
                            var from = new PointF(RightToLeft(text, letters[previous].First) ? prior.Left : prior.Right,
                                prior.Top + prior.Height * .79f);
                            var to = new PointF(RightToLeft(text, letters[current].First) ? box.Right : box.Left,
                                box.Top + box.Height * .79f);
                            float duration = Math.Clamp(1.6f + Math.Abs(to.X - from.X) / 105f, 2, 6);
                            returns.Add((current, duration, from, to));
                            total += duration;
                        }
                        previous = current;
                        prior = box;
                    }
                }
                finally { foreach (var region in regions) region.Dispose(); }
                if (previous < offset) break;
            }
        }

        internal (float Glyph, PointF? Lift) At(float fraction)
        {
            float position = fraction * total;
            foreach (var jump in returns)
            {
                if (position < jump.At) break;
                if (position < jump.At + jump.Duration)
                {
                    float t = (position - jump.At) / jump.Duration;
                    return (jump.At, InkStroke.Between(jump.From, jump.To, t * t * (3 - 2 * t)));
                }
                position -= jump.Duration;
            }
            return (position, null);
        }
    }

    // Caller owns the graphics state and format. Restore the clip before drawing the pen.
    internal static PointF Clip(Graphics g, string text, CharacterRange[] letters, RectangleF layout,
        Font font, StringFormat format, float fraction, bool measureOnly = false, Flow? flow = null)
    {
        var (position, lift) = flow?.At(fraction) ?? (letters.Length * fraction, (PointF?)null);
        int index = Math.Min((int)position, letters.Length - 1);
        var current = letters[index];
        format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
        // Prefix regions follow the logical reading order even across wraps and bidirectional runs.
        format.SetMeasurableCharacterRanges(current.First == 0 ? [current] : [current, new CharacterRange(0, current.First)]);
        var regions = g.MeasureCharacterRanges(text, font, layout, format);
        using var glyph = regions[0];
        using var mask = regions.Length == 2 ? regions[1] : new Region(RectangleF.Empty);
        var box = glyph.GetBounds(g);
        bool rtl = RightToLeft(text, current.First);
        float part = Math.Clamp(position - index, 0, 1);
        float edge = rtl ? box.Right - box.Width * part : box.Left + box.Width * part;
        if (!measureOnly)
        {
            if (!box.IsEmpty && part > 0)
                mask.Union(new RectangleF(rtl ? edge : box.Left, box.Top, box.Width * part, box.Height));
            g.SetClip(mask, CombineMode.Intersect);
        }
        if (lift.HasValue) return lift.Value;
        if (!box.IsEmpty) return new PointF(edge, box.Top + box.Height * .79f);
        var prior = mask.GetBounds(g);
        return prior.IsEmpty ? layout.Location : new PointF(prior.Right, prior.Bottom);
    }
}
