// Spoken punctuation for dictation: "ponto final" becomes ".", in Portuguese and English.
using System.Text.RegularExpressions;
namespace Piloto.Voice;

/// <summary>
/// Turns the spoken names of punctuation into the marks themselves, so a dictated phrase reads like written text.
/// Only standalone words count ("vírgula" yes, "vírgulas" no), the longest names are tried first ("ponto e vírgula"
/// before "vírgula") and the mark sticks to the word before it. Everything else is left as it was.
/// </summary>
internal static class Dictation
{
    // The spoken names, longest first, each with its mark.
    static readonly (string Name, string Mark)[] Marks =
    [
        ("ponto e vírgula", ";"), ("ponto de interrogação", "?"), ("ponto de exclamacao", "!"), ("ponto de exclamação", "!"),
        ("ponto final", "."), ("dois pontos", ":"), ("nova linha", "\n"), ("novo parágrafo", "\n\n"), ("novo paragrafo", "\n\n"),
        ("abre parênteses", "("), ("fecha parênteses", ")"), ("abre parenteses", "("), ("fecha parenteses", ")"),
        ("abre aspas", "\""), ("fecha aspas", "\""), ("exclamação", "!"), ("exclamacao", "!"), ("interrogação", "?"),
        ("interrogacao", "?"), ("reticências", "…"), ("reticencias", "…"), ("vírgula", ","), ("virgula", ","),
        ("sublinhado", "_"), ("hífen", "-"), ("hifen", "-"), ("parágrafo", "\n\n"), ("paragrafo", "\n\n"),
        ("ponto", "."), ("arroba", "@"),
        ("semicolon", ";"), ("question mark", "?"), ("exclamation mark", "!"), ("full stop", "."), ("new paragraph", "\n\n"),
        ("new line", "\n"), ("open parenthesis", "("), ("close parenthesis", ")"), ("open quote", "\""),
        ("close quote", "\""), ("ellipsis", "…"), ("comma", ","), ("colon", ":"), ("period", "."), ("hyphen", "-"),
        ("at sign", "@"), ("underscore", "_"),
    ];

    /// <summary>The text with the spoken punctuation replaced by its mark (case and accents as the transcriber wrote them).</summary>
    internal static string Punctuate(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        foreach (var (name, mark) in Marks)
            text = Regex.Replace(text, @"\s*\b" + Regex.Escape(name) + @"\b", _ => mark,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // A mark never has spaces of its own: one line per line, one space after the marks that stay in a line.
        text = Regex.Replace(text, @"[ \t]*\n[ \t]*", "\n", RegexOptions.CultureInvariant);
        return Regex.Replace(text, @"[ \t]+([.,!?;:…])", "$1", RegexOptions.CultureInvariant).Trim();
    }
}