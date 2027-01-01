// --dictate-test: dictation types into the app the user was in.
using System.Diagnostics;
namespace Piloto.DesktopTests;
/// <summary>The --dictate-test part: the typing half of dictation (the voice comes from the microphone).</summary>
partial class TestPilot
{
    /// <summary>
    /// On Shown, opens the fixture window, tracks it, lets the bar take the focus (as after the shortcut) and calls
    /// Dictate: the focus goes back to the fixture and the text is typed there, with the bar hidden.
    /// </summary>
    public void TestDictate()
    {
        Shown += async (_, _) =>
        {
            try
            {
                await Task.Delay(250);
                using var helper = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "Piloto.DesktopTests.exe"),
                    "--fixture") { UseShellExecute = false })!;
                try
                {
                    for (int i = 0; i < 60 && helper.MainWindowHandle == 0; i++) { await Task.Delay(80); helper.Refresh(); }
                    var h = helper.MainWindowHandle;
                    if (h == 0) throw new TestFailureException("fixture");
                    ForceForeground(h);
                    for (int i = 0; i < 25 && GetForegroundWindow() != h; i++) await Task.Delay(50);
                    Track();
                    Activate(); await Task.Delay(150);
                    await Services.Actions.Dictate("ditado123", CancellationToken.None);
                    await Task.Delay(250); helper.Refresh();
                    if (helper.MainWindowTitle != "test-ditado123")
                        throw new TestFailureException("dictated title: " + helper.MainWindowTitle);
                    // The bar stays (it shows the dictation state until the user stops it).
                    if (!Visible) throw new TestFailureException("bar hidden after dictation");
                    Console.WriteLine("dictation typed into the target");
                }
                finally { if (!helper.HasExited) helper.CloseMainWindow(); }
            }
            catch (Exception e) { Console.WriteLine(e.Message); Environment.ExitCode = 1; }
            finally { Close(); }
        };
    }
}