// Each step of a batch goes to the handler of its action.
using Piloto.Actions.Handlers;
using Piloto.Infrastructure;
namespace Piloto.Actions;

/// <summary>
/// Registry of the desktop tool's actions: one <see cref="StepHandler"/> per action name. Validation
/// (<see cref="StepRules"/>), the guard (<see cref="StepGuard"/>) and the executor (<see cref="Executor"/>) ask it for a
/// step's handler instead of keeping their own lists of action names.
/// </summary>
/// <remarks>
/// To add an action: write a <see cref="StepHandler"/> in <c>Actions/Handlers</c> and include it in
/// <see cref="Handlers"/>. The registration order is the order of <see cref="StepRules.Actions"/>.
/// </remarks>
internal static class ActionDispatcher
{
    /// <summary>All handlers, in the order of the tool's action list.</summary>
    internal static readonly IReadOnlyList<StepHandler> Handlers =
    [
        new OpenHandler(), new MoveHandler(), new ClickHandler(), new DoubleClickHandler(), new RightClickHandler(), new SetValueHandler(), new ToggleHandler(), new ReadControlHandler(), new ZoomHandler(),
        new ScrollHandler(), new PressHandler(), new TypeHandler(), new PasteHandler(), new LabelHandler(), new BoxHandler(), new LineHandler(),
        new CopyRegionHandler(), new RecordHandler(), new WaitHandler(), new DragHandler(), new WindowHandler(), new VolumeHandler(),
        new FetchHandler(), new ReadFileHandler(), new WriteFileHandler(), new RememberHandler(), new ForgetHandler(), new WebSearchHandler(),
        new ClipboardHandler(), new FocusWindowHandler(), new OpenUrlHandler(), new EditFileHandler(), new FindFilesHandler(), new SearchTextHandler(), new RenderHandler(), new BrowserHandler(), new OpenPathHandler(), new DownloadHandler(), new McpHandler(),
        new DelegateHandler(), new BoardHandler(), new SetValueHandler(append: true),
    ];

    static readonly Dictionary<string, StepHandler> byAction = Handlers.ToDictionary(h => h.Action, StringComparer.Ordinal);

    /// <summary>The registered action names, in registration order.</summary>
    internal static readonly string[] Actions = [.. Handlers.Select(h => h.Action)];

    /// <summary>Handler of an action name (ordinal, as the model sent it), or null for an unknown action.</summary>
    internal static StepHandler? Find(string? action) => action != null && byAction.TryGetValue(action, out var handler) ? handler : null;

    /// <summary>Handler of a step's action; an unknown action throws "Unsupported action".</summary>
    internal static StepHandler For(Step step) => Find(step.action) ?? throw new InvalidDataException("Unsupported action");

    /// <summary>
    /// Runs one step of a batch: takeover check, status line, handler preparation, sandbox
    /// admission (<paramref name="admit"/>), the guard's <c>BeforeStep</c> (review, reference frame, native activation of
    /// a centered button) and the handler. Says whether the batch continues.
    /// </summary>
    internal static async Task<bool> RunAsync(Step step, ActionContext context, Func<Step, string?>? admit)
    {
        context.Token.ThrowIfCancellationRequested();
        if (!context.LocalOnly && (step.action is "type" or "paste" or "press") &&
            context.Desktop.ResolveEdit() is { } caret)
        {
            if (admit?.Invoke(step) is string denial) throw new SandboxRefusedException(denial);
            bool delete = false;
            if (step.action == "press")
            {
                var key = step.text?.Trim().ToLowerInvariant();
                // A private Enter is a reviewed line break, never a global submit.
                if (key == "space" || (key is "enter" or "shift+enter" && caret.Multiline))
                    step = new Step("type", key == "space" ? " " : "\r\n");
                else
                {
                    delete = key is "backspace" or "delete";
                    caret = key switch
                    {
                        "primary+a" or "ctrl+a" => caret with { Anchor = 0, Offset = caret.Length, Column = null },
                        "ctrl+shift+home" or "primary+shift+home" => caret with { Offset = 0, Anchor = caret.Anchor ?? caret.Offset, Column = null },
                        "ctrl+shift+end" or "primary+shift+end" => caret with { Offset = caret.Length, Anchor = caret.Anchor ?? caret.Offset, Column = null },
                        "ctrl+home" or "primary+home" => caret with { Offset = 0, Anchor = null, Column = null },
                        "ctrl+end" or "primary+end" => caret with { Offset = caret.Length, Anchor = null, Column = null },
                        "home" or "end" or "up" or "down" or "shift+up" or "shift+down" or
                        "left" or "right" or "shift+left" or "shift+right" or "shift+home" or "shift+end" or
                            "backspace" or "delete" => await context.Guard.Navigate(caret, key),
                        _ => throw new PausedException("Paused · Unsupported background key. No global key was sent.")
                    };
                    if (!delete || !caret.Selected)
                    {
                        context.Desktop.UpdateCaret(caret);
                        context.Append(delete ? "Nothing to delete." : "Agent selection updated in background field.");
                        return true;
                    }
                }
            }
            var bounds = context.Bounds;
            // Native multiline Edit counts CRLF as two UTF-16 positions.
            var replacement = step.text?.ReplaceLineEndings(caret.Rich ? "\r" : "\r\n");
            step = new Step("append_text", replacement, (caret.Point.X - bounds.X) * 1000d / bounds.Width,
                (caret.Point.Y - bounds.Y) * 1000d / bounds.Height) { Caret = caret, DeleteSelection = delete };
        }
        var handler = For(step);
        context.KeyboardStep = step.action is "type" or "press" or "paste";
        using var recipient = context.KeyboardStep ? context.Desktop.BeginKeyboard(paste: step.action == "paste") : null;
        context.Observed = context.Last;
        if (handler.ChecksControlFirst) context.Observed = context.Check();
        context.Desktop.Status(I18n.Tr(step.action.Replace("_", " ") + "…"));
        step = handler.Prepare(step, context);
        if (admit?.Invoke(step) is string refused) throw new SandboxRefusedException(refused);
        var before = context.LocalOnly ? new Before() : await context.Guard.BeforeStep(step, context.CheckAsync);
        context.Token.ThrowIfCancellationRequested();
        if (before.Pressed)
        {
            // An accessibility click also moves the virtual pointer and ends any previous text selection.
            if (context.Mode == "independent" && before.Resolved is { x: double x, y: double y })
                context.Desktop.BindKeyboard(context.Physical(x, y));
            await context.Delay(55);
            return await context.Verify(step);
        }
        var result = await handler.ExecuteAsync(step, before, context);
        if (!context.LocalOnly && (context.KeyboardStep || step.action == "click"))
            context.Desktop.RememberSelection();
        return result;
    }
}
