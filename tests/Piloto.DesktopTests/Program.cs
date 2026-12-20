// Piloto.DesktopTests.exe --<mode>: the test and diagnostic modes that touch the screen, the input or real connections.
// One TestMode per flag (Modes/*.cs); the first flag of the list found on the command line runs, in the list order.
// Two flags are not modes: --uia, because the app's UI Automation client starts this executable as its helper
// (WindowsControls.ProcessChild), and --fixture, the window that --desktop opens as its target.
using Piloto.DesktopTests.Modes;
namespace Piloto.DesktopTests;
/// <summary>
/// Entry point of Piloto.DesktopTests.exe: runs the mode of the first flag in the Modes list found on the command line (in the list's
/// order) and returns its exit code; without a known flag, prints the usage and exits with 2. <c>--uia</c> runs the UI Automation
/// helper (the WindowsControls child process, on an MTA thread) and <c>--fixture</c> opens the <c>--desktop</c> target window; neither
/// is a mode.
/// </summary>
static class Program
{
    static readonly TestMode[] Modes =
    [
        new ModelsMode(), new VisionProbeMode(), new VoiceTestMode(), new SubscriptionTestMode(), new ResumeLiveMode(), new InkLiveMode(), new WritingMode(), new WritingTestMode(), new ChoiceLiveMode(), new InteractionLiveMode(), new MotionLiveMode(), new MotionDemoMode(), new PenDemoMode(), new CodexAccountMode(),
        new CloudMeasureMode(), new GeminiTestMode(), new OverlayTestMode(),
        new AppsMode(), new ChromeMode(), new BrowserMode(), new McpLiveMode(), new RealtimeTestMode(), new LiveTestMode(), new AgentTestMode(),
        new PaintDragMode(), new WindowTestMode(), new HintsTestMode(), new AgentRunMode(), new LiveRunMode(),
        new ThemeTestMode(), new CloseTestMode(), new PickerTestMode(), new AskTestMode(), new VoiceAppMode(),
        new DelegateTestMode(), new BoardVoiceMode(), new CursorTestMode(), new SettingsTestMode(), new CaptureTestMode(), new SettingsNavMode(), new DictateMode(), new VoiceChoiceMode(), new RegressionMode(), new UiAuditMode(), new RecordTestMode(),
        new GuideTestMode(), new ReviewTestMode(), new BarTestMode(), new TrayTestMode(), new DesktopMode(), new UiMode(),
        new MockMode(), new CheckMode(), new WakeMode(),
    ];

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--uia"))
        {
            // As in Piloto.exe: UI Automation clients must not run on a message-less STA thread.
            int code = 1;
            var worker = new Thread(() => code = Piloto.Desktop.UiaWorker.Run(args.Contains("--dry-run")));
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start(); worker.Join();
            return code;
        }
        // What ApplicationConfiguration.Initialize() does in Piloto.exe (the generated class of the app is visible here
        // through InternalsVisibleTo and would clash with this project's own).
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        if (args.Contains("--fixture")) { TestPilot.Fixture(); return 0; }
        var mode = Modes.FirstOrDefault(m => args.Contains(m.Flag));
        if (mode == null)
        {
            Console.WriteLine("Usage: Piloto.DesktopTests.exe <mode> [values]. Modes: " + string.Join(" ", Modes.Select(m => m.Flag)));
            return 2;
        }
        return mode.Run(args);
    }
}
