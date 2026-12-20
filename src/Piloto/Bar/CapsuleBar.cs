// The capsule of the bar, split in components — the request field (BarInput), the header line (BarStatus), the suggestion chips
// (SuggestionStrip), the microphone button (MicButton), the painted states (CapsuleCanvas) and the window's shape and
// shadow (CapsuleFrame). This file holds the state they share and lays the capsule out for each state.
using Piloto.Actions;
using Piloto.Agent;
using Piloto.App;
using Piloto.Connection;
using Piloto.Conversation;
using Piloto.Ui;
using Piloto.Voice;
namespace Piloto.Bar;

/// <summary>
/// The bar as a capsule that changes shape with what Piloto is doing (Ready, Listening, Working, Done): the request
/// field, the model line, the plan, the answer, the suggestion chips, the shadow and the motion. It reads the services' state
/// and never changes a rule. Its parts are components (<see cref="BarInput"/>, <see cref="BarStatus"/>,
/// <see cref="SuggestionStrip"/>, <see cref="MicButton"/>, <see cref="CapsuleCanvas"/>, <see cref="CapsuleFrame"/>);
/// this class holds the state they share and positions them. Created by the BarWindow constructor; UI thread.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001",
    Justification = "The capsule's controls belong to the bar window's control tree and are disposed with it; its timers end on " +
    "FormClosed.")]
internal sealed partial class CapsuleBar
{
    /// <summary>The capsule's four shapes. The state is read from what already exists (source, chatBusy, plan, listening, status);
    /// no rule changes here.</summary>
    internal enum BarState
    {
        /// <summary>Waiting for a request: the field, the model line and the suggestions.</summary>
        Ready,
        /// <summary>The microphone is open (or the live conversation is on).</summary>
        Listening,
        /// <summary>A request is running (or a proposal is waiting for confirmation).</summary>
        Working,
        /// <summary>The last request finished: "Completed", steps and time.</summary>
        Done,
    }

    /// <summary>The capsule's width in 96-dpi units.</summary>
    internal const int CapsuleWidth = 500;
    internal bool Slim { get; private set; }
    internal int DisplayWidth => Slim ? barState == BarState.Ready ? 256 : 178 : CapsuleWidth;
    /// <summary>The header row's height in 96-dpi units (also the Working header).</summary>
    internal const int HeaderHeight = 64;

    readonly FlowLayoutPanel box;
    readonly PictureBox logo = new() { Name = "logo", SizeMode = PictureBoxSizeMode.Zoom, Cursor = Cursors.SizeAll,
        AccessibleName = "Piloto", AccessibleRole = AccessibleRole.Graphic };
    readonly BarStyle.IconButton gear, stop, dismissButton, hide;
    readonly PillButton yes, resume;
    // The agent plan, between the header and the answer.
    readonly PlanView planView;
    // Replies are rendered as simple Markdown (bold, italic, lists, code, links) instead of raw text.
    readonly MarkdownView detail;
    readonly string initial;
    bool dismiss, continuing, wasListening;
    int doneSteps, dpi;

    /// <summary>Builds the capsule in the bar window, next to the full panel <paramref name="box"/>.</summary>
    internal CapsuleBar(BarWindow owner, FlowLayoutPanel box)
    {
        Owner = owner;
        this.box = box;
        var barTitle = AdaptPanel();
        Theme = BarStyle.SystemTheme();
        hide = new BarStyle.IconButton(Theme, BarStyle.Glyph.Dismiss) { Name = "hide", Width = 28, Height = 34,
            AccessibleName = PilotContext.Tr("Hide and stop") };
        hide.Click += (_, _) => owner.HidePilot();
        barTitle.Width = 90;
        box.Controls.Add(hide); box.Controls.SetChildIndex(hide, 4);
        gear = new BarStyle.IconButton(Theme, BarStyle.Glyph.Settings) { Name = "gear" };
        stop = new BarStyle.IconButton(Theme, BarStyle.Glyph.Stop) { Name = "stop", Caption = PilotContext.Tr("Stop · Esc"),
            AccessibleName = PilotContext.Tr("Stop") };
        Mic = new MicButton(this);
        dismissButton = new BarStyle.IconButton(Theme, BarStyle.Glyph.Dismiss) { Name = "dismiss", Corner = 12 };
        yes = new PillButton(PillKind.Accent) { Name = "approve", Text = PilotContext.Tr("Run"), Theme = Theme };
        resume = new PillButton(PillKind.Accent) { Name = "continue", Text = PilotContext.Tr("Continue from here"), Theme = Theme };
        Suggestions = new SuggestionStrip(this);
        Status = new BarStatus(this);
        planView = new PlanView(Theme) { Name = "plan", Visible = false };
        detail = new MarkdownView(Theme) { Name = "answer", AccessibleName = PilotContext.Tr("Answer") };
        Input = new BarInput(this);
        initial = owner.Widgets.Status.Text;
        AddControls();
        Dress();
        Frame = new CapsuleFrame(this, logo, barTitle);
        Canvas = new CapsuleCanvas(this);
        Wire();
    }

