// type.
namespace Piloto.Actions.Handlers;

/// <summary><c>type</c>: types the text in chunks of 60 code points, checking for a takeover before each one. Reviewed.</summary>
internal sealed class TypeHandler : StepHandler
{
    /// <inheritdoc/>
    internal override string Action => "type";
    /// <inheritdoc/>
    protected override bool RequiresText => true;
    /// <inheritdoc/>
    internal override bool Mutates => true;
    /// <inheritdoc/>
    internal override bool NeedsReview(Step step) => true;

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        foreach (var chunk in Chunks(step.text!, 60))
        {
            context.Check();
            context.Desktop.Type(chunk);
            await context.Delay(12);
        }
        bool settled = await context.Settle(step);
        // A field that exposes its value and does not hold the text: the focus may have been elsewhere.
        if (!context.LocalOnly && await context.Guard.FocusedValue() is string value && !Landed(value, step.text!))
            context.Append("The text is not in the focused field. Check where the focus is before typing again.");
        return settled;
    }

    /// <summary>
    /// Whether the typed text appears in the field's value: letters and digits only, ignoring case, so masks and
    /// formatting (phone numbers, upper-cased input) still match. An empty value never holds the text.
    /// </summary>
    internal static bool Landed(string value, string text)
    {
        static string Plain(string s) => new(s.Where(char.IsLetterOrDigit).ToArray());
        var typed = Plain(text);
        return typed.Length == 0 || Plain(value).Contains(typed, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>text.match(/.{1,60}/gsu): splits by Unicode code points, never in the middle of a surrogate pair.</summary>
    internal static IEnumerable<string> Chunks(string text, int size)
    {
        // Code points, with a lone surrogate kept as its own unit (Rune would replace it with U+FFFD).
        var points = new List<string>();
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length
                && char.IsLowSurrogate(text[i + 1])) { points.Add(text.Substring(i, 2)); i++; }
            else points.Add(text[i].ToString());
        }
        for (int i = 0; i < points.Count; i += size)
            yield return string.Concat(points.Skip(i).Take(size));
    }
}
