using System.Globalization;

namespace Piloto.Actions;

/// <summary>Local, text-only result. The model cannot define the actions for either control.</summary>
internal static class InteractionResult
{
    internal const string Again = "Outra rodada", Done = "Concluir";

    internal static Interaction Layout(string result, Size canvas, Rectangle work, Point center)
    {
        int width = Math.Min(work.Width - 24, Math.Clamp(work.Width / 3, 410, 640));
        int height = Math.Min(work.Height - 24, 330);
        if (width < 280 || height < 180) throw new InvalidDataException("Área pequena demais para mostrar o resultado.");
        int left = Math.Clamp(center.X - width / 2, work.Left + 12, work.Right - width - 12);
        int top = Math.Clamp(center.Y - height / 2, work.Top + 12, work.Bottom - height - 12);
        float X(int n) => 1000f * n / canvas.Width;
        float Y(int n) => 1000f * n / canvas.Height;
        var marks = new List<InkMark>();
        var targets = new List<Interaction.Target>();
        int controls = top + height - 55;
        int fontSize = Math.Clamp(width / 19, 18, 30);
        using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
        using var format = StringFormat.GenericTypographic;
        using var measure = new Bitmap(1, 1);
        using var g = Graphics.FromImage(measure);
        int spacing = (int)Math.Ceiling(font.GetHeight(g)) + 5;
        int limit = (height - 80) / spacing;
        var lines = new List<string>();
        bool Fits(string s) => g.MeasureString(s, font, 32767, format).Width <= width - 12;
        string line = "";
        foreach (var word in result.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length != 0 && !Fits(line + " " + word))
            {
                lines.Add(line);
                line = "";
            }
            if (lines.Count >= limit) break;
            if (line.Length != 0) line += " ";
            var chars = StringInfo.GetTextElementEnumerator(word);
            while (chars.MoveNext())
            {
                var next = chars.GetTextElement();
                if (line.Length != 0 && !Fits(line + next))
                {
                    lines.Add(line);
                    line = "";
                    if (lines.Count >= limit) break;
                }
                line += next;
            }
        }
        if (line.Length != 0) lines.Add(line);
        else if (lines.Count > 0)
        {
            var tail = lines[^1];
            while (tail.Length > 0 && !Fits(tail + "…"))
                tail = tail[..StringInfo.ParseCombiningCharacters(tail)[^1]];
            lines[^1] = tail + "…";
        }
        int start = controls - 28 - lines.Count * spacing;
        for (int i = 0; i < lines.Count; i++)
            marks.Add(new("text", text: lines[i], x: X(left), y: Y(start + i * spacing), size: fontSize,
                color: "#FFFFFF"));
        void Button(string id, int x, int w, string color)
        {
            int labelSize = Math.Clamp(w / 8, 15, 22);
            marks.Add(new("text", text: id, x: X(x + 6), y: Y(controls + 8), size: labelSize, color: color));
            targets.Add(new(id, (int)X(x), (int)Y(controls), Math.Max(1, (int)X(w)), Math.Max(1, (int)Y(46))));
        }
        Button(Again, left, width / 2, "#54D4FF");
        Button(Done, left + width * 56 / 100, width * 42 / 100, "#79EBB1");
        return new Interaction(ButtonLabels.Layout(canvas, [.. marks], [.. targets]), [.. targets]);
    }
}
