// focus_window: brings an open window to the front.
using Piloto.Desktop;
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>focus_window</c>: activates the open top-level window whose title contains the text (the app's own bar is never
/// a target); without text it lists the open windows. Not reviewed: no content changes and no pointer or keyboard
/// input is sent.
/// </summary>
internal sealed class FocusWindowHandler : StepHandler
{
    /// <inheritdoc/>
    internal override string Action => "focus_window";
    /// <summary>No pointer or keyboard input: nothing to take over.</summary>
    internal override bool ChecksControlFirst => false;
    /// <summary>It changes the screen, but the result text is the point: an unchanged screen is not a failed input.</summary>
    internal override bool Untargeted(Step step) => true;

    /// <inheritdoc/>
    internal override Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        var windows = DesktopWindows.TopWindows().Where(w => !DesktopWindows.OwnWindow(w.Window)).ToList();
        // No text: the list of what can be focused.
        if (string.IsNullOrEmpty(step.text)) { context.Append(Format(windows.Select(w => (w.Title, w.App)))); return Task.FromResult(true); }
        var match = Match(windows.Select(w => w.Title), step.text);
        if (match == null)
        {
            var open = string.Join(", ", windows.Select(w => w.Title).Where(t => t.Length > 0).Take(10));
            context.Append(open.Length == 0 ? "Window not found; nothing is open." : "Window not found. Open: " + open);
            return Task.FromResult(true);
        }
        var target = windows.First(w => w.Title == match).Window;
        DesktopWindows.FocusWindow(target);
        // Say what really happened: Windows can refuse the foreground change.
        context.Append(Piloto.Desktop.Win32.GetForegroundWindow() == target
            ? "Focused: " + match : "Windows did not bring that window to the front.");
        return Task.FromResult(true);
    }

    /// <summary>The open windows as lines (title and app), empty titles skipped, at most 50; "No visible windows." when none.</summary>
    internal static string Format(IEnumerable<(string Title, string App)> windows)
    {
        var lines = windows.Where(w => !string.IsNullOrWhiteSpace(w.Title))
            .Select(w => w.Title + (string.IsNullOrWhiteSpace(w.App) ? "" : " (" + w.App + ")"))
            .Distinct().Take(50).ToArray();
        return lines.Length == 0 ? "No visible windows." : string.Join("\n", lines);
    }

    /// <summary>The first title that contains the text (ignoring case), or null; empty titles never match.</summary>
    internal static string? Match(IEnumerable<string> titles, string text) => titles
        .FirstOrDefault(t => t.Length > 0 && t.Contains(text, StringComparison.OrdinalIgnoreCase));
}