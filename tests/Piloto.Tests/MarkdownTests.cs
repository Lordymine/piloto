// The Markdown subset of the bar's replies.
namespace Piloto.Tests;
/// <summary>The Markdown subset of the bar's replies.</summary>
internal static partial class Scenarios
{
    static void MarkdownRules()
    {
        static string Show(Markdown.Run[] runs) =>
            string.Concat(runs.Select(r => (r.Style.Bold ? "B" : "") + (r.Style.Italic ? "I" : "") + (r.Style.Code ? "C" : "")
            + (r.Style.Link != null ? "L" : "") + "[" + r.Text + "]"));
        Check(Show(Markdown.Inline("um **dois** três")) == "[um ]B[dois][ três]", "bold: " + Show(Markdown.Inline("um **dois** três")));
        Check(Show(Markdown.Inline("um *dois* e _três_")) == "[um ]I[dois][ e ]I[três]", "italic");
        Check(Show(Markdown.Inline("***tudo***")) == "BI[tudo]", "bold italic: " + Show(Markdown.Inline("***tudo***")));
        Check(Show(Markdown.Inline("use `primary+l` agora")) == "[use ]C[primary+l][ agora]", "inline code");
        Check(Show(Markdown.Inline("`**não negrito**`")) == "C[**não negrito**]", "no marks inside code");
        // Text that only looks like Markdown stays as typed.
        Check(Show(Markdown.Inline("2*3*4 e snake_case_name")) == "[2*3*4 e snake_case_name]",
            "intraword marks kept: " + Show(Markdown.Inline("2*3*4 e snake_case_name")));
        Check(Show(Markdown.Inline("* solto e ** solto")) == "[* solto e ** solto]", "lone marks kept");
        Check(Show(Markdown.Inline("um \\*literal\\*")) == "[um *literal*]", "escapes");
        Check(Show(Markdown.Inline("sem fim **aberto")) == "[sem fim **aberto]", "unclosed bold kept");

        // Links: only http(s) becomes a link; the label is what is shown.
        var link = Markdown.Inline("veja [a ajuda](https://support.google.com/mail) já");
        Check(Show(link) == "[veja ]L[a ajuda][ já]" && link[1].Style.Link == "https://support.google.com/mail", "markdown link");
        Check(Show(Markdown.Inline("[abrir](file:///C:/Windows/System32)")) == "[abrir]"
            && Show(Markdown.Inline("[x](javascript:alert(1))")).Contains("[x]")
            && !Show(Markdown.Inline("[x](javascript:alert(1))")).Contains('L'), "unsafe link schemes are plain text");
        Check(Show(Markdown.Inline("[x](ms-settings:privacy)")) == "[x]", "settings URI is plain text");
        var bare = Markdown.Inline("Acesse https://mail.google.com/mail/u/0/. Pronto");
        Check(Show(bare) == "[Acesse ]L[https://mail.google.com/mail/u/0/][. Pronto]", "bare URL without the final period: " + Show(bare));
        Check(Markdown.SafeLink("http://exemplo.com") == "http://exemplo.com/" && Markdown.SafeLink("https://") == null
            && Markdown.SafeLink("C:\\x") == null, "safe link");

        // Blocks.
        var blocks =
            Markdown.Parse(
            "# Título\nParágrafo um\nsegunda linha\n\n- item a\n  continua\n- item b\n    - sub\n\n1. passo\n2) outro\n\n> " +
            "citação\n\n---\n```js\nconst x = 1;\n\tident\n```");
        Check(string.Join(",", blocks.Select(b => b.Kind)) == "Heading,Paragraph,Bullet,Bullet,Bullet,Numbered,Numbered,Quote,Rule,Code",
            "block kinds: " + string.Join(",", blocks.Select(b => b.Kind)));
        Check(blocks[0].Level == 1 && blocks[1].Runs[0].Text == "Parágrafo um\nsegunda linha", "heading and line breaks kept");
        Check(string.Concat(blocks[2].Runs.Select(r => r.Text)) == "item a\ncontinua" && blocks[4].Level == 2 && blocks[6].Marker == "2.",
            "list items, continuation and levels");
        Check(blocks[9].Lines!.SequenceEqual(["const x = 1;", "    ident"]), "code block lines kept verbatim");
        Check(Markdown.Parse("```\nsem fim").Single().Lines!.SequenceEqual(["sem fim"]), "unclosed fence takes the rest");
        Check(Markdown.Parse("").Length == 0 && Markdown.Parse("Olá").Single().Kind == Markdown.Kind.Paragraph, "empty and plain");
        // Status messages of the app are plain text and stay readable.
        var status = "Pausado · Você assumiu o controle";
        Check(Markdown.Plain(Markdown.Parse(status)) == status, "plain status unchanged");
        Check(Markdown.Plain(Markdown.Parse("**Pronto.** Abri o *Gmail*.\n- um\n`x`")) == "Pronto. Abri o Gmail.\n• um\nx",
            "plain text for copy and screen readers: " + Markdown.Plain(Markdown.Parse("**Pronto.** Abri o *Gmail*.\n- um\n`x`")));
    }
}
