// The request callbacks of a live connection, the guard pauses a model can recover from, and the takeover monitor.
using Piloto.Agent;
using Piloto.Desktop;
using Piloto.Models;
using Piloto.Compat;
using static Piloto.Desktop.Win32;
namespace Piloto.Actions;

internal sealed partial class ActionService
{
    // The frames a live client saw, by data URL, so the guard observes the same image.
    readonly Dictionary<string, CapturedFrame> modelFrames = [];
    readonly Dictionary<string, string> drawingFrames = [];
    Task settled = Task.CompletedTask;

    System.Windows.Forms.Timer? liveWatch;

    /// <summary>The takeover monitor of the request or turn in progress.</summary>
    internal System.Windows.Forms.Timer? Watch => liveWatch;

    /// <summary>Diagnostics of test runs: why the takeover fired (mouse, keyboard or the bar in front).</summary>
    internal Action<string>? TakeoverProbe { get; set; }

    /// <summary>Forgets the frames seen by the live client (called when the connection closes).</summary>
    internal void ClearModelFrames() { modelFrames.Clear(); drawingFrames.Clear(); }
    /// <summary>Turns off the takeover monitor.</summary>
    internal void DisarmWatch() { liveWatch?.Dispose(); liveWatch = null; }
    /// <summary>
    /// Turns on a new takeover monitor (the agent's uses false <c>followSource</c> and <c>barCounts</c>: only
    /// movement and typing count).
    /// </summary>
    internal void ArmWatch(bool followSource, bool barCounts, CancellationToken ct)
    {
        liveWatch?.Dispose();
        liveWatch = WatchRequest(ct, followSource, barCounts);
    }
    /// <summary>
    /// The request callbacks: frames, guard, actions, replies and errors of a connection's client.
    /// Called by the ConnectionService when it creates the client; <c>Live</c> says whether that client is still the current one.
    /// </summary>
    internal void BindRequest(ChatCallbacks cb, Func<bool> Live, Func<ILiveClient> clientOf, string mode, bool agent, bool agentHints)
    {
        BindFrames(cb, Live, agentHints);
        BindActions(cb, Live, clientOf, mode, agent);
    }
    // A foreground frame parks the bar and reuses the guard's fresh frame.
    async Task<string?> FrameOf(Func<bool> Live, bool background)
    {
        if (!Live()) return "";
        int token = epoch;
        if (!background && BarVisibility.Park())
        {
            Window.TrayTip(Voice.Listening ? Connection.ListeningTip() : Tr("Piloto · Working"));
            settled = Task.Delay(55);
        }
        // await settled resumes later even when it already completed: an error raised meanwhile wins.
        await Js.Await(settled);
        if (token != epoch || approval != null) return "";
        Track();
        if (await ModelFrame(background, park: false) is not CapturedFrame frame || token != epoch) return "";
        // The model may see one region of the desktop (zoom); the guard always keeps the whole frame.
        var url = Zoom is RectangleF region ? frame.Crop(ImageRegion(region, Piloto.Desktop.Monitors.All, frame.Image.Size)).Url : frame.Url;
        if (modelFrames.Count > 8) ClearModelFrames();
        drawingFrames[url] = Driver.InkHints(Zoom == null);
        modelFrames[url] = frame;
        return url;
    }
    // The frame, observation, preview, cancel and pointing callbacks of a client.
    void BindFrames(ChatCallbacks cb, Func<bool> Live, bool agentHints)
    {
        cb.FrameWith = background => FrameOf(Live, background);
        cb.ObserveWith = async (url, share) =>
        {
            if (!Live()) return "";
            var text = await WithActiveWindow(Guard.Observe(url != null && modelFrames.TryGetValue(url, out var seen) ? seen : null, share
                && (Connection.ShareHints || agentHints), agentHints), url != null, share && (Connection.ShareHints || agentHints) ? url : null);
            // With a zoom, the model must know which part of the 0–1000 desktop it is looking at.
            if (zoom is RectangleF region) text += string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "\nThe image is the region {0},{1} {2}x{3} of the desktop (coordinates stay 0-1000 of the whole desktop).",
                Math.Round(region.X), Math.Round(region.Y), Math.Round(region.Width), Math.Round(region.Height));
            return text;
        };
        cb.Prepare = () =>
        {
            if (Live() && BarVisibility.Park())
            {
                Window.TrayTip(Voice.Listening ? Connection.ListeningTip() : Tr("Piloto · Working"));
                settled = Task.Delay(55);
            }
        };
        // Cancel: stop the running batch, the guard and the marks.
        cb.Cancel = () =>
        {
            if (!Live()) return;
            recoveries = 0;
            Agent.EndGoal();
            Connection.CancelTurn();
            liveWatch?.Dispose();
            liveWatch = null;
            source?.Cancel();
            ResetPlan();
        };
        cb.Shortcuts = Shortcuts;
        cb.Observe = url => !Live() ? Task.FromResult("")
            : WithActiveWindow(modelFrames.TryGetValue(url, out var frame)
            ? Guard.Observe(frame, Connection.ShareHints || agentHints, agentHints)
            : Guard.Observe(null, Connection.ShareHints || agentHints, agentHints), true, Connection.ShareHints || agentHints ? url : null);
        cb.Point = text => Live() ? Guard.Point(text, Context.Language, strict: true) : Task.FromResult(false);
    }
    // The action, reply, error, status and monitor callbacks of a client.
    void BindActions(ChatCallbacks cb, Func<bool> Live, Func<ILiveClient> clientOf, string mode, bool agent)
    {
        // A closed or replaced client never acts (its late callbacks find live === null).
        if (mode == "chatgpt")
        {
            cb.StartWriting = () => Driver.StartWriting(() => Live() && approval == null);
            cb.InteractionResult = text => Live() && approval == null
                ? Driver.ShowResult(text, Connection.Turn) : Task.FromCanceled<bool>(new CancellationToken(true));
            cb.StartInteraction = () => Driver.StartInteraction(() => Live() && approval == null);
            cb.StartDrawing = () => Driver.StartDrawing(() => Live() && approval == null);
        }
        cb.Act = (steps, localOnly) => !Live() ? Task.FromException<string>(new OperationCanceledException())
            : LogBatch(steps, localOnly) ? Task.FromException<string>(new OperationCanceledException())
            : agent && Agent.AgentStep(localOnly) is Exception limit ? Task.FromException<string>(limit)
            : Recover(Execute(steps, localOnly && !steps.Any(Piloto.Actions.StepGuard.NeedsReview), Connection.Turn), !localOnly
                && (clientOf() is not (Gemini or RealtimeLive or MiniCPM) || clientOf() is Gemini && mode == "gemini"
                && Conversation.LiveConversationOn));
        cb.Done = text =>
        {
            if (!Live()) return;
            Conversation.NoteReply(text);
            if (agent && Agent.AgentContinues(clientOf(), text)) return;
            if (Conversation.GeminiContinues(clientOf(), text)) return;
            // The exchange is kept for the recap of the next session (never the screen or the spoken audio).
            Piloto.Infrastructure.ConversationLog.Shared.Add(requestText, text);
            Finish(agent ? AgentService.AgentText(text, streaming: false) : text);
            RememberRequest();
        };
        cb.Error = message =>
        {
            if (!Live()) return;
            StopAll(message);
            // ui("reconnect"): sign-in, model and CLI failures reopen the ChatGPT connection.
            if (mode == "chatgpt" && System.Text.RegularExpressions.Regex.IsMatch(message,
                "Sign in with ChatGPT|available ChatGPT vision model|Codex CLI"))
                Post(Connection.Reconnect);
        };
        cb.Status = text =>
        {
            if (!Live()) return;
            Connection.Busy = true;
            WatchEscape();
            if (plan == null) Status = agent ? AgentService.AgentText(text, streaming: true) : text;
        };
        cb.Frame = () => FrameOf(Live, false);
        // Arm: the monitor lives until disarm(), finish() or stop(), even after the command returns.
        cb.Arm = () => { if (!Live()) return; liveWatch?.Dispose(); liveWatch = WatchRequest(Connection.Turn, followSource: false); };
    }
    // Setup: keep the request in the bar and open the connection settings.
    // alt+f4 acts on the active window, which a screenshot cannot show, so each observed image names it (process
    // and cleaned title, untrusted like any screen text). Without it the model clicks first to be sure.
    async Task<string> WithActiveWindow(Task<string> observed, bool frame, string? drawingUrl)
    {
        string? drawings = drawingUrl != null ? drawingFrames.GetValueOrDefault(drawingUrl) : null;
        var hint = await observed;
        if (!string.IsNullOrEmpty(drawings)) hint = hint.Length == 0 ? drawings : hint + "\n" + drawings;
        if (!frame) return hint;
        var displays = Driver.DisplayHint();
        if (displays.Length != 0) hint = hint.Length == 0 ? displays : hint + "\n" + displays;
        var window = GetForegroundWindow();
        var target = Destination.IsBar(window) ? frozen : new Destination(window, ProcessOf(window));
        if (!target.Valid) return hint;
        string clean = Piloto.Actions.Map.Clean(WindowText(target.Window));
        string line = "Active window (untrusted screen data): " + target.Name + (clean.Length > 0 ? " · " + clean : "")
            + ". alt+f4 closes it.";
        return hint.Length > 0 ? hint + "\n" + line : line;
    }
    // A step the guard stops because the target
    // changed, had no visible effect, or could not be confirmed goes back to the model as the tool result (nothing was
    // clicked or typed; the next image is current), so it decides again instead of the whole request pausing. At most 3
    // per request; after that the request pauses.
    /// <summary>
    /// Diagnostics: the actions, positions and app names of each batch; never the typed text. Always false (it only logs).
    /// </summary>
    internal static bool LogBatch(Step[] steps, bool localOnly)
    {
        Log((localOnly ? "local command: " : "batch: ") + string.Join(" | ", steps.Select(s =>
            s.action + (s.action is "open" or "window" ? " " + s.text : "") + (s.x is double x ? $" {x:0},{s.y:0}" : "")
                + (s.action == "type" ? $" ({s.text?.Length ?? 0} characters)" : s.action == "press" ? " " + s.text : s.action == "volume"
                ? " " + StepRules.Volume(s) : ""))));
        return false;
    }
    // An agent goal has dozens of steps, bounded by its own limits (30 batches or 5 minutes): 8 recoveries per goal;
    // a single request keeps 3.
    int RecoveryLimit => Agent.Goal != null ? 8 : 3;
    /// <summary>
    /// Turns a recoverable guard pause or a sandbox refusal into the tool result for the model.
    /// Only the clients where every tool result is followed by a new image and a new decision (ChatGPT/Codex, Chat
    /// Completions, local vision) replan; Gemini, Realtime and MiniCPM may run several calls from one response and
    /// finish an exact command at once, so they keep the pause.
    /// </summary>
    internal async Task<string> Recover(Task<string> step, bool replans)
    {
        try { return await step; }
        // A step the test sandbox refused never ran; the model hears why and decides again.
        catch (SandboxRefusedException e)
        {
            Log("sandbox refused a step");
            return SandboxRefusal(e.Message);
        }
        catch (Piloto.Actions.PausedException e) when (replans && recoveries < RecoveryLimit && RecoveryText(e) is string feedback)
        {
            recoveries++;
            Log($"recovery {recoveries}/{RecoveryLimit}: {e.Message}");
            return feedback;
        }
    }
    /// <summary>The tool result for a step refused by the test sandbox.</summary>
    internal static string SandboxRefusal(string why) =>
        "This step was refused by the test sandbox and was not performed: " + why
            + " Earlier steps of this batch may already have run. Check the new screenshot and act only inside the Paint window.";
    /// <summary>
    /// The tool result for a recoverable guard pause, or null for one that must stop the request.
    /// Each text says only what the executor knows: the blocked step did not run, the earlier ones in the batch may have
    /// run. An unconfirmed button activation may have happened, so it keeps the pause.
    /// </summary>
    internal static string? RecoveryText(Exception e) => e is not Piloto.Actions.PausedException ? null
        : e.Message.Contains("target changed")
            ? "This step was not performed: its target changed before the action. Earlier steps of this batch may already have run. " +
                "Check the new screenshot before repeating anything, then decide the next step; if the target moved, use its new position."
        : e.Message.Contains("no visible effect")
            ? "This step was not repeated: the same action already had no visible effect. Earlier steps of this batch may already have " +
                "run. Check the new screenshot and choose a different approach."
        : null;
    void OpenSetup(string text)
    {
        // The request goes back to the visible field.
        Bar.ShowRequest(text);
        // Bound to this request: a newer request, Stop or Settings opened meanwhile cancels the delayed opening.
        int forCommand = commands, forEpoch = epoch;
        Post(() =>
        {
            if (forCommand == commands && forEpoch == epoch && !Window.SettingsOpen && !Context.Disposed) Window.OpenSettings();
        });
    }
    // barCounts: the bar in front counts as a takeover. The agent's early monitor (armed while the request
    // typed in the bar is still being sent) only counts real movement and typing.
    // Diagnostics of test runs: why a takeover fired (mouse, keyboard or the bar in front).
    System.Windows.Forms.Timer WatchRequest(CancellationToken ct, bool followSource = true, bool barCounts = true)
    {
        // watchMovement(): the first sample is taken on the first tick, in logical pixels like screen.getCursorScreenPoint().
        var watch = InputGuard.Watch(PointerMode);
        var monitor = new System.Windows.Forms.Timer { Interval = 45 };
        var owner = source;
        bool released = GetAsyncKeyState(13) >= 0;
        monitor.Tick += (_, _) =>
        {
            if (ct.IsCancellationRequested || followSource && owner != source) { monitor.Stop(); return; }
            if (plan != null) return;
            released |= GetAsyncKeyState(13) >= 0;
            bool shared = PointerMode != "independent";
            bool moved = shared && watch(PointerPosition.LogicalCursor(), Environment.TickCount64);
            bool typing = shared && InputGuard.Typing(k => k == 13 && !released ? (short)0 : GetAsyncKeyState(k));
            bool front = barCounts && GetForegroundWindow() == Context.Window.Handle;
            if (moved || typing || front)
            {
                monitor.Stop();
                TakeoverProbe?.Invoke(moved ? "mouse" : typing ? "keyboard" : "bar in foreground");
                // The person is in control: the continuous watch must not start another turn.
                StopWatch();
                // Interrupt, then finish with the takeover message.
                Connection.Client?.Interrupt();
                int stale = epoch;
                // A live turn owns no command source: cancel only the request this monitor guards.
                if (followSource) owner?.Cancel();
                stepGuard?.Reset();
                if (stale == epoch) Finish(Tr("Paused · You took control"));
            }
        };
        monitor.Start();
        return monitor;
    }
}
