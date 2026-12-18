// The consent and key dialog of a cloud transcriber (Groq or Google Gemini), in the Piloto design — a title in Space
// Grotesk, the consent text, a masked key field in a rounded frame, a link to the provider's key page and the buttons as
// pills. The key is never shown in clear, logged or written here.
using System.Diagnostics;
using Piloto.Bar;
using Piloto.Ui;
using Piloto.Voice;
namespace Piloto.Connection;

/// <summary>
/// The consent and key dialog of a cloud transcriber (Groq or Gemini), opened by VoiceService.AskCloudKey; the design
/// is described in the file header.
/// </summary>
internal static class CloudKeyDialog
{
    /// <summary>
    /// The dialog texts of a provider: title, consent, privacy notice, field hint, link to create the key and the accept
    /// button.
    /// </summary>
    internal sealed record Spec(string Title, string Consent, string Privacy, string Placeholder, string LinkText, string LinkUrl,
        string Accept);
    static string Tr(string text) => Piloto.Infrastructure.I18n.Tr(text);
    /// <summary>The provider's texts (in the interface language): "gemini" gives Google Gemini's; any other, Groq's.</summary>
    internal static Spec For(string provider) => provider == "gemini"
        ? new(Tr("Google Gemini (cloud)"),
            Tr("With the microphone on, each detected speech segment goes to Google Gemini (gemini-transcribe-1) for transcription, " +
                "including conversations before you say Piloto. The key is the same as the Gemini Live connection’s, encrypted with " +
                "DPAPI on Windows."),
            Tr("Free with a daily limit. On the free tier, Google may use the audio to improve its products."),
            Tr("Gemini API key • encrypted in the Windows key store"), Tr("Create a key in Google AI Studio"),
                "https://aistudio.google.com/apikey", Tr("Use Gemini"))
        : new(Tr("Groq (cloud)"),
            Tr("With the microphone on, each detected speech segment goes to Groq, including conversations before you say Piloto. " +
                "Usage counts against your Groq quota and may incur charges. The key is encrypted with DPAPI and saved for later use."),
            "",
            Tr("Groq API key • encrypted in the Windows key store"), Tr("Create a key in the Groq console"),
                "https://console.groq.com/keys", Tr("Use Groq"));
    /// <summary>
    /// Built apart from ShowDialog so the interface audit can draw it. current is the key shown masked; fromEnvironment
    /// locks the field (environment variable key); field returns the key box.
    /// </summary>
    internal static Form Build(Spec spec, string current, bool fromEnvironment, out TextBox field)
    {
        var style = BarStyle.SystemTheme();
        var t = style.T;
        var dlg = new Form
        {
            Name = "cloudKeyDialog",
            Text = "Piloto • " + spec.Title,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false, MinimizeBox = false, ShowIcon = false, ShowInTaskbar = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            AutoScaleMode = AutoScaleMode.None,
            BackColor = t.Window, ForeColor = t.Text,
        };
        int Px(float n) => (int)Math.Round(n * dlg.DeviceDpi / 96d);
        dlg.Font = Fonts.Body(Px(13));
        int width = Px(440), left = Px(24), top = Px(20);
        Label Text(string value, Font font, Color color, string name)
        {
            var label = new Label { Name = name, Text = value, UseMnemonic = false, Font = font, ForeColor = color, BackColor = t.Window,
                AutoSize = false };
            int h = value.Length == 0 ? 0 : TextRenderer.MeasureText(value, font, new Size(width, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            label.SetBounds(left, top, width, h);
            top += h + (h > 0 ? Px(10) : 0);
            return label;
        }
        var title = Text(spec.Title, Fonts.Title(Px(20)), t.Text, "keyTitle");
        var consent = Text(spec.Consent, Fonts.Body(Px(13)), t.Soft, "keyConsent");
        var privacy = Text(spec.Privacy, Fonts.Body(Px(12)), t.AmberText, "keyPrivacy");
        top += Px(4);
        var frame = new Rectangle(left, top, width, Px(40));
        var key = field = new TextBox
        {
            Name = "cloudKey", UseSystemPasswordChar = true, BorderStyle = BorderStyle.None, Text = current,
            PlaceholderText = spec.Placeholder, BackColor = t.SurfaceLow, ForeColor = t.Text, Font = Fonts.Body(Px(13)),
            AccessibleName = Tr("API key"), ReadOnly = fromEnvironment,
        };
        key.SetBounds(frame.Left + Px(12), frame.Top + (frame.Height - key.PreferredHeight) / 2, frame.Width - Px(24), key.PreferredHeight);
        top = frame.Bottom + Px(10);
        var link = KeyLink(spec, fromEnvironment, Fonts.Body(Px(12)), t, new Point(left, top));
        top += Px(40);
        var ok = new PillButton(PillKind.Accent) { Name = "keyAccept", Text = spec.Accept, Theme = style, DialogResult = DialogResult.OK };
        var back = new PillButton(PillKind.Outline) { Name = "keyCancel", Text = Tr("Cancel"), Theme = style,
            DialogResult = DialogResult.Cancel };
        int okWidth = Math.Max(Px(132), ok.NaturalWidth()), backWidth = Math.Max(Px(108), back.NaturalWidth());
        ok.SetBounds(left + width - okWidth, top, okWidth, Px(36));
        back.SetBounds(ok.Left - Px(8) - backWidth, top, backWidth, Px(36));
        dlg.ClientSize = new Size(width + left * 2, top + Px(36) + Px(20));
        dlg.Paint += (_, e) => PaintKeyFrame(e.Graphics, frame, Px(10), t, key.Focused);
        key.GotFocus += (_, _) => dlg.Invalidate(frame); key.LostFocus += (_, _) => dlg.Invalidate(frame);
        style.Frame(dlg);
        dlg.Controls.AddRange([title, consent, privacy, key, link, back, ok]);
        dlg.AcceptButton = ok; dlg.CancelButton = back;
        dlg.Shown += (_, _) => { if (!fromEnvironment) key.Focus(); else ok.Focus(); };
        return dlg;
    }
    // The link to the provider's key page (inert while the key comes from an environment variable).
    static LinkLabel KeyLink(Spec spec, bool fromEnvironment, Font font, Tokens t, Point location)
    {
        var link = new LinkLabel { Name = "keyLink",
            Text = fromEnvironment ? Tr("Using the key from the environment variable") : spec.LinkText,
            AutoSize = true, Font = font, BackColor = t.Window, LinkColor = t.AccentText, ActiveLinkColor = t.AccentText,
            VisitedLinkColor = t.AccentText, ForeColor = t.Secondary };
        link.Location = location;
        if (fromEnvironment) link.LinkArea = new LinkArea(0, 0);
        link.LinkClicked += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(spec.LinkUrl) { UseShellExecute = true })?.Dispose(); } catch (Exception) { }
        };
        return link;
    }
    // The rounded frame around the key field; its edge takes the accent while the field has the focus.
    static void PaintKeyFrame(Graphics g, Rectangle frame, int radius, Tokens t, bool focused)
    {
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var path = BarStyle.Rounded(new RectangleF(frame.Left + .5f, frame.Top + .5f, frame.Width - 1, frame.Height - 1), radius);
        using var fill = new SolidBrush(t.SurfaceLow);
        using var edge = new Pen(focused ? t.Accent : t.BorderStrong);
        g.FillPath(fill, path);
        g.DrawPath(edge, path);
    }
    /// <summary>
    /// The typed key (trimmed) when accepted and usable; null when declined. Modal over owner; environmentKey, when present, shows in
    /// place of the saved one and cannot be edited.
    /// </summary>
    internal static string? Ask(IWin32Window owner, string provider, string current, string? environmentKey)
    {
        using var dlg = Build(For(provider), environmentKey ?? current, environmentKey != null, out var key);
        return dlg.ShowDialog(owner) == DialogResult.OK && CloudSpeech.Usable(key.Text) ? CloudSpeech.Effective(key.Text) : null;
    }
}
