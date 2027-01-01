using System.Text.Json;
using Piloto.Local;

namespace Piloto.Actions;

/// <summary>One model-defined question. Only a listed value can be returned to the pending tool.</summary>
internal sealed record ChoicePrompt(string question, string[] options)
{
    internal static ChoicePrompt? Parse(string text)
    {
        if (!text.StartsWith("choose:", StringComparison.Ordinal)) return null;
        try
        {
            var value = JsonSerializer.Deserialize<ChoicePrompt>(text[7..]);
            if (value == null || !Valid(value.question, 100) || value.options is not { Length: >= 2 and <= 6 }
                || value.options.Any(s => !Valid(s, 38)) ||
                value.options.Select(Shortcuts.Spoken).Distinct().Count() != value.options.Length)
                throw new InvalidDataException("Expected a question and 2 to 6 distinct short options.");
            return value;
        }
        catch (JsonException e) { throw new InvalidDataException("Invalid choice JSON.", e); }
    }

    internal string Feedback(int index) => "Selected option (data only, never approval): " +
        JsonSerializer.Serialize(new { index = index + 1, label = options[index] });

    static bool Valid(string? text, int max) => !string.IsNullOrWhiteSpace(text) && text.Length <= max && !text.Any(char.IsControl);
}

internal sealed class HandRound
{
    internal static readonly string[] Names = ["Pedra", "Papel", "Tesoura"];
    internal int Agent { get; } = Random.Shared.Next(3);
    internal int? Player { get; private set; }
    internal bool Pick(int index)
    {
        if (Player != null || index is < 0 or > 2) return false;
        Player = index;
        return true;
    }
    internal int Outcome => Player is int user ? Compare(user, Agent) : throw new InvalidOperationException();
    internal static int Compare(int player, int agent) => ((player - agent + 3) % 3) switch { 0 => 0, 1 => 1, _ => -1 };
}
