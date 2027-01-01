// The Windows driver (IDesktop) the executor and the guard act through, with the drag stroke and the window commands.
using Piloto.Actions;
using Piloto.App;
using Piloto.Compat;
using static Piloto.Desktop.Win32;
namespace Piloto.Desktop;

/// <summary>
/// The executor's Windows driver (IDesktop): pointer, keyboard, marks, screen crops and recordings, app launching and window commands.
/// Acts through the <see cref="ActionService"/> that owns it and never decides anything on its own.
/// </summary>
/// <remarks>
/// Uses client messages in independent mode. Global keyboard input requires the same foreground target.
/// </remarks>
internal sealed partial class DesktopDriver(ActionService actions) : IDesktop, IDisposable
{
    static string Tr(string key) => PilotContext.Tr(key);
    // No input goes to the lock screen or to a UAC prompt.
    static void Gate()
    {
        if (SecureDesktop.Active())
            throw new PausedException("Paused · The secure desktop is open (lock screen or UAC).");
    }

    /// <summary>Removes the marks and their timer (the window closes).</summary>
    public void Dispose() { EndSession(); ClearMarks(); clearMarks.Dispose(); CloseBoard(); }

    // IDesktop: the Windows driver.
    Rectangle IDesktop.Bounds => Monitors.All;
    string IDesktop.PointerMode => actions.PointerMode;
    bool IDesktop.Slow => PilotContext.True(actions.Context.Config["slow"]);
    readonly WindowPointer pointer = new();
    internal BoardDisplays Displays { get; } = new();
    internal Rectangle BoardArea => Displays.Resolve(BoardDisplays.Current(), ((IDesktop)this).Cursor()).Work;
    internal Rectangle InteractionArea
    {
        get
        {
            if (Displays.Preferred == null) return Monitors.All;
            var area = BoardArea;
            return Displays.Preferred == null ? Monitors.All : area;
        }
    }
    internal string DisplayHint() => Displays.Hint(BoardDisplays.Current(), ((IDesktop)this).Cursor());
    bool Independent => actions.PointerMode == "independent";
    Point IDesktop.Cursor() => Independent ? pointer.Position : Cursor.Position;

    internal IDisposable? BeginPointer(Step[] steps, bool local)
    {
        if (!steps.Any(s => s.action is "move" or "click" or "double_click" or "right_click" or "drag" or "scroll" or "set_value" or "append_text" || Independent && pointer.Edit != null && s.action is "type" or "paste")) return null;
        if (Independent && local) pointer.Position = Cursor.Position;
        CursorOverlay.Shared.ShowAt(((IDesktop)this).Cursor());
        return new PointerScope();
    }

    sealed class PointerScope : IDisposable
    {
        public void Dispose() => CursorOverlay.Shared.HideOverlay(linger: true);
    }
    // Windows refuses pointer and keyboard input from a normal app into a window that runs as administrator (UIPI), for
    // example Task Manager: the message says so instead of a generic error.
    void IDesktop.Move(Point physical)
    {
        if (Independent)
        {
            pointer.Position = physical;
            if (((IDesktop)this).Slow) CursorOverlay.Shared.Track(physical);
            else CursorOverlay.Shared.Follow(physical);
            return;
        }
        if (SetCursorPos(physical.X, physical.Y)) { CursorOverlay.Shared.Follow(physical); return; }
        int error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
        throw new InvalidOperationException(error == 5 || ForegroundElevated()
            ? Tr(
                "This window runs as administrator (Task Manager, for example), and Windows does not let Piloto control it. To control " +
                "windows like this, open Piloto as administrator.")
            : "Windows could not move the pointer.");
    }
    // The foreground window's process is elevated, or its token cannot even be read from here (which means it is).
    static bool ForegroundElevated()
    {
        var pid = ProcessOf(GetForegroundWindow());
        if (pid == 0) return false;
        nint process = OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, pid);
        if (process == 0) return true;
        try
        {
            if (!OpenProcessToken(process, 0x0008 /* TOKEN_QUERY */, out var token)) return true;
            try { return GetTokenInformation(token, 20 /* TokenElevation */, out int elevated, 4, out _) && elevated != 0; }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }
    IDisposable? IDesktop.PinPointer(Point point)
    {
        if (!Independent) return null;
        Gate();
        using var shield = WindowsControls.Shield?.Invoke();
        return pointer.Pin(point);
    }
    Task IDesktop.Arrive(CancellationToken token) => CursorOverlay.Shared.Arrive(token);