    /// <summary>The bar window.</summary>
    internal BarWindow Owner { get; }
    /// <summary>The current theme (a new theme repaints the capsule at once).</summary>
    internal BarStyle Theme { get; private set; }
    /// <summary>The capsule panel: double-buffered, so the painted states never flicker.</summary>
    internal readonly Panel ribbon = new BarPanel { Dock = DockStyle.Fill };
    /// <summary>The request field.</summary>
    internal BarInput Input { get; }
    /// <summary>The model line, the state label and the dot.</summary>
    internal BarStatus Status { get; }
    /// <summary>The quick suggestions under the capsule.</summary>
    internal SuggestionStrip Suggestions { get; }
    /// <summary>The microphone (and send) button.</summary>
    internal MicButton Mic { get; }
    /// <summary>The painted parts of each state and their motion.</summary>
    internal CapsuleCanvas Canvas { get; }
    /// <summary>The window's shape, its shadow and its positioning.</summary>
    internal CapsuleFrame Frame { get; }
    /// <summary>The capsule is visible (false: the full panel from the first previews).</summary>
    internal bool compact;
    /// <summary>The state the capsule shows.</summary>
    internal BarState barState;
    /// <summary>The last request that finished, shown with the Done header ("Completed", steps and time).</summary>
    internal string? doneText;
    /// <summary>How long the last request took (ms).</summary>
    internal long doneTime;
    /// <summary>When the current request started (Environment.TickCount64).</summary>
    internal long workStarted;
    /// <summary>The capsule's height in 96-dpi units (the chips go below it).</summary>
    internal int capsuleHeight = HeaderHeight;

    /// <summary>The bar's shared context (config, language, state).</summary>
    internal PilotContext Context => Owner.Context;
    /// <summary>The model connection service (read by the components).</summary>
    internal ConnectionService Connection => Owner.Services.Connection;
    /// <summary>The voice service (microphone, transcription, level).</summary>
    internal VoiceService Voice => Owner.Services.Voice;
    /// <summary>The agent mode service (plan, state).</summary>
    internal AgentService Agent => Owner.Services.Agent;
    /// <summary>The live conversation service.</summary>
    internal ConversationService Conversation => Owner.Services.Conversation;
    /// <summary>The requests and actions service (Work, StopAll, proposal).</summary>
    internal ActionService Actions => Owner.Services.Actions;
    /// <summary>The capsule's request field.</summary>
    internal BarStyle.Entry prompt => Owner.Widgets.Prompt;
    /// <summary>Goes back from the full panel to the capsule.</summary>
    internal Button toggle => Owner.Widgets.Toggle;
    /// <summary>The Stop pill of the Working state.</summary>
    internal BarStyle.IconButton StopButton => stop;
    /// <summary>The Run pill of a proposal.</summary>
    internal PillButton Approve => yes;
    /// <summary>The capsule's tooltips.</summary>
    internal ToolTip Tips { get; } = new();

    /// <summary>A length in 96-dpi units converted to the window's DPI.</summary>
    internal int Px(float n) => (int)Math.Round(n * Owner.DeviceDpi / 96d);
    /// <summary>The window's DPI scale.</summary>
    internal float Scale() => Owner.DeviceDpi / 96f;
    /// <summary>Positions a control in 96-dpi units.</summary>
    internal void Position(Control c, int x, int y, int w, int h) => c.SetBounds(Px(x), Px(y), Px(w), Px(h));

    /// <summary>Switches between the capsule (true) and the full panel.</summary>
    internal Action<bool> SwitchMode => SizeBar;
    /// <summary>The answer on screen becomes the Done state (steps and time).</summary>
    internal Action MarkDone => Done;
    /// <summary>Shows the quick suggestions again (the bar was opened).</summary>
    internal Action ShowSuggestions => () => { Suggestions.Wanted = true; UpdateBar(); };
    /// <summary>The window's shapes in client pixels (the capsule and the chips), for the shadow and the test captures.</summary>
    internal Func<List<BarShadow.Shape>> BarShapes => Frame.Shapes;

    // The full panel of the first previews, adapted: the title, the toggle, Apps and the model line.
    Control AdaptPanel()
    {
        var w = Owner.Widgets;
        var barTitle = box.Controls[0]; barTitle.Width = 108; barTitle.Text = "Piloto";
        box.Controls.Add(toggle); box.Controls.SetChildIndex(toggle, 1);
        var programs = BarControls.Btn("Apps", 87); box.Controls.Add(programs); box.Controls.SetChildIndex(programs, 3);
        programs.Click += async (_, _) => await OpenApp();
        box.Controls.Add(w.FocusInfo); box.Controls.SetChildIndex(w.FocusInfo, 4);
        toggle.Text = PilotContext.Tr("Collapse");
        box.Padding = new Padding(10);
        w.Preview.Height = 132; w.Ask.Width = 140; w.Run.Width = w.Cancel.Width = 136;
        Owner.Controls.Add(ribbon);
        barTitle.Cursor = Cursors.SizeAll;
        return barTitle;
    }

