// The capsule's events and its layout for each state, split by part: the state, the header row, the body (progress,
// plan, answer, Done buttons), the chips and the window's shape.
using Piloto.Agent;
using Piloto.Ui;
namespace Piloto.Bar;

internal sealed partial class CapsuleBar
{
    void Wire()
    {
        toggle.Click += (_, _) => SizeBar(true);
        Owner.KeyPreview = true;
        Owner.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Escape) return;
            e.Handled = true;
            if (!compact) SizeBar(true); else { Actions.StopAll(); Owner.Hide(); }
        };
        // $("gear").onclick = () => openSettings()
        gear.Click += (_, _) => Owner.OpenSettings();
        Input.Wire();
        Owner.Widgets.Status.TextChanged += (_, _) => dismiss = false;
        Owner.Widgets.Heard.TextChanged += (_, _) => { if (Voice.Waiting) dismiss = false; };
        Mic.Wire();
        dismissButton.Click += (_, _) => { dismiss = true; continuing = false; UpdateBar(); if (Owner.ContainsFocus) prompt.Focus(); };
        // "Continue from here": the field comes back (with the reply still shown) and takes the focus for the next request.
        resume.Click += (_, _) => { continuing = true; UpdateBar(); prompt.Focus(); };
        Suggestions.Wire();
        stop.Click += (_, _) =>
        {
            // Stop: the same as the general stop.
            bool idleBar = Actions.Source == null;
            Actions.StopAll();
            if (idleBar) Owner.Widgets.Input.Clear();
            dismiss = true; UpdateBar();
        };
        yes.Click += async (_, _) => await Actions.Work(true);
        // A new theme (preference or Windows mode) repaints the bar at once.
        Action onTheme = () => { if (Owner.IsHandleCreated && !Owner.IsDisposed) Owner.BeginInvoke(Retheme); };
        BarStyle.Changed += onTheme;
        Owner.FormClosed += (_, _) => BarStyle.Changed -= onTheme;
        WireWindow();
    }

    // The window's life: the first show, closing, DPI, the 120 ms refresh and the services' events.
    void WireWindow()
    {
        Action? stopActiveWatch = null;
        Owner.Shown += (_, _) => stopActiveWatch = Started();
        Owner.FormClosed += (_, _) => stopActiveWatch?.Invoke();
        Owner.FormClosed += (_, _) => { Tips.Dispose(); logo.Image?.Dispose(); };
        Owner.DpiChanged += (_, _) => { dpi = 0; Owner.BeginInvoke(() => { UpdateBar(); Frame.Shape(); }); };
        long next = 0;
        Owner.Ticks += (_, _) =>
        {
            if (Environment.TickCount64 < next) return;
            next = Environment.TickCount64 + 120;
            Actions.Track();
            Owner.Widgets.FocusInfo.Text = Status.FocusLine();
            UpdateBar();
        };
        // A proposal under review: the capsule switches to "Confirm the action" (with Run and Stop) at once, not on
        // the next 120 ms refresh, so the buttons are there when the review panel is.
        Actions.ProposalShown += UpdateBar;
        Agent.PlanShown += () => { if (Agent.ShownPlan.Length > 0) dismiss = false; planView.Set(Agent.ShownPlan); UpdateBar(); };
    }

    // The bar's first show: the app catalog loads, the capsule appears, listening starts or ChatGPT warms up, and the
    // previous app is followed. Returns how to stop following it.
    Action Started()
    {
        // Load the installed-app catalog for validate() before the first model batch.
        _ = Piloto.Desktop.WindowsApps.List();
        SizeBar(true);
        // Start-up: welcome settings before onboarding (Program.cs), else listen automatically or warm ChatGPT.
        if (Owner.Onboarded)
        {
            // The route that will run must have a transcriber: built-in Whisper or the cloud transcriber for the wake word.
            if (App.PilotContext.True(Context.Config["autoListen"]) && Voice.TranscriberReady) { if (!Voice.Listening) Voice.Listen(); }
            else if (Connection.Provider == "chatgpt") Connection.Warm();
        }
        // watchActiveWindow(): remember the previous app only while the bar is not focused.
        return Visibility.WatchActiveWindow(Owner.Adapter(),
            () => { try { if (Owner.IsHandleCreated && !Owner.IsDisposed) Owner.BeginInvoke(Actions.Track); } catch (Exception) { } });
    }

    void Retheme()
    {
        if (Owner.IsDisposed) return;
        Theme = BarStyle.SystemTheme();
        dpi = 0;
        Dress();
        UpdateBar();
        Frame.FollowShadow();
    }

    /// <summary>Shows the capsule (true) or the full panel and positions the window for it.</summary>
    internal void SizeBar(bool small)
    {
        compact = small;
        box.Visible = !small; ribbon.Visible = small;
        Owner.AcceptButton = small ? Mic.Button : Owner.Widgets.Ask;
        if (small) { Frame.Place(CapsuleWidth, HeaderHeight); UpdateBar(); }
        else { Frame.Place(480, 670); box.PerformLayout(); }
    }

    /// <summary>Lays the capsule out for what the services are doing now (called on every change and every 120 ms).</summary>
    internal void UpdateBar()
    {
        if (!compact || !Owner.Visible) return;
        bool listening = Voice.Listening;
        bool working = Connection.Busy || Actions.Source != null || Actions.CatalogWait != null || Actions.Proposal != null;
        bool busy = working || Connection.Connecting;
        ScaleFonts();
        string text = Voice.Waiting ? Owner.Widgets.Heard.Text : Owner.Widgets.Status.Text;
        bool show = (!dismiss && text.Length > 0 && text != initial && !(listening && text == "Ouvindo…")) || Actions.Proposal != null;
        // The plan shows while the goal runs and after it ends, until a new goal or the dismiss button.
        bool planned = !dismiss && Agent.ShownPlan.Length > 0;
        if (text != doneText) continuing = false;
        var previous = barState;
        barState = working ? BarState.Working : listening ? BarState.Listening : show && doneText != null && text == doneText && !continuing
            ? BarState.Done : BarState.Ready;
        if (barState == BarState.Working && previous != BarState.Working) workStarted = Environment.TickCount64;
        if (barState is BarState.Listening or BarState.Working) Canvas.Animate();
        if (prompt.Text.Length > 0 || barState != BarState.Ready) Suggestions.Wanted = Suggestions.Wanted && barState == BarState.Ready;
        Suggestions.Read(Context.Config["recent"]);
        bool changed = show && detail.Text != text;
        if (changed) detail.Text = text;
        bool rowState = barState is BarState.Ready or BarState.Listening;
        bool previousSlim = Slim;
        Slim = !show && !planned && !Suggestions.Available && prompt.TextLength == 0 &&
            Actions.Proposal == null && !Conversation.Conversing && !Voice.ClientMicOn &&
            (barState is BarState.Working or BarState.Listening || barState == BarState.Ready && !busy);
        stop.Caption = Slim ? null : Piloto.App.PilotContext.Tr("Stop · Esc");
        if (Slim)
        {
            LayoutSlim(listening);
            Frame.Reshape([], previous != barState || !previousSlim);
            Finish(previous, rowState);
            return;
        }
        string line = LayoutHeader(listening, busy, rowState);
        capsuleHeight = Math.Max(HeaderHeight, LayoutBody(show, planned, rowState, changed, line));
        bool chipsShown = Suggestions.Wanted && barState == BarState.Ready && !show && !planned && prompt.TextLength == 0;
        var boxes = Suggestions.Layout(chipsShown, capsuleHeight, dpi);
        Frame.Reshape(boxes, previous != barState || previousSlim);
        Finish(previous, rowState);
    }

    // Preserve the expanded layout whenever there is a request, a proposal, shared-screen disclosure or a result.
    void LayoutSlim(bool listening)
    {
        capsuleHeight = 38;
        bool ready = barState == BarState.Ready;
        Canvas.ClearLines();
        Suggestions.Layout(false, capsuleHeight, dpi);
        Status.Show(false);
        detail.Visible = planView.Visible = dismissButton.Visible = resume.Visible = yes.Visible = false;
        gear.Visible = logo.Visible = ready;
        prompt.Visible = barState != BarState.Working;
        Mic.Button.Visible = barState != BarState.Working;
        Mic.ShowIcon(listening);
        stop.Visible = barState == BarState.Working;
        Position(logo, 10, 10, 18, 18);
        Position(gear, DisplayWidth - 65, 4, 30, 30);
        Position(Mic.Button, DisplayWidth - 34, 4, 30, 30);
        Position(stop, DisplayWidth - 34, 4, 30, 30);
        Position(prompt, 34, 8, DisplayWidth - (ready ? 99 : 69), 22);
        prompt.PlaceholderText = ready ? Piloto.App.PilotContext.Tr("What should we do?") : Piloto.App.PilotContext.Tr("Listening");
        ribbon.AccessibleDescription = ready ? Status.ActiveModel() : Piloto.App.PilotContext.Tr(listening ? "Listening" : "Working");
    }

    // ---- the header row of each state ----
    string LayoutHeader(bool listening, bool busy, bool rowState)
    {
        int right = CapsuleWidth - 10;
        logo.Visible = barState == BarState.Ready;
        prompt.Visible = rowState;
        Status.Show(rowState);
        gear.Visible = barState == BarState.Ready;
        Mic.Button.Visible = rowState;
        stop.Visible = barState == BarState.Working;
        yes.Visible = barState == BarState.Working && Actions.Proposal != null; yes.Enabled = Owner.Widgets.Run.Enabled;
        resume.Visible = barState == BarState.Done;
        Mic.ShowIcon(listening);
        if (listening != wasListening) { Status.Dot.Invalidate(); wasListening = listening; }
        Position(Mic.Button, right - 44, 10, 44, 44);
        Position(gear, right - 44 - 12 - 44, 10, 44, 44);
        Position(logo, 18, 21, 22, 22);
        int textLeft = barState == BarState.Listening ? 18 + 27 + 14 : 52;
        int textRight = (barState == BarState.Ready ? right - 44 - 12 - 44 : right - 44) - 12;
        Position(prompt, textLeft, 13, textRight - textLeft, 22);
        prompt.PlaceholderText = Input.Placeholder();
        return Status.Layout(listening, busy, textLeft, textRight);
    }

    // ---- below the header: progress, plan, answer and the Done buttons; returns the capsule's height ----
    int LayoutBody(bool show, bool planned, bool rowState, bool changed, string line)
    {
        int y;
        Canvas.ClearLines();
        if (barState == BarState.Working) y = LayoutWorking();
        else if (barState == BarState.Done)
        {
            y = 18 + 26 + 12;
            ribbon.AccessibleDescription = Piloto.App.PilotContext.Tr("Completed") + " · " + DoneMeta();
        }
        else { y = HeaderHeight; ribbon.AccessibleDescription = line; }
        planView.Compact = barState == BarState.Done;
        int planHeight = planned ? PlanView.Units(Agent.ShownPlan.Length, planView.Compact) : 0;
        planView.Visible = planned;
        bool sectioned = rowState && (show || planned);
        if (sectioned) { Canvas.DividerY = HeaderHeight; y = HeaderHeight + 1; }
        if (planned) { Position(planView, 0, y, CapsuleWidth, planHeight); y += planHeight; }
        detail.Visible = show;
        dismissButton.Visible = show && Actions.Proposal == null;
        if (show) y = LayoutAnswer(y, rowState, planned, sectioned, changed);
        if (barState == BarState.Done)
        {
            y += 14;
            Position(resume, 18, y, Math.Max(120, (int)Math.Ceiling(resume.NaturalWidth() * 96d / dpi)), 36);
            Position(dismissButton, CapsuleWidth - 18 - 36, y, 36, 36);
            dismissButton.Visible = true;
            y += 36 + 18;
        }
        else if (barState == BarState.Working) y += show || planned ? 14 : 0;
        else if (sectioned) y += 14;
        return y;
    }

    // The Working header: Stop (and Run for a proposal), the title and details the canvas paints, the progress.
    int LayoutWorking()
    {
        int stopWidth = Math.Max(Px(96), stop.PillWidth(Fonts.Body(Px(13), 600)));
        stop.SetBounds(Px(CapsuleWidth - 12) - stopWidth, Px((HeaderHeight - 36) / 2), stopWidth, Px(36));
        int yesWidth = yes.NaturalWidth();
        yes.SetBounds(stop.Left - Px(8) - yesWidth, stop.Top, yesWidth, Px(36));
        var plan = Agent.ShownPlan;
        var active = Array.FindIndex(plan, p => p.Status == PlanStatus.Active);
        int doneCount = plan.Count(p => p.Status == PlanStatus.Done);
        string elapsed = Elapsed(Environment.TickCount64 - workStarted);
        string live = Conversation.Conversing ? Piloto.App.PilotContext.Tr(" · Live") : "";
        if (Actions.Proposal != null)
            Canvas.SetWork(Piloto.App.PilotContext.Tr("Confirm the action"),
                Piloto.App.PilotContext.Tr("Waiting for your answer · Esc cancels"));
        else if (plan.Length > 0)
        {
            int current = active >= 0 ? active : Math.Min(plan.Length - 1, doneCount);
            Canvas.SetWork(plan[current].Title, Piloto.Infrastructure.I18n.Tr("Step {current} of {total} · {elapsed}",
                new Dictionary<string, string> { ["current"] = $"{current + 1}", ["total"] = $"{plan.Length}", ["elapsed"] = elapsed })
                + live);
        }
        else
            Canvas.SetWork(Actions.RequestText is { Length: > 0 } r ? r : Actions.CatalogWait != null
                    ? Piloto.App.PilotContext.Tr("Looking for the app") : Piloto.App.PilotContext.Tr("Working"),
                (Agent.Goal != null ? Agent.AgentState : Piloto.App.PilotContext.Tr("Processing")) + " · " + elapsed + live);
        Canvas.Progress = plan.Length > 0 ? (doneCount + (active >= 0 ? .5 : 0)) / plan.Length : -1;
        Canvas.ProgressY = HeaderHeight;
        ribbon.AccessibleDescription = Canvas.WorkTitle + " · " + Canvas.WorkDetail;
        return HeaderHeight + 3;
    }

    // The answer (Markdown), with the dismiss button beside it in the field's states; returns the new bottom.
    int LayoutAnswer(int y, bool rowState, bool planned, bool sectioned, bool changed)
    {
        int answerLeft = 18, answerWidth = CapsuleWidth - 36;
        if (rowState) answerWidth = CapsuleWidth - 18 - 54;
        if (!planned && sectioned) y += 12;
        else if (planned) y += barState == BarState.Done ? 8 : 0;
        int lines = detail.Measure(Px(answerWidth));
        int max = barState == BarState.Done ? 300 : 260;
        int answerHeight = Math.Clamp((int)Math.Ceiling(lines * 96d / dpi) + 4, 22, max);
        Position(detail, answerLeft, y, answerWidth, answerHeight);
        if (rowState) Position(dismissButton, CapsuleWidth - 10 - 36, y - 6, 36, 36);
        // A long reply that is still streaming follows its end, like the text box did.
        if (changed) detail.ScrollToEnd();
        return y + answerHeight;
    }

    // The field and the microphone follow the panel's Send button, the language's direction, and the repaint.
    void Finish(BarState previous, bool rowState)
    {
        prompt.Enabled = Owner.Widgets.Ask.Enabled;
        Mic.Button.Enabled = Owner.Widgets.Ask.Enabled;
        // The gear stays available while working; opening settings stops the work (openSettings sends "stop").
        gear.Enabled = true;
        Input.FollowDirection(detail);
        if (previous != barState)
        {
            ribbon.Invalidate();
            // Back to a row with the field: the field gets the focus again if the bar has it.
            if (rowState && Owner.ContainsFocus && !prompt.Focused
                && Owner.ActiveControl is not (null or PillButton { Visible: true })) prompt.Focus();
        }
        else ribbon.Invalidate(new Rectangle(0, 0, ribbon.Width, Px(capsuleHeight)), false);
    }
}
