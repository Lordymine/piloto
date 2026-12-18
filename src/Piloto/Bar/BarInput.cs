// The command field as the capsule shows it; a component of the capsule.
using Piloto.Infrastructure;
namespace Piloto.Bar;

/// <summary>
/// The capsule's request field. It mirrors the full panel's request (the one the services read): typing in one updates
/// the other, the first letter warms the connection, and sending copies the field into the request, clears the field and runs it. The hint
/// follows the state and the language, and the direction follows right-to-left languages.
/// </summary>
internal sealed class BarInput
{
    readonly CapsuleBar bar;
    // Set while the capsule clears a field itself: the other field must not follow.
    bool clearing;

    /// <summary>Creates the field's behaviour (the field is the bar's <see cref="Piloto.App.BarControls.Prompt"/>).</summary>
    internal BarInput(CapsuleBar bar) => this.bar = bar;

    BarStyle.Entry Prompt => bar.prompt;
    TextBox Request => bar.Owner.Widgets.Input;

    /// <summary>The field's colours.</summary>
    internal void Dress(BarStyle theme) { Prompt.BackColor = theme.Surface; Prompt.ForeColor = theme.Ink; Prompt.HintColor = theme.Muted; }

    /// <summary>The two fields follow each other (called once by CapsuleBar.Wire).</summary>
    internal void Wire()
    {
        Prompt.TextChanged += (_, _) =>
        {
            if (Prompt.Text.Length == 1) bar.Connection.Warm();
            if (!clearing && Prompt.Text != Request.Text) Request.Text = Prompt.Text;
            bar.UpdateBar();
        };
        Request.TextChanged += (_, _) => { if (!bar.compact && !clearing && Prompt.Text != Request.Text) Prompt.Text = Request.Text; };
    }

    /// <summary>Sends what was typed (Enter or the main button): the field becomes the request and is cleared, and ActionService.Work(false)
    /// runs it; the request is also cleared afterwards (unless a proposal is waiting or the model is still busy).</summary>
    internal async Task Send()
    {
        bar.Suggestions.Wanted = false;
        Request.Text = Prompt.Text;
        clearing = true;
        try { Prompt.Clear(); } finally { clearing = false; }
        await bar.Actions.Work(false);
        if (bar.Actions.Proposal == null && Request.Text.Length > 0 && !bar.Connection.Busy)
        {
            clearing = true;
            try { Request.Clear(); } finally { clearing = false; }
        }
        bar.UpdateBar();
    }

    /// <summary>The state's hint: "Go ahead…" while listening, an example in the response language, or
    /// "What should we do?".</summary>
    internal string Placeholder()
    {
        var language = bar.Context.Language;
        return bar.barState == CapsuleBar.BarState.Listening
            ? (bar.Conversation.Conversing ? I18n.Tr("Go ahead, I’m listening…") : I18n.Tr("Go ahead…"))
            : Languages.Examples(language).FirstOrDefault() is string ex && language != "auto"
                && !language.StartsWith("pt", StringComparison.Ordinal) ? ex : I18n.Tr("What should we do?");
    }

    /// <summary>Right-to-left languages (ar, fa, he, ur) flip the field and the answer.</summary>
    internal void FollowDirection(Control answer)
    {
        var language = bar.Context.Language;
        if (Prompt.RightToLeft != RightToLeft.Yes && language.Split('-')[0] is "ar" or "fa" or "he" or "ur")
            Prompt.RightToLeft = answer.RightToLeft = RightToLeft.Yes;
        else if (Prompt.RightToLeft == RightToLeft.Yes && language.Split('-')[0] is not ("ar" or "fa" or "he" or "ur"))
            Prompt.RightToLeft = answer.RightToLeft = RightToLeft.No;
    }
}
