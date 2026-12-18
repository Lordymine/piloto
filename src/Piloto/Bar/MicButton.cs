// The send/voice button of the capsule, also held for the live conversation; a component of the capsule.
using Piloto.Compat;
namespace Piloto.Bar;

/// <summary>
/// The round button on the right of the capsule: with text in the field, it sends the request; with the field empty, it turns listening on or off
/// (before onboarding it opens the welcome settings; during the live conversation, it ends it). Held for 0.6 s,
/// it starts or ends the live conversation when that mode is on. The symbol follows the field.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001",
    Justification = "The hold timer is disposed on the bar window's FormClosed, like the capsule's other timers.")]
internal sealed class MicButton
{
    readonly CapsuleBar bar;
    // Holding the microphone button for 0.6 s starts or ends the live conversation (when the mode is on).
    readonly System.Windows.Forms.Timer hold = new() { Interval = 600 };
    bool held;

    /// <summary>Creates the button with the microphone symbol.</summary>
    internal MicButton(CapsuleBar bar)
    {
        this.bar = bar;
        Button = new BarStyle.IconButton(bar.Theme, BarStyle.Glyph.Mic) { Name = "go" };
    }

    /// <summary>The button (the window's AcceptButton with the capsule: Enter in the field triggers it).</summary>
    internal BarStyle.IconButton Button { get; }

    /// <summary>The symbol for the field text and listening (send, microphone, stop); the tooltip follows it.</summary>
    internal void ShowIcon(bool listening)
    {
        var icon = BarStyle.Action(bar.prompt.Text, listening);
        if (icon != Button.Icon) { Button.Set(icon); bar.Tips.SetToolTip(Button, Button.AccessibleName); }
    }

    /// <summary>Hold, click and close (called once by CapsuleBar.Wire).</summary>
    internal void Wire()
    {
        var owner = bar.Owner;
        Button.MouseDown += (_, e) =>
        {
            held = false;
            if (e.Button == MouseButtons.Left && bar.Conversation.LiveConversationOn && owner.SettingsWindow == null) hold.Start();
        };
        Button.MouseUp += (_, _) => hold.Stop();
        Button.MouseLeave += (_, _) => hold.Stop();
        hold.Tick += (_, _) => { hold.Stop(); held = true; bar.Conversation.ToggleConversation(); bar.UpdateBar(); };
        owner.FormClosed += (_, _) => hold.Dispose();
        Button.Click += async (_, _) => await Clicked();
    }

    async Task Clicked()
    {
        if (held) { held = false; return; }
        var owner = bar.Owner;
        // if (!$("settings").hidden) return;
        if (owner.SettingsWindow != null) return;
        // input.value.trim(): JavaScript whitespace decides between voice and text.
        if (Js.Trim(bar.prompt.Text).Length > 0) { await bar.Input.Send(); return; }
        // beginVoice(): before onboarding the main button opens the welcome settings.
        if (!owner.Onboarded) { owner.OpenSettings(); return; }
        var connecting = bar.Connection.Connecting;
        // During the live conversation the microphone button closes it.
        if (bar.Conversation.Conversing && !connecting) { bar.Conversation.EndConversation("Conversa encerrada."); return; }
        // With voice on, the empty bar sends "stop" (which also ends a pending review); otherwise it starts voice.
        if (bar.Voice.Listening && !connecting) { bar.Actions.StopAll(); return; }
        // Starting voice during a review is allowed: no audio reaches the model while it is open.
        if (!connecting) bar.Voice.Listen();
    }
}
