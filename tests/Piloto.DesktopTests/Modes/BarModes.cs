// Interface modes: the bar, its windows and its states, isolated and without real providers. Each mode starts the
// test of the same name in TestPilot and runs the bar's message loop until the test closes it.
namespace Piloto.DesktopTests.Modes;

internal sealed class WritingTestMode : BarMode
{
    internal override string Flag => "--writing-test";
    protected override void Start(TestPilot ui) => ui.TestWriting();
}

/// <summary>Feed Brazilian Portuguese speech through the live microphone block handler without opening a device.</summary>
internal sealed class BoardVoiceMode : BarMode
{
    internal override string Flag => "--board-voice";
    protected override void Start(TestPilot ui) => ui.TestBoardVoice();
}

/// <summary>
/// <c>--agent-test</c>: the agent mode loop on the bar with fake live clients — automatic continuation until "STATUS: done", the
/// plan shown and closed, a question that stops the loop, limited idle continuations, the step and time limits, Stop with a
/// pending continuation and agent mode off. Only "wait" steps run and no review is answered; no network. Saves
/// obj/agent-plan.png.
/// </summary>
internal sealed class AgentTestMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--agent-test";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestAgent();
}

/// <summary>
/// <c>--cursor-test</c>: the agent's own cursor overlay - shown at the pointer, eased to a new point,
/// hidden again, with independent client input, click-through drawings and the interactive game.
/// </summary>
internal sealed class CursorTestMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--cursor-test";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestCursor();
}

/// <summary>
/// <c>--delegate-test</c>: the delegate action end to end with fake live clients - the read-only sub-agent's answer
/// comes back, its tool is filtered, a click is refused and its client is closed; no network, no real input.
/// </summary>
internal sealed class DelegateTestMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--delegate-test";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestDelegate();
}

/// <summary>
/// <c>--theme-test [light|dark]</c>: the light and dark themes switched live with the bar open, without restarting. Captures the
/// bar's four states, the five Settings sections, the connection guide and the review card in obj/ui-004/ and checks the colors. The
/// card is opened by ProposeModel and canceled: nothing is approved or typed.
/// </summary>
internal sealed class ThemeTestMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--theme-test";
    /// <summary>
    /// With <c>light</c> or <c>dark</c> after the flag, forces that theme mode on the bar before it is built
    /// (BarStyle.Forced); the other windows switch mode inside the test.
    /// </summary>
    protected override void Prepare() { if (Value(Flag) is { } mode) BarStyle.Forced = mode == "dark"; }
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestTheme();
}

/// <summary>
/// <c>--bar-test</c>: the bar's capsule — icons per state, the other Piloto instance is never a target, a typed local command runs only
/// once and without review (in an input recorder, never the focused app), canceling the proposal sends nothing, scrollable answer,
/// formatted Markdown, link click (in a recorder, never the browser), close, and the Settings gear. Captures in obj/*.png.
/// </summary>
internal sealed class BarTestMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--bar-test";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestBar();
}

/// <summary>
/// <c>--review-test</c>: the review of a step proposed as if by the model — the card doesn't steal focus, cancel by voice, expired
/// accept, a voice confirmation of an earlier review never approves the current one, and the timeout. Captures the screen for the proposal;
/// no step is executed.
/// </summary>
internal sealed class ReviewTestMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--review-test";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestReview();
}

/// <summary>
/// <c>--realtime-test</c>: the OpenAI Realtime client through connect(), with a fake socket and the real review panel —
/// typed request with an image, audio blocked during the review (in three stages), interruption, empty response id, Stop and the
/// refusal without a key. No network; the key is fake and stays only in the isolated environment.
/// </summary>
internal sealed class RealtimeTestMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--realtime-test";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestRealtime();
}

/// <summary>
/// <c>--live-test</c>: the connect() wiring with fake clients — second command, late events, Stop during a batch,
/// takeover with the request pending or already returned, the global Esc and the executor that disarms the monitor; then, the live
/// conversation with a fake Gemini socket. Moves the real mouse (simulates the takeover and runs "move" steps) and registers the global
/// Esc: requires the mouse to stay still. The pointer returns to its starting position at the end.
/// </summary>
internal sealed class LiveTestMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--live-test";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestLive();
}

/// <summary>
/// <c>--settings-test</c>: the Settings window — connection list, validation before saving, tabs, closing without saving,
/// saving from another tab, first run, removing the key, Groq and wake word only on save, the Gemini card with the encrypted
/// key, a failing preference write and Live conversation. Preferences in temporary files under %TEMP%; fake
/// keys; nothing is sent.
/// </summary>
internal sealed class SettingsTestMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--settings-test";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestSettings();
}

/// <summary>
/// <c>--settings-nav</c>: Settings by keyboard — the menu's five sections, ↑/↓ and Enter, Tab in visual order, Esc, the
/// question before discarding an unsaved connection, "Outros" with every provider, and an Agent setting applied at once. The
/// keys are posted only to the test's own windows; temporary preferences.
/// </summary>
internal sealed class SettingsNavMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--settings-nav";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestSettingsNav();
}

