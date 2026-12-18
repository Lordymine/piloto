// Formatted replies in the bar. A small Markdown subset — paragraphs, headings, bullet
// and numbered lists, quotes, rules, fenced code blocks, and inline bold, italic, code and links — laid out and painted
// by this control. No HTML and no embedded browser: the text is model output (possibly influenced by the screen), so it
// is only drawn; a link opens only when the user clicks it, only for http(s), and its address is shown first.
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Text.RegularExpressions;
using Piloto.Actions;
using Piloto.Infrastructure;
using Piloto.Ui;
namespace Piloto.Bar;

/// <summary>
/// Formatted replies in the bar: lays out and paints the Markdown subset of <c>Markdown</c>. No HTML and no
/// embedded browser: the text is model output (possibly influenced by the screen), so it is only drawn; a link opens only on
/// a user click, only for http(s), and the address appears first in the tooltip.
/// </summary>
internal sealed class MarkdownView : Panel
{
    sealed record Piece(Rectangle Bounds, string Text, Font Font, Color Color, bool CodeBack, string? Link, bool RightToLeft);
    sealed record Back(Rectangle Bounds, bool Quote);
    BarStyle theme;
    string source = "";
    Markdown.Block[] blocks = [];
    readonly List<Piece> pieces = [];
    readonly List<Back> backs = [];
    readonly List<Rectangle> rules = [];
    readonly Dictionary<(bool, bool, bool, bool, float), Font> fonts = [];
    int laidWidth = -1, contentHeight;
    string? hover;
    readonly ToolTip tip = new();
    /// <summary>Opens an already checked link; the tests swap the opener, the app opens the default browser (errors ignored).</summary>
    internal static Action<string> Opener = url =>
        { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); } catch (Exception) { } };

    /// <summary>Creates the view with the theme, the Copy menu and the dark scroll bar in dark mode.</summary>
    internal MarkdownView(BarStyle style)
    {
        theme = style;
        AutoScroll = true;
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.UserPaint, true);
        AccessibleRole = AccessibleRole.StaticText;
        var menu = new ContextMenuStrip();
        menu.Items.Add(I18n.Tr("Copy"), null, (_, _) => Copy());
        ContextMenuStrip = menu;
        BackColor = theme.Surface; ForeColor = theme.Ink;
        // Dark scroll bar in dark mode.
        theme.Scrollbars(this);
    }
    /// <summary>Changes the theme and repaints.</summary>
    internal void SetTheme(BarStyle style) { theme = style; BackColor = style.Surface; ForeColor = style.Ink; Invalidate(); }
    /// <summary>The parsed blocks of the current text.</summary>
    internal Markdown.Block[] Blocks => blocks;
    /// <summary>The current text without marks (what Copy puts on the clipboard).</summary>
    internal string PlainText => Markdown.Plain(blocks);
    /// <summary>The links laid out in the current view: text and address (tests and accessibility).</summary>
    internal (string Text, string Url)[] Links => pieces.Where(p => p.Link != null).GroupBy(p => p.Link!)
        .Select(g => (string.Join(" ", g.Select(p => p.Text)).Trim(), g.Key)).ToArray();
    /// <summary>The vertical scroll bar is visible (the text does not fit).</summary>
    internal bool Scrolling => VerticalScroll.Visible;
    /// <summary>The Markdown text shown; assigning parses it, updates the accessible description, lays out again and repaints.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    // Control.Text accepts null (WinForms passes it); the view keeps "" instead ([AllowNull] in place of a pragma).
    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string Text
    {
        get => source;
        set
        {
            value ??= "";
            if (value == source) return;
            source = value;
            blocks = Markdown.Parse(value);
            AccessibleDescription = PlainText;
            laidWidth = -1;
            Relayout();
            Invalidate();
        }
    }
    /// <summary>Copies the text without marks to the clipboard (clipboard failures are ignored).</summary>
    internal void Copy()
    {
        var plain = PlainText;
        if (plain.Length > 0) try { Clipboard.SetText(plain); } catch (System.Runtime.InteropServices.ExternalException) { }
    }
    /// <summary>Scrolls to the end when there is a scroll bar.</summary>
    internal void ScrollToEnd() { if (Scrolling) AutoScrollPosition = new Point(0, contentHeight); }
    int Px(float n) => (int)Math.Round(n * DeviceDpi / 96d);

    /// <summary>The height of the text laid out at a width, in pixels (the bar sizes itself with it).</summary>
    internal int Measure(int width)
    {
        LayoutLines(Math.Max(1, width));
        return contentHeight;
    }
    /// <summary>Lays out again at the new width.</summary>
    protected override void OnResize(EventArgs eventargs) { base.OnResize(eventargs); Relayout(); }
    /// <summary>Disposes the derived fonts and lays out again.</summary>
    protected override void OnFontChanged(EventArgs e)
    {
        foreach (var f in fonts.Values) f.Dispose();
        fonts.Clear();
        laidWidth = -1;
        base.OnFontChanged(e);
        Relayout();
    }
    /// <summary>Lays out again in the new text direction.</summary>
    protected override void OnRightToLeftChanged(EventArgs e) { laidWidth = -1; base.OnRightToLeftChanged(e); Relayout(); }
    void Relayout()
    {
        if (Width <= 0) return;
        int full = Math.Max(1, ClientRectangle.Width + (VerticalScroll.Visible ? SystemInformation.VerticalScrollBarWidth : 0));
        LayoutLines(full);
        int width = full;
        if (contentHeight > Height) { width = Math.Max(1, full - SystemInformation.VerticalScrollBarWidth); LayoutLines(width); }
        AutoScrollMinSize = new Size(0, contentHeight > Height ? contentHeight : 0);
        Invalidate();
    }

    // Inter for text (its SemiBold cut for bold), JetBrains Mono for code, at the design's 14/12 px.
    Font FontOf(Markdown.Style style, float scale = 1, bool underline = false)
    {
        var key = (style.Bold, style.Italic, style.Code, underline, scale);
        if (fonts.TryGetValue(key, out var font)) return font;
        var flags = (style.Italic ? FontStyle.Italic : 0) | (underline ? FontStyle.Underline : 0);
        float size = Font.Size * scale * (style.Code ? 12f / 14f : 1);
        using var face = style.Code ? Fonts.Mono(size) : Fonts.Body(size, style.Bold ? 600 : 400);
        return fonts[key] = new Font(face.FontFamily, size, flags, Font.Unit);
    }
    // Line spacing of the design (line-height 1.6 at 14 px).
    int Leading => Math.Max(1, (int)Math.Round(Font.Height * .38));
    static readonly TextFormatFlags Measuring = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
    static int TextWidth(string text, Font font) => text.Length == 0 ? 0
        : TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue), Measuring).Width;

    void LayoutLines(int width)
    {
        if (width == laidWidth) return;
        laidWidth = width;
        pieces.Clear(); backs.Clear(); rules.Clear();
        bool rtl = RightToLeft == RightToLeft.Yes;
        int y = 0;
        int gap = Px(8);
        for (int b = 0; b < blocks.Length; b++)
        {
            var block = blocks[b];
            if (b > 0) y += block.Kind is Markdown.Kind.Bullet or Markdown.Kind.Numbered
                && blocks[b - 1].Kind is Markdown.Kind.Bullet or Markdown.Kind.Numbered ? Px(2) : gap;
            switch (block.Kind)
            {
                case Markdown.Kind.Rule:
                    rules.Add(new Rectangle(0, y + Px(4), width, 1));
                    y += Px(9);
                    break;
                case Markdown.Kind.Code:
                    y = LayoutCode(block, width, y);
                    break;
                default:
                    y = LayoutText(block, width, y, rtl);
                    break;
            }
        }
        contentHeight = y;
    }
    // A fenced code block: its lines wrapped by character on a tinted back. Returns the y below it.
    int LayoutCode(Markdown.Block block, int width, int y)
    {
        var font = FontOf(new Markdown.Style(Code: true));
        int pad = Px(12), top = y;
        y += pad / 2 + Px(2);
        int line = font.Height;
        foreach (var raw in block.Lines!.DefaultIfEmpty(""))
        {
            // Long lines wrap by character: the bar never scrolls sideways.
            var rest = raw;
            do
            {
                int take = Fit(rest, font, width - pad * 2);
                pieces.Add(new Piece(new Rectangle(pad, y, width - pad * 2, line), rest[..take], font, theme.Ink, false, null,
                    false));
                rest = rest[take..];
                y += line;
            } while (rest.Length > 0);
        }
        y += pad / 2 + Px(2);
        backs.Add(new Back(new Rectangle(0, top, width, y - top), false));
        return y;
    }
    // A paragraph, heading, list item or quote: the marker of a list item, then the runs flowed. Returns the y below it.
    int LayoutText(Markdown.Block block, int width, int y, bool rtl)
    {
        float scale = block.Kind == Markdown.Kind.Heading ? block.Level <= 1 ? 1.2f : block.Level == 2 ? 1.1f : 1.03f : 1;
        var runs = block.Kind == Markdown.Kind.Heading
            ? block.Runs.Select(r => r with { Style = r.Style with { Bold = true } }).ToArray() : block.Runs;
        int indent = 0, top = y;
        if (block.Kind is Markdown.Kind.Bullet or Markdown.Kind.Numbered)
        {
            var markerFont = FontOf(new Markdown.Style(), 1);
            int levelIndent = block.Level * Px(14);
            int markerWidth = Math.Max(TextWidth(block.Marker, markerFont), Px(block.Kind == Markdown.Kind.Bullet ? 8 : 14));
            var marker = block.Kind == Markdown.Kind.Bullet && block.Level > 0 ? "◦" : block.Marker;
            var bounds = new Rectangle(levelIndent, y, markerWidth + Px(2), markerFont.Height);
            pieces.Add(new Piece(rtl ? Mirror(bounds, width) : bounds, marker, markerFont, theme.Muted, false, null, rtl));
            indent = levelIndent + markerWidth + Px(6);
        }
        if (block.Kind == Markdown.Kind.Quote) indent = Px(12);
        y = Flow(runs, scale, indent, width, y, block.Kind == Markdown.Kind.Quote ? theme.Muted
            : block.Kind == Markdown.Kind.Heading ? theme.Ink : theme.T.Soft, rtl);
        if (block.Kind == Markdown.Kind.Quote) backs.Add(new Back(new Rectangle(0, top, Px(3), y - top), true));
        return y;
    }
    static Rectangle Mirror(Rectangle r, int width) => new(width - r.Right, r.Y, r.Width, r.Height);
    static int Fit(string text, Font font, int width)
    {
        if (text.Length <= 1 || TextWidth(text, font) <= width) return text.Length;
        int low = 1, high = text.Length;
        while (low < high) { int mid = (low + high + 1) / 2; if (TextWidth(text[..mid], font) <= width) low = mid; else high = mid - 1; }
        // Never split a surrogate pair.
        if (low < text.Length && char.IsLowSurrogate(text[low]) && low > 1) low--;
        return Math.Max(1, low);
    }
    // Word-wraps styled runs: words are measured one by one; a word longer than the line is split by characters.
    int Flow(Markdown.Run[] runs, float scale, int indent, int width, int y, Color ink, bool rtl)
    {
        var line = new List<(Markdown.Run Run, string Text, Font Font, int X, int W)>();
        int x = indent, lineHeight = FontOf(new Markdown.Style(), scale).Height;
        bool space = false;
        void Break()
        {
            int height = line.Count == 0 ? lineHeight : line.Max(p => p.Font.Height);
            foreach (var (run, text, font, px, w) in line)
            {
                var bounds = new Rectangle(px, y + (height - font.Height) / 2, w, font.Height);
                var color = run.Style.Link != null ? theme.Accent : run.Style.Code || run.Style.Bold ? theme.Ink : ink;
                pieces.Add(new Piece(rtl ? Mirror(bounds, width) : bounds, text, font, color, run.Style.Code, run.Style.Link, rtl));
            }
            y += height + Leading;
            line.Clear(); x = indent; space = false;
        }
        foreach (var run in runs)
        {
            var font = FontOf(run.Style, scale, run.Style.Link != null);
            // Inline code stays one piece (one box), split only when it is wider than the line.
            var tokens = run.Style.Code ? new[] { run.Text }
                : Regex.Matches(run.Text, @"\n|[^\S\n]+|[^\s]+").Select(m => m.Value).ToArray();
            foreach (var token in tokens)
            {
                var word = token;
                if (word == "\n") { Break(); continue; }
                if (char.IsWhiteSpace(word[0])) { space = line.Count > 0; continue; }
                int spaceWidth = space ? TextWidth(" ", font) + (run.Style.Code ? 0 : 0) : 0;
                int w = TextWidth(word, font);
                if (line.Count > 0 && x + spaceWidth + w > width) { Break(); spaceWidth = 0; }
                while (w > width - indent && word.Length > 1)
                {
                    int take = Fit(word, font, width - x);
                    if (take >= word.Length) break;
                    if (x > indent && take < 1) { Break(); continue; }
                    line.Add((run, word[..take], font, x, TextWidth(word[..take], font)));
                    Break();
                    word = word[take..];
                    w = TextWidth(word, font);
                }
                // A link or code span keeps the space before it inside the same style only when both sides share it.
                x += spaceWidth;
                // Italic glyphs lean past their measured box: a little room keeps the last letter whole.
                if (run.Style.Italic) w += Px(2);
                // Inline code sits in a small box (6 px of padding each side, like the design's <code>).
                if (run.Style.Code) { x += Px(6); line.Add((run, word, font, x, w)); x += w + Px(6); space = false; continue; }
                line.Add((run, word, font, x, w));
                x += w;
                space = false;
            }
        }
        if (line.Count > 0 || runs.Length == 0) Break();
        return y;
    }

    /// <summary>Paints the code and quote backgrounds, the horizontal rules and the runs, offset by the scroll.</summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(0, AutoScrollPosition.Y);
        using (var field = new SolidBrush(theme.Card))
        using (var border = new Pen(theme.Line))
        using (var bar = new SolidBrush(theme.Line))
            foreach (var back in backs)
            {
                if (back.Quote) { g.FillRectangle(bar, back.Bounds); continue; }
                using var shape = LabelLayout.Rounded(Rectangle.FromLTRB(back.Bounds.Left, back.Bounds.Top, back.Bounds.Right - 1,
                    back.Bounds.Bottom - 1), Px(10));
                g.FillPath(field, shape);
                g.DrawPath(border, shape);
            }
        using (var line = new Pen(theme.Line)) foreach (var rule in rules) g.DrawLine(line, rule.Left, rule.Top, rule.Right, rule.Top);
        using var codeBack = new SolidBrush(theme.Card);
        using var codeEdge = new Pen(theme.Line);
        foreach (var piece in pieces)
        {
            if (piece.CodeBack)
            {
                var r = Rectangle.Inflate(piece.Bounds, Px(6), Px(2));
                r.Width -= 1; r.Height -= 1;
                using var shape = LabelLayout.Rounded(r, Px(6));
                g.FillPath(codeBack, shape);
                g.DrawPath(codeEdge, shape);
            }
            var flags = Measuring | (piece.RightToLeft ? TextFormatFlags.RightToLeft : 0);
            // TextRenderer ignores the transform: draw in device coordinates.
            var at = piece.Bounds; at.Offset(0, AutoScrollPosition.Y);
            TextRenderer.DrawText(e.Graphics, piece.Text, piece.Font, at, piece.Color, flags);
        }
    }
    string? LinkAt(Point point)
    {
        var p = new Point(point.X, point.Y - AutoScrollPosition.Y);
        return pieces.FirstOrDefault(x => x.Link != null && Rectangle.Inflate(x.Bounds, 0, 1).Contains(p))?.Link;
    }
    /// <summary>Over a link, shows the hand and the address in the tooltip (the destination always appears before the click).</summary>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var link = LinkAt(e.Location);
        if (link == hover) return;
        hover = link;
        Cursor = link != null ? Cursors.Hand : Cursors.Default;
        // The destination is always visible before a click.
        tip.SetToolTip(this, link ?? "");
    }
    /// <summary>A left click opens the link under the pointer (see Activate).</summary>
    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left) Activate(e.Location);
    }
    /// <summary>A left click at a point of the view: opens the link there, if any (http and https only); returns whether it opened.</summary>
    internal bool Activate(Point point)
    {
        if (LinkAt(point) is not string link || Markdown.SafeLink(link) is not string safe) return false;
        Opener(safe);
        return true;
    }
    /// <summary>The centre of a link in view coordinates, or null (tests).</summary>
    internal Point? LinkPoint(string url) => pieces.FirstOrDefault(p => p.Link == url) is { } piece
        ? new Point(piece.Bounds.X + piece.Bounds.Width / 2, piece.Bounds.Y + piece.Bounds.Height / 2 + AutoScrollPosition.Y) : null;
    /// <summary>Repaints after the mouse wheel.</summary>
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Invalidate(); }
    /// <summary>Repaints after scrolling.</summary>
    protected override void OnScroll(ScrollEventArgs se) { base.OnScroll(se); Invalidate(); }
    /// <summary>Ctrl+C copies the text without marks.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Control && e.KeyCode == Keys.C) { Copy(); e.Handled = true; }
    }
    /// <summary>Disposes the tooltip, the derived fonts and the context menu.</summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing) { tip.Dispose(); foreach (var f in fonts.Values) f.Dispose(); fonts.Clear(); ContextMenuStrip?.Dispose(); }
        base.Dispose(disposing);
    }
}
