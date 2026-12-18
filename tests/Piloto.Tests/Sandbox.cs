// The test sandbox, only for tests and diagnostics (--agent-run --sandbox paint).
// Every step is admitted right before it runs, and anything that could reach outside the target app's window is refused
// (it never runs; the model hears why). Inside the sandbox no confirmation is asked, because the sandbox contains the
// steps; the takeover by mouse or keyboard still stops everything.
// It lives outside the app; the app keeps only its hook (Executor.Admit, SandboxRefusedException).
using System.Text.RegularExpressions;
using Piloto.Actions;
using Piloto.Compat;
namespace Piloto.Tests;

/// <summary>
/// What the sandbox sees of the desktop at the moment a step is admitted. Implemented by the test double in OperatorTests.cs and, with the
/// real Paint, by Piloto.DesktopTests.
/// </summary>
internal interface ISandboxView
{
    /// <summary>The screen bounds, in physical pixels.</summary>
    Rectangle Screen { get; }
    /// <summary>The target app's main window on screen, or null while it isn't open.</summary>
    Rectangle? Window { get; }
    /// <summary>The top-level window under a physical point is the target's main window.</summary>
    bool OwnsPoint(Point physical);
    /// <summary>The active window is the target's main window.</summary>
    bool ActiveIsTarget { get; }
    /// <summary>The target of a window action (null: the active window) resolves to the target's main window.</summary>
    bool OwnsWindow(string? target);
    /// <summary>The current pointer position, in physical pixels.</summary>
    Point Cursor { get; }
}

/// <summary>
/// The rules of the test sandbox (outside the app): every step is admitted right before it runs, and anything that could leave
/// the target app's window is refused.
/// </summary>
internal static class SandboxRules
{
    /// <summary>The sandbox's only target app.</summary>
    internal const string App = "paint";
    // Saving is never possible: no save shortcuts, no closing (its "save?" prompt), no app switching, no Start menu.
    static readonly Regex Forbidden = new(
        @"(?:^|\+)\s*meta\s*(?:\+|$)|primary\s*\+\s*(?:shift\s*\+\s*)?s$|ctrl\s*\+\s*(?:shift\s*\+\s*)?s$|alt\s*\+\s*(?:tab|f4|escape|" +
        @"space)$|ctrl\s*\+\s*(?:alt|escape)|ctrl\s*\+\s*shift\s*\+\s*escape|primary\s*\+\s*(?:w|q|o|p|n)$|ctrl\s*\+\s*(?:w|q|o|p|n)$|" +
            @"^f12$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    /// <summary>Whether the given app name is Paint (Paint, Microsoft Paint, mspaint, paint.exe).</summary>
    internal static bool IsTargetApp(string? name) => name != null
        && Regex.IsMatch(StepRules.AppName(name), @"^(?:microsoft\s+|ms)?paint(?:\.exe)?$", RegexOptions.IgnoreCase);

    /// <summary>Null when the step may run; otherwise, the reason for the refusal (in English, as the model hears it).</summary>
    internal static string? Admit(Step s, ISandboxView view)
    {
        Point Physical(double x, double y)
        {
            var b = view.Screen;
            return new(b.X + Math.Min(b.Width - 1, (int)Math.Round(x * b.Width / 1000, MidpointRounding.AwayFromZero)),
                b.Y + Math.Min(b.Height - 1, (int)Math.Round(y * b.Height / 1000, MidpointRounding.AwayFromZero)));
        }
        string? Inside(Point p, Rectangle window) =>
            !window.Contains(p) ? $"the point {p.X},{p.Y} is outside the Paint window."
            : !view.OwnsPoint(p) ? $"another window covers the point {p.X},{p.Y}."
            : null;
        if (s.action == "wait") return null;
        if (s.action == "open") return IsTargetApp(s.text) ? null : "only Paint may be opened in this test.";
        if (s.action is "record" or "copy_region") return "screen recording and the clipboard are not available in this test.";
        // The test never changes the volume of the computer.
        if (s.action == "volume") return "the volume is not available in this test.";
        if (view.Window is not Rectangle window) return "Paint is not open. Open Paint first.";
        switch (s.action)
        {
            case "window":
                if (s.text == "close") return "closing windows is not allowed in this test (the test closes Paint itself).";
                return view.OwnsWindow(s.target) ? null : "only the Paint window may be changed.";
            case "type":
            case "press":
                if (!view.ActiveIsTarget) return "the active window is not Paint.";
                if (s.action == "press" && Forbidden.IsMatch(
                    Js.Trim(s.text ?? ""))) return "this shortcut is not allowed in this test (no saving, closing or switching apps).";
                return null;
            case "drag":
                foreach (var (x, y) in new[] { (s.x!.Value, s.y!.Value), (s.x2!.Value, s.y2!.Value)
                    }.Concat((s.path ?? []).Select(p => (p[0], p[1]))))
                    if (Inside(Physical(x, y), window) is string why) return why;
                return view.ActiveIsTarget ? null : "the active window is not Paint.";
            default:
                // Clicks, moves, scrolls and marks: their point (or the pointer, without one) must be on the Paint window.
                var point = s.x is double px && s.y is double py ? Physical(px, py) : view.Cursor;
                return Inside(point, window);
        }
    }
}
