// The review, the frames, the guard and the executor of every batch.
using Piloto.Desktop;
using Piloto.Infrastructure;
using static Piloto.Desktop.Win32;
namespace Piloto.Actions;

internal sealed partial class ActionService
{
    StepGuard? stepGuard;
    Executor? executor;
    string lastResult = "";
    int reviewCount;
    int reviewGeneration;

    TaskCompletionSource<bool>? approval;
    ReviewPanel? reviewPanel;

    /// <summary>The open proposal, answered by the panel, by a spoken confirmation or by Ctrl+Shift+Enter (a test may
    /// put one in its place).</summary>
    internal TaskCompletionSource<bool>? Approval { get => approval; set => approval = value; }

    /// <summary>The review panel on screen, or null.</summary>
    internal ReviewPanel? Panel => reviewPanel;

    /// <summary>A proposal's panel is on screen (its plan is set): the bar shows "Confirme a ação" right away.</summary>
    internal event Action? ProposalShown;

    /// <summary>The executor, if already created (a test clears its admission hook), or null.</summary>
    internal Executor? CreatedExecutor => executor;

    /// <summary>The guard of all steps, created on first use.</summary>
    internal StepGuard Guard => stepGuard ??= new StepGuard(new ControlAccess(new WindowsControls(), 2000),
        () => Piloto.Desktop.Monitors.All,
        ReadFrame, Approve, CapturedFrame.PatchMatches, step => ((IDesktop)Driver).Mark(step))
        { IndependentFields = () => PointerMode == "independent", TrackLabel = Driver.MarkLocated, PointPixels = Driver.PointPixels };
    /// <summary>The executor of all batches, created on first use.</summary>
    internal Executor Executor => executor ??= new Executor(Driver, Guard, Shortcuts, () => approval != null,
        () => { liveWatch?.Dispose(); liveWatch = null; }, DelegateTask, SetZoom);

    // The region (0–1000 of the desktop) the model's images show, or null for the whole desktop.
    RectangleF? zoom;
    /// <summary>The region the model's images show, or null (the tests read it).</summary>
    internal RectangleF? Zoom => zoom;
    /// <summary>Sets (or clears) the region the model's images show.</summary>
    internal void SetZoom(RectangleF? region) => zoom = region;

    /// <summary>
    /// The image region of a 0–1000 desktop region: the frame is the (scaled) whole desktop, so both axes scale by
    /// their own factor; the result is clamped to the image.
    /// </summary>
    internal static Rectangle ImageRegion(RectangleF region, Rectangle desktop, Size image)
    {
        if (desktop.Width <= 0 || desktop.Height <= 0 || image.Width <= 0 || image.Height <= 0) return Rectangle.Empty;
        double sx = image.Width / (double)desktop.Width, sy = image.Height / (double)desktop.Height;
        var wanted = Rectangle.FromLTRB(
            (int)Math.Floor(region.X * desktop.Width / 1000d * sx), (int)Math.Floor(region.Y * desktop.Height / 1000d * sy),
            (int)Math.Ceiling((region.X + region.Width) * desktop.Width / 1000d * sx),
            (int)Math.Ceiling((region.Y + region.Height) * desktop.Height / 1000d * sy));
        return Rectangle.Intersect(wanted, new Rectangle(Point.Empty, image));
    }

    /// <summary>Runs a delegated sub-agent turn (the <c>delegate</c> step): it reads only and answers with text.</summary>
    internal Task<string> DelegateTask(Subagent.Delegation delegation, CancellationToken ct) =>
        Connection.Delegate(delegation, SubagentFrame, delegation.CanAct ? RunActingSteps : RunSubagentSteps, ct);

    // A capture that meets a review is discarded; beside other sub-agents that is usual, so it is taken again.
    async Task<string?> SubagentFrame()
    {
        int mine = epoch;
        while (mine == epoch)
        {
            if (await ModelFrame(background: true, park: false) is { } frame) return frame.Url;
            await Task.Delay(50);
        }
        return null;
    }

    // One review panel: sub-agents that run together ask in turn.
    readonly SemaphoreSlim subagentReview = new(1, 1);
    async Task ReviewSubagentStep(Step step, CancellationToken ct)
    {
        if (!StepGuard.RequiresApproval(step)) return;
        await subagentReview.WaitAsync(ct);
        try
        {
            if (!await Approve(new Approval(step, null, "", ct))) throw new InvalidOperationException("Action cancelled");
            ct.ThrowIfCancellationRequested();
        }
        finally { subagentReview.Release(); }
    }

