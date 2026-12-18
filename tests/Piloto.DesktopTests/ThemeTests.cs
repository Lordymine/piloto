// --theme-test [light|dark]: the Piloto theme in the light and the dark mode, switched live with
// the bar open (no restart). Captures the bar's four states, the settings sections, the setup guide and the review card
// in obj/ui-004/ and checks the theme colours. The review card is opened by ProposeModel and cancelled: nothing is
// approved and nothing is typed.
using Piloto.Actions;
using Piloto.Ui;
namespace Piloto.DesktopTests;
/// <summary>The --theme-test part: the light and dark theme.</summary>
partial class TestPilot
{
    /// <summary>
    /// On Shown, switches the theme live and captures in obj/ui-004/ the bar's states, Settings, the guide and the review card,
    /// checking the colors of each one.
    /// </summary>
    public void TestTheme()
    {
        Shown += async (_, _) =>
        {
            void Assert(bool ok, string name) { if (!ok) throw new TestFailureException(name); Console.WriteLine("OK " + name); }
            T Find<T>(Control root, string name) where T : Control =>
                (T)(root.Controls.Find(name, true).FirstOrDefault() ?? throw new TestFailureException("missing " + name));
            var forced = BarStyle.Forced;
            try
            {
                await Task.Delay(200);
                // The theme changes live with the bar open — dark, light, dark — without a restart.
                foreach (var dark in new[] { true, false, true })
                {
                    BarStyle.Forced = dark;
                    BarStyle.Announce();
                    await Task.Delay(150);
                    var t = dark ? Tokens.Dark : Tokens.Light;
                    Assert(ribbon.BackColor == t.Surface && prompt.BackColor == t.Surface
                        && ((BarStyle.IconButton)ribbon.Controls["go"]!).Theme.Dark == dark,
                        "bar follows the theme live (" + (dark ? "dark" : "light") + ")");
                    SnapBar("theme-live-" + (dark ? "dark" : "light"));
                }
                foreach (var dark in new[] { true, false })
                {
                    BarStyle.Forced = dark;
                    BarStyle.Announce();
                    await Task.Delay(150);
                    var theme = BarStyle.SystemTheme();
                    string suffix = dark ? "dark" : "light";
                    // The four states of the capsule.
                    foreach (var (wanted, name) in new[] { (BarState.Ready, "ready"), (BarState.Listening, "listening"),
                        (BarState.Working, "working"), (BarState.Done, "done") })
                    {
                        await ShowBarState(wanted);
                        Assert(barState == wanted, $"bar state {wanted} ({suffix}): {barState}");
                        SnapBar($"bar-{name}-{suffix}");
                    }
                    Assert(ribbon.Controls["plan"]!.Visible && ribbon.Controls["answer"]!.Visible && ribbon.Controls["continue"]!.Visible,
                        "done shows the plan, the reply and Continuar daqui (" + suffix + ")");
                    await ResetBarState();

                    OpenSettings();
                    var form = settingsWindow!;
                    await Task.Delay(300);
                    var save = Find<Button>(form, "save");
                    Assert(save is PillButton { Kind: PillKind.Accent }
                        && Find<CheckBox>(form, "wakeWord") is ToggleSwitch { Theme.Dark: var d } && d == dark
                        && Find<TextBox>(form, "key").BorderStyle == BorderStyle.None, "settings controls " + suffix);
                    foreach (var (tab, name) in new[] { ("tabConnection", "connection"), ("tabAgent", "agent"), ("tabVoice", "voice"),
                        ("tabPermissions", "permissions"), ("tabOptions", "general") })
                    {
                        Find<Control>(form, tab).Focus();
                        if (Find<Control>(form, tab) is Button b) b.PerformClick();
                        await Task.Delay(200);
                        SnapWindow(form, $"settings-{name}-{suffix}");
                    }
                    form.Close();
                    await Task.Delay(100);

                    // The setup guide (modal): captured from a posted callback, then closed with Back.
                    bool guided = false;
                    BeginInvoke(async () =>
                    {
                        for (int i = 0; i < 50 && !guided; i++)
                        {
                            await Task.Delay(60);
                            if (Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Text == "Piloto • Guia de conexão") is Form guide)
                            {
                                await Task.Delay(150);
                                guided = guide.BackColor == theme.T.Window
                                    && Find<Button>(guide, "use") is PillButton { Kind: PillKind.Accent };
                                SnapWindow(guide, "guide-" + suffix);
                                guide.DialogResult = DialogResult.Cancel;
                                return;
                            }
                        }
                    });
                    SetupGuide.Show(this, Context.LocalServices, _ => false, true);
                    Assert(guided, "guide colours " + suffix);

                    // The review card: opened for a proposal, captured, then cancelled.
                    var proposal = await ProposeModel(new Step("type", "teste"));
                    for (int i = 0; i < 40 && reviewPanel is not { Visible: true }; i++) await Task.Delay(25);
                    var panel = reviewPanel ?? throw new TestFailureException("no review card");
                    await Task.Delay(100);
                    Assert(panel.Controls.OfType<PillButton>().Any(b => b.Kind == PillKind.Amber)
                        && panel.Controls.OfType<PillButton>().Any(b => b.Kind == PillKind.Outline), "review card buttons " + suffix);
                    SnapWindow(panel, "confirmation-" + suffix);
                    StopAll();
                    await proposal;
                    Assert(plan == null && reviewPanel == null, "review cancelled " + suffix);
                }
            }
            catch (Exception ex) { Console.WriteLine(ex); Environment.ExitCode = 1; }
            finally { BarStyle.Forced = forced; StopAll(); Close(); }
        };
    }
}
