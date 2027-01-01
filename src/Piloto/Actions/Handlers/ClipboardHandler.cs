// clipboard: reads or writes the text clipboard.
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>clipboard</c>: with text, copies it to the clipboard (instant for long text); without text, returns what is in it.
/// Reading is reviewed (the clipboard may hold private text); writing is not. No input is sent to the screen.
/// </summary>
internal sealed class ClipboardHandler : StepHandler
{
    /// <summary>The most clipboard text returned to the model.</summary>
    internal const int MaxChars = 20000;

    /// <summary>The clipboard access (tests replace it): the text or null, and setting it.</summary>
    internal static Func<string?> Read = () => System.Windows.Forms.Clipboard.ContainsText()
        ? System.Windows.Forms.Clipboard.GetText() : null;
    internal static Action<string> Write = text => System.Windows.Forms.Clipboard.SetText(text);

    /// <inheritdoc/>
    internal override string Action => "clipboard";
    /// <summary>Reading may expose private text: it waits for approval. Writing does not.</summary>
    internal override bool NeedsReview(Step step) => string.IsNullOrEmpty(step.text);
    /// <summary>Nothing is sent to the screen: an unchanged screen is not a failed input.</summary>
    internal override bool Untargeted(Step step) => true;
    /// <summary>No pointer or keyboard input: nothing to take over.</summary>
    internal override bool ChecksControlFirst => false;

    /// <inheritdoc/>
    internal override Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        context.Append(Run(step.text, Read, Write));
        return Task.FromResult(true);
    }

    /// <summary>
    /// Copies the text when there is one (the result is "Copied."); otherwise returns the clipboard, up to
    /// <see cref="MaxChars"/> characters, or "(empty clipboard)" when empty.
    /// </summary>
    internal static string Run(string? text, Func<string?> read, Action<string> write)
    {
        if (!string.IsNullOrEmpty(text)) { write(text); return "Copied."; }
        var content = read();
        if (string.IsNullOrEmpty(content)) return "(empty clipboard)";
        return content.Length > MaxChars ? content[..MaxChars] + "…" : content;
    }
}