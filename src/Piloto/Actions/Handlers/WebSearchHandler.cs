// web_search: a web search with titles and links, through the same HTTP sender as fetch.
using System.Net;
using System.Text.RegularExpressions;
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>web_search</c>: searches DuckDuckGo's HTML page and returns up to six titles with their links. Not reviewed and
/// not mutating: nothing on the desktop changes, and the results come back as the tool result.
/// </summary>
internal sealed class WebSearchHandler : StepHandler
{
    /// <summary>The most results returned to the model.</summary>
    internal const int MaxResults = 6;

    /// <inheritdoc/>
    internal override string Action => "web_search";
    /// <inheritdoc/>
    protected override bool RequiresText => true;
    /// <summary>No pointer or keyboard input: nothing to take over.</summary>
    internal override bool ChecksControlFirst => false;

    /// <summary>The search address of a query (a GET, escaped once).</summary>
    internal static Uri Url(string query) => new("https://html.duckduckgo.com/html/?q=" + Uri.EscapeDataString(query));

    /// <summary>
    /// The result links of the page as \"title\\nlink\", separated by a blank line; redirect links are resolved to
    /// their uddg target and tags are removed from the titles. \"No results.\" when the page has none.
    /// </summary>
    internal static string Results(string html)
    {
        var found = new List<string>();
        foreach (Match match in Regex.Matches(html,
            "<a[^>]+class=\"[^\"]*result__a[^\"]*\"[^>]*href=\"([^\"]+)\"[^>]*>(.*?)</a>", RegexOptions.Singleline))
        {
            var link = WebUtility.HtmlDecode(match.Groups[1].Value);
            var title = Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(match.Groups[2].Value, "<[^>]+>", " ")), "\\s+", " ").Trim();
            if (link.StartsWith("//", StringComparison.Ordinal)) link = "https:" + link;
            if (Regex.Match(link, "uddg=([^&]+)") is { Success: true } target) link = Uri.UnescapeDataString(target.Groups[1].Value);
            // The snippet under the link, when the page has one: enough to choose without fetching every result.
            var snippet = Regex.Match(html[(match.Index + match.Length)..],
                "class=\"[^\"]*result__snippet[^\"]*\"[^>]*>(.*?)</a>", RegexOptions.Singleline);
            var summary = snippet.Success
                ? Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(snippet.Groups[1].Value, "<[^>]+>", " ")), "\\s+", " ").Trim()
                : "";
            if (summary.Length > 240) summary = summary[..240].TrimEnd() + "…";
            if (title.Length > 0) found.Add(title + "\n" + link + (summary.Length > 0 ? "\n" + summary : ""));
            if (found.Count == MaxResults) break;
        }
        return found.Count == 0 ? "No results." : string.Join("\n\n", found);
    }

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(context.Token);
        limit.CancelAfter(TimeSpan.FromSeconds(FetchHandler.TimeoutSeconds));
        using var request = new HttpRequestMessage(HttpMethod.Get, Url(step.text!));
        request.Headers.TryAddWithoutValidation("User-Agent", "Piloto");
        using var response = await FetchHandler.Send(request, limit.Token);
        if (!response.IsSuccessStatusCode) throw new InvalidDataException("Search returned " + (int)response.StatusCode);
        context.Append(Results(await response.Content.ReadAsStringAsync(limit.Token)));
        return true;
    }
}