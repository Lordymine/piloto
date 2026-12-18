// --close-test: real app path, real ChatGPT. Notepad opens, the request "Feche o Bloco de notas." goes through
// AskLive and the app's own Execute; the test passes when Notepad's window is gone. Reviews are declined, never approved.
using Piloto.Models;
namespace Piloto.DesktopTests;
/// <summary>The --close-test part (restricted use): closing Notepad with the real ChatGPT.</summary>
partial class TestPilot
{
    /// <summary>
    /// Opens Notepad, asks the real ChatGPT to close it and declines every review; exit code 0 when no Notepad window remains
    /// (from any process), 3 if one remains, 1 on error.
    /// </summary>
    public void TestCloseApp()
    {
        LiveFactory = cb => new Subscription(cb, () => new CodexServer());
        Context.Config["provider"] = "chatgpt";
        liveProvider = "chatgpt";
        Shown += async (_, _) =>
        {
            var started = DateTime.Now;
            void Log(string text) => Console.WriteLine($"{(DateTime.Now - started).TotalSeconds,6:0.00}s {text}");
            status.TextChanged += (_, _) => Log("status: " + status.Text);
            System.Diagnostics.Process? notepad = null;
            try
            {
                int before = System.Diagnostics.Process.GetProcessesByName("Notepad").Length;
                notepad = System.Diagnostics.Process.Start("notepad.exe");
                await Task.Delay(2500);
                Log($"notepad open: windows={NotepadWindows()}");
                await AskLive("Feche o Bloco de notas.");
                for (int i = 0; i < 900 && (chatBusy || source != null || plan != null); i++)
                {
                    await Task.Delay(100);
                    if (approval != null) { Log("review requested: " + plan); approval.TrySetResult(false); }
                }
                await Task.Delay(1500);
                int left = NotepadWindows();
                Console.WriteLine($"RESULT status={status.Text} Notepad windows={left}");
                Environment.ExitCode = left == 0 ? 0 : 3;
            }
            catch (Exception e) { Console.WriteLine("FAIL " + e); Environment.ExitCode = 1; }
            finally { LiveFactory = null; StopAll(); Close(); }
        };
    }
    static int NotepadWindows()
    {
        int count = 0;
        foreach (var p in System.Diagnostics.Process.GetProcessesByName("Notepad")) using (p) if (p.MainWindowHandle != 0) count++;
        return count;
    }
}
