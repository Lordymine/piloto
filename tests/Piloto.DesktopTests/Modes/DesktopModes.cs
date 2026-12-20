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
    protected override void Start(TestPilot ui)
    {
        if (Args.Contains("--single-reply")) ui.TestSingleReply();
        else ui.TestLiveRun(Value("--sandbox"), Args.Contains("--stop-only"));
    }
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

/// <summary>
/// <c>--browser-live</c>: the hidden browser page kept between calls, against the real Chrome/Edge and the network:
/// opens example.com, then reuses the page for a script, a default read and a same-page navigation, and finally closes
/// it (a call without a url then fails). Requires Chrome or Edge installed and network access.
/// </summary>
internal sealed class BrowserMode : TestMode
{
    /// <inheritdoc/>
    internal override string Flag => "--browser-live";
    /// <inheritdoc/>
    protected override void Execute()
    {
        var exe = Piloto.Actions.Handlers.RenderHandler.Browser()
            ?? throw new InvalidOperationException("No Chrome or Edge found.");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var ct = limit.Token;
        var first = Piloto.Desktop.HeadlessBrowser.Run(exe, "https://example.com", null, ct).GetAwaiter().GetResult();
        Check(first.Contains("example.com"), "first read: " + first);
        var reused = Piloto.Desktop.HeadlessBrowser.Run(exe, null, "location.href + '|' + document.readyState", ct).GetAwaiter().GetResult();
        Check(reused.StartsWith("https://example.com/|", StringComparison.Ordinal) && reused.EndsWith("|complete", StringComparison.Ordinal), "reused page: " + reused);
        var title = Piloto.Desktop.HeadlessBrowser.Run(exe, null, "document.title", ct).GetAwaiter().GetResult();
        Check(title.Length > 0, "reused page title: " + title);
        try
        {
            Piloto.Desktop.HeadlessBrowser.Run(exe, null, "throw new Error('boom')", ct).GetAwaiter().GetResult();
            Check(false, "a failing script must throw");
        }
        catch (Exception e) { Check(e.Message.Contains("boom"), "script error: " + e.Message); }
        var afterError = Piloto.Desktop.HeadlessBrowser.Run(exe, null, "document.title", ct).GetAwaiter().GetResult();
        Check(afterError.Length > 0, "the page survives a script error");
        var same = Piloto.Desktop.HeadlessBrowser.Run(exe, "https://example.com/#top", "location.href", ct).GetAwaiter().GetResult();
        Check(same.EndsWith("#top", StringComparison.Ordinal), "same-page navigation: " + same);
        var other = Piloto.Desktop.HeadlessBrowser.Run(exe, "https://example.org", "location.host", ct).GetAwaiter().GetResult();
        Check(other == "example.org", "other page: " + other);
        Piloto.Desktop.HeadlessBrowser.Close();
        try
        {
            Piloto.Desktop.HeadlessBrowser.Run(exe, null, "1", ct).GetAwaiter().GetResult();
            Check(false, "a closed page must not run");
        }
        catch (InvalidDataException) { }
        // The idle timer closes an unused page (1 s here; its tick is every 15 s).
        Piloto.Desktop.HeadlessBrowser.IdleSeconds = 1;
        var idle = Piloto.Desktop.HeadlessBrowser.Run(exe, "https://example.com", null, ct).GetAwaiter().GetResult();
        Check(idle.Contains("example.com"), "idle page: " + idle);
        Thread.Sleep(TimeSpan.FromSeconds(17));
        try
        {
            Piloto.Desktop.HeadlessBrowser.Run(exe, null, "1", ct).GetAwaiter().GetResult();
            Check(false, "the idle page must close");
        }
        catch (InvalidDataException) { }
        Piloto.Desktop.HeadlessBrowser.IdleSeconds = 120;
        Piloto.Desktop.HeadlessBrowser.Close();
        Console.WriteLine("browser live OK");
    }
    static void Check(bool ok, string what)
    {
        if (ok) return;
        Environment.ExitCode = 1;
        throw new InvalidOperationException("browser live FAILED: " + what);
    }
}

