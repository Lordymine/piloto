// The Markdown subset of the bar's replies — paragraphs, headings, bullet and numbered
// lists, quotes, rules, fenced code blocks, and inline bold, italic, code and links — parsed into blocks of styled runs.
// MarkdownView lays out and paints what this parses.
using System.Text;
using System.Text.RegularExpressions;
namespace Piloto.Bar;

/// <summary>The parser of the bar's replies: <see cref="Parse"/> turns the text into blocks, <see cref="Plain"/> gives the
/// text without marks. Links are kept only for http(s) (<see cref="SafeLink"/>).</summary>
internal static class Markdown
{
    /// <summary>The style of a run: bold, italic, code and the link address (null without a link).</summary>
    internal sealed record Style(bool Bold = false, bool Italic = false, bool Code = false, string? Link = null);
    /// <summary>A run of text with a style.</summary>
    internal sealed record Run(string Text, Style Style);
    /// <summary>The kind of a block: paragraph, heading, bullet item, numbered item, quote, code or horizontal rule.</summary>
    internal enum Kind
    {
        /// <summary>A plain paragraph.</summary>
        Paragraph,
        /// <summary>Heading (#…######; the level is in Block.Level).</summary>
        Heading,
        /// <summary>Bullet list item (-, *, +, •).</summary>
        Bullet,
        /// <summary>Numbered list item (1. or 1)).</summary>
        Numbered,
        /// <summary>Quote (&gt;).</summary>
        Quote,
        /// <summary>Fenced code block (``` or ~~~); the text is in Block.Lines.</summary>
        Code,
        /// <summary>Horizontal rule (---, ***, ___).</summary>
        Rule
    }
    /// <summary>A block: its kind, the runs, the level (heading or list indent), the marker and the lines of a code block.</summary>
    internal sealed record Block(Kind Kind, Run[] Runs, int Level = 0, string Marker = "", string[]? Lines = null);

    static readonly Regex Fence = new(@"^\s{0,3}(`{3,}|~{3,})", RegexOptions.CultureInvariant);
    static readonly Regex RuleLine = new(@"^\s{0,3}([-*_])(?:\s*\1){2,}\s*$", RegexOptions.CultureInvariant);
    static readonly Regex BulletLine = new(@"^(\s*)[-*+•]\s+(.*)$", RegexOptions.CultureInvariant);
    static readonly Regex NumberLine = new(@"^(\s*)(\d{1,3})[.)]\s+(.*)$", RegexOptions.CultureInvariant);
    static readonly Regex HeadingLine = new(@"^\s{0,3}(#{1,6})\s+(.*?)\s*#*\s*$", RegexOptions.CultureInvariant);
    static readonly Regex QuoteLine = new(@"^\s{0,3}>\s?(.*)$", RegexOptions.CultureInvariant);