    /// <summary>
    /// Runs the steps of a sub-agent that may change the desktop: it gets its own guard and executor (the main batch's
    /// guard is never disturbed), while a step that needs confirmation still opens the bar's one review panel (the
    /// main batch is suspended, so there is only one). The steps are validated again first.
    /// </summary>
    internal async Task<string> RunActingSteps(Step[] steps, CancellationToken ct)
    {
        steps = StepRules.Validate(StepRules.Nodes(steps));
        using var guard = new StepGuard(new ControlAccess(new WindowsControls(), 2000),
            () => Piloto.Desktop.Monitors.All, ReadFrame, Approve, CapturedFrame.PatchMatches, step => ((IDesktop)Driver).Mark(step))
        { IndependentFields = () => PointerMode == "independent", TrackLabel = Driver.MarkLocated, PointPixels = Driver.PointPixels };
        var executor = new Executor(Driver, guard, Shortcuts, () => approval != null,
            () => { liveWatch?.Dispose(); liveWatch = null; });
        var context = new ActionContext(executor, Driver, guard, false, null, steps.Length, ct, subagent: true);
        using var pointer = Driver.BeginPointer(steps, false);
        for (int index = 0; index < steps.Length; index++)
        {
            context.Index = index;
            if (!await ActionDispatcher.RunAsync(steps[index], context, Executor.Admit)) break;
        }
        return context.Result;
    }

    /// <summary>
    /// Runs the sub-agent's read-only steps: the outer batch is still executing, so they go straight to the handlers
    /// in their own context (a second Executor.Act would refuse as "Another action is pending", and the guard is not
    /// needed since nothing changes). A step that needs a review (a local file, an MCP server) still asks for it.
    /// </summary>
    internal async Task<string> RunSubagentSteps(Step[] steps, CancellationToken ct)
    {
        var context = new ActionContext(Executor, Driver, Guard, true, null, steps.Length, ct, subagent: true);
        for (int index = 0; index < steps.Length; index++)
        {
            context.Index = index;
            await ReviewSubagentStep(steps[index], ct);
            if (!await ActionDispatcher.RunAsync(steps[index], context, Executor.Admit)) break;
        }
        return context.Result;
    }

