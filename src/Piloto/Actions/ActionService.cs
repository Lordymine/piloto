// Stop, Finish, the command handler and the Esc shortcut: every request of the bar, typed or spoken, goes through
// here. The review and the frames are in ActionService.Review.cs,
// the client's request callbacks and the takeover monitor in ActionService.Requests.cs, and the steps of one request
// (app catalog, local command, local pointer, model) in ActionService.Steps.cs.
using System.Text.Json.Nodes;
using Piloto.App;
using Piloto.Bar;
using Piloto.Desktop;
using static Piloto.Desktop.Win32;
namespace Piloto.Actions;

/// <summary>
/// The bar's actions: the request in progress (<see cref="Work"/>, <see cref="StopAll"/>, <see cref="Finish"/>), its
/// review (<see cref="Approve"/>), the frames and the guard, the executor and its Windows driver
/// (<see cref="Driver"/>), the app launcher (<see cref="Launcher"/>), the takeover monitor and the Esc shortcut.
/// </summary>
internal sealed partial class ActionService : PilotService
{
    EscapeHook? escapeHook;
    bool escapeArmed;
    long escapeTime = long.MinValue / 2;
    int recoveries;
    Destination last, frozen;

    /// <summary>Creates the action service with its driver and its launcher, and loads the pointer tolerance.</summary>
    internal ActionService(PilotServices services) : base(services)
    {
        Driver = new DesktopDriver(this);
        Launcher = new AppLauncher(this);
        PointerMode = PointerTolerance.Load();
    }

    /// <summary>The Windows driver used by the executor.</summary>
    internal DesktopDriver Driver { get; }

    /// <summary>The app picker and launcher.</summary>
    internal AppLauncher Launcher { get; }

    /// <summary>The screen recorder (for the driver).</summary>
    internal RecordingService Recorder => Recording;

    /// <summary>The bar's visibility during the actions.</summary>
    internal Visibility BarVisibility => Window.BarVisibility;

    /// <summary>The local commands and their sequences.</summary>
    internal Piloto.Local.LocalCommands Shortcuts { get; } = new();

    CancellationTokenSource? source;
    Plan? plan;
    IntPtr target;

    /// <summary>The request in progress (cancelled by Stop, Esc or a newer request); a test may set one.</summary>
    internal CancellationTokenSource? Source { get => source; set => source = value; }

    /// <summary>The proposal under review (its plan), or null.</summary>
    internal Plan? Proposal => plan;

    /// <summary>The request's target window.</summary>
    internal IntPtr Target => target;

    /// <summary>Epoch: a stopped request never reports its late error.</summary>
    internal int Epoch => epoch;
    int epoch;

    /// <summary>Counts the commands: a newer one replaces the request in progress.</summary>
    internal int Commands => commands;
    int commands;

    long deadline;
    string? requestText;

    /// <summary>The request being worked on, remembered as a quick suggestion when it ends (never the answer); a
    /// test may set it.</summary>
    internal string? RequestText { get => requestText; set => requestText = value; }

    /// <summary>The wait for the installed-app catalog of the request in progress.</summary>
    internal CancellationTokenSource? CatalogWait => catalogWait;
    CancellationTokenSource? catalogWait;

    /// <summary>The pointer tolerance ("pointerMode" preference).</summary>
    internal string PointerMode { get; private set; }

    /// <summary>The last app the bar saw in the foreground.</summary>
    internal Destination Last => last;

    /// <summary>The app the request was frozen on.</summary>
    internal Destination Frozen => frozen;

    /// <summary>The tray's "Confirm actions" follows Settings (and vice versa).</summary>
    internal event Action<bool>? ConfirmChanged;

    /// <summary>The Esc shortcut (a test sends it the hotkey message), or null before the first registration.</summary>
    internal EscapeHook? Escape => escapeHook;