    /// <summary>Parses the replies' Markdown subset into blocks (pure function; the text comes from the model and is never executed).</summary>
    internal static Block[] Parse(string text)
    {
        var blocks = new List<Block>();
        var lines = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var paragraph = new List<string>();
        var quote = new List<string>();
        void Flush()
        {
            if (paragraph.Count > 0) blocks.Add(new Block(Kind.Paragraph, Inline(string.Join("\n", paragraph))));
            if (quote.Count > 0) blocks.Add(new Block(Kind.Quote, Inline(string.Join("\n", quote))));
            paragraph.Clear(); quote.Clear();
        }
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (Fence.Match(line) is { Success: true } open)
            {
                Flush();
                blocks.Add(FencedCode(lines, ref i, open.Groups[1].Value));
                continue;
            }
            if (line.Trim().Length == 0) { Flush(); continue; }
            if (SingleLineBlock(line) is Block single) { Flush(); blocks.Add(single); continue; }
            if (QuoteLine.Match(line) is { Success: true } q) { if (paragraph.Count > 0) Flush(); quote.Add(q.Groups[1].Value); continue; }
            if (quote.Count > 0) Flush();
            // A continuation line of a list item (indented, right after it) belongs to that item.
            if (paragraph.Count == 0 && blocks.Count > 0 && blocks[^1].Kind is Kind.Bullet or Kind.Numbered
                && line.StartsWith("  ", StringComparison.Ordinal) && i > 0 && lines[i - 1].Trim().Length > 0)
            {
                var last = blocks[^1];
                blocks[^1] = last with { Runs = [.. last.Runs, new Run("\n", new Style()), .. Inline(line.Trim())] };
                continue;
            }
            paragraph.Add(line);
        }
        Flush();
        return [.. blocks];
    }
    static int Indent(string space) => space.Replace("\t", "    ").Length / 2;
    // A fenced code block: the lines after the opening fence (i) up to the closing one, which i ends on.
    static Block FencedCode(string[] lines, ref int i, string mark)
    {
        var code = new List<string>();
        for (i++; i < lines.Length && !lines[i].TrimStart().StartsWith(mark, StringComparison.Ordinal);
            i++) code.Add(lines[i].Replace("\t", "    "));
        return new Block(Kind.Code, [], Lines: [.. code]);
    }
    // A block that a single line makes on its own: a rule, a heading, a bullet or a numbered item; null otherwise.
    static Block? SingleLineBlock(string line)
    {
        if (RuleLine.IsMatch(line)) return new Block(Kind.Rule, []);
        if (HeadingLine.Match(line) is { Success: true } heading)
            return new Block(Kind.Heading, Inline(heading.Groups[2].Value), heading.Groups[1].Length);
        if (BulletLine.Match(line) is { Success: true } bullet)
            return new Block(Kind.Bullet, Inline(bullet.Groups[2].Value), Math.Min(3, Indent(bullet.Groups[1].Value)), "•");
        if (NumberLine.Match(line) is { Success: true } number)
            return new Block(Kind.Numbered, Inline(number.Groups[3].Value), Math.Min(3, Indent(number.Groups[1].Value)),
                number.Groups[2].Value + ".");
        return null;
    }

    static bool Punctuation(char c) => char.IsPunctuation(c) || char.IsSymbol(c);
    static readonly Regex BareUrl = new(@"\Ghttps?://[^\s<>""'`]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    /// <summary>Only web addresses become links: returns the normalized address for http(s), or null for anything else (file:,
    /// javascript:, ms-settings:…).</summary>
    internal static string? SafeLink(string url) =>
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            && !string.IsNullOrEmpty(uri.Host) ? uri.AbsoluteUri : null;

    /// <summary>Splits a line into styled runs (bold, italic, code, links and bare URLs), starting from the given style.</summary>
    internal static Run[] Inline(string text, Style? style = null)
    {
        style ??= new Style();
        var runs = new List<Run>();
        var plain = new StringBuilder();
        void Emit() => Flush(runs, plain, style);
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '\\' && i + 1 < text.Length && Punctuation(text[i + 1])) { plain.Append(text[i + 1]); i += 2; continue; }
            if (c == '`' && !style.Code) { i = CodeSpan(text, i, style, runs, plain); continue; }
            if ((c == '*' || c == '_') && i + 1 < text.Length && text[i + 1] == c && Opens(text, i, 2)
                && Closing(text, i + 2, new string(c, 2)) is int strong)
            {
                Emit();
                runs.AddRange(Inline(text[(i + 2)..strong], style with { Bold = true }));
                i = strong + 2;
                continue;
            }
            if ((c == '*' || c == '_') && Opens(text, i, 1) && Closing(text, i + 1, c.ToString()) is int emphasis)
            {
                Emit();
                runs.AddRange(Inline(text[(i + 1)..emphasis], style with { Italic = true }));
                i = emphasis + 1;
                continue;
            }
            if (c == '[' && style.Link == null && LinkAt(text, i, style, runs, plain) is int afterLink) { i = afterLink; continue; }
            if ((c == 'h' || c == 'H') && style.Link == null && (i == 0 || !char.IsLetterOrDigit(text[i - 1]))
                && BareUrlAt(text, i, style, runs, plain) is int afterUrl) { i = afterUrl; continue; }
            plain.Append(c); i++;
        }
        Emit();
        return [.. runs];
    }
    // The plain text gathered so far becomes a run of the current style.
    static void Flush(List<Run> runs, StringBuilder plain, Style style)
    {
        if (plain.Length > 0) { runs.Add(new Run(plain.ToString(), style)); plain.Clear(); }
    }
    // A code span opened by the backticks at i: its run when it closes, else the backticks as text. Returns where to go on.
    static int CodeSpan(string text, int i, Style style, List<Run> runs, StringBuilder plain)
    {
        int ticks = 1;
        while (i + ticks < text.Length && text[i + ticks] == '`') ticks++;
        int close = text.IndexOf(new string('`', ticks), i + ticks, StringComparison.Ordinal);
        if (close > i + ticks)
        {
            Flush(runs, plain, style);
            var code = text[(i + ticks)..close];
            if (code.Length > 1 && code[0] == ' ' && code[^1] == ' ') code = code[1..^1];
            runs.Add(new Run(code.Replace('\n', ' '), style with { Code = true }));
            return close + ticks;
        }
        plain.Append(text, i, ticks);
        return i + ticks;
    }
    // A [label](url) link at i, on one line: its runs (linked only for http(s)) and where to go on; null when it is not one.
    static int? LinkAt(string text, int i, Style style, List<Run> runs, StringBuilder plain)
    {
        int end = text.IndexOf("](", i + 1, StringComparison.Ordinal);
        int close = end < 0 ? -1 : text.IndexOf(')', end + 2);
        if (end > i + 1 && close > end + 2 && text.IndexOf('\n', i, close - i) < 0)
        {
            Flush(runs, plain, style);
            var label = text[(i + 1)..end];
            var link = SafeLink(text[(end + 2)..close]);
            runs.AddRange(Inline(label, link == null ? style : style with { Link = link }));
            return close + 1;
        }
        return null;
    }
    // A bare http(s) address at i, without trailing punctuation: its linked run and where to go on; null when it is not one.
    static int? BareUrlAt(string text, int i, Style style, List<Run> runs, StringBuilder plain)
    {
        if (BareUrl.Match(text, i) is not { Success: true } bare) return null;
        var url = bare.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '*', '_');
        if (SafeLink(url) is not string safe) return null;
        Flush(runs, plain, style);
        runs.Add(new Run(url, style with { Link = safe }));
        return i + url.Length;
    }
    // A delimiter opens before a non-space character, and (for "_" and "*") not inside a word, so 2*3*4 or
    // snake_case_names stay as typed.
    static bool Opens(string text, int at, int width)
    {
        int after = at + width;
        if (after >= text.Length || char.IsWhiteSpace(text[after])) return false;
        return at == 0 || !char.IsLetterOrDigit(text[at - 1]);
    }
    static int? Closing(string text, int from, string mark)
    {
        for (int at = text.IndexOf(mark, from, StringComparison.Ordinal); at >= 0;
            at = text.IndexOf(mark, at + 1, StringComparison.Ordinal))
        {
            if (at == from || char.IsWhiteSpace(text[at - 1])) continue;
            int after = at + mark.Length;
            // A single delimiter is not the first half of a double one.
            if (mark.Length == 1 && after < text.Length && text[after] == mark[0]) { at++; continue; }
            // A double delimiter closes at the end of a longer run ("***x***" is bold around "*x*").
            while (mark.Length == 2 && after < text.Length && text[after] == mark[0]) { at++; after++; }
            if (after < text.Length && char.IsLetterOrDigit(text[after])) continue;
            return at;
        }
        return null;
    }
    /// <summary>The text without Markdown marks: what copying and screen readers get.</summary>
    internal static string Plain(Block[] blocks) => string.Join("\n", blocks.Select(b => b.Kind switch
    {
        Kind.Code => string.Join("\n", b.Lines ?? []),
        Kind.Rule => "—",
        Kind.Bullet or Kind.Numbered => new string(' ', b.Level * 2) + b.Marker + " " + string.Concat(b.Runs.Select(r => r.Text)),
        _ => string.Concat(b.Runs.Select(r => r.Text)),
    }));
}
