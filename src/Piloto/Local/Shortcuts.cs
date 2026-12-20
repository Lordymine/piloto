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
    // Explicit creation requests go to the model. A colon after "na tela" keeps the literal note shortcut.
    // A new overlay can start immediately. Preserve the tool path for work inside
    // other applications, edits, locating things and tasks that require several actions.
    static bool NewOverlay(string spoken, bool implied = false)
    {
        if (Regex.IsMatch(spoken, @"\b(?:arquivo|pasta|onde|aponte|marque|destaque|salve|exporte|envie|abra|pesquise|procure|altere|adicione|apague|remova|continue|existente|anterior|por cima desse|execute|inicie|digite|acesse|navegue|sem animacao)\b"))
            return false;
        if (Regex.IsMatch(spoken, @"\b(?:no|na|pelo|pela|tela do|tela da|usando o|usando a) (?:paint|word|excel|powerpoint|canva|figma|photoshop|navegador|site|documento|aplicativo|programa|editor|planilha)\b"))
            return false;
        return implied || Regex.IsMatch(spoken, @"\b(?:(?:na|sobre a) (?:minha |sua )?tela|no quadro|no desktop|ao vivo|em tempo real)\b");
    }

    const string Request = @"^(?:por favor,? )?(?:(?:pode|poderia|consegue) |(?:quero|preciso) que (?:voce )?)?";
    const string DrawVerb = @"(?:desenhe|desenha|desenhar|trace|ilustre)";
    const string Interactive = @"\b(?:interativ[ao]s?|campos? de (?:texto|respostas?)|para (?:eu )?digitar|resposta digitada|jogos?|jogar|quiz|contagem regressiva|temporizador|timer|cronometrad[ao]s?|clicar|clicaveis|clicavel|arrastar|arraste|escolher|botoes|desafio|quebra-cabeca|com fisica|anime|animar|animacao|animacoes|em movimento|quicando|saltitando|orbitando|em orbita|vai e volta|se movendo)\b";

    // An invitation to play together is enough to start an overlay. Requests involving
    // another application, existing content or external actions stay on the regular path.
    static bool PlayTogether(string spoken)
    {
        if (!Regex.IsMatch(spoken, Request + @"(?:(?:vamos|bora|vamo|podemos|que tal|a gente pode|quero) (?:jogar|brincar de|disputar|fazer um quiz)|(?:jogue|joga|brinque|brinca) comigo|(?:vamos|bora|que tal) (?:um quiz|uma partida de|um jogo de)|(?:crie|monte|faca|invente) (?:um |uma )?(?:jogo|quiz|desafio) (?:para|pra) (?:nos|(?:a )?gente|eu) jogar)\b"))
            return false;
        if (Regex.IsMatch(spoken, @"\b(?:fora|lixo|lixeira|computador|app|steam|navegador|online|site|chrome|edge|firefox|console|instalado|instale|baixe|baixar|abra|abrir|servidor|multiplayer|link|apostas?|dinheiro|so por voz|apenas por voz|sem (?:tela|desenho|quadro|interface)|por texto|no chat)\b|https?://"))
            return false;
        return NewOverlay(spoken, implied: true);
    }

    internal static bool InteractsLive(string text)
    {
        var spoken = Shortcuts.Spoken(text);
        if (PlayTogether(spoken)) return true;
        if (Regex.IsMatch(spoken, Request + @"(?:desenhe|desenha|crie|monte|faca|gere) (?:(?:na tela|no quadro) )?(?:ao vivo|em tempo real)\b"))
            return Regex.IsMatch(spoken, Interactive) || Regex.IsMatch(spoken, @"\b(?:clique|botao|fisica)\b");
        return Regex.IsMatch(spoken, Request + @"(?:" + DrawVerb + @"|anime|animar|crie|criar|monte|montar|faca|fazer|gere) ") &&
            NewOverlay(spoken) && Regex.IsMatch(spoken, Interactive);
    }

    internal static bool DrawsLive(string text)
    {
        var spoken = Shortcuts.Spoken(text);
        if (Regex.IsMatch(spoken, Request + @"(?:escreva|escreve|escrever|crie|monte|gere|faca) ") &&
            NewOverlay(spoken) && Regex.IsMatch(spoken, @"\b(?:com|sobre|em) (?:um )?fundo\b")) return true;
        if (!Regex.IsMatch(spoken, Request + DrawVerb + " ")) return false;
        if (Regex.IsMatch(spoken, Request + DrawVerb + @" (?:(?:na tela|no quadro|sobre a tela) )?(?:ao vivo|em tempo real)\b")) return true;
        return NewOverlay(spoken) && !Regex.IsMatch(spoken, @"\b(?:seta|botao|clique)\b");
    }

    internal static bool WritesOnScreen(string text) => Regex.IsMatch(Shortcuts.Spoken(text),
        @"^(?:por favor,? )?(?:escreva|escreve|escrever|crie|gere|monte|faca) (?:(?:ao vivo|em tempo real) (?:na tela|no quadro)|(?:na tela|no quadro|sobre a tela) (?:ao vivo|em tempo real|(?:um|uma) (?:lista|resumo|poema|poesia|frase|texto|lembrete|roteiro|checklist|receita|mensagem|historia)\b))");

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
        if (WritesOnScreen(raw)) return null;
        if (extras)
        {
            var spoken = Shortcuts.Spoken(raw);
            if (Regex.IsMatch(spoken, @"^(?:por favor,? )?(?:(?:vamos|bora|quero|podemos|vamo|que tal|a gente) )?(?:(?:jogar|jogue|joga|iniciar|inicie|abra|abre|abrir|play|let's play) )?(?:(?:um jogo de|uma partida de|um|o) )?(?:pedra,? papel,? (?:e )?tesoura|jo ?ken ?po|rock,? paper,? scissors)(?: comigo| com voce| aqui| na tela| no piloto|,? por favor| de novo)*$"))
                return new Step("board", "rock_paper_scissors");
            if (Regex.IsMatch(spoken, @"^(?:por favor,? )?(?:(?:vamos|bora|quero|podemos|vamos la|vamo|que tal|a gente) )?(?:(?:jogar|jogue|joga|iniciar|inicie|abra|abre|abrir|desenhe|desenha|play|let's play) )?(?:(?:um|o|uma partida de|um tabuleiro de) )?(?:jogo da velha|tic[ -]?tac[ -]?toe)(?: comigo| com voce| aqui| na tela| no piloto|,? por favor| de novo)*$"))
                return new Step("board", "tic_tac_toe");
            var note = Regex.Match(raw, @"^\s*(?:quadro\s*:\s*|(?:escreva no quadro|anote na tela|escreva na tela|escreve na tela|escreva sobre a tela)(?:\s*:\s*|\s+))(.+)$",
                RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (note.Success) return new Step("board", note.Groups[1].Value);
        }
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
