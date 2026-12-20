// paste, a verified clipboard paste.
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>paste</c>: puts the text on the clipboard, checks that it is really there, sends the paste shortcut and puts the
/// previous clipboard back (when the text is still ours). Long text arrives at once instead of key by key. Reviewed
/// (it changes the screen) and checked against the focused field, like typing.
/// </summary>
internal sealed class PasteHandler : StepHandler
{
    /// <inheritdoc/>
    internal override string Action => "paste";
    /// <inheritdoc/>
    protected override bool RequiresText => true;
    /// <inheritdoc/>
    internal override bool Mutates => true;
    /// <inheritdoc/>
    internal override bool NeedsReview(Step step) => true;
    /// <inheritdoc/>
    // The clipboard content and the focused field are checked instead of the pixels of the whole screen.
    internal override bool ChecksFrame => false;

    /// <summary>How long the clipboard stays ours before the previous text is put back, in ms.</summary>
    internal const int RestoreDelay = 250;

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        var text = step.text!;
        context.Desktop.CheckKeyboard();
        var old = ClipboardHandler.Read();
        ClipboardHandler.Write(text);
        if (ClipboardHandler.Read() != text)
        {
            context.Append("Couldn’t put the text on the clipboard.");
            return true;
        }
        bool settled;
        try
        {
            context.Check();
            context.Desktop.Press("primary+v");
            await context.Delay(80);
            settled = await context.Settle(step);
            if (old != null) await context.Delay(RestoreDelay);
        }
        finally
        {
            // A changed recipient can abort the shortcut after preparation.
            if (old != null && ClipboardHandler.Read() == text) ClipboardHandler.Write(old);
        }
        if (!context.LocalOnly && await context.Guard.FocusedValue() is string value && !TypeHandler.Landed(value, text))
            context.Append("The text is not in the focused field. Check where the focus is before pasting again.");
        return settled;
    }
}