    // media("frame"): the guard compares the same ≤1440 px frames that models receive.
    // media("frame") rejects after 25 s with "Screen capture timed out."
    async Task<object?> ReadFrame()
    {
        Point? pointer = PointerMode == "independent" ? ((IDesktop)Driver).Cursor() : null;
        var capture = Task.Run(() =>
        {
            using var timing = Piloto.Infrastructure.Timing.Shared.Measure("capture.frame");
            using var bare = Piloto.Desktop.Capture.Screen(cursor: false);
            using var full = (Bitmap)bare.Clone();
            if (pointer is Point p)
            {
                using var graphics = Graphics.FromImage(full);
                var scale = CursorOverlay.ScaleAt(p);
                using var arrow = CursorOverlay.AgentImage(scale);
                var hotspot = CursorOverlay.Hotspot(scale);
                graphics.DrawImageUnscaled(arrow, p - (Size)Monitors.All.Location - new Size(hotspot, hotspot));
            }
            else Piloto.Desktop.Capture.DrawPointer(full);
            var frame = new CapturedFrame(Piloto.Desktop.Capture.Scaled(full), Piloto.Desktop.Capture.Scaled(bare));
            // Encode the JPEG here, on the worker: the UI thread only reads the cached data URL later.
            _ = frame.Url;
            return frame;
        });
        try
        {
            var result = await capture.WaitAsync(TimeSpan.FromSeconds(25));
            if (Piloto.Infrastructure.Timing.Shared.Due("capture.frame"))
                DiagnosticLog.Write("timing: " + Piloto.Infrastructure.Timing.Shared.Report());
            return result;
        }
        catch (TimeoutException)
        {
            _ = capture.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Image.Dispose(); }, TaskScheduler.Default);
            throw new TimeoutException("Screen capture timed out.");
        }
    }
    /// <summary>
    /// Runs a batch through the shared executor: validates the steps (StepRules.Validate, with the app catalog when there is
    /// a dynamic open) and calls Executor.Act. The caller owns the request's token. <c>picked</c>: choice made in the bar.
    /// </summary>
    internal async Task<string> Execute(Step[] steps, bool localOnly, CancellationToken ct, WindowsApp? picked = null,
        WindowsApps.Budget? budget = null)
    {
        if (Conversation.PointingOnly && steps.Any(s => s.action is not ("label" or "board" or "line" or "box" or "zoom")))
            throw new PausedException("Este pedido permite apenas apontar na tela.");
        // One catalog budget per request or model batch (never one inherited from another request's context).
        budget ??= new WindowsApps.Budget();
        var validated = new WindowsApp[]?[steps.Length];
        if (picked != null)
        {
            // The bar's own pick is revalidated by its identity in the refreshed catalog, not by its title: a
            // literal title such as "Programa X.exe" or "Notas - Beta" is a catalog entry, not a path from a model.
            if (steps is not [{ action: "open" }]) throw new InvalidDataException("Unsupported app");
            picked = await Piloto.Desktop.WindowsApps.Current(picked, budget, ct);
        }
        else
        {
            // act() validates every batch, local or not, before the first input, against one fresh snapshot.
            var snapshot = steps.Any(s => s.action == "open" && !StepRules.AppNames.Contains(StepRules.AppName(s.text ?? "")))
                ? await Piloto.Desktop.WindowsApps.Within(budget, ct) : null;
            // A turn replaced during that wait never reaches admission.
            ct.ThrowIfCancellationRequested();
            var original = steps;
            steps = snapshot == null ? StepRules.Validate(StepRules.Nodes(steps)) : StepRules.Validate(StepRules.Nodes(steps), snapshot);
            // Each dynamic step stays bound, by its index, to the entries it was accepted with: what the client accepted
            // must still be there by id (never a different app that took the same name meanwhile).
            if (snapshot != null)
                for (int i = 0; i < steps.Length; i++)
                    if (steps[i].action == "open" && steps[i].text is string name && !StepRules.AppNames.Contains(name))
                    {
                        var now = Piloto.Desktop.WindowsApps.Find(snapshot.Apps, name);
                        if (StepRules.Candidates(original[i]) is { } before)
                        {
                            now = now.Where(a => before.Any(b => string.Equals(a.Id, b.Id, StringComparison.OrdinalIgnoreCase))).ToArray();
                            if (now.Length == 0) throw new InvalidOperationException(I18n.Tr("The app changed. Ask again."));
                        }
                        validated[i] = now;
                    }
        }
        if (steps is not [{ action: "board", text: string payload }] ||
            !payload.StartsWith("interact:", StringComparison.Ordinal))
            Driver.RetireInteraction();
        bool own = source == null;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var pointer = Driver.BeginPointer(steps, localOnly);
        if (own) source = linked;
        try
        {
            return await Executor.Act(steps, localOnly, linked.Token,
                new OpenContext(picked, validated, budget, Agent: !localOnly && Agent.Goal != null));
        }
        finally { if (own && source == linked) source = null; }
    }
    /// <summary>JSON options to serialize steps without the null fields.</summary>
    internal static readonly System.Text.Json.JsonSerializerOptions StepJson =
        new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    /// <summary>A model batch: text answers go to the bar, actions run against the frame the model saw.</summary>
    internal async Task RunModelSteps(Step[] steps, Bitmap? frame, CancellationToken ct)
    {
        foreach (var answer in steps.Where(s => s.action == "answer")) Status = answer.text ?? "";
        var actions = steps.Where(s => s.action != "answer").ToArray();
        if (actions.Length == 0) { lastResult = ""; return; }
        await Guard.Observe(frame == null ? null : new CapturedFrame(Piloto.Desktop.Capture.Scaled(frame)));
        lastResult = await Execute(actions, false, ct);
        if (lastResult.Length > 0 && plan == null) Status = lastResult;
    }


    /// <summary>A typed command leaves the bar and gives focus back to the previous app.</summary>
    internal async Task Release(CancellationToken ct)
    {
        if (GetForegroundWindow() != Context.Window.Handle) return;
        // bar.blur(): without a previous app, focus leaves the bar for the desktop.
        SetForegroundWindow(frozen.Valid ? target : GetShellWindow());
        for (int i = 0; i < 12 && GetForegroundWindow() == Context.Window.Handle; i++) await Task.Delay(15, ct);
    }

    /// <summary>
    /// Hides the bar, reuses the guard's recent frame and discards a capture that crossed
    /// a review; null in that case or if the request changed.
    /// </summary>
    internal async Task<CapturedFrame?> ModelFrame(bool background = false, bool park = true)
    {
        int token = epoch;
        if (!background && park && BarVisibility.Park()) await Task.Delay(55);
        if (token != epoch || approval != null) return null;
        int count = reviewCount;
        if (!background) ObservedWindow = GetForegroundWindow();
        var frame = (!background ? Guard.TakeFrame() as CapturedFrame : null) ?? (CapturedFrame)(await ReadFrame())!;
        return token == epoch && count == reviewCount && approval == null ? frame : null;
    }

    // Approve: one pending proposal, non-activating panel, 24 s.
    // Advances when a review opens and when it closes: odd while one is open. Voice clips carry it.
    void ReviewAdvanced() { Interlocked.Increment(ref reviewGeneration); Voice.ReviewChanged(); Conversation.ReviewChanged(); }
    async Task<bool> Approve(Approval proposal)
    {
        if (proposal.Signal.IsCancellationRequested || approval != null) return false;
        // The proposal belongs to the window of this request: during continuous listening the user may have
        // switched apps since the microphone started, so the target is refreshed from the active window (the bar is
        // never a target; Track() keeps the previous app then).
        Track();
        if (last.Valid) { frozen = last; target = last.Window; }
        reviewCount++;
        var pending = approval = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ReviewAdvanced();
        plan = StepRules.ToPlan(proposal.Step); Bar.CanConfirm = true; deadline = Environment.TickCount64 + 24000;
        try
        {
            ShowApproval(proposal, allow => pending.TrySetResult(allow));
            ProposalShown?.Invoke();
            // Spoken confirmation is offered only when its local route can transcribe; otherwise say so.
            if (!Voice.SpokenReviewReady) Status = Tr("Confirm with the buttons: spoken confirmation needs the built-in Whisper.");
            using var stop = proposal.Signal.Register(() => pending.TrySetResult(false));
            using var expire = new CancellationTokenSource(24000);
            using var late = expire.Token.Register(() => pending.TrySetResult(false));
            bool allowed = await pending.Task;
            // Confirming from the bar focuses it. Give the destination its focus back before acting.
            if (allowed && frozen.Valid && GetForegroundWindow() == Context.Window.Handle)
            {
                SetForegroundWindow(target);
                for (int i = 0; i < 12 && GetForegroundWindow() == Context.Window.Handle; i++) await Task.Delay(15);
            }
            return allowed;
        }
        finally
        {
            if (approval == pending) { approval = null; ReviewAdvanced(); }
            // A later proposal owns the panel now: only this one's own state is cleared here.
            if (approval == null) { plan = null; Bar.CanConfirm = false; CloseReview(); }
        }
    }
    void ShowApproval(Approval proposal, Action<bool> answer)
    {
        CloseReview();
        var step = proposal.Step;
        var p = StepRules.ToPlan(step);
        bool click = step.action.Contains("click");
        var reviewApp = frozen;
        if (proposal.Item?.VisiblePoint is Point at)
        {
            using var shield = WindowsControls.Shield?.Invoke();
            var root = GetAncestor(WindowFromPoint(at), 2);
            reviewApp = new Destination(root, ProcessOf(root));
        }
        Bitmap? picture = (click || proposal.Item?.VisiblePoint != null || step.action == "copy_region") && proposal.Frame is CapturedFrame frame
            ? Review.Capture(frame.Seen, step).Picture(step) : null;
        string title = Tr(step.action switch
        {
            "click" => "Click", "double_click" => "Double-click", "right_click" => "Right-click", "append_text" =>
                step.DeleteSelection ? (step.Caret is { All: true } ? "Apagar todo o campo" : "Apagar seleção do Piloto") :
                step.Caret is { All: true } ? "Substituir todo o campo" :
                step.Caret is { Selected: true } ? "Substituir seleção do Piloto" :
                step.Caret != null ? "Inserir na posição do Piloto" : "Acrescentar ao fim do campo", "set_value" => "Set value", "toggle" => "Toggle control", "read_control" => "Read control", "record" => "Record screen",
            "copy_region" => "Copy screenshot", "press" => "Press keys", "type" => "Type text", "paste" => "Paste text", "drag" => "Drag",
                "window" => "Close window", "read_file" => "Read file", "search_text" => "Search in files", "find_files" => "Find files", "write_file" => "Write file", "edit_file" => "Edit file", "clipboard" => "Read clipboard",
                "remember" => "Remember", "forget" => "Forget", "open_path" => "Open file", "download" => "Download file", "mcp" => "Use MCP tool",
                _ => "Pointer",
        });
        string details = click
            ? (proposal.Item == null ? "" : proposal.Item.Name + " · ") + Math.Round(step.x!.Value / 10, MidpointRounding.AwayFromZero)
                + "%, " + Math.Round(step.y!.Value / 10, MidpointRounding.AwayFromZero) + "%"
            : step.action == "record" ? step.seconds + " s"
            : step.action == "copy_region" ? Tr("Replace the clipboard with a screenshot")
            : step.action == "drag" ? Math.Round(step.x!.Value / 10, MidpointRounding.AwayFromZero) + "%, "
                + Math.Round(step.y!.Value / 10, MidpointRounding.AwayFromZero) + "% → "
                + Math.Round(step.x2!.Value / 10, MidpointRounding.AwayFromZero) + "%, "
                + Math.Round(step.y2!.Value / 10, MidpointRounding.AwayFromZero) + "%"
            : step.action == "window" ? step.target ?? Tr("Active window")
            : step.action == "clipboard" ? Tr("The clipboard text goes to the model")
            : step.action == "read_file" ? Piloto.Actions.Handlers.ReadFileHandler.Parse(step.text).Path
            : step.action == "search_text" && Piloto.Actions.Handlers.SearchTextHandler.Parse(step.text) is var search
                ? search.Query + " · " + search.Root
            : step.action == "find_files" && Piloto.Actions.Handlers.FindFilesHandler.Parse(step.text) is var find
                ? find.Pattern + " · " + find.Root
            : step.action == "write_file" ? Piloto.Actions.Handlers.WriteFileHandler.Parse(step.text).Path
            : step.action == "edit_file" ? Piloto.Actions.Handlers.EditFileHandler.Parse(step.text).Path
            : step.Caret != null && step.text is "\r\n" or "\r" ? "Quebra de linha"
            : step.Caret != null && step.text == " " ? "Espaço"
            : step.text ?? "";
        if (proposal.Item?.VisiblePoint != null) details = proposal.Item.Name + " · " + details;
        if (step.Caret is { Selected: true, All: false } range)
            details += $" · intervalo {range.Start + 1}–{range.End} (UTF-16)";
        var panel = new ReviewPanel(title, details, picture, reviewApp.Name);
        // The panel keeps clear of the point the step acts on.
        if (step.x is double sx && step.y is double sy)
        {
            var screen = Piloto.Desktop.Monitors.All;
            panel.Avoid = new Point(screen.X + (int)(sx * screen.Width / 1000), screen.Y + (int)(sy * screen.Height / 1000));
        }
        reviewPanel = panel;
        panel.Answer += allow => { if (reviewPanel == panel) answer(allow); };
        panel.Show();
    }
    async Task ConfirmPending()
    {
        var pending = approval;
        if (pending == null) return;
        if (Environment.TickCount64 >= deadline || reviewPanel is not { Visible: true }) { pending.TrySetResult(false); return; }
        // Ctrl+Shift+Enter must be released first so it never reaches the destination.
        for (int i = 0; i < 100 && (GetAsyncKeyState(16) < 0 || GetAsyncKeyState(17) < 0 || GetAsyncKeyState(13) < 0);
            i++) await Task.Delay(15);
        pending.TrySetResult(!(GetAsyncKeyState(16) < 0 || GetAsyncKeyState(17) < 0 || GetAsyncKeyState(13) < 0));
    }

    /// <summary>
    /// An unverified last step changes the message; the guard and the bar are reset and the
    /// agent's goal ends.
    /// </summary>
    internal void Finish(string message)
    {
        Driver.RetireInteraction();
        // disarm(); busy = false; a finished request also ends the wait for a second Esc.
        escapeArmed = false;
        recoveries = 0;
        Connection.CloseSubagents();
        // A finished request ends its goal (the plan stays shown).
        Agent.EndGoal();
        // Finish receives app statuses and model answers alike, so its content is never logged (only the length);
        // internal stop reasons are logged where they arise (StopAll, recoveries).
        Log($"end: message of {message.Length} characters");
        liveWatch?.Dispose(); liveWatch = null; Connection.Busy = false;
        Window.TrayTip(Voice.Listening ? Connection.ListeningTip() : "Piloto");
        if (stepGuard?.Unverified == true) message = Tr("No visible change. Check the result before continuing.");
        stepGuard?.Reset();
        BarVisibility.Restore();
        Status = message;
        if (!Voice.Listening) Connection.StartIdle();
        WatchEscape();
        // A delegated goal returns this answer to the conversation.
        Conversation.GoalFinished(message);
    }
    /// <summary>The connection's idle tick: closes the chat when there is no request, review or listening.</summary>
    internal void IdleClose()
    {
        Connection.StopIdle();
        if (source != null || approval != null || Voice.Listening) return;
        Connection.StopChat();
    }
    /// <summary>Closes and disposes the review panel, if any.</summary>
    internal void CloseReview()
    {
        var old = reviewPanel;
        reviewPanel = null;
        old?.Dispose();
    }
}
