// Real desktop modes: they open safe targets (Paint, Calculator, a fixture window), move the real pointer or read the
// installed apps. Paint always closes without saving.
namespace Piloto.DesktopTests.Modes;

/// <summary>
/// <c>--apps</c>: the catalog of installed Windows apps recognizes every title and the requests to open Chrome, Edge, VS Code, Calculator and
/// Notepad, without opening any app (it only reads the catalog). Base of ChromeMode.
/// </summary>
internal class AppsMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--apps";
    /// <summary>False here; ChromeMode returns true to really open Chrome by voice.</summary>
    protected virtual bool Chrome => false;
    /// <summary>On Shown, runs TestApps; an exception becomes exit code 1 and the bar always closes.</summary>
    protected override void Start(TestPilot ui)
    {
        ui.Shown += async (_, _) =>
        {
            try { await ui.TestApps(Chrome); }
            catch (Exception ex) { Console.WriteLine(ex); Environment.ExitCode = 1; }
            finally { ui.Close(); }
        };
    }
}

/// <summary>
/// <c>--chrome</c>: the same as --apps plus the phrase "Piloto, abra o Google Chrome." through the voice path: Chrome really opens and must
/// be in the foreground, with the bar still visible. Requires Chrome installed; the opened window stays.
/// </summary>
internal sealed class ChromeMode : AppsMode
{
    /// <inheritdoc/>
    internal override string Flag => "--chrome";
    /// <inheritdoc/>
    protected override bool Chrome => true;
}

/// <summary>
/// <c>--paint-drag</c>: opens a new maximized Paint and draws a diagonal on the canvas with an executor "drag" step (real mouse); passes
/// with more than 150 pixels changed between the captures and the button released at the end. Requires Paint closed and the mouse still;
/// Paint closes without saving. PILOTO_DRAG_SHAPE, PILOTO_DRAG_TOOL, PILOTO_DRAG_WAIT, PILOTO_DRAG_STRAIGHT and PILOTO_DRAG_TWICE vary the stroke.
/// </summary>
internal sealed class PaintDragMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--paint-drag";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestPaintDrag();
}

/// <summary>
/// <c>--window-test</c>: opens Calculator and applies the "window" action through the executor (maximize, restore, minimize, focus, maximize
/// the active one and close), checking the real window; the bar is never a target. Requires Calculator closed; ends the Calculator
/// processes at the end.
/// </summary>
internal sealed class WindowTestMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--window-test";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestWindow();
}

/// <summary>
/// <c>--hints-test</c>: opens Paint and reads the agent's control hints through the real UI Automation helper; passes if they name at
/// least two Paint tools within the hint limit. Doesn't click or type; requires Paint closed; Paint closes without saving.
/// </summary>
internal sealed class HintsTestMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--hints-test";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestHints();
}

/// <summary>
/// <c>--agent-run [--sandbox paint] [--front calc] [--via-bar] "goal"</c> (restricted use): runs the goal, the last argument,
/// in agent mode through the app's real path, with the user's real ChatGPT/Codex connection (the model comes from their preferences, only read).
/// Moves the mouse and keyboard and sends screen captures to the model.
/// </summary>
/// <remarks>
/// Without --sandbox, every review is declined. With --sandbox paint, a plain backdrop covers the screen until the model opens Paint on its own,
/// only steps inside Paint are admitted (without confirmation; a takeover by mouse or keyboard still stops everything) and it passes with more
/// than 2000 pixels changed on the canvas; Paint closes without saving. --front calc opens Calculator first and closes it at the end; --via-bar
/// types the goal in the bar and sends it like a person. PILOTO_RUN_PROVIDER=gemini uses Gemini Live with GEMINI_API_KEY. Requires Paint and
/// Calculator closed, the mouse still and the ChatGPT sign-in in Codex.
/// </remarks>
internal sealed class AgentRunMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--agent-run";
    /// <summary>Calls TestAgentRun with the goal (the last argument) and the values of --sandbox, --front and --via-bar.</summary>
    protected override void Start(TestPilot ui) =>
        ui.TestAgentRun(Args[^1], Value("--sandbox"), Value("--front"), Args.Contains("--via-bar"));
}