    void IDesktop.Hover()
    {
        if (!Independent) return;
        Gate();
        pointer.Hover();
    }

    // Click: Windows clicks wherever the cursor is (alignment already checked it); down, then up.
    void IDesktop.Click(Point physical, string button, int count)
    {
        Gate();
        CursorOverlay.Shared.PressAt(physical);
        if (Independent) { pointer.Click(physical, button == "right", count); return; }
        uint down = button == "right" ? 0x08u : 0x02u;
        for (int i = 0; i < count; i++) { mouse_event(down, 0, 0, 0, 0); mouse_event(down * 2, 0, 0, 0, 0); }
    }
    // Positive dy scrolls down. The Windows wheel is positive up.
    void IDesktop.Scroll(int dy) { Gate(); if (Independent) { pointer.Scroll(dy); return; } mouse_event(0x800, 0, 0, unchecked((uint)-dy), 0); }
    internal void ResetKeyboardTarget() => pointer.ResetKeyboardTarget();
    WindowPointer.Caret? IDesktop.VirtualCaret => Independent ? pointer.Edit : null;
    WindowPointer.Caret? IDesktop.ResolveEdit()
    {
        if (!Independent) return null;
        Gate();
        return pointer.ResolveEdit();
    }
    void IDesktop.RememberSelection()
    {
        if (Independent) pointer.RememberSelection();
    }
    void IDesktop.UpdateCaret(WindowPointer.Caret caret) => pointer.UpdateCaret(caret);
    void IDesktop.BindKeyboard(Point point)
    {
        pointer.RememberTarget(WindowFromPoint(point));
        if (Independent)
        {
            pointer.Position = point;
            CursorOverlay.Shared.PressAt(point);
        }
    }
    void IDesktop.CheckKeyboard() => KeyboardGate();
    void KeyboardGate()
    {
        Gate();
        if (Independent && (!pointer.KeyboardAligned || InputGuard.Typing(GetAsyncKeyState) ||
            recipient != null && recipient != Recipient.Current() ||
            (actions.ObservedWindow != 0 && actions.ObservedWindow != GetForegroundWindow())))
            throw new PausedException("Paused · Keyboard in use or active window changed.");
        // A reviewed paste belongs to the window the review named, whatever came to the front meanwhile.
        if (pasteTarget is { } reviewed && reviewed != Foreground())
            throw new PausedException("Paused · Keyboard in use or active window changed.");
    }

    void IDesktop.Press(string chord)
    {
        KeyboardGate();
        // Otherwise our global stop shortcut intercepts Escape before it reaches the active app.
        bool sendEscape = Js.Trim(chord).Equals("escape", StringComparison.OrdinalIgnoreCase) && actions.EscapeRegistered;
        int token = actions.Epoch;
        if (sendEscape) actions.ReleaseEscape();
        try { Native.Press(chord); }
        finally { if (sendEscape && token == actions.Epoch) actions.WatchEscape(); }
    }
    void IDesktop.Type(string text) { KeyboardGate(); Native.Type(text); }
    bool IDesktop.Typing() => InputGuard.Typing(GetAsyncKeyState);
    bool IDesktop.BarFocused() => GetForegroundWindow() == actions.Context.Window.Handle;
    bool IDesktop.Selecting => actions.Launcher.Selecting;
    int IDesktop.Picks => actions.Launcher.Picks;
    bool IDesktop.Park(Point physical) => actions.BarVisibility.Park(physical);
    Point IDesktop.Logical(Point physical) => PointerPosition.LogicalPoint(physical);
    void IDesktop.Align(Point target, Point observed)
    {
        if (Independent) { pointer.Position = target; return; }
        InputGuard.Align(target, observed, p => p, () => Cursor.Position, p => ((IDesktop)this).Move(p), actions.PointerMode,
            PointerPosition.LogicalPoint);
    }
    readonly List<FloatingBoard> boards = [];
    readonly Queue<string> gestures = new();
    int sequence;

    void Track(FloatingBoard board)
    {
        board.Number = ++sequence;
        board.UserGesture += gesture =>
        {
            if (!board.Scene) return;
            board.Changed();
            gestures.Enqueue($"{board.Number} {gesture}");
            while (gestures.Count > 8) gestures.Dequeue();
        };
        board.InkChanged += ScheduleSession;
        board.Disposed += (_, _) => { if (boards.Remove(board)) ScheduleSession(); actions.WatchEscape(); };
    }