/// <summary>
/// <c>--mcp-live</c>: the MCP path end to end against a real process: a PowerShell script plays the server (initialize,
/// tools/list, tools/call), configured in a temporary mcp.json; the same server is reused within the action and ended
/// when it is disposed. Requires Windows PowerShell and nothing else.
/// </summary>
internal sealed class McpLiveMode : TestMode
{
    /// <inheritdoc/>
    internal override string Flag => "--mcp-live";
    /// <inheritdoc/>
    protected override void Execute()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "piloto-mcp-live-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var script = System.IO.Path.Combine(dir, "server.ps1");
            File.WriteAllText(script, ServerScript);
            var config = System.IO.Path.Combine(dir, "mcp.json");
            File.WriteAllText(config, new System.Text.Json.Nodes.JsonObject
            {
                ["servers"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject
                {
                    ["name"] = "fake",
                    ["command"] = "powershell.exe",
                    ["args"] = new System.Text.Json.Nodes.JsonArray("-NoProfile", "-NonInteractive", "-ExecutionPolicy",
                        "Bypass", "-File", script),
                    // The configured environment and folder reach the server process.
                    ["env"] = new System.Text.Json.Nodes.JsonObject { ["PILOTO_MCP_HELLO"] = "mundo" },
                    ["cwd"] = dir,
                }),
            }.ToJsonString());
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            // Each process writes its id on start: the file says how many servers were started.
            var pids = System.IO.Path.Combine(dir, "pids.txt");
            Environment.SetEnvironmentVariable("PILOTO_MCP_PID", pids);
            try
            {
                var tools = new Piloto.Infrastructure.McpServers(config).Tools("fake", limit.Token).GetAwaiter().GetResult();
                Console.WriteLine(tools);
                // Another instance (as another action would be) reuses the running server and its state.
                var result = new Piloto.Infrastructure.McpServers(config).Call("fake", "echo",
                    new System.Text.Json.Nodes.JsonObject { ["text"] = "oi" }, limit.Token).GetAwaiter().GetResult();
                Console.WriteLine(result.Text);
                // Resources go through the same running server.
                var resources = new Piloto.Infrastructure.McpServers(config).Resources("fake", limit.Token).GetAwaiter().GetResult();
                Console.WriteLine(resources);
                var content = new Piloto.Infrastructure.McpServers(config).ReadResource("fake", "test://doc", limit.Token)
                    .GetAwaiter().GetResult();
                Console.WriteLine(content);
                var prompts = new Piloto.Infrastructure.McpServers(config).Prompts("fake", limit.Token).GetAwaiter().GetResult();
                Console.WriteLine(prompts);
                var filled = new Piloto.Infrastructure.McpServers(config).GetPrompt("fake", "greet",
                    new System.Text.Json.Nodes.JsonObject { ["name"] = "Ana" }, limit.Token).GetAwaiter().GetResult();
                Console.WriteLine(filled);
                var started = File.ReadAllLines(pids).Length;
                Console.WriteLine("servers started: " + started);
                if (!tools.Contains("echo") || !tools.Contains("arguments") || !tools.Contains("Use echo only.")
                    || !result.Text.StartsWith("echo oi mundo ", StringComparison.Ordinal) || !result.Text.Contains(dir)
                    || !resources.Contains("test://doc") || content != "conteudo do recurso"
                    || !prompts.Contains("greet") || filled != "Ola, Ana") Environment.ExitCode = 1;
                if (started != 1) { Environment.ExitCode = 1; return; }
                // Closing ends it: the next call starts a new process.
                Piloto.Infrastructure.McpServers.Close();
                new Piloto.Infrastructure.McpServers(config).Call("fake", "echo",
                    new System.Text.Json.Nodes.JsonObject { ["text"] = "de novo" }, limit.Token).GetAwaiter().GetResult();
                var after = File.ReadAllLines(pids).Length;
                Console.WriteLine("servers after close: " + after);
                if (after != 2) Environment.ExitCode = 1;
            }
            finally
            {
                Piloto.Infrastructure.McpServers.Close();
                Environment.SetEnvironmentVariable("PILOTO_MCP_PID", null);
            }
        }
        finally { Directory.Delete(dir, true); }
    }

    // The fake MCP server: one JSON-RPC message per line, answered on the standard output.
    const string ServerScript = """
        [IO.File]::AppendAllText($env:PILOTO_MCP_PID, "$PID`n")
        while ($null -ne ($line = [Console]::In.ReadLine())) {
            $m = $line | ConvertFrom-Json
            if ($null -eq $m.id) { continue }
            $result = $null
            switch ($m.method) {
                'initialize' { $result = @{ protocolVersion = '2025-06-18'; capabilities = @{ tools = @{} }; serverInfo = @{ name = 'fake'; version = '1.0' }; instructions = 'Use echo only.' } }
                'tools/list' { $result = @{ tools = @(@{ name = 'echo'; description = 'Echoes'; inputSchema = @{ type = 'object'; properties = @{ text = @{ type = 'string' } } } }) } }
                'tools/call' { $result = @{ content = @(@{ type = 'text'; text = ('echo ' + $m.params.arguments.text + ' ' + $env:PILOTO_MCP_HELLO + ' ' + (Get-Location).Path) }); isError = $false } }
                'resources/list' { $result = @{ resources = @(@{ uri = 'test://doc'; name = 'Doc'; mimeType = 'text/plain' }) } }
                'resources/read' { $result = @{ contents = @(@{ uri = 'test://doc'; mimeType = 'text/plain'; text = 'conteudo do recurso' }) } }
                'prompts/list' { $result = @{ prompts = @(@{ name = 'greet'; description = 'Greets'; arguments = @(@{ name = 'name'; required = $true }) }) } }
                'prompts/get' { $result = @{ messages = @(@{ role = 'user'; content = @{ type = 'text'; text = ('Ola, ' + $m.params.arguments.name) } }) } }
            }
            $answer = @{ jsonrpc = '2.0'; id = $m.id; result = $result } | ConvertTo-Json -Depth 10 -Compress
            [Console]::Out.WriteLine($answer)
            [Console]::Out.Flush()
        }
        """;
}