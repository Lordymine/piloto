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
        new DelegateHandler(),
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
        var handler = For(step);
        context.Token.ThrowIfCancellationRequested();
        context.Observed = context.Last;
        if (handler.ChecksControlFirst) context.Observed = context.Check();
        context.Desktop.Status(I18n.Tr(step.action.Replace("_", " ") + "…"));
        step = handler.Prepare(step, context);
        if (admit?.Invoke(step) is string refused) throw new SandboxRefusedException(refused);
        var before = context.LocalOnly ? new Before() : await context.Guard.BeforeStep(step, context.CheckAsync);
        context.Token.ThrowIfCancellationRequested();
        if (before.Pressed)
        {
            // The guard activated the button natively: no pointer input, only the after-step comparison.
            await context.Delay(55);
            return await context.Verify(step);
        }
        return await handler.ExecuteAsync(step, before, context);
    }
}
