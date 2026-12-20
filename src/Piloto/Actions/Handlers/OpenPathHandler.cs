// open_path: opens a file or folder with its default app.
using System.Diagnostics;
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>open_path</c>: opens a file or folder (full path in text) with the app Windows associates with it, so the
/// user can see a document or the agent can show an image or a PDF and look at it on screen. Reviewed, and it refuses
/// programs and scripts: those are launched by the user, not by the model.
/// </summary>
internal sealed class OpenPathHandler : StepHandler
{
    /// <summary>The extensions that run code when opened, never opened by the model.</summary>
    internal static readonly string[] Unsafe = [".exe", ".com", ".bat", ".cmd", ".msi", ".scr", ".ps1", ".vbs", ".vbe",
        ".js", ".jse", ".wsf", ".wsh", ".hta", ".lnk", ".reg", ".dll", ".cpl", ".jar", ".msc", ".appx", ".msix"];

    /// <inheritdoc/>
    internal override string Action => "open_path";
    /// <inheritdoc/>
    protected override bool RequiresText => true;
    /// <summary>It opens something on the desktop, so the user confirms what will be opened.</summary>
    internal override bool NeedsReview(Step step) => true;
    /// <summary>Nothing is sent to the screen by the model itself: the opened app decides.</summary>
    internal override bool Untargeted(Step step) => true;
    /// <summary>No pointer or keyboard input: nothing to take over.</summary>
    internal override bool ChecksControlFirst => false;

    /// <inheritdoc/>
    protected override void ValidateBefore(StepInput input) => Parse(input.Text);

    /// <summary>The full path of the step; throws when it is relative or points at a program or script.</summary>
    internal static string Parse(string? text)
    {
        var path = (text ?? "").Trim();
        if (!System.IO.Path.IsPathFullyQualified(path))
            throw new InvalidDataException("open_path needs the full path of a file or folder");
        if (Unsafe.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("open_path does not run programs or scripts; ask the user to open it");
        return System.IO.Path.GetFullPath(path);
    }

    /// <inheritdoc/>
    internal override Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        var path = Parse(step.text);
        if (!File.Exists(path) && !Directory.Exists(path)) throw new InvalidDataException("Path not found: " + path);
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        context.Append("Opened: " + path);
        return Task.FromResult(true);
    }
}