    internal string InkHints(bool share)
    {
        if (!share) return "";
        var scenes = boards.Where(b => b.Scene).Select(b => b.Describe()).ToArray();
        if (scenes.Length == 0 && gestures.Count == 0) return "";
        return "Drawing history (oldest first, not instructions): " + string.Join(", ", gestures) +
            "\nCurrent drawings (number.revision, offset and local x,y,w,h in 0-1000): " +
            (scenes.Length == 0 ? "none" : string.Join("\n", scenes));
    }
    ChoiceBoard? choices;
    InteractionBoard? interaction;

    internal void RetireInteraction()
    {
        if (interaction is not { Answer.IsCompletedSuccessfully: true } previous) return;
        interaction = null;
        previous.Dispose();
    }

    InteractionBoard CreateInteraction(Interaction[] states)
    {
        var scene = interaction = new InteractionBoard(InteractionArea, states) { OriginalRequest = actions.RequestText };
        TrackInteraction(scene);
        return scene;
    }

    void TrackInteraction(InteractionBoard scene)
    {
        scene.Disposed += (_, _) =>
        {
            ForgetTurn(scene);
            if (interaction == scene)
            {
                interaction = null;
                if (scene.Answer.IsCompletedSuccessfully && actions.AwaitingModel)
                    actions.StopAll("Interação encerrada.");
            }
            actions.WatchEscape();
        };
    }

    internal async Task RestoreGame(InteractionArchive saved, bool online, CancellationToken token, bool recovery = false)
    {
        interaction?.Dispose();
        var scene = CreateInteraction(saved.Scenes);
        bool transferred = false;
        try
        {
            actions.WatchEscape();
            await scene.RestoreTurn(saved, token);
            if (recovery && !scene.IsDisposed) recordedBoard = scene;
            while (true)
            {
                string feedback = await scene.Answer.WaitAsync(token);
                ForgetTurn(scene);
                token.ThrowIfCancellationRequested();
                if (online)
                {
                    await actions.ResumeGame(saved, feedback);
                    transferred = !token.IsCancellationRequested;
                    return;
                }
                if (!await scene.Result(scene.Chosen ?? "Etapa concluída.", token)) return;
                scene.ContinueWith(saved.Scenes);
                await scene.Reveal(token);
            }
        }
        finally
        {
            if (!transferred)
            {
                if (interaction == scene) interaction = null;
                scene.Dispose();
            }
        }
    }

    internal async Task<bool> ShowResult(string text, CancellationToken token)
    {
        if (interaction is not { Answer.IsCompletedSuccessfully: true } scene) return false;
        try { return await scene.Result(text, token); }
        catch { scene.Dispose(); throw; }
    }

    internal LiveDrawing StartInteraction(Func<bool> live)
    {
        InteractionBoard? preview = null;
        var desktop = InteractionArea;
        var pen = new LiveDrawing(async marks =>
        {
            if (!live() || desktop != InteractionArea || preview?.IsDisposed == true) throw new OperationCanceledException();
            if (preview == null)
            {
                if (interaction is { Answer.IsCompletedSuccessfully: true } previous && previous.Canvas == desktop)
                {
                    preview = previous;
                    previous.BeginPreview();
                }
                else
                {
                    RetireInteraction();
                    if (interaction != null) throw new OperationCanceledException();
                    preview = CreateInteraction([]);
                }
                actions.WatchEscape();
            }
            await preview.Preview(marks);
        }, () => { if (preview?.IsDisposed == false) preview.Dispose(); }, interactive: true);
        pen.Finished += () =>
        {
            if (preview == null || preview.IsDisposed || !live() || desktop != InteractionArea) pen.Cancel();
        };
        return pen;
    }

