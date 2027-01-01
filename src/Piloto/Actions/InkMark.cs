using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text.Json;

namespace Piloto.Actions;

/// <summary>Declarative desktop ink. No paths, URLs or executable commands are evaluated.</summary>
internal sealed record InkMark(string action, string? id = null, string? text = null, float? x = null, float? y = null,
    float? w = null, float? h = null, float? x2 = null, float? y2 = null, float[][]? points = null,
    string? color = null, float width = 3, float size = 24, float start = 0, float sweep = 180, string? fill = null, float radius = 14,
    string? tool = null, float[]? pressure = null, float? speed = null, string? group = null, string? backing = null)
{
    internal static InkMark[]? Parse(string text)
    {
        int offset = InkTarget.Parse(text) != null ? text.IndexOf(':') + 1 : text.StartsWith("draw:", StringComparison.Ordinal) ? 5 :
            text.StartsWith("add:", StringComparison.Ordinal) ? 4 : 0;
        if (offset == 0) return null;
        try
        {
            var marks = JsonSerializer.Deserialize<InkMark[]>(text[offset..]);
            if (marks is not { Length: >= 1 and <= 64 } || marks.Any(m => m == null || !m.Valid()))
                throw new InvalidDataException("Invalid drawing. Check shapes, text, colors and 0-1000 coordinates.");
            return marks;
        }
        catch (JsonException e) { throw new InvalidDataException("Invalid drawing JSON.", e); }
    }

    static bool Coordinate(float? n) => n is >= 0 and <= 1000;

    static bool ValidColor(string? value) => value == null || value.Length == 7 && value[0] == '#' &&
        int.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _);

    internal bool Valid()
    {
        if (backing != null && (action is not ("text" or "label") ||
            backing is not ("system" or "off") && !ValidColor(backing))) return false;
        if (group != null && (group.Length > 64 || string.IsNullOrWhiteSpace(group) || group.Any(char.IsControl))) return false;
        if (speed is not (null or >= .25f and <= 4) || id is { Length: 0 or > 64 } || width is < 1 or > 25 || size is < 10 or > 120 ||
            radius is < 0 or > 200 || !ValidColor(color) || !ValidColor(fill)) return false;
        if (tool is not (null or "pen" or "pen2" or "pen3" or "pen4" or "pen5" or "pen6" or "pen7") ||
            (tool != null || pressure != null) && action != "polyline" ||
            pressure != null && (pressure.Length != points?.Length || pressure.Any(p => !(p is >= 0 and <= 1)))) return false;
        if (action == "erase") return id != null;
        if (action == "polyline") return points is { Length: >= 2 and <= 256 } &&
            points.All(p => p is { Length: 2 } && Coordinate(p[0]) && Coordinate(p[1]));
        if (!Coordinate(x) || !Coordinate(y)) return false;
        return action switch
        {
            "text" or "label" => !string.IsNullOrWhiteSpace(text),
            "line" or "arrow" => Coordinate(x2) && Coordinate(y2) && (x != x2 || y != y2),
            "box" or "rect" or "fill" or "platter" or "ellipse" or "arc" => w > 0 && h > 0 && x + w <= 1000 && y + h <= 1000 &&
                start is >= -360 and <= 360 && sweep is >= -360 and <= 360,
            _ => false
        };
    }

    internal InkMark Inherit(InkMark? previous)
    {
        if (previous == null) return this;
        return this with { group = group ?? previous.group,
            backing = action is "text" or "label" ? backing ?? previous.backing : null };
    }

    internal static List<InkMark> Update(IEnumerable<InkMark> previous, IEnumerable<InkMark> changes)
    {
        var next = previous.ToList();
        foreach (var mark in changes)
        {
            var old = mark.id == null ? null : next.Find(m => m.id == mark.id);
            if (mark.id != null) next.RemoveAll(m => m.id == mark.id);
            if (mark.action != "erase") next.Add(mark.Inherit(old));
        }
        if (next.Count > 128 || next.Sum(m => m.text?.Length ?? 0) > 16000) throw new InvalidDataException("Clear some ink first.");
        return next;
    }

    internal static Bitmap Render(Size bounds, IEnumerable<InkMark> marks)
    {
        var frame = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppPArgb);
        try
        {
            using var g = Graphics.FromImage(frame);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var mark in marks) mark.Paint(g, bounds);
            return frame;
        }
        catch { frame.Dispose(); throw; }
    }

    internal bool Backed => backing is not (null or "off");
    Color Background => backing == "system" ? (Piloto.Bar.BarStyle.EffectiveDark ? Ui.Tokens.Dark : Ui.Tokens.Light).Surface
        : ColorTranslator.FromHtml(backing!);
    internal Color Tint
    {
        get
        {
            var ink = color != null ? ColorTranslator.FromHtml(color) : Color.WhiteSmoke;
            if (!Backed) return ink;
            var plate = Background;
            if (Ui.Tokens.Contrast(ink, plate) >= 4.5) return ink;
            return Ui.Tokens.Contrast(Color.Black, plate) > Ui.Tokens.Contrast(Color.White, plate)
                ? Color.Black : Color.White;
        }
    }

    internal Rectangle BackingBox(RectangleF glyphs)
    {
        var box = Rectangle.Ceiling(glyphs);
        box.Inflate((int)Math.Clamp(size * .48f, 7, 22), (int)Math.Clamp(size * .34f, 5, 16));
        return box;
    }

    internal void PaintBacking(Graphics g, RectangleF glyphs, float opacity)
    {
        if (!Backed || glyphs.IsEmpty || opacity <= 0) return;
        using var plate = LabelLayout.Rounded(BackingBox(glyphs), (int)radius);
        using var brush = new SolidBrush(Color.FromArgb((int)(235 * Math.Min(1, opacity)), Background));
        g.FillPath(brush, plate);
    }

    internal RectangleF TextLayout(Size bounds, StringFormat format)
    {
        float left = x!.Value * bounds.Width / 1000, top = y!.Value * bounds.Height / 1000;
        float available = Math.Max(1, bounds.Width - left);
        if (w is > 0 and <= 1000)
        {
            available = Math.Max(1, w.Value * bounds.Width / 1000);
            format.Alignment = StringAlignment.Center;
            if (h is > 0 and <= 1000)
            {
                format.Trimming = StringTrimming.EllipsisCharacter;
                return new RectangleF(left, top, available, Math.Max(1, h.Value * bounds.Height / 1000));
            }
        }
        return new RectangleF(left, top, available, Math.Max(1, bounds.Height - top));
    }

    internal void Trace(GraphicsPath path, Size bounds)
    {
        float sx = bounds.Width / 1000f, sy = bounds.Height / 1000f;
        var origin = new PointF((x ?? 0) * sx, (y ?? 0) * sy);
        var end = new PointF((x2 ?? 0) * sx, (y2 ?? 0) * sy);
        var box = new RectangleF(origin.X, origin.Y, Math.Max(1, (w ?? 0) * sx), Math.Max(1, (h ?? 0) * sy));
        switch (action)
        {
            case "text":
            case "label":
                using (var font = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    using var format = new StringFormat(StringFormat.GenericTypographic);
                    path.AddString(text!, font.FontFamily, (int)font.Style, size, TextLayout(bounds, format), format);
                }
                return;
            case "arrow":
            case "line": path.AddLine(origin, end); break;
            case "platter":
                using (var shape = LabelLayout.Rounded(Rectangle.Round(box), (int)radius)) path.AddPath(shape, false);
                break;
            case "fill":
            case "rect":
            case "box": path.AddRectangle(box); break;
            case "ellipse": path.AddEllipse(box); break;
            case "arc": path.AddArc(box, start, sweep); break;
            case "polyline": path.AddLines(points!.Select(p => new PointF(p[0]*sx, p[1]*sy)).ToArray()); break;
            default: return;
        }
    }

    internal void Paint(Graphics g, Size bounds, bool includeBacking = true)
    {
        using var path = new GraphicsPath();
        Trace(path, bounds);
        if (tool != null || pressure != null)
        {
            var samples = path.PathPoints;
            InkBrush.Paint(g, this, samples, samples.Length, samples[^1], 1);
            return;
        }
        var tint = Tint;
        using var pen = new Pen(tint, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var shadow = new Pen(Color.FromArgb(165, Color.Black), width + 2) { LineJoin = LineJoin.Round };
        if (action is "text" or "label")
        {
            if (Backed && includeBacking) PaintBacking(g, path.GetBounds(), 1);
            using var brush = new SolidBrush(tint);
            shadow.Width = Backed ? 1 : 3;
            g.DrawPath(shadow, path);
            g.FillPath(brush, path);
            return;
        }
        if (action == "arrow")
        {
            using var cap = new AdjustableArrowCap(4, 5);
            pen.CustomEndCap = cap;
        }
        if (action is "platter" or "fill" || fill != null && action is "box" or "rect" or "ellipse")
        {
            var background = fill != null ? ColorTranslator.FromHtml(fill) : tint;
            using var brush = new SolidBrush(Color.FromArgb(action == "platter" ? 190 : 255, background));
            g.FillPath(brush, path);
            if (action is "platter" or "fill") return;
        }
        g.DrawPath(shadow, path);
        g.DrawPath(pen, path);
    }
}
