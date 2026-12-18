// The line under the request field; a component of the capsule.
using Piloto.Agent;
using Piloto.Ui;
using static Piloto.App.PilotContext;
namespace Piloto.Bar;

/// <summary>
/// The capsule's status line: the dot (highlighted while a model is connected), the model line ("ChatGPT · model",
/// "Listening · …", "Live · …") and the state on the right ("Vision", "Review", "Processing"…), plus the full panel's model,
/// voice and destination line. It only reads the services; nothing changes here.
/// </summary>
internal sealed class BarStatus
{
    readonly CapsuleBar bar;
    string? oldInfo;

    /// <summary>Creates the line's labels and the dot.</summary>
    internal BarStatus(CapsuleBar bar)
    {
        this.bar = bar;
        Dot.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var fill = new SolidBrush(bar.Connection.Configured() ? bar.Theme.AccentFill : bar.Theme.T.Pending);
            e.Graphics.FillEllipse(fill, 0, 0, Dot.Width - 1, Dot.Height - 1);
        };
    }

    /// <summary>The model line.</summary>
    internal PlainLabel Identity { get; } = new() { Name = "model", AutoEllipsis = true, BackColor = Color.Transparent };

    /// <summary>The state on the right of the line.</summary>
    internal PlainLabel State { get; } =
        new() { Name = "state", AutoEllipsis = true, TextAlign = ContentAlignment.TopRight, BackColor = Color.Transparent };

    /// <summary>The dot before the model line.</summary>
    internal Panel Dot { get; } = new() { Name = "dot", BackColor = Color.Transparent };

    /// <summary>The line's colours.</summary>
    internal void Dress(BarStyle theme) { Identity.ForeColor = theme.Muted; State.ForeColor = theme.Accent; }

    /// <summary>The line's font at the current DPI (pixels).</summary>
    internal void ScaleFonts(int pixels) => State.Font = Identity.Font = Fonts.Body(pixels);

    /// <summary>The line appears in the field states (Ready, Listening).</summary>
    internal void Show(bool rowState) => Identity.Visible = Dot.Visible = State.Visible = rowState;

    /// <summary>displayModel(provider, id): the saved connection and its model, or the model a client reported.</summary>
    internal string ActiveModel()
    {
        var config = bar.Context.Config;
        var id = Str(config["provider"]) ?? Piloto.Connection.Providers.AvailableKey(config, Piloto.Connection.Providers.ProcessEnv())
            ?? "chatgpt";
        var model = bar.Connection.SelectedModel
            ?? Piloto.Connection.Providers.ModelSettings(config, Piloto.Connection.Providers.ProcessEnv()).GetValueOrDefault(id, "");
        if (model == "default") model = "";
        return Tr(Piloto.Settings.SettingsWindow.ProviderNames.GetValueOrDefault(id, id)) + " · "
            + (model.Length > 0 ? model : Tr("Automatic model"));
    }

    /// <summary>Fills and positions the line of the header row; returns the model line (the capsule's description).</summary>
    internal string Layout(bool listening, bool busy, int textLeft, int textRight)
    {
        string info = Info(listening, busy);
        string line = Line();
        int labelWidth = info == "" ? 0 : TextRenderer.MeasureText(info, State.Font).Width;
        Dot.Visible = bar.barState == CapsuleBar.BarState.Ready;
        bar.Position(Dot, textLeft, 41, 6, 6);
        int lineLeft = bar.barState == CapsuleBar.BarState.Ready ? textLeft + 12 : textLeft;
        State.SetBounds(bar.Px(textRight) - labelWidth, bar.Px(35), labelWidth, bar.Px(17));
        Identity.SetBounds(bar.Px(lineLeft), bar.Px(35), Math.Max(1, State.Left - bar.Px(lineLeft) - (labelWidth > 0 ? bar.Px(6) : 0)),
            bar.Px(17));
        Identity.Text = line; State.Text = info;
        var focusInfo = bar.Owner.Widgets.FocusInfo.Text;
        if (oldInfo != focusInfo) { oldInfo = focusInfo; bar.Tips.SetToolTip(Identity, line + " · " + oldInfo); }
        return line;
    }

    // The state on the right: live, nothing while listening, the work's stage, or vision.
    string Info(bool listening, bool busy) => bar.Conversation.Conversing ? Tr("Live") : listening ? ""
        : busy ? (bar.Actions.Proposal != null ? Tr("Review") : bar.Agent.Goal != null ? bar.Agent.AgentState : Tr("Processing"))
        : bar.Owner.Widgets.Screen.Checked ? Tr("Vision") : "";

    // The model line: live, listening (with how to speak and the cloud transcriber) or the model and agent mode.
    string Line()
    {
        var voice = bar.Voice;
        var connection = bar.Connection;
        if (bar.barState == CapsuleBar.BarState.Listening && bar.Conversation.Conversing)
            return Tr("Live · Gemini hears and sees the screen") + (bar.Conversation.LiveHeadset ? Tr(" · headset") : "");
        if (bar.barState == CapsuleBar.BarState.Listening)
            return (voice.ClientMicOn && (connection.GeminiSelected || connection.Provider == "minicpm")
                ? Tr("Listening · microphone and screen shared")
                    : True(bar.Context.Config["wakeWord"]) ? Tr("Listening · say “Piloto” and your request")
                        : Tr("Listening · stay silent to send"))
                + (voice.Transcribing && bar.Context.Bar.CloudOn || voice.ClientMicOn && voice.CloudNote.Length > 0
                    ? " · " + (voice.CloudNote.Length > 0 ? voice.CloudNote : voice.CloudName) : "");
        return ActiveModel() + (bar.Agent.AgentMode && AgentService.AgentClient(connection.Provider) ? Tr(" · agent mode") : "");
    }

    /// <summary>The full panel's line: model · voice · destination (updated every 120 ms).</summary>
    internal string FocusLine()
    {
        var actions = bar.Actions;
        var voice = bar.Voice;
        var connection = bar.Connection;
        var dest = actions.Proposal != null || actions.Source != null ? actions.Frozen : actions.Last;
        var voiceState = !voice.Listening ? Tr("Mic off")
            : voice.ClientMicOn && (connection.GeminiSelected || connection.Provider == "minicpm") ? Tr("Mic + screen")
            : voice.Transcribing && bar.Context.Bar.CloudOn
                ? (voice.CloudNote.Length > 0 ? voice.CloudNote : voice.CloudName + Tr(" · listening")) : Tr("Listening");
        return $"{ActiveModel()} · {voiceState} · {(bar.Owner.Widgets.Screen.Checked ? Tr("Vision") : dest.Name)}";
    }
}