    // "Apps": the app picker of the full panel, then the app chosen opens.
    async Task OpenApp()
    {
        if (Actions.Source != null || Actions.Launcher.Selecting) return;
        try
        {
            Actions.Shortcuts.Reset(); Actions.ResetPlan(); Piloto.Desktop.WindowsApps.Invalidate();
            var budget = new Piloto.Desktop.WindowsApps.Budget();
            var app = await Actions.Launcher.ChooseApp("", null, budget, CancellationToken.None);
            if (app != null) await Actions.Launcher.Launch(await Piloto.Desktop.WindowsApps.Current(app, budget, CancellationToken.None),
                CancellationToken.None);
        }
        catch (Exception ex) { Owner.Widgets.Status.Text = Piloto.Infrastructure.StatusText.Localize(ex.Message); }
    }

    void AddControls()
    {
        prompt.Name = "prompt";
        ribbon.Controls.AddRange([logo, prompt, Status.Identity, Status.State, Status.Dot, gear, stop, Mic.Button, planView, detail,
            dismissButton, yes, resume]);
        ribbon.Controls.AddRange(Suggestions.Chips);
        ribbon.AccessibleName = PilotContext.Tr("Piloto bar");
        foreach (var button in new[] { gear, Mic.Button, dismissButton }) Tips.SetToolTip(button, button.AccessibleName);
        Tips.SetToolTip(stop, PilotContext.Tr("Stop (Esc)"));
        Tips.SetToolTip(logo, PilotContext.Tr("Drag to move Piloto"));
        prompt.AccessibleName = PilotContext.Tr("Request");
        dismissButton.AccessibleName = PilotContext.Tr("Close");
    }

    // The theme on the full panel and on every part of the capsule.
    void Dress()
    {
        var w = Owner.Widgets;
        Owner.BackColor = ribbon.BackColor = Theme.Surface;
        Theme.Apply(box, w.Ask);
        w.FocusInfo.ForeColor = Theme.Accent;
        w.Heard.ForeColor = Theme.Muted;
        w.Status.ForeColor = Theme.Ink;
        Input.Dress(Theme);
        Status.Dress(Theme);
        foreach (var b in new[] { hide, gear, stop, Mic.Button, dismissButton }) b.Theme = Theme;
        Suggestions.Dress(Theme);
        foreach (var b in new[] { yes, resume }) b.Theme = Theme;
        planView.SetTheme(Theme); detail.SetTheme(Theme);
        ribbon.Invalidate(true);
    }

    // The bar's symbol: the ring and the horizon, without the centre dot (as in the design's 22 px version).
    static Bitmap LogoImage(int pixels, Color ink)
    {
        var bmp = new Bitmap(pixels, pixels);
        using var g = Graphics.FromImage(bmp);
        BarStyle.DrawLogo(g, new RectangleF(0, 0, pixels, pixels), ink, dot: false);
        return bmp;
    }

    // Inter (embedded) at the design sizes, once per DPI.
    void ScaleFonts()
    {
        if (dpi == Owner.DeviceDpi) return;
        dpi = Owner.DeviceDpi;
        prompt.Font = Fonts.Body(Px(16), 500);
        detail.Font = Fonts.Body(Px(14));
        Status.ScaleFonts(Px(12));
        logo.Image?.Dispose(); logo.Image = LogoImage(Px(22), Theme.AccentFill);
    }

    void Done()
    {
        doneText = Owner.Widgets.Status.Text;
        doneSteps = Agent.ShownPlan.Length;
        doneTime = workStarted > 0 ? Environment.TickCount64 - workStarted : 0;
        continuing = false;
    }

    /// <summary>"2 steps · 1 min 12 s": the details of the Done header.</summary>
    internal string DoneMeta()
    {
        var parts = new List<string>();
        if (doneSteps > 0) parts.Add(doneSteps + (doneSteps == 1 ? PilotContext.Tr(" step") : PilotContext.Tr(" steps")));
        if (doneTime >= 1000) parts.Add(Elapsed(doneTime));
        return string.Join(" · ", parts);
    }

    /// <summary>"12 s", "1 min 5 s": a duration in ms as text.</summary>
    internal static string Elapsed(long ms)
    {
        long total = Math.Max(0, ms / 1000);
        return total < 60 ? total + " s" : total / 60 + " min" + (total % 60 > 0 ? " " + total % 60 + " s" : "");
    }

    // The capsule panel: double-buffered, so the painted states never flicker.
    sealed class BarPanel : Panel
    {
        internal BarPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                | ControlStyles.ResizeRedraw, true);
        }
    }
}