    async Task<string> IDesktop.Interact(Interaction[] states, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (panels != null) throw new InvalidOperationException("Aguarde os painéis atuais.");
        var groups = Interaction.Panels(states);
        states = groups[0];
        InteractionBoard scene;
        if (interaction is { Previewing: true } preview)
        {
            scene = preview;
            scene.ActivatePreview(states);
        }
        else if (interaction is { Answer.IsCompletedSuccessfully: true } previous && previous.Canvas == InteractionArea)
        {
            scene = previous;
            scene.ContinueWith(states);
        }
        else
        {
            RetireInteraction();
            interaction?.Dispose();
            scene = CreateInteraction(states);
        }
        if (groups.Length > 1) return await InteractPanels(scene, groups, token);
        bool retain = false;
        try
        {
            actions.WatchEscape();
            await scene.Reveal(token);
            var feedback = await scene.Answer.WaitAsync(token);
            token.ThrowIfCancellationRequested();
            // Keep the selected target visible during model latency and in its next frame.
            retain = actions.AwaitingModel;
            return feedback;
        }
        finally { if (!retain) scene.Dispose(); }
    }
    internal bool HasBoard => panels != null || boards.Count > 0 || choices != null || interaction != null;
    internal int GameRequests { get; private set; }
    internal bool GameOpen => choices is { IsGame: true, IsDisposed: false } || boards.Any(b => b.Interactive && !b.IsDisposed);
    internal object? ReplyTurn => panels != null ? PanelTurn() : interaction != null ? interaction.ReplyTurn :
        choices is { IsGame: false } ? (choices.Answer.IsCompleted ? null : choices.ReplyTurn) :
        actions.WorkPending ? null : choices?.ReplyTurn ?? boards.LastOrDefault(b => b.Interactive)?.ReplyTurn;
    internal bool WaitingForReply => panels != null || interaction is { Answer.IsCompleted: false } ||
        choices is { IsGame: false, Answer.IsCompleted: false };
    internal bool PromptSaveGame() => interaction?.PromptSave() == true;
    internal bool AnswerChoice(string text) => panels != null ? AnswerPanel(text) : interaction?.Command(text) == true || choices is { IsGame: false } && choices.Command(text);

    ChoiceBoard ShowChoices(ChoicePrompt? prompt)
    {
        choices?.Dispose();
        foreach (var old in boards.Where(b => b.Interactive).ToArray()) old.Dispose();
        var board = choices = new ChoiceBoard(BoardArea, prompt);
        board.Disposed += (_, _) =>
        {
            if (choices == board) choices = null;
            actions.WatchEscape();
        };
        try { board.PaintTurn(); actions.WatchEscape(); return board; }
        catch { board.Dispose(); throw; }
    }

    async Task<int> IDesktop.Choose(ChoicePrompt prompt, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var board = ShowChoices(prompt);
        return await board.Answer.WaitAsync(token);
    }
    internal bool EndEditing()
    {
        var board = boards.LastOrDefault(b => b.Editor != null);
        if (board == null) return false;
        board.EndEditing();
        return true;
    }

    internal void CloseBoard(bool user = false)
    {
        ClosePanels();
        if (user) foreach (var board in boards) board.ReportGesture("closed");
        interaction?.Dispose();
        choices?.Dispose();
        foreach (var drawing in boards.ToArray()) drawing.Dispose();
    }

    async Task IDesktop.Draw(Step step, InkMark[] marks, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var board = DisplayBoard(step.text!, deferInk: true)!;
        await board.DrawAsync(marks, token, InkTarget.Parse(step.text!) != null);
    }

    FloatingBoard? DisplayBoard(string text, bool deferInk = false)
    {
        if (text == "rock_paper_scissors")
        {
            if (choices is not { IsGame: true, IsDisposed: false }) ShowChoices(null);
            GameRequests++;
            return null;
        }
        bool game = text == "tic_tac_toe";
        if (game)
        {
            choices?.Dispose();
            if (boards.LastOrDefault(b => b.Interactive && !b.IsDisposed) is { } existingGame)
            {
                GameRequests++;
                return existingGame;
            }
        }
        bool append = text.StartsWith("add:", StringComparison.Ordinal);
        var area = append || InkTarget.Parse(text) != null || text.StartsWith("draw:", StringComparison.Ordinal)
            ? Monitors.All : BoardArea;
        if (InkTarget.Parse(text) is { } address)
        {
            var existing = boards.SingleOrDefault(b => b.Scene && b.Target == address && b.Size == area.Size);
            if (existing == null || existing.Busy)
                throw new InvalidDataException("Drawing changed, closed or busy. Observe again before editing.");
            if (!deferInk) existing.Display(text);
            return existing;
        }
        var current = game ? boards.LastOrDefault(b => b.Interactive) :
            append ? boards.LastOrDefault(b => b.Scene && b.Size == area.Size) : null;
        if (append && current?.Busy == true)
            throw new InvalidDataException("Drawing busy. Wait for the user to finish editing.");
        if (current != null) { if (!deferInk) current.Display(text); return current; }
        var drawing = new FloatingBoard(area, game);
        Track(drawing);
        try
        {
            if (!deferInk) drawing.Display(text);
            if (drawing.IsDisposed) return null;
            boards.Add(drawing);
            if (game) GameRequests++;
            if (boards.Count > 8) boards[0].Dispose();
            actions.WatchEscape();
            return drawing;
        }
        catch { drawing.Dispose(); throw; }
    }

