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
        return await context.Settle(step);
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
