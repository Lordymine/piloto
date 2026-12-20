// open_url: opens an http(s) address in the default browser.
using System.Diagnostics;
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>open_url</c>: opens an http(s) address with the shell (the default browser). Not reviewed and not mutating the
/// user's data; no pointer or keyboard input is sent.
/// </summary>
internal sealed class OpenUrlHandler : StepHandler
{
    /// <inheritdoc/>
    internal override string Action => "open_url";
    /// <inheritdoc/>
    protected override bool RequiresText => true;
    /// <summary>No pointer or keyboard input: nothing to take over.</summary>
    internal override bool ChecksControlFirst => false;
    /// <summary>The browser opens on its own: an unchanged screen is not a failed input.</summary>
    internal override bool Untargeted(Step step) => true;

    /// <summary>The address of the step: absolute http(s), anything else is "open_url needs an http(s) URL".</summary>
    internal static Uri Parse(string? text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps)
            ? url : throw new InvalidDataException("open_url needs an http(s) URL");

    /// <inheritdoc/>
    protected override void ValidateBefore(StepInput input) => Parse(input.Text);

    /// <inheritdoc/>
    internal override Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        var url = Parse(step.text);
        Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
        context.Append("Opened " + url.Host + ".");
        return Task.FromResult(true);
    }
}