using Piloto.Infrastructure;
using Piloto.Models;
namespace Piloto.DesktopTests;
/// <summary>The --guide-test part: the connection guide.</summary>
partial class TestPilot
{
    /// <summary>
    /// On Shown, checks the simulated permissions, the guide's route switch, the recommendation applied in Settings without turning on
    /// listening, and that nothing was saved.
    /// </summary>
    internal void TestGuide()
    {
        Shown += async (_, _) =>
        {
            try
            {
                using var timeout = new CancellationTokenSource(12000);
                using var checks = Permissions.Dialog(-1, "Simulado", () => new Bitmap(32, 32), _ => Task.CompletedTask);
                checks.Show(this);
                foreach (string name in new[] { "testScreen", "testMic" })
                {
                    var button = (Button)checks.Controls[name]!;
                    button.PerformClick();
                    if (button.Enabled || !button.Text.Contains("Pronto")) throw new TestFailureException(name);
                }
                checks.Close();
                bool verified = false;
                Exception? error = null;
                // The guide leaves an unsaved connection: closing discards it without the question.
                SettingsWindow.AskDiscard = _ => true;
                async Task Drive()
                {
                    Form? guide = null;
                    try
                    {
                        async Task<Form> Find(string name)
                        {
                            for (; ; )
                            {
                                await Task.Delay(40, timeout.Token);
                                if (Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Text == name) is Form form) return form;
                            }
                        }
                        OpenSettings();
                        var form = settingsWindow!;
                        await Task.Delay(200, timeout.Token);
                        async Task Select()
                        {
                            guide = await Find("Piloto • Guia de conexão");
                            var route = (ComboBox)guide.Controls["route"]!;
                            var choice = (ComboBox)guide.Controls["choice"]!;
                            // The Live route offers Gemini Live only, never OpenAI Realtime.
                            route.SelectedIndex = 1; route.SelectedIndex = 2;
                            if (choice.Items.Count != 2) throw new TestFailureException("live choices " + choice.Items.Count);
                            choice.SelectedIndex = 1;
                            await Task.Delay(300, timeout.Token);
                            if (!guide.Controls.OfType<Label>()
                                .Any(l => l.Text == GeminiWire.RouterModels[0])) throw new TestFailureException("stale recommendation");
                            using var bmp = new Bitmap(guide.Width, guide.Height);
                            guide.DrawToBitmap(bmp, new Rectangle(Point.Empty, bmp.Size)); bmp.Save("obj/setup-guide.png");
                            ((Button)guide.Controls["use"]!).PerformClick();
                        }
                        var drive = Select();
                        _ = drive.ContinueWith(_ => BeginInvoke(() => guide?.Close()), TaskContinuationOptions.OnlyOnFaulted);
                        ((Button)form.Controls.Find("chooseSetup", true)[0]).PerformClick();
                        await drive;
                        // useSetup: provider first, then the recommended model once the provider loaded.
                        var provider = (ComboBox)form.Controls.Find("provider", true)[0];
                        for (int i = 0; i < 100 && ((form.Controls.Find("modelList", true)[0] as ComboBox)?.SelectedItem?.ToString()
                            ?? "") == ""; i++) await Task.Delay(30, timeout.Token);
                        var list = (ComboBox)form.Controls.Find("modelList", true)[0];
                        if (SettingsOrder[provider.SelectedIndex] != "routerlive"
                            || list.SelectedItem?.GetType().GetProperty("Id")?.GetValue(
                            list.SelectedItem) as string != GeminiWire.RouterModels[0]) throw new TestFailureException(
                            "recommendation not applied: " + SettingsOrder[provider.SelectedIndex] + " " + list.SelectedItem);
                        if (((CheckBox)form.Controls.Find("autoListen", true)[0]).Checked) throw new TestFailureException(
                            "guide turned on listening");
                        verified = true;
                        form.Close();
                    }
                    catch (Exception e) { error = e; settingsWindow?.Close(); }
                }
                await Drive();
                if (error != null) throw error;
                if (!verified || Listening || screen.Checked
                    || Str(Context.Config["provider"]) != null) throw new TestFailureException("unexpected changes");
                Console.WriteLine("OK guide • route switch, provisional selection, cancellation, simulated permissions");
            }
            catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
            finally { SettingsWindow.AskDiscard = null; Close(); }
        };
    }
}
