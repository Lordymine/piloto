// Spoken-phrase shortcuts and the local commands recognized without a model.
using System.Text.RegularExpressions;
using Piloto.Actions;
using Piloto.Desktop;
using Piloto.Compat;
namespace Piloto.Local;

/// <summary>
/// Normalizes the spoken phrase and turns it into a local shortcut (<c>Plan</c>) without a model: screen capture,
/// keys, tabs, arrows, double/right clicks and scrolling.
/// </summary>
internal static class Shortcuts
{
    /// <summary>
    /// Normalizes a spoken phrase like the catalog key (no accents and no final punctuation), removing "hey piloto",
    /// "can you", "please"… Also used by the volume phrase in Desktop/AudioMixer.
    /// </summary>
    internal static string Spoken(string input)
    {
        var text = Regex.Replace(Js.Trim(WindowsApps.Key(input).TrimEnd('.', '!', '?')),
            @"^(?:(?:hey,? )?piloto,? )?(?:can you |could you )?(?:please,? )?", "");
        return Regex.Replace(text, @",? please\z", "");
    }
    /// <summary>The shortcut for a phrase already normalized by <c>Spoken</c>, or null; a scroll above 3000 becomes an explanation.</summary>
    internal static Plan? Match(string s)
    {
        Plan Key(string spec) => new("tecla", spec, 0, 0);
        if (s is "screenshot" or "take a screenshot" or "copy a screenshot" or "copiar tela" or "capturar tela")
            return new("copiar tela", "Copiar o monitor principal para a área de transferência", 0, 0);
        var normalized = Regex.Replace(s, @"^(?:go|switch) to (?:the )?(?=(?:next|previous|last) tab$)", "");
        if (LocalLaunches.ShortcutKeys.TryGetValue(normalized, out var chord)) return Key(chord);
        if (Regex.IsMatch(s, @"^(?:(?:go|switch) to )?(?:tab|aba) [1-9]\z")) return Key("Ctrl+" + s[^1]);
        var arrow = Regex.Match(s, @"^press (?:the )?(left|right|up|down) arrow(?: key)?\z");
        if (arrow.Success) return Key(arrow.Groups[1].Value);
        if (s is "double click" or "double-click" or "doubleclick" or "clique duplo") return new("duplo", "Clique duplo", -1, 0);
        if (s is "right click" or "right-click" or "rightclick" or "clique direito") return new("direito", "Clique direito", -1, 0);
        var scroll =
            Regex.Match(s,
            @"^(?:scroll|role|rolar) (?:para )?(up|down|cima|baixo)(?: (a (?:little(?: bit)?|bit)(?: more)?|more|again|um " +
            @"pouco|[0-9]+))?\z");
        if (!scroll.Success) return null;
        var amount = scroll.Groups[2].Value;
        int distance = amount.Contains(' ') ? 200 : 600;
        if (amount.Length > 0 && char.IsAsciiDigit(amount[0]) && (!int.TryParse(amount, out distance) || distance > 3000))
            return new("explicar", Piloto.Infrastructure.I18n.Tr("Use a scroll of up to 3000."), 0, 0);
        return Scroll(scroll.Groups[1].Value is "up" or "cima" ? distance : -distance);
    }
    /// <summary>A scroll <c>Plan</c> (positive up, negative down).</summary>
    internal static Plan Scroll(int amount) => new("rolar", amount > 0 ? "Para cima" : "Para baixo", 0, amount);
}

/// <summary>
/// Recognition of a request's local commands and of a short follow-up ("a little
/// more") only after a successful local scroll (within 15 s). One instance per executor and per model client.
/// </summary>
internal sealed class LocalCommands(Func<long>? clock = null)
{
    long Now => clock?.Invoke() ?? Environment.TickCount64;
    long at;
    int direction;
    /// <summary>Forgets the last scroll (Stop, new request, plan reset).</summary>
    internal void Reset() => direction = 0;
    /// <summary>Records a completed local step: a scroll keeps its direction and time for the follow-up.</summary>
    internal void Completed(Step step)
    {
        if (step.action == "scroll" && step.dy is int dy && dy != 0) { at = Now; direction = Math.Sign(dy); }
    }
    /// <summary>
    /// The local step for a request, or null (it goes to the model). Consumes the scroll follow-up. <c>extras</c>: the bar and the
    /// wake-word path also accept the previews' Portuguese commands and the volume phrases.
    /// </summary>
    internal Step? Match(string raw, string language, bool extras)
    {
        int prior = direction;
        Reset();
        if (prior != 0 && Now - at is >= 0 and < 15000 &&
            (StepRules.Spoken(raw) is "a little more" or "a bit more" or "scroll a little more" || extras
                && Shortcuts.Spoken(raw) is "um pouco mais" or "mais um pouco"))
            return new Step("scroll", dy: prior * 200);
        // The Portuguese volume phrases, with the other Portuguese extras.
        return StepRules.Local(raw, language) ?? (extras ? VolumeControl.Phrase(raw) ?? Extra(raw) : null);
    }
    // The extras cover the Portuguese commands of the previews, and only those: an English form the grammar refuses
    // (click with accents, doubleclick, rightclick) never becomes a local step here. The grammar is matched on the
    // normalized phrase (accents and final punctuation removed, like the catalog keys).
    static readonly HashSet<string> PortugueseKeys =
        ["nova aba", "abra uma nova aba", "proxima aba", "aba anterior", "ultima aba", "reabrir aba",
        "barra de endereco", "buscar na pagina", "aumentar zoom", "diminuir zoom", "restaurar zoom", "pagina abaixo", "pagina acima",
        "selecionar tudo", "copiar selecao", "negrito", "italico", "sublinhar", "voltar", "avancar", "alternar aplicativos",
        "ir para o topo", "ir para o fim", "inicio da linha", "fim da linha", "copiar tela", "capturar tela", "clique", "clique duplo",
        "clique direito", "um pouco mais", "mais um pouco"];
    // "scroll para baixo/cima" were local in the previews too (hybrid forms).
    static readonly Regex PortugueseForms =
        new(
        Js.Re(@"\A(?:aba [1-9]|(?:role|rolar) .+|scroll para (?:cima|baixo)(?: .+)?|(?:gravar|grave)(?: .+)?|(?:abra|abre|abrir) .+)\z"),
        RegexOptions.CultureInvariant);
    // Literals keep everything after the keyword (like Pilot.Local): matched before any normalization.
    static readonly Regex PortugueseLiteral =
        new(Js.Re(@"\A(?:(?:digite|escreva)\s|legenda )"), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    /// <summary>The phrase is one of the Portuguese commands of the Windows previews, and only those.</summary>
    internal static bool Portuguese(string raw)
    {
        if (PortugueseLiteral.IsMatch(Js.Trim(raw))) return true;
        var spoken = Shortcuts.Spoken(raw);
        return PortugueseKeys.Contains(spoken) || PortugueseForms.IsMatch(spoken);
    }
    // The Portuguese commands of the earlier Windows previews.
    static Step? Extra(string raw) => !Portuguese(raw) ? null : LocalLaunches.Local(raw) switch
    {
        null => null,
        { action: "explicar" } p => new Step("answer", p.value),
        { action: "abrir" } p => new Step("open", LocalLaunches.LaunchName(p.value)),
        var p => StepRules.FromPlan(p),
    };
}
