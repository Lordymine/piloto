// browser: a hidden browser page kept between steps, read or driven by a short script.
using System.Text.Json.Nodes;
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>browser</c>: opens an http(s) address in a hidden Chrome/Edge and returns the page text, or runs a short
/// JavaScript script on the page (to click, fill or read a specific part) and returns its value. The page stays open
/// for the following calls (omit the url to reuse it) and closes with close: true or after a couple of minutes unused.
/// Nothing appears on screen and only public addresses are opened.
/// </summary>
internal sealed class BrowserHandler : StepHandler
{
    /// <summary>The most characters of a script.</summary>
    internal const int MaxScript = 4000;
    /// <summary>How long the page and the script have, in seconds.</summary>
    internal const int TimeoutSeconds = 25;

    /// <inheritdoc/>
    internal override string Action => "browser";
    /// <inheritdoc/>
    protected override bool RequiresText => true;
    /// <summary>No pointer or keyboard input: nothing to take over.</summary>
    internal override bool ChecksControlFirst => false;

    /// <inheritdoc/>
    protected override void ValidateBefore(StepInput input) => Parse(input.Text);

    /// <summary>
    /// The address (null reuses the open page), the optional script and whether to close the page at the end;
    /// throws with the message to show when unusable.
    /// </summary>
    internal static (Uri? Url, string? Script, bool Close) Parse(string? text)
    {
        JsonObject? json = null;
        try { json = JsonNode.Parse(text ?? "") as JsonObject; } catch (System.Text.Json.JsonException) { }
        if (json == null) throw new InvalidDataException("Browser needs a JSON object in text (url, script or close).");
        var raw = json["url"] is JsonValue uv && uv.TryGetValue<string>(out var u) ? u : null;
        var script = json["script"] is JsonValue sv && sv.TryGetValue<string>(out var s) ? s : null;
        var close = json["close"] is JsonValue cv && cv.TryGetValue<bool>(out var c) && c;
        var url = raw == null ? null : FetchHandler.Parse(raw, "Browser");
        if (script is { Length: > MaxScript }) throw new InvalidDataException("The script is too long (at most " + MaxScript + " characters).");
        return (url, string.IsNullOrWhiteSpace(script) ? null : script, close);
    }

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        var (url, script, close) = Parse(step.text);
        if (url == null && script == null && close)
        {
            Piloto.Desktop.HeadlessBrowser.Close();
            context.Append("Closed the page.");
            return true;
        }
        if (url != null && await FetchHandler.Private(url, context.Token)) throw new InvalidDataException("Browser only reaches public addresses");
        var browser = RenderHandler.Browser() ?? throw new InvalidDataException("No Chrome or Edge found to open the page.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(context.Token);
        limit.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));
        string result;
        try { result = await Piloto.Desktop.HeadlessBrowser.Run(browser, url?.AbsoluteUri, script, limit.Token); }
        // The linked token also cancels on Stop: only its own deadline is a timeout.
        catch (OperationCanceledException) when (!context.Token.IsCancellationRequested)
        {
            throw new TimeoutException("The browser did not answer in time.");
        }
        finally { if (close) Piloto.Desktop.HeadlessBrowser.Close(); }
        context.Append(result.Length == 0 ? "(the page has no text)" : result);
        return true;
    }
}