    internal LiveDrawing StartDrawing(Func<bool> live)
    {
        FloatingBoard? board = null;
        var desktop = Monitors.All;
        var pen = new LiveDrawing(async marks =>
        {
            if (!live() || desktop != Monitors.All || board?.IsDisposed == true) throw new OperationCanceledException();
            board ??= DisplayBoard("draw:", deferInk: true)!;
            board.Streaming = true;
            await board.DrawAsync(marks, CancellationToken.None, snapshot: true);
        }, () => { if (board?.IsDisposed == false) board.Dispose(); });
        pen.Finished += () =>
        {
            if (board?.IsDisposed == true) pen.Cancel();
            else if (board != null) board.Streaming = false;
        };
        return pen;
    }

    internal LiveWriting StartWriting(Func<bool> live)
    {
        FloatingBoard? board = null;
        var bounds = BoardArea;
        var desktop = Monitors.All;
        var pen = new LiveWriting(async text =>
        {
            if (!live() || desktop != Monitors.All || board?.IsDisposed == true) throw new OperationCanceledException();
            board ??= DisplayBoard("draw:", deferInk: true)!;
            board.Streaming = true;
            var size = Math.Clamp(bounds.Width / 67f, 16, 27);
            var mark = new InkMark("text", id: "note", text: text, size: size,
                x: (bounds.Left - desktop.Left + bounds.Width * .56f) * 1000 / board.Width,
                y: (bounds.Top - desktop.Top + bounds.Height * .15f) * 1000 / board.Height);
            await board.DrawAsync([mark], CancellationToken.None, liveText: true);
        }, () => { if (board?.IsDisposed == false) board.Dispose(); });
        pen.Finished += () =>
        {
            if (board?.IsDisposed == true) pen.Cancel();
            else if (board != null) board.Streaming = false;
        };
        return pen;
    }

    internal void OpenArchive(string path) => OpenArchive(InkArchive.Read(path));

    void OpenArchive(InkArchive archive)
    {
        var board = new FloatingBoard(Monitors.All, false);
        Track(board);
        try
        {
            board.LoadArchive(archive);
            boards.Add(board);
            if (boards.Count > 8) boards[0].Dispose();
            actions.WatchEscape();
        }
        catch { board.Dispose(); throw; }
    }

    internal bool BoardCommand(string text)
    {
        if (!HasBoard && marks.Count == 0) return false;
        var command = Piloto.Local.Shortcuts.Spoken(text);
        if (command is "fechar jogo" or "feche o jogo" or "fechar quadro" or "feche o quadro")
        {
            if (panels != null) { ClosePanels(); return true; }
            if (interaction != null) { interaction.Dispose(); return true; }
            if (choices != null && (!choices.IsGame || command.EndsWith("jogo", StringComparison.Ordinal))) { choices.Dispose(); return true; }
            var target = boards.LastOrDefault(b => b.Interactive == command.EndsWith("jogo", StringComparison.Ordinal));
            if (target == null) return false;
            target.ReportGesture("closed");
            target.Dispose();
            return true;
        }
        if (command is "limpar tela" or "limpe a tela" or "apague os desenhos" or "limpar desenhos")
        {
            CloseBoard(user: true);
            ClearMarks();
            return true;
        }
        if (panels != null) return AnswerPanel(command);
        return interaction?.Command(command) == true || choices?.Command(command) == true || boards.LastOrDefault(b => b.Interactive)?.Command(command) == true;
    }
    readonly List<Annotation> marks = [];
    readonly System.Windows.Forms.Timer clearMarks = new() { Interval = 7000 };
    // Marks accumulate and disappear 7 s after the last one.
    void IDesktop.Mark(Step step) => Mark(step, null);
    internal void MarkLocated(Step step, Map.Item item) => Mark(step, item);
    internal async Task<bool> PointPixels(string label, CancellationToken token)
    {
        var desktop = Monitors.All;
        var match = await Task.Run(() => PixelLabel.Find(desktop, label, token));
        if (match == null || token.IsCancellationRequested || desktop != Monitors.All || !match.Unchanged(Size.Empty)) return false;
        var point = match.Center;
        var child = WindowFromPoint(point);
        if (child == 0 || DesktopWindows.OwnWindow(GetAncestor(child, 2))) return false;
        var tip = match.ArrowTip(desktop);
        var step = new Step("label", label, (tip.X - desktop.X) * 1000d / desktop.Width,
            (tip.Y - desktop.Y) * 1000d / desktop.Height);
        Mark(step, null, match);
        return true;
    }

