// What the Gemini Live connection is told in voice mode, and the announcement
// check that lets a turn that only announced an action continue by itself.
using Piloto.Agent;
using Piloto.Compat;
namespace Piloto.Conversation;

/// <summary>The Gemini Live voice-mode prompts and their announcement check.</summary>
internal static class GeminiVoice
{
    // In a spoken conversation Gemini tends to announce an action ("vou abrir…") and end its turn without calling
    // desktop. The voice mode asks it to act in the same turn, and a turn that ends on an announcement continues by itself
    // (at most 3 times per request), like the agent loop of the ChatGPT connection.
    /// <summary>The voice-mode instructions (act in the same turn; drawing in Paint).</summary>
    internal const string Prompt =
        "This is a spoken conversation. When the user asks for something on the computer, call desktop in the same turn and keep acting " +
        "until the whole request is done; never end your turn just announcing what you will do. Speak only a short sentence when you " +
            "finish or need the user. " + AgentGoal.Actions +
        "To draw in Paint or any canvas: first click the tool (brush, pencil, a shape such as rectangle, ellipse or line) and the color, " +
            "then use drag on the canvas; for a curve or polygon give the path points. Clicking two points or pressing arrow keys never " +
                "draws.";
    /// <summary>The nudge after a turn that only announced an action.</summary>
    internal const string ContinuePrompt =
        "Continue: faça agora o que você acabou de dizer, chamando a ferramenta desktop, e siga até terminar o pedido. Não anuncie; aja.";
    static readonly System.Text.RegularExpressions.Regex Announces = new(
        @"\b(?:vou|irei|vamos|deixa\s+eu|deixe-me|deixe\s+eu|agora\s+eu|já\s+já|em\s+seguida|i'll|i\s+will|let\s+me|i'm\s+going\s+to|" +
            @"going\s+to|voy\s+a)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // The last sentence of a reply, for the announcement check (earlier sentences may describe what was already done).
    /// <summary>True when the last sentence of a reply announces an action.</summary>
    internal static bool AnnouncesAction(string text)
    {
        var t = Js.Trim(text);
        if (t.Length == 0 || t.Contains('?')) return false;
        var sentences = System.Text.RegularExpressions.Regex.Split(t, @"(?<=[.!…])\s+").Where(s => s.Trim().Length > 0).ToArray();
        return sentences.Length > 0 && Announces.IsMatch(sentences[^1]);
    }
}