/// <summary>
/// <c>--live-run [--sandbox paint] [--stop-only]</c> (restricted use): the acceptance of the live conversation with a real gemini-4-live
/// session and the real agent (the user's ChatGPT/Codex connection), fed by synthetic voice.
/// </summary>
/// <remarks>
/// The Google key comes only from GEMINI_API_KEY and is never printed. The speech is generated by the Microsoft Maria Desktop voice (pt-BR) and
/// enters in real time as the microphone; the answer's audio goes to a collector, never to the speakers. Case 1: a simple question, without
/// delegating. With --sandbox paint: case 2, a drawing delegated to the agent in the Paint sandbox (obj/paint-live.png), and case 3, "Pare."
/// cancels the agent; --stop-only skips case 2. Real network; requires the Maria voice installed, Paint closed and the mouse still; Paint
/// closes without saving.
/// </remarks>
internal sealed class LiveRunMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--live-run";
    /// <summary>Calls TestLiveRun with the value of --sandbox and whether --stop-only is present.</summary>
    protected override void Start(TestPilot ui) => ui.TestLiveRun(Value("--sandbox"), Args.Contains("--stop-only"));
}

/// <summary>
/// <c>--close-test</c> (restricted use): opens Notepad and asks the real ChatGPT "Feche o Bloco de notas." through the app's AskLive and
/// Execute; passes when no Notepad window remains (it counts all of them, including the user's). Reviews are declined. It goes against the
/// rule of never using Notepad as a target: only run it with no Notepad open.
/// </summary>
internal sealed class CloseTestMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--close-test";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestCloseApp();
}

/// <summary>
/// <c>--picker-test</c>: opens Chrome on the profile picker and clicks like the model (recheck, movement and click, without confirmation)
/// at the center of the first "Open profile" card; passes when the profile screen closes, exit code 2 if it doesn't appear. Real mouse;
/// requires Chrome showing the profile screen. PILOTO_REVIEW=1 keeps the confirmation and the test approves only its own click.
/// </summary>
internal sealed class PickerTestMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--picker-test";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestPicker();
}

/// <summary>
/// <c>--ask-test "request"</c>: a typed request through the app's real path with the real ChatGPT/Codex; logs status, plan and every review,
/// which is always declined. Sends screen captures to the model; requires the ChatGPT sign-in in Codex.
/// </summary>
internal sealed class AskTestMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--ask-test";
    /// <summary>Calls TestAskApp with the argument that comes after the flag.</summary>
    protected override void Start(TestPilot ui) => ui.TestAskApp(Args[Array.IndexOf(Args, Flag) + 1]);
}

/// <summary>
/// <c>--voice-app file.wav</c>: a spoken request through the app's real path — the WAV goes to the ChatGPT client (Codex app-server) in
/// 20 ms blocks, as from the microphone, and the actions run through the app's Execute (Chrome really opens); also checks that the bar doesn't
/// appear in the captures. Reviews declined; passes with more Chrome windows and the bar visible. PILOTO_LOCALVOICE=1 uses local Whisper.
/// </summary>
internal sealed class VoiceAppMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--voice-app";
    /// <summary>Calls TestVoiceApp with the WAV file that comes after the flag.</summary>
    protected override void Start(TestPilot ui) => ui.TestVoiceApp(Args[Array.IndexOf(Args, Flag) + 1]);
}

/// <summary>
/// <c>--desktop</c>: the bar on the real desktop — compact size, 1 s recording, local commands, review without hiding the bar, parking
/// and restoring and, in a test window of its own (--fixture), typing, finding the button through the UI Automation map, clicking, safe keys
/// without review and the closed target blocking the step. Really types and clicks (only in the test window); requires the mouse still, a
/// clear desktop and ffmpeg.exe on the PATH.
/// </summary>
internal sealed class DesktopMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--desktop";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestDesktop();
}