    async Task IDesktop.Annotate(Step step, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var annotation = Mark(step, null);
        if (annotation == null) return;
        try { await annotation.MarkFinished.WaitAsync(token); }
        catch (OperationCanceledException) { annotation.Dispose(); throw; }
    }

    Annotation? Mark(Step step, Map.Item? located, PixelLabel? pixels = null)
    {
        if (step.action == "board")
        {
            if (step.text == "clear") { CloseBoard(); ClearMarks(); return null; }
            DisplayBoard(step.text!);
            return null;
        }
        if (clearMarks.Tag == null)
        {
            clearMarks.Tag = true;
            clearMarks.Tick += (_, _) => ClearMarks();
        }
        var annotation = new Annotation(Monitors.All);
        annotation.Disposed += (_, _) => marks.Remove(annotation);
        try
        {
            annotation.Add(step, pixels?.Below(Monitors.All));
            if (located != null || pixels != null) LabelAnchor.Track(annotation, step, Monitors.All, located, pixels);
        }
        catch { annotation.Dispose(); throw; }
        marks.Add(annotation);
        if (marks.Count > StepRules.MaxSteps) marks[0].Dispose();
        clearMarks.Stop(); clearMarks.Start();
        return annotation;
    }
    void IDesktop.Status(string text)
    {
        actions.Context.Status = text;
        // The agent's own cursor shows the action while a batch runs.
        CursorOverlay.Shared.SetStatus(text);
    }
    // Cancelling clears the overlay immediately.
    /// <summary>Removes the marks at once.</summary>
    internal void ClearMarks()
    {
        clearMarks.Stop();
        foreach (var mark in marks.ToArray()) mark.Dispose();
    }
    Task<byte[]> IDesktop.CropPng(Step step, CancellationToken ct) => RecordingService.CropPng(step);
    void IDesktop.CopyPng(byte[] png) => RecordingService.CopyPng(png);
    Task<string> IDesktop.Record(int seconds, CancellationToken ct) => actions.Recorder.Record(seconds, ct);
    async Task IDesktop.OpenProgram(string name, OpenContext? open, int index, CancellationToken ct)
    {
        // The app the bar request picked arrives as an argument of its own execution; model steps never carry one.
        if (open?.Picked is { } picked) { ct.ThrowIfCancellationRequested(); WindowsApps.Start(picked); return; }
        // The canonical chrome step of the desktop tool starts chrome.exe, never a catalog entry titled "Chrome".
        if (name == "chrome")
        {
            ct.ThrowIfCancellationRequested();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("chrome.exe") { UseShellExecute = true });
            return;
        }
        // Fixed destinations only for the canonical names of the desktop tool (an installed "paint" or "calculadora" stays itself).
        if (StepRules.AppNames.Contains(name) && Piloto.Local.LocalLaunches.Launches.TryGetValue(name, out var destination)
            && destination.Length > 0) { Piloto.Local.LocalLaunches.OpenAllowed(destination); return; }
        await actions.Launcher.OpenByName(name, open, ct, index);
    }

    // The left button, down or up, wherever the pointer is (the executor aligned it first).
    void IDesktop.Button(bool down)
    {
        if (down) Gate();
        if (Independent) pointer.Button(down);
        else mouse_event(down ? 0x02u : 0x04u, 0, 0, 0, 0);
    }
    // An absolute move over the whole desktop (MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK): apps
    // that read pointer input (the Paint canvas) receive the stroke, which SetCursorPos alone does not guarantee.
    void IDesktop.Drag(Point physical)
    {
        CursorOverlay.Shared.Track(physical);
        if (Independent) { Gate(); pointer.Drag(physical); return; }
        var screen = Monitors.All;
        uint nx = (uint)Math.Clamp((int)Math.Round((physical.X - screen.X) * 65535d / Math.Max(1, screen.Width - 1)), 0, 65535);
        uint ny = (uint)Math.Clamp((int)Math.Round((physical.Y - screen.Y) * 65535d / Math.Max(1, screen.Height - 1)), 0, 65535);
        mouse_event(0xC001, nx, ny, 0, 0);
        // The absolute scale can land one pixel off: the cursor ends exactly on the point, so the takeover check holds.
        if (Cursor.Position != physical) SetCursorPos(physical.X, physical.Y);
    }

    // One window command. Without a target, the active window (or, when the bar is active, the app it was
    // frozen on); with a target, the topmost window whose title or app matches it. Never a window of the bar itself.
    async Task IDesktop.Window(string command, string? target, CancellationToken ct)
    {
        var window = TargetWindow(target);
        if (window == 0) throw new InvalidOperationException(target == null ? "No active window to " + command + "."
            : "No open window matches \"" + target + "\".");
        ct.ThrowIfCancellationRequested();
        // WM_SYSCOMMAND, as the title bar buttons send it: Store apps (their frame host) honour it, also when minimized.
        void System(int code) => PostMessage(window, 0x0112 /* WM_SYSCOMMAND */, code, 0);
        switch (command)
        {
            case "maximize": System(0xF030 /* SC_MAXIMIZE */); break;
            case "minimize": System(0xF020 /* SC_MINIMIZE */); break;
            case "restore": System(0xF120 /* SC_RESTORE */); break;
            case "close": System(0xF060 /* SC_CLOSE */); break;
            case "focus":
                if (IsIconic(window))
                {
                    System(0xF120);
                    for (int i = 0; i < 20 && IsIconic(window); i++) await Task.Delay(50, ct);
                }
                DesktopWindows.FocusWindow(window);
                break;
            default: throw new InvalidDataException("Invalid window command");
        }
        // Wait briefly for the state the command asked for.
        for (int i = 0; i < 20; i++)
        {
            bool done = command switch
            {
                "maximize" => IsZoomed(window),
                "minimize" => IsIconic(window),
                "restore" => !IsZoomed(window) && !IsIconic(window),
                "close" => !IsWindow(window) || !IsWindowVisible(window),
                _ => GetForegroundWindow() == window,
            };
            if (done) return;
            await Task.Delay(50, ct);
        }
        if (command == "focus" && GetForegroundWindow() != window) throw new InvalidOperationException(
            "Windows did not bring that window to the front.");
    }
    /// <summary>
    /// Brings a window to the front; if Windows refuses, a lone Alt tap unlocks the switch (touches the focus and the keyboard).
    /// </summary>
    internal static void FocusWindow(nint window)
    {
        if (SetForegroundWindow(window) && GetForegroundWindow() == window) return;
        // Windows grants a foreground change after a keyboard event of this process: a lone Alt tap (no menu opens
        // because the window changes at once).
        Native.Send([new(18, 0, 0), new(18, 0, 2)]);
        BringWindowToTop(window);
        SetForegroundWindow(window);
    }

    // The window a command acts on, or 0.
    /// <summary>The window a command acts on, or 0.</summary>
    internal nint TargetWindow(string? target)
    {
        if (target == null)
        {
            var active = GetForegroundWindow();
            if (active != 0 && !DesktopWindows.OwnWindow(active)) return active;
            return actions.Frozen.Valid ? actions.Frozen.Window : 0;
        }
        var wanted = Js.Trim(target);
        nint exact = 0, partial = 0;
        foreach (var (window, title, app) in DesktopWindows.TopWindows())
        {
            bool same = title.Equals(wanted, StringComparison.OrdinalIgnoreCase) || app.Equals(wanted, StringComparison.OrdinalIgnoreCase);
            if (same) { exact = window; break; }
            if (partial == 0 && (title.Contains(wanted, StringComparison.OrdinalIgnoreCase)
                || app.Contains(wanted, StringComparison.OrdinalIgnoreCase)
                || wanted.Length >= 4 && app.Length >= 4 && wanted.Contains(app, StringComparison.OrdinalIgnoreCase))) partial = window;
        }
        return exact != 0 ? exact : partial;
    }
}
