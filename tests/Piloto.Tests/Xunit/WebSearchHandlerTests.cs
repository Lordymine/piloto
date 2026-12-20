// web_search: the query address and the parsing of the results page.
using Piloto.Actions.Handlers;
using Xunit;
namespace Piloto.Tests;
/// <summary>The pure parts of WebSearchHandler.</summary>
public sealed class WebSearchHandlerTests
{
    /// <summary>The query is escaped once, as a URL component.</summary>
    [Fact]
    public void TheQueryIsEscapedOnce() =>
        Assert.Equal("https://html.duckduckgo.com/html/?q=ol%C3%A1%20mundo", WebSearchHandler.Url("olá mundo").AbsoluteUri);

    /// <summary>Redirect links resolve to their target, tags leave the title and entries are separated by a blank line.</summary>
    [Fact]
    public void ResultsResolveRedirectsAndTitles()
    {
        var html = "<a class=\"result__a\" href=\"//duckduckgo.com/l/?uddg=https%3A%2F%2Fexample.com%2F1&amp;rut=x\">Primeiro <b>resultado</b></a>" +
            "<a class=\"result__a\" href=\"https://example.com/2\">Segundo</a>" +
            "<a class=\"result__snippet\" href=\"x\">Resumo do <b>segundo</b> resultado</a>";
        var results = WebSearchHandler.Results(html);
        Assert.Contains("Primeiro resultado\nhttps://example.com/1", results);
        Assert.Contains("Segundo\nhttps://example.com/2\nResumo do segundo resultado", results);
    }

    /// <summary>A page without results says so instead of returning nothing.</summary>
    [Fact]
    public void NoResults() => Assert.Equal("No results.", WebSearchHandler.Results("<html></html>"));
}