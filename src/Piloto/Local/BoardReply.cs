using System.Text.RegularExpressions;
using Piloto.Actions;

namespace Piloto.Local;

/// <summary>Whole utterances only. A board reply can select a visible value, never execute an action.</summary>
internal static class BoardReply
{
    static string Answer(string text) => Regex.Replace(Shortcuts.Spoken(text),
        @"^(?:(?:eu )?(?:escolho|prefiro|quero|vou de)|minha (?:resposta|escolha|jogada) (?:e|sera)) +", "");

    internal static int Match(string text, IReadOnlyList<string> names, bool ordered = false)
    {
        string raw = Shortcuts.Spoken(text);
        int Find(string key)
        {
            int found = -1;
            for (int i = 0; i < names.Count; i++)
            {
                if (Shortcuts.Spoken(names[i]) != key) continue;
                if (found >= 0) return -1;
                found = i;
            }
            return found;
        }
        int exact = Find(raw);
        if (exact >= 0) return exact;
        string answer = Answer(raw);
        int direct = Find(answer);
        if (direct >= 0) return direct;
        string value = Regex.Replace(answer, @"^(?:o|a|os|as) +", "");
        int named = Find(value);
        if (named >= 0) return named;
        var button = Regex.Match(value, @"^(?:botao|opcao|alternativa)[: ,]+(.+)$");
        if (button.Success)
        {
            int caption = Find(button.Groups[1].Value);
            if (caption >= 0) return caption;
        }
        if (!ordered) return -1;
        var option = Regex.Match(value, @"^(?:opcao |alternativa |resposta )?(?:numero )?([1-6]|um|uma|dois|duas|tres|quatro|cinco|seis|primeira|segunda|terceira|quarta|quinta|sexta)(?: opcao)?$");
        if (!option.Success) return -1;
        int index = option.Groups[1].Value switch
        {
            "1" or "um" or "uma" or "primeira" => 0,
            "2" or "dois" or "duas" or "segunda" => 1,
            "3" or "tres" or "terceira" => 2,
            "4" or "quatro" or "quarta" => 3,
            "5" or "cinco" or "quinta" => 4,
            _ => 5
        };
        if (value == option.Groups[1].Value && value is not ("primeira" or "segunda" or "terceira" or "quarta" or "quinta" or "sexta") &&
            names.Any(n => int.TryParse(n, out _))) return Find((index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
        return index < names.Count ? index : -1;
    }

    internal static string? InPanel(string phrase, string? panel)
    {
        if (panel == null) return null;
        var name = Shortcuts.Spoken(panel);
        if (name.Length == 0 || phrase.Length <= name.Length || !phrase.StartsWith(name, StringComparison.Ordinal) ||
            phrase[name.Length] is not (' ' or ',' or ':')) return null;
        var reply = phrase[name.Length..].TrimStart(' ', ',', ':');
        return reply.Length > 0 ? reply : null;
    }

    // Only short labels from the active scene may bias the local recognizer.
    internal static string? Vocabulary(IEnumerable<string> labels)
    {
        var words = labels.Select(label => label.Trim()).Where(label => label.Length is >= 2 and <= 32 &&
            label.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-')).Distinct(StringComparer.OrdinalIgnoreCase).Take(10).ToArray();
        return words.Length == 0 ? null : "Jogo interativo. Botões disponíveis: " + string.Join(", ", words) + ". Eu escolho o botão";
    }

    internal static IEnumerable<(string Label, int Index)> Captions(Interaction scene, IReadOnlyList<InkMark> displayed, Size canvas)
    {
        var document = new InkDocument(canvas, [.. displayed]);
        for (int i = 0; i < displayed.Count; i++)
        {
            if (displayed[i] is not { action: "text" or "label", text: { Length: > 0 } caption }) continue;
            var box = document.Bounds(i);
            if (box.IsEmpty) continue;
            var center = Point.Round(new PointF(box.Left + box.Width / 2, box.Top + box.Height / 2));
            var target = scene.Hit(center, canvas);
            if (target == null || target.kind is "sketch" or "input" || target.carry != null || target.drops != null) continue;
            yield return (caption, Array.IndexOf(scene.targets, target));
        }
    }

    // A generated button may show "Rio" while its event id is "answer_b".
    // Return the original target index, including when the JSON order differs from visual order.
    internal static int Scene(string text, Interaction scene, IReadOnlyList<InkMark> displayed, Size canvas)
    {
        var buttons = scene.targets;
        if (buttons.Any(t => t.kind == "input")) return -1;
        var aliases = new Dictionary<string, int>(StringComparer.Ordinal);
        void Add(string name, int index)
        {
            var normalized = Shortcuts.Spoken(name);
            if (normalized.Length == 0) return;
            if (aliases.TryGetValue(normalized, out int old) && old != index) aliases[normalized] = -1;
            else aliases[normalized] = index;
        }
        for (int i = 0; i < buttons.Length; i++) Add(buttons[i].id, i);
        int count = buttons.Length;
        foreach (var body in scene.motion?.bodies ?? [])
        {
            if (body.tap == null) continue;
            Add(body.id, count);
            foreach (var mark in body.marks)
                if (mark.text is { Length: > 0 } name && mark.action is "text" or "label") Add(name, count);
            count++;
        }
        foreach (var caption in Captions(scene, displayed, canvas)) Add(caption.Label, caption.Index);
        var names = aliases.Keys.ToArray();
        int match = Match(text, names);
        if (match >= 0) return aliases[names[match]];

        // An ordinal only has an obvious meaning for a single row or column.
        if (count != buttons.Length || count is < 2 or > 6 ||
            buttons.Any(t => t.kind != null || t.carry != null || t.drops != null)) return -1;
        bool row = buttons.Max(t => t.y) < buttons.Min(t => t.y + t.h);
        bool column = buttons.Max(t => t.x) < buttons.Min(t => t.x + t.w);
        if (!row && !column) return -1;
        var order = Enumerable.Range(0, count).OrderBy(i => row ? buttons[i].x : buttons[i].y).ToArray();
        var reply = Answer(text);
        int relative = reply switch
        {
            "esquerda" or "da esquerda" or "a da esquerda" when row => 0,
            "direita" or "da direita" or "a da direita" when row => count - 1,
            "de cima" or "a de cima" when column => 0,
            "de baixo" or "a de baixo" when column => count - 1,
            "do meio" or "a do meio" when count % 2 == 1 => count / 2,
            "ultima" or "a ultima" or "ultima opcao" or "a ultima opcao" => count - 1,
            _ => -1
        };
        if (relative >= 0) return order[relative];
        // A number by itself can be the actual answer, independent of the number of buttons.
        int ordinal = Match(text, ["1", "2", "3", "4", "5", "6"], ordered: true);
        if (ordinal < 0) return -1;
        if (Regex.IsMatch(reply, @"^(?:[1-6]|um|uma|dois|duas|tres|quatro|cinco|seis)$") &&
            names.Any(n => int.TryParse(n, out _)))
            return aliases.GetValueOrDefault((ordinal + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), -1);
        return ordinal < count ? order[ordinal] : -1;
    }

    internal static int Cell(string text)
    {
        var match = Regex.Match(Answer(text), @"^(?:jogo |jogar |(?:a )?casa |minha jogada |marque )?(a|b|be|c|ce) ?(1|2|3|um|dois|tres)$");
        if (!match.Success) return -1;
        var row = match.Groups[2].Value switch { "1" or "um" => 0, "2" or "dois" => 1, _ => 2 };
        return 3 * row + match.Groups[1].Value[0] - 'a';
    }
}