/// <summary>
/// <c>--voice-choice</c>: the ChatGPT connection with the Gemini transcriber (the user's setup on 12/16/2026) — after restoring, in
/// Settings → Voice and after saving the connection again, the chosen transcriber stays Gemini. Temporary preferences; the Gemini
/// key only looks usable and nothing is sent.
/// </summary>
internal sealed class VoiceChoiceMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--voice-choice";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestVoiceChoice();
}

/// <summary>
/// <c>--state-regression</c>: the three state bugs of 12/16/2026 — speaking in the live conversation doesn't cancel the agent's
/// goal; the chosen transcriber doesn't change when the connection changes; the cloud choice (cloudVoiceChoice) is remembered while the
/// connection can't use it. Fake Gemini and Codex sockets, temporary preferences, no network.
/// </summary>
internal sealed class RegressionMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--state-regression";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestRegression();
}

/// <summary>
/// <c>--ui-audit</c>: the audit of every new screen (the bar in its four states, the confirmation card, the guide, the five Settings
/// sections, Voice with Gemini, the Gemini key, Live conversation and the "Live" bar) in the dark and light themes: accessible name, visible
/// focus, contrast of at least 4.5:1 and clipped text at 100, 125 and 150 %. Report in obj/ui-004/audit.txt, captures in obj/ui-005
/// and obj/ui-006; any failure gives exit code 1.
/// </summary>
internal sealed class UiAuditMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--ui-audit";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestUiAudit();
}

/// <summary>
/// <c>--record-test</c>: screen recording — WebM VP8 at 24 fps published only after success, 10 s of the real screen
/// within 25 s, and Stop during the recording leaves nothing behind. Records the real screen into a temporary folder deleted at the end;
/// requires ffmpeg.exe and ffprobe.exe on the PATH.
/// </summary>
internal sealed class RecordTestMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--record-test";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestRecord();
}

/// <summary>
/// <c>--guide-test</c>: the connection guide — the simulated permissions dialog (screen and microphone), route switching (the Live route
/// only offers Gemini Live), the recommendation applied in Settings without turning on listening, and the close that discards the
/// provisional connection. Captures obj/setup-guide.png; nothing is saved.
/// </summary>
internal sealed class GuideTestMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--guide-test";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestGuide();
}

/// <summary>
/// <c>--tray-test</c>: the tray icon — the four pointer modes, display picker, the menu's fixed items
/// (updates, Stop, Exit), "Ocultar e parar" cancels the request and hides the bar, and restoring shows it again. Creates the icon in the
/// notification area during the test.
/// </summary>
internal sealed class TrayTestMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--tray-test";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestTray();
}

/// <summary>
/// <c>--ui</c>: the bar's classic layout (three check boxes, the capture one off) and the local screen preview (Preview), which captures
/// the real screen. Exit code 2 if the layout is wrong, 3 if the preview doesn't come out.
/// </summary>
internal sealed class UiMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--ui";
    /// <summary>On Shown, checks the check boxes, generates the local preview and closes the bar.</summary>
    protected override void Start(TestPilot ui)
    {
        ui.Shown += (_, _) => ui.BeginInvoke(() =>
        {
            var checks = ui.Controls[0].Controls.OfType<CheckBox>().ToArray();
            Console.WriteLine($"UI {ui.ClientSize} bottom={ui.Controls[0].Controls.Cast<Control>().Max(c => c.Bottom)} " +
                $"checks={checks.Length} capture={checks[2].Checked}");
            if (checks.Length != 3 || checks[1].Checked || checks[2].Checked) Environment.ExitCode = 2;
            checks[2].Checked = true;
            ui.Preview();
            Console.WriteLine($"Local preview: {ui.preview.Image?.Size}");
            if (ui.preview.Image == null) Environment.ExitCode = 3;
            checks[2].Checked = false;
            ui.Close();
        });
    }
}

/// <summary>
/// <c>--overlay-test</c>: the annotation layer (a caption and a box) appears on screen, without the bar, without changing the foreground
/// window.
/// </summary>
internal sealed class OverlayTestMode : TestMode
{
    /// <inheritdoc/>
    internal override string Flag => "--overlay-test";
    /// <inheritdoc/>
    protected override void Execute() => TestPilot.TestOverlay();
}

/// <summary>
/// <c>--dictate-test</c>: dictation's typing half (the voice comes from the microphone): the bar takes the focus, a
/// fixture window is the tracked target, and Dictate gives it the focus back and types there.
/// </summary>
internal sealed class DictateMode : BarMode
{
    /// <inheritdoc/>
    internal override string Flag => "--dictate-test";
    /// <inheritdoc/>
    protected override void Start(TestPilot ui) => ui.TestDictate();
}