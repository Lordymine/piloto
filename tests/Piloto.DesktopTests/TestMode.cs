// The base of every desktop test mode: one subclass per command-line flag (Modes/*.cs).
// The base isolates the run from the user's preferences, keys, environment and microphone (PilotContext.Isolated), runs the
// mode, and reports the exit code.
using Piloto.App;
using Piloto.Tests;
namespace Piloto.DesktopTests;
/// <summary>
/// Base of every desktop test mode: one subclass per command-line flag (Modes/*.cs).
/// </summary>
/// <remarks>
/// Run makes the repository root the current directory, isolates the run from the user's preferences, keys, environment and microphone
/// (PilotContext.Isolated, unless Isolated is false), runs Execute, prints "[flag] OK|FAIL · exit N · time" and returns
/// Environment.ExitCode as the process exit code.
/// </remarks>
internal abstract class TestMode
{
    /// <summary>The command-line flag that selects the mode, for example <c>--bar-test</c>.</summary>
    internal abstract string Flag { get; }

    /// <summary>
    /// True (default): the run is isolated from the user's preferences and keys. Only the diagnostics that deliberately read the
    /// user's own connection (--models, --vision-probe, --voice-test, --subscription-test, --codex-account) return false.
    /// </summary>
    protected virtual bool Isolated => true;

    /// <summary>
    /// The whole command line, for the modes that take values (--ask-test, --voice-app, --agent-run, --gemini-test…).
    /// </summary>
    protected string[] Args { get; private set; } = [];

    /// <summary>The argument right after the given flag on the command line, or null.</summary>
    protected string? Value(string flag) => Array.IndexOf(Args, flag) is var i && i >= 0 && i + 1 < Args.Length ? Args[i + 1] : null;

    /// <summary>
    /// Runs the mode with the given command line and returns the exit code (0 = passed). An exception from Execute is not caught here: the
    /// process ends with a failure.
    /// </summary>
    internal int Run(string[] args)
    {
        Args = args;
        TestEnvironment.UseRepoRoot();
        PilotContext.Isolated = Isolated;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Execute();
        int code = Environment.ExitCode;
        Console.WriteLine($"[{Flag}] {(code == 0 ? "OK" : "FAIL")} · exit {code} · {clock.Elapsed.TotalSeconds:0.0} s");
        return code;
    }

    /// <summary>
    /// Runs the test; a failure puts a nonzero code in Environment.ExitCode (as the tests always did) or throws.
    /// </summary>
    protected abstract void Execute();
}

/// <summary>
/// A mode that runs inside the bar: builds a TestPilot, attaches the test to it and runs the message loop until the test closes it. Base
/// of the interface, desktop and voice modes.
/// </summary>
internal abstract class BarMode : TestMode
{
    /// <summary>Runs before the bar is built (for example, the forced theme of --theme-test).</summary>
    protected virtual void Prepare() { }

    /// <summary>Attaches the test to the bar (usually in the Shown event).</summary>
    protected abstract void Start(TestPilot ui);

    /// <summary>False for the modes that check the bar without showing it (--mock, --check, --wake); true for the rest.</summary>
    protected virtual bool MessageLoop => true;

    /// <summary>Calls Prepare, builds the TestPilot, calls Start and, if MessageLoop, runs the message loop until the bar closes.</summary>
    protected sealed override void Execute()
    {
        Prepare();
        using var ui = new TestPilot();
        Start(ui);
        if (MessageLoop) Application.Run(ui);
    }
}
