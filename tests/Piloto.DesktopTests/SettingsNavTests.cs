// --settings-nav: the settings window by keyboard — the five sections of the menu, ↑/↓ and Enter, Tab in
// the visual order, Esc to close, the question before discarding an unsaved connection, "Outros" with every
// provider, and a switch of Agente applied at once (written to a temporary preferences.json, nothing real).
using System.Runtime.InteropServices;
using Piloto.Ui;
namespace Piloto.DesktopTests;
/// <summary>The --settings-nav part: Settings by keyboard.</summary>
partial class TestPilot
{
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] static extern bool PostKey(nint window, uint message, nint wParam, nint lParam);
    /// <summary>
    /// On Shown, navigates Settings with keys posted to its own window (menu, Tab, Enter, Esc) and checks the order, the immediate
    /// write and the question before discarding; temporary preferences. The section names checked are the Portuguese interface's.
    /// </summary>
    public void TestSettingsNav()
    {
        Shown += async (_, _) =>
        {
            void Assert(bool ok, string name) { if (!ok) throw new TestFailureException(name); Console.WriteLine("OK " + name); }
            T Find<T>(Control root, string name) where T : Control =>
                (T)(root.Controls.Find(name, true).FirstOrDefault() ?? throw new TestFailureException("missing " + name));
            async Task Key(Form form, Keys key)
            {
                var target = form.ActiveControl ?? form;
                while (target is ContainerControl { ActiveControl: { } inner }) target = inner;
                PostKey(target.Handle, 0x100, (nint)key, 0);
                PostKey(target.Handle, 0x101, (nint)key, unchecked((nint)0xC0000001));
                await Task.Delay(120);
            }
            var saved = Context.PreferencesFile;
            var temp = Path.Combine(Path.GetTempPath(), "piloto-nav-" + Guid.NewGuid().ToString("N") + ".json");
            Context.PreferencesFile = new Piloto.Infrastructure.Preferences(temp);
            int asked = 0; bool answer = false;
            SettingsWindow.AskDiscard = _ => { asked++; return answer; };
            try
            {
                await Task.Delay(150);
                OpenSettings();
                var form = settingsWindow!;
                await Task.Delay(400);
                string[] names = ["tabConnection", "tabAgent", "tabVoice", "tabPermissions", "tabOptions"];
                var items = names.Select(n => Find<NavItem>(form, n)).ToArray();
                Assert(items.All(i => i.Visible) && items.Select(i => i.Text)
                    .SequenceEqual(["Conexão", "Agente", "Voz", "Permissões", "Geral"]), "five sections in the menu");
                Assert(items.Zip(items.Skip(1)).All(p => p.First.Top < p.Second.Top), "menu in order");
                items[0].Focus();
                await Key(form, Keys.Down);
                Assert(items[1].Focused, "↓ moves to Agente");
                await Key(form, Keys.Enter);
                Assert(Find<FlowLayoutPanel>(form, "agentPage").Visible && items[1].Current, "Enter opens Agente");
                await Key(form, Keys.Down); await Key(form, Keys.Down); await Key(form, Keys.Up);
                Assert(items[2].Focused, "↑/↓ keep within the menu");
                // Tab walks the section in reading order.
                Find<NavItem>(form, "tabAgent").PerformClick();
                await Task.Delay(150);
                Find<CheckBox>(form, "agentMode").Focus();
                var order = new List<Control>();
                for (int i = 0; i < 7; i++)
                {
                    var c = form.ActiveControl; while (c is ContainerControl { ActiveControl: { } inner }) c = inner;
                    if (c != null) order.Add(c);
                    await Key(form, Keys.Tab);
                }
                var points = order.Select(c => form.PointToClient(c.PointToScreen(Point.Empty))).ToList();
                bool reading = points.Zip(points.Skip(1))
                    .All(p => p.Second.Y > p.First.Y + 2 || Math.Abs(p.Second.Y - p.First.Y) <= 2 && p.Second.X > p.First.X);
                Assert(reading, "Tab follows the visual order: " + string.Join(" → ", order.Select(c => c.Name)));
                // A switch of Agente applies at once (no save) and is written.
                var slow = Find<CheckBox>(form, "slow");
                bool before = slow.Checked;
                slow.Focus();
                await Key(form, Keys.Enter);
                await Task.Delay(100);
                var written = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(temp))!.AsObject();
                Assert(slow.Checked != before && True(written["slow"]) == slow.Checked && True(Context.Config["slow"]) == slow.Checked,
                    "Mouse mais lento applies at once and is saved");
                // Outros: every provider of the list, none lost behind the cards.
                Find<NavItem>(form, "tabConnection").PerformClick();
                await Task.Delay(150);
                Find<Button>(form, "otherProviders").PerformClick();
                await Task.Delay(100);
                var provider = Find<ComboBox>(form, "provider");
                Assert(provider.Visible && provider.Items.Count == SettingsOrder.Length, "Outros lists every provider");
                // Esc with an unsaved connection asks; "no" keeps the window, "yes" discards and closes.
                provider.SelectedIndex = Array.IndexOf(SettingsOrder, "gemini");
                await Task.Delay(500);
                Assert(Find<Label>(form, "navStatus").Text == "Conexão não salva", "unsaved connection shown in the menu");
                form.Activate(); provider.Focus();
                await Key(form, Keys.Escape);
                Assert(asked == 1 && settingsWindow == form && !form.IsDisposed, "Esc asks before discarding (kept)");
                answer = true;
                await Key(form, Keys.Escape);
                await Task.Delay(150);
                Assert(asked == 2 && settingsWindow == null, "discarded and closed");
                Assert((Str(Context.Config["provider"]) ?? "") != "gemini", "the unsaved provider was not saved");
                // Esc on a clean window closes at once.
                OpenSettings();
                form = settingsWindow!;
                await Task.Delay(400);
                form.Activate(); Find<NavItem>(form, "tabOptions").Focus();
                await Key(form, Keys.Escape);
                await Task.Delay(150);
                Assert(settingsWindow == null && asked == 2, "Esc closes a clean window without asking");
            }
            catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
            finally
            {
                SettingsWindow.AskDiscard = null;
                settingsWindow?.Close();
                Context.PreferencesFile = saved;
                try { File.Delete(temp); } catch (IOException) { }
                Close();
            }
        };
    }
}