    /// <summary>Time (TickCount64, ms) when the open proposal expires; a test moves it into the past.</summary>
    internal long Deadline { get => deadline; set => deadline = value; }

    /// <summary>The Esc shortcut is registered now.</summary>
    internal bool EscapeRegistered => escapeHook?.Registered == true;

    /// <summary>Releases the Esc shortcut so that an Escape step reaches the active app.</summary>
    internal void ReleaseEscape() => escapeHook!.Unregister();

    /// <summary>Interrupts the live client's turn.</summary>
    internal void InterruptClient() => Connection.Client?.Interrupt();

    /// <summary>The 40 ms tick (BarWindow timer, UI thread): the Esc shortcut and the expiry of a proposal.</summary>
    internal void Tick()
    {
        Driver.FlushSession();
        WatchEscape();
        if (plan != null && Environment.TickCount64 > deadline) { ResetPlan(); Status = Tr("Action expired. Ask again."); }
    }

    /// <summary>The window closes: the Esc shortcut and the review panel go away.</summary>
    protected override void OnStop() { Driver.EndSession(); Driver.CloseBoard(); escapeHook?.Dispose(); CloseReview(); }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing) { Driver.Dispose(); stepGuard?.Dispose(); }
        base.Dispose(disposing);
    }

    /// <summary>
    /// The review a voice clip belongs to: the number of the open proposal (generation counter; odd while one is
    /// open).
    /// </summary>
    internal int ReviewToken => Volatile.Read(ref reviewGeneration);
    /// <summary>The generation indicates an open review (odd number).</summary>
    internal static bool ReviewOpen(int review) => (review & 1) == 1;
    /// <summary>A spoken "cancel" skips the open review and the next one (both generations end).</summary>
    internal void SkipReview() => Interlocked.Add(ref reviewGeneration, 2);
    // Epoch: a stopped request never reports its late error.
    /// <summary>
    /// watchEscape(): keeps the Esc shortcut registered while Esc stops something, and for 1050 ms after a first
    /// press.
    /// </summary>
    internal void WatchEscape()
    {
        escapeHook ??= new EscapeHook(() => Post(EscapePressed));
        if (EscapeStops && !Context.Disposed) escapeHook.Register(); else escapeHook.Unregister();
    }
    /// <summary>
    /// The Esc press (posted to the UI thread): stops everything; a second press within 1 s also hides the bar
    /// and releases Esc.
    /// </summary>
    internal void EscapePressed()
    {
        if (Driver.EndEditing()) return;
        if (Driver.HasBoard && !WorkPending && !Voice.Listening)
        {
            Driver.CloseBoard(user: true);
            WatchEscape();
            return;
        }
        Voice.StopWaiting();
        long now = Environment.TickCount64;
        bool second = now - escapeTime < 1000;
        escapeTime = now;
        StopAll(second ? "" : Tr("Paused · Esc again to close"));
        // The first press keeps Esc for the second one; the second hides the bar and releases it.
        escapeArmed = !second;
        if (second) Window.HideBar();
        WatchEscape();
    }
    // Esc stops work, a review, a busy live turn or listening; a second press soon after closes.
    // After a first press Esc stays registered for 1050 ms; any stop() ends that.
    // A cancelled request still unwinding no longer holds Esc.
    /// <summary>
    /// Any work in progress of a request: what Stop, Esc, a monitor change and closing end.
    /// </summary>
    internal bool AwaitingModel => Connection.Busy;
    internal bool WorkPending => source != null || catalogWait != null || approval != null || Connection.Busy;
    /// <summary>
    /// Esc stops something now. While the app picker is open, Esc belongs entirely to it (it never stops the
    /// voice session or the request).
    /// </summary>
    internal bool EscapeStops => !Launcher.Selecting
        && (source is { IsCancellationRequested: false } || catalogWait is { IsCancellationRequested: false } || approval != null
        || Connection.Busy || Voice.Listening || Driver.HasBoard || escapeArmed && Environment.TickCount64 - escapeTime < 1050);
    /// <summary>
    /// Cancelling clears what is pending synchronously: the proposal ends at once (the epoch advances, marks, review and
    /// guard are reset).
    /// </summary>
    internal void ResetPlan()
    {
        epoch++;
        Driver.RetireInteraction();
        Driver.ClearMarks();
        if (approval is { } open) { approval = null; ReviewAdvanced(); open.TrySetResult(false); }
        CloseReview();
        stepGuard?.Reset();
        plan = null;
        Bar.CanConfirm = false;
    }
    /// <summary>
    /// Entry point of every bar request (buttons, Enter, delegated conversation), via act(): first local commands,
    /// then the local pointer, then the selected model. <c>execute</c>: confirms the pending proposal instead.
    /// </summary>
    internal async Task Work(bool execute)
    {
        if (execute) { await ConfirmPending(); return; }
        // A request from the person: "… em tempo real" (or "assistir: …") starts the continuous watch, another
        // request ends it (the watch's own turns are not the person taking over).
        if (!watchingTurn)
        {
            if (watchStop is { IsCancellationRequested: false })
            {
                if (WatchCommand(Bar.Request) is { Length: > 0 }) { Bar.Request = ""; Status = Tr("Already watching"); return; }
                StopWatch();
            }
            else if (WatchCommand(Bar.Request) is { Length: > 0 } watching)
            {
                Bar.Request = "";
                _ = StartWatch(watching);
                return;
            }
        }
        if (Launcher.Selecting || Piloto.Compat.Js.Trim(Bar.Request).Length == 0) return;
        if (!Conversation.QuietRequest && !watchingTurn &&
            Piloto.Local.Shortcuts.Spoken(Bar.Request) is "lembrar desenhos" or "esquecer desenhos")
        {
            bool enable = Piloto.Local.Shortcuts.Spoken(Bar.Request) == "lembrar desenhos";
            Bar.Request = "";
            Driver.RememberDrawings(enable);
            return;
        }
        if (!Conversation.QuietRequest && !watchingTurn)
        {
            var command = Piloto.Local.Shortcuts.Spoken(Bar.Request);
            if (await TaskCommand(command)) return;
            if (Driver.RecoveryCommand(command)) { Bar.Request = ""; return; }
            if (command is "retomar ultima partida" or "continuar ultima partida")
            {
                Bar.Request = "";
                await ResumeLastGame();
                return;
            }
        }
        if (!Conversation.QuietRequest && Piloto.Local.Shortcuts.Spoken(Bar.Request) == "salvar partida")
        {
            Bar.Request = "";
            if (!Driver.PromptSaveGame()) Status = "Para salvar, aguarde sua vez em um quadro interativo.";
            return;
        }
        if (Driver.AnswerChoice(Bar.Request)) { Bar.Request = ""; return; }
        commands++;
        recoveries = 0;
        Log(Conversation.QuietRequest ? $"live conversation request ({Bar.Request.Length} characters)" : "request: " + Bar.Request);
        var text = Bar.Request;
        if (!WorkPending && !Conversation.QuietRequest &&
            Piloto.Local.Shortcuts.Spoken(text) is "retomar partida" or "abrir partida salva" or "continuar partida salva")
        {
            using var picker = new OpenFileDialog
            {
                Filter = InteractionArchive.Filter, Title = "Retomar partida", RestoreDirectory = true, CheckFileExists = true
            };
            if (picker.ShowDialog() != DialogResult.OK) return;
            InteractionArchive saved;
            try { saved = InteractionArchive.Read(picker.FileName); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            { Finish("Não foi possível abrir a partida. " + e.Message); return; }
            var choice = Connection.CodexSelected && Connection.Configured() ?
                MessageBox.Show("Continuar com o ChatGPT? Após sua jogada, o Piloto enviará o pedido salvo, o quadro, o histórico e a escolha. Selecione Não para jogar apenas as etapas locais.",
                    "Retomar partida", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) : DialogResult.No;
            if (choice == DialogResult.Cancel || WorkPending) return;
            await TakeOver(text, null, null, new Piloto.Desktop.WindowsApps.Budget(), saved, choice == DialogResult.Yes);
            return;
        }
        if (!WorkPending && !Conversation.QuietRequest &&
            Piloto.Local.Shortcuts.Spoken(text) is "abrir quadro salvo" or "abrir desenho salvo")
        {
            using var picker = new OpenFileDialog
            {
                Filter = InkArchive.Filter, Title = "Abrir quadro do Piloto", RestoreDirectory = true, CheckFileExists = true
            };
            if (picker.ShowDialog() != DialogResult.OK) return;
            try { Driver.OpenArchive(picker.FileName); Finish("Quadro aberto."); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            { Finish("Não foi possível abrir o quadro. " + e.Message); }
            return;
        }
        if (Driver.BoardCommand(text))
        {
            Finish(Tr("Done"));
            return;
        }
        var memory = Piloto.Infrastructure.Memory.Command(text);
        if (memory.Kind != Piloto.Infrastructure.Memory.Kind.None)
        {
            var store = Piloto.Infrastructure.Memory.Shared;
            string reply;
            switch (memory.Kind)
            {
                case Piloto.Infrastructure.Memory.Kind.Remember:
                    reply = store.Remember(memory.Text) ? "Remembered." : "Nothing to remember.";
                    break;
                case Piloto.Infrastructure.Memory.Kind.Forget:
                    reply = store.Forget(memory.Text) > 0 ? "Forgotten." : "Nothing to forget.";
                    break;
                case Piloto.Infrastructure.Memory.Kind.List:
                    reply = store.Describe();
                    break;
                default:
                    var count = store.Clear();
                    reply = count > 0 ? $"Forgot {count} memories." : "Nothing remembered.";
                    break;
            }
            Finish(reply);
            return;
        }
        if (Piloto.Infrastructure.ConversationLog.Asks(text))
        {
            Finish(Piloto.Infrastructure.ConversationLog.Shared.Describe());
            return;
        }
        if (Piloto.Infrastructure.ConversationLog.Forget(text))
        {
            var count = Piloto.Infrastructure.ConversationLog.Shared.Clear();
            // A new conversation also starts a new ChatGPT thread when the thread is kept.
            var thread = Connection.ClearThread();
            Finish(count > 0 ? $"Forgot {count} earlier exchanges." + (thread ? " A new ChatGPT thread will start." : "")
                : thread ? "A new ChatGPT thread will start." : "Nothing to forget.");
            return;
        }
        requestText = null;
        Piloto.Actions.Step? matched;
        try { matched = Shortcuts.Match(text, Context.Language, extras: true); }
        catch (Exception e) { Status = e.Message; return; }
        // ui("setup", input): with no connection, no built-in and no local target, Settings opens with the request.
        var pointing = matched == null ? Piloto.Actions.Map.PointTarget(text, Context.Language, strict: false) : null;
        // An "open …" request counts as an app only when the installed catalog knows it; otherwise, without a
        // connection, it is a setup case like any other request, before anything is interrupted.
        // One catalog budget for this request's automatic waits, passed explicitly (renewed only by the picker).
        var budget = new Piloto.Desktop.WindowsApps.Budget();
        // One catalog resolution per request, with explicit outcomes: found (the app opens), absent (Settings, as
        // for any unknown request), unavailable or timed out (said so, nothing else happens).
        bool knownApp = false;
        Piloto.Desktop.WindowsApps.Snapshot? catalog = null;
        if (matched == null && !Connection.Configured() && pointing == null
            && (Piloto.Desktop.WindowsApps.Requested(text) != null || Piloto.Desktop.WindowsApps.Literal(text) != null))
        {
            (bool resolved, knownApp, catalog) = await ResolveApp(text, budget);
            if (!resolved) return;
        }
        if (matched == null && !Connection.Configured() && pointing == null && !knownApp) { OpenSetup(text); return; }
        await TakeOver(text, matched, catalog, budget);
    }
    internal async Task ResumeLastGame()
    {
        if (WorkPending) { Status = "Termine a atividade atual antes de retomar a partida."; return; }
        InteractionArchive? previous;
        try { previous = Driver.LastGame(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        { Status = "Não foi possível recuperar a partida. " + ex.Message; return; }
        if (previous == null) { Status = "Não há partida pendente neste computador."; return; }
        commands++;
        recoveries = 0;
        await TakeOver("retomar última partida", null, null, new Piloto.Desktop.WindowsApps.Budget(), previous, recovery: true);
    }

    // The request takes over the bar: the previous one is interrupted, then it runs until it ends, fails or is replaced.
    async Task TakeOver(string text, Piloto.Actions.Step? matched, Piloto.Desktop.WindowsApps.Snapshot? catalog,
        Piloto.Desktop.WindowsApps.Budget budget, InteractionArchive? saved = null, bool online = false, bool recovery = false,
        Piloto.Agent.PausedTask? resume = null)
    {
        Connection.StopIdle();
        requestText = text;
        // Interrupt the live client, or cancel, before this request takes over.
        // The bar stays enabled while busy: a new command replaces the running one.
        if (Connection.Client != null) Connection.Client.Interrupt(); else ResetPlan();
        Connection.Busy = false;
        source?.Cancel();
        catalogWait?.Cancel();
        var request = new CancellationTokenSource();
        source = request; var token = request.Token;
        WatchEscape();
        Window.KeepTicking();
        int mine = epoch;
        try
        {
            mine = epoch;
            if (resume != null)
            {
                Freeze();
                await Release(token);
                token.ThrowIfCancellationRequested();
                if (!CanResume(resume))
                    throw new InvalidOperationException("A conexão mudou. Retome a tarefa novamente.");
                await Connection.AskLive(resume.Request, resume);
            }
            else if (saved != null)
            {
                if (!recovery) Bar.Request = "";
                Status = "Retomando partida…";
                await Driver.RestoreGame(saved, online, token, recovery);
                if (!online && !token.IsCancellationRequested && mine == epoch) Finish("Partida encerrada.");
            }
            else await Request(text, matched, catalog, budget, mine, token);
        }
        // catch (e) { if (token === epoch) stop(e.message); } — a replaced or stopped request stays quiet.
        catch (Exception e) when (mine == epoch && source == request)
        {
            if (e is OperationCanceledException) ResetPlan(); else StopAll(e.Message);
        }
        catch (Exception) { }
        finally
        {
            if (source == request)
            {
                source = null;
                if (mine == epoch && !Voice.Listening) escapeArmed = false;
                WatchEscape();
                if (!Connection.Busy) BarVisibility.Restore();
                Bar.CanConfirm = plan != null;
            }
            request.Dispose();
        }
    }
    internal async Task ResumeGame(InteractionArchive saved, string feedback)
    {
        if (!Connection.CodexSelected || Connection.Connect() is not Piloto.Models.Subscription client)
            throw new InvalidOperationException("Conecte o ChatGPT para continuar a partida.");
        await client.ResumeGame(saved, feedback);
    }

    /// <summary>Ends the request, the live session and the microphone; <c>message</c> goes to the status.</summary>
    internal void StopAll(string message = "")
    {
        recoveries = 0;
        requestText = null;
        // Stop, Esc, a takeover, a guard pause or an error ends the agent goal and the watch.
        Agent.EndGoal();
        StopWatch();
        // A delegated goal ends with its reason, and the live conversation's voice stops (the session stays).
        Conversation.GoalStopped(message);
        if (message.Length > 0) Log("stop: " + message);
        escapeArmed = false;
        Connection.StopChat();
        Voice.StopVoice();
        Connection.StopIdle(); source?.Cancel(); catalogWait?.Cancel(); ResetPlan(); Voice.StopWaiting(); Shortcuts.Reset();
        BarVisibility.Restore();
        Window.TrayTip("Piloto");
        Status = message;
        // stop(): globalShortcut.unregister("Escape") at once.
        WatchEscape();
    }
    /// <summary>Remembers the foreground window as the last valid target (the bar is never a target).</summary>
    internal void Track()
    {
        var h = GetForegroundWindow();
        var current = new Destination(h, ProcessOf(h));
        if (current.Valid) last = current;
        else if (!last.Valid) last = default;
    }
    internal nint ObservedWindow { get; private set; }

    /// <summary>Freezes the request's target on the last app seen in the foreground.</summary>
    internal void Freeze()
    {
        Driver.ResetKeyboardTarget();
        ObservedWindow = 0;
        Track();
        frozen = last; target = frozen.Window;
    }
    /// <summary>
    /// Types a dictated phrase into the app the user was in (no review: the speech is the request). The text is split
    /// like the type action and typed in order, checking the stop signal between chunks.
    /// </summary>
    internal async Task Dictate(string text, CancellationToken token)
    {
        Freeze();
        await Release(token);
        // Never type into the bar itself: without the focus back, nothing is typed.
        if (GetForegroundWindow() == Context.Window.Handle) { Status = Tr("Couldn’t give the focus back to the app."); return; }
        using var recipient = ((IDesktop)Driver).BeginKeyboard();
        foreach (var chunk in Handlers.TypeHandler.Chunks(text, 60))
        {
            token.ThrowIfCancellationRequested();
            ((IDesktop)Driver).Type(chunk);
            await Task.Delay(12, token);
        }
    }

    /// <summary>
    /// Pointer mode (pointerMode): saves it in the preferences and applies it at once; an unknown mode throws ArgumentException.
    /// </summary>
    internal void ApplyPointerMode(string mode)
    {
        if (source != null || approval != null) throw new InvalidOperationException("Finish the current action before switching pointers.");
        if (mode != InputGuard.Mode(mode)) throw new ArgumentException("Unknown pointer tolerance.");
        var next = (JsonObject)Config.DeepClone();
        next["pointerMode"] = mode;
        next["independentPointer"] = mode == "independent";
        Context.PreferencesFile.Save(next);
        Driver.ResetKeyboardTarget();
        Context.Config = next; PointerMode = mode;
    }
    /// <summary>
    /// Saved like pointerMode (a copy of the live configuration, then the configuration itself), so that saving
    /// any other option later keeps the user's choice. Notifies the tray through ConfirmChanged.
    /// </summary>
    internal void ApplyConfirmActions(bool enabled)
    {
        var next = (JsonObject)Config.DeepClone();
        next["confirmActions"] = enabled;
        Context.PreferencesFile.Save(next);
        Context.Config = next; Piloto.Actions.StepGuard.Confirm = enabled;
        // The tray's item follows a change made in Settings (and the other way round).
        ConfirmChanged?.Invoke(enabled);
    }
    /// <summary>
    /// The request being worked on, remembered as a quick suggestion when it ends (never the answer); also marks the
    /// answer as done in the bar.
    /// </summary>
    internal void RememberRequest()
    {
        // The bar shows this reply with the Done header (steps and time), also for a spoken request.
        Window.MarkDone();
        var text = requestText;
        requestText = null;
        if (text == null) return;
        try
        {
            var next = (JsonObject)Config.DeepClone();
            next["recent"] = Recent.ToJson(Recent.Add(Config["recent"], text));
            Context.PreferencesFile.Save(next);
            Context.Config = next;
        }
        // Suggestions are a convenience: a failed write never affects the request.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
