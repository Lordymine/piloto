// --picker-test: Chrome's profile picker opens; a model-like click (localOnly false: recheck, move, click) lands on the
// centre of the first "Abrir perfil" card. Confirmations are switched off for this run (never auto-approved). Passes
// when the picker closes, i.e. the profile really opened.
using Piloto.Actions;
namespace Piloto.DesktopTests;
/// <summary>The --picker-test part: the click on Chrome's profile screen.</summary>
partial class TestPilot
{
    /// <summary>
    /// On Shown, opens Chrome, finds the "Abrir perfil" (Open profile) card through UI Automation and clicks it like the model; exit code 0
    /// when the profile screen closes, 2 if it doesn't appear, 3 if it stays open, 1 on error.
    /// </summary>
    public void TestPicker()
    {
        Shown += async (_, _) =>
        {
            void Log(string text) => Console.WriteLine(text);
            status.TextChanged += (_, _) => Log("status: " + status.Text);
            bool saved = Piloto.Actions.StepGuard.Confirm;
            try
            {
                Piloto.Actions.StepGuard.Confirm = false;
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("chrome.exe") { UseShellExecute = true
                    })?.Dispose();
                await Task.Delay(3000);
                var card = FindProfileCard();
                if (card == null) { Console.WriteLine("RESULT the profile screen didn't appear"); Environment.ExitCode = 2; return; }
                var b = Screen.PrimaryScreen!.Bounds;
                var center = new Point((int)(card.Value.X + card.Value.Width / 2), (int)(card.Value.Y + card.Value.Height / 2));
                var step = new Step("click", x: Math.Round((center.X - b.X) * 1000.0 / b.Width),
                    y: Math.Round((center.Y - b.Y) * 1000.0 / b.Height));
                Log($"card at {card} → step {step.x},{step.y}");
                Track(); Freeze();
                // PILOTO_REVIEW=1: confirmations stay on. The test approves only the click it created itself (never a model
                // step), after moving the real pointer onto the panel, as a person answering it would.
                bool review = Environment.GetEnvironmentVariable("PILOTO_REVIEW") == "1";
                Piloto.Actions.StepGuard.Confirm = review;
                var run = Execute([step], false, CancellationToken.None);
                if (review)
                {
                    for (int i = 0; i < 100 && reviewPanel is not { Visible: true }; i++) await Task.Delay(50);
                    if (reviewPanel is { } panel)
                    {
                        var area = new Rectangle(panel.Location, panel.Size);
                        Log($"review card at {area}; covers the profile: {area.Contains(center)}");
                        Cursor.Position = new Point(area.X + area.Width - 60, area.Y + area.Height - 30);
                        await Task.Delay(300);
                        if (plan is { x: var px } && approval is { } pending) pending.TrySetResult(true);
                    }
                }
                try { var result = await run; Log("result: " + result); }
                catch (Exception e) { Log("stopped: " + e.Message); }
                await Task.Delay(2500);
                bool stillOpen = FindProfileCard() != null;
                Console.WriteLine($"RESULT profile screen open after the click: {stillOpen}");
                Environment.ExitCode = stillOpen ? 3 : 0;
            }
            catch (Exception e) { Console.WriteLine("FAIL " + e); Environment.ExitCode = 1; }
            finally { Piloto.Actions.StepGuard.Confirm = saved; StopAll(); Close(); }
        };
    }
    static System.Windows.Rect? FindProfileCard()
    {
        var root = System.Windows.Automation.AutomationElement.RootElement;
        foreach (System.Windows.Automation.AutomationElement e in root.FindAll(System.Windows.Automation.TreeScope.Descendants,
            new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ControlTypeProperty,
                System.Windows.Automation.ControlType.Button)))
            if (e.Current.Name.StartsWith("Abrir perfil", StringComparison.Ordinal)) return e.Current.BoundingRectangle;
        return null;
    }
}
