// --ui-audit: walks every new screen — the bar in its four states, the confirmation card, the setup guide
// and the five settings sections, in the dark and the light theme — and checks, for each one:
//  • every control that takes the focus has an accessible name;
//  • the focus is visible (the control draws its own ring, or is a native field with a caret);
//  • text contrast is at least 4.5:1 (the text colour against the colour it is drawn on);
//  • no label is cut (text measured with TextRenderer against its bounds), at the screen's scale and projected to
//    125 % and 150 % (fonts and bounds both scale; the projection catches text that only fits by a hair).
// The report goes to obj/ui-004/audit.txt; any failure makes the exit code 1. Nothing is approved or typed.
using Piloto.Actions;
using Piloto.Connection;
using Piloto.Ui;
namespace Piloto.DesktopTests;
/// <summary>The --ui-audit part: the audit of the new screens.</summary>
partial class TestPilot
{
    /// <summary>
    /// On Shown, audits every screen in both themes (accessible name, focus, contrast, clipping), writes the report to obj/ui-004/audit.txt
    /// and sets exit code 1 if anything fails.
    /// </summary>
    public void TestUiAudit()
    {
        Shown += async (_, _) =>
        {
            var report = new List<string>();
            int failures = 0, checkedControls = 0;
            var forced = BarStyle.Forced;
            void Fail(string screen, string what) { failures++; report.Add("FAIL   " + screen + " · " + what); }
            static Color Back(Control c)
            {
                for (var x = c; x != null; x = x.Parent) if (x.BackColor.A == 255) return x.BackColor;
                return Color.White;
            }
            static bool DrawsFocus(Control c) => c is BarStyle.IconButton or PillButton or ToggleSwitch or Dropdown or OptionCard
                or Segmented or NavItem or Slider or TextBoxBase;
            static string Name(Control c) => string.IsNullOrEmpty(c.Name) ? c.GetType().Name : c.Name;
            bool Visible(Control c) { for (var x = c; x != null; x = x.Parent) if (!x.Visible) return false; return true; }
            void Audit(Control root, string screen)
            {
                int before = failures;
                foreach (var c in Walk(root))
                {
                    if (!Visible(c) || c.Width <= 0 || c.Height <= 0) continue;
                    checkedControls++;
                    bool focusable = c.CanSelect && c.TabStop && c is not (Label or Panel or Form);
                    if (focusable)
                    {
                        var name = c.AccessibilityObject?.Name;
                        if (string.IsNullOrWhiteSpace(name)) Fail(screen, $"{Name(c)} without an accessible name");
                        if (!DrawsFocus(c)) Fail(screen, $"{Name(c)} ({c.GetType().Name}) without its own visible focus");
                    }
                    if (c is Label label && label.Text.Length > 0 && label.Enabled)
                    {
                        double ratio = Tokens.Contrast(label.ForeColor, Back(label));
                        if (ratio < 4.5) Fail(screen, $"{Name(c)} contrast {ratio:0.00} (“{Short(label.Text)}”)");
                        foreach (var scale in new[] { 1f, 1.25f, 1.5f })
                        {
                            bool cut = false;
                            // An auto-sized note measures itself again at any scale: only its 100 % fit counts.
                            if (label.AutoSize && scale > 1) continue;
                            // So does a settings row's title and hints: the row measures them again on every layout, at the new DPI.
                            if (label.Parent is Piloto.Ui.SettingsRow && scale > 1) continue;
                            if (label is TextBlock)
                            {
                                using var font = new Font(label.Font.FontFamily, label.Font.Size * scale, label.Font.Style,
                                    label.Font.Unit);
                                cut = TextBlock.Measure(label.Text, font, (int)Math.Round(label.Width * scale))
                                    .Height > Math.Round(label.Height * scale) + 1 + scale;
                            }
                            else if (label is PlainLabel plain && !plain.AutoEllipsis)
                            {
                                using var font = new Font(label.Font.FontFamily, label.Font.Size * scale, label.Font.Style,
                                    label.Font.Unit);
                                cut = TextRenderer.MeasureText(label.Text, font, Size.Empty,
                                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width > Math.Round(label.Width * scale) + 1
                                    + scale;
                            }
                            if (cut) { Fail(screen, $"{Name(c)} clipped at {scale:P0} (“{Short(label.Text)}”)"); break; }
                        }
                    }
                }
                report.Add((failures == before ? "ok     " : "       ") + screen);
            }
            static string Short(string s) => s.Length > 40 ? s[..40] + "…" : s;
            static IEnumerable<Control> Walk(Control root)
            {
                foreach (Control c in root.Controls) { yield return c; foreach (var d in Walk(c)) yield return d; }
            }
            try
            {
                await Task.Delay(200);
                report.Add($"Interface audit · screen scale {DeviceDpi * 100 / 96}% (clipping projected at 125% and 150%)");
                foreach (var dark in new[] { true, false })
                {
                    BarStyle.Forced = dark;
                    BarStyle.Announce();
                    await Task.Delay(150);
                    string suffix = dark ? "dark" : "light";
                    foreach (var state in new[] { BarState.Ready, BarState.Listening, BarState.Working, BarState.Done })
                    {
                        await ShowBarState(state);
                        Audit(this, $"bar {state} ({suffix})");
                    }
                    await ResetBarState();
                    var proposal = await ProposeModel(new Step("type", "test"));
                    for (int i = 0; i < 40 && reviewPanel is not { Visible: true }; i++) await Task.Delay(25);
                    if (reviewPanel is { } panel) Audit(panel, $"confirmation ({suffix})"); else Fail("confirmation", "didn't open");
                    StopAll();
                    await proposal;
                    OpenSettings();
                    var form = settingsWindow!;
                    await Task.Delay(300);
                    foreach (var tab in new[] { "tabConnection", "tabAgent", "tabVoice", "tabPermissions", "tabOptions" })
                    {
                        ((Button)form.Controls.Find(tab, true)[0]).PerformClick();
                        await Task.Delay(200);
                        Audit(form, $"settings {tab} ({suffix})");
                    }
                    // Voice with the three transcribers available (a Whisper connection, the wake word, Gemini chosen)
                    // and the Gemini key dialog; captures in obj/ui-005. Nothing is saved: closing discards.
                    SettingsWindow.AskDiscard = _ => true;
                    ((ComboBox)form.Controls.Find("provider", true)[0]).SelectedIndex = Array.IndexOf(SettingsOrder, "custom");
                    await Task.Delay(300);
                    ((Button)form.Controls.Find("tabVoice", true)[0]).PerformClick();
                    ((CheckBox)form.Controls.Find("wakeWord", true)[0]).Checked = true;
                    ((RadioButton)form.Controls.Find("cardGemini", true)[0]).Checked = true;
                    await Task.Delay(250);
                    Audit(form, $"settings voice with Gemini ({suffix})");
                    var folder = ShotFolder;
                    ShotFolder = Path.Combine("obj", "ui-005");
                    SnapWindow(form, $"voice-{suffix}");
                    using (var dialog = CloudKeyDialog.Build(CloudKeyDialog.For("gemini"), "", false, out _))
                    {
                        dialog.Show(this);
                        await Task.Delay(250);
                        Audit(dialog, $"Gemini key ({suffix})");
                        SnapWindow(dialog, $"gemini-key-{suffix}");
                        dialog.Close();
                    }
                    // The Live conversation card (unavailable without the key, then available and on) and the
                    // "Ao vivo" (Live) bar (listening, and with the agent working); captures in obj/ui-006.
                    ShotFolder = Path.Combine("obj", "ui-006");
                    void ShowLive(Form f)
                    {
                        ((Button)f.Controls.Find("tabVoice", true)[0]).PerformClick();
                        ((ScrollableControl)f.Controls.Find("content", true)[0]).ScrollControlIntoView(
                            f.Controls.Find("liveNotice", true)[0]);
                    }
                    ShowLive(form);
                    await Task.Delay(250);
                    Audit(form, $"settings live conversation unavailable ({suffix})");
                    SnapWindow(form, $"voice-live-unavailable-{suffix}");
                    form.Close();
                    await Task.Delay(100);
                    VoiceFactory = _ => throw new InvalidOperationException("audit only");
                    Context.Config["liveConversation"] = true;
                    OpenSettings();
                    var liveForm = settingsWindow!;
                    await Task.Delay(300);
                    ShowLive(liveForm);
                    await Task.Delay(250);
                    Audit(liveForm, $"settings live conversation on ({suffix})");
                    SnapWindow(liveForm, $"voice-live-{suffix}");
                    liveForm.Close();
                    await Task.Delay(100);
                    foreach (var working in new[] { false, true })
                    {
                        await ShowLiveBar(working);
                        if (barState != (working ? BarState.Working : BarState.Listening) || !working
                            && ribbon.Controls["state"]!.Text != "Ao vivo") Fail(
                            "live bar", $"state {barState} · {ribbon.Controls["state"]!.Text} · compact={compact} " +
                            $"conversation={voiceClient != null}");
                        Audit(this, $"live bar{(working ? " with the agent" : "")} ({suffix})");
                        SnapBar($"bar-live{(working ? "-agent" : "")}-{suffix}");
                    }
                    await EndLiveBar();
                    Context.Config.Remove("liveConversation");
                    VoiceFactory = null;
                    ShotFolder = folder;
                    await Task.Delay(100);
                    bool seen = false;
                    BeginInvoke(async () =>
                    {
                        for (int i = 0; i < 50 && !seen; i++)
                        {
                            await Task.Delay(60);
                            if (Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Text == "Piloto • Guia de conexão") is Form guide)
                            {
                                await Task.Delay(150);
                                seen = true;
                                Audit(guide, $"guide ({suffix})");
                                guide.DialogResult = DialogResult.Cancel;
                            }
                        }
                    });
                    SetupGuide.Show(this, Context.LocalServices, _ => false, true);
                    if (!seen) Fail("guide", "didn't open");
                }
            }
            catch (Exception ex) { Fail("audit", ex.ToString()); }
            finally
            {
                BarStyle.Forced = forced;
                SettingsWindow.AskDiscard = null;
                report.Add($"{checkedControls} controls checked · {failures} failure(s)");
                Directory.CreateDirectory(ShotFolder);
                File.WriteAllLines(Path.Combine(ShotFolder, "audit.txt"), report);
                foreach (var line in report) Console.WriteLine(line);
                if (failures > 0) Environment.ExitCode = 1;
                StopAll(); settingsWindow?.Close(); Close();
            }
        };
    }
}
