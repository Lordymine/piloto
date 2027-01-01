// The fetch action: only http(s) public URLs, and HTML read as text.
using Piloto.Actions.Handlers;
using Xunit;
namespace Piloto.Tests;
/// <summary>The pure parts of FetchHandler: URL rules, private addresses and HTML to text.</summary>
public sealed class FetchHandlerTests
{
    /// <summary>Only absolute http(s) URLs are accepted; anything else says what is missing.</summary>
    [Theory]
    [InlineData("https://example.com/a?b=1", true)]
    [InlineData("http://example.com", true)]
    [InlineData("file:///C:/Windows/win.ini", false)]
    [InlineData("ftp://example.com", false)]
    [InlineData("example.com", false)]
    public void OnlyHttpAndHttpsUrlsAreAccepted(string text, bool ok)
    {
        if (ok) Assert.Equal("example.com", FetchHandler.Parse(text).Host);
        else Assert.Throws<InvalidDataException>(() => FetchHandler.Parse(text));
    }

    /// <summary>Loopback and private addresses are refused before any request.</summary>
    [Fact]
    public async Task PrivateAddressesAreNeverFetched()
    {
        Assert.True(await FetchHandler.Private(new Uri("http://127.0.0.1:8080/x"), CancellationToken.None));
        Assert.True(await FetchHandler.Private(new Uri("http://192.168.0.10"), CancellationToken.None));
        Assert.True(await FetchHandler.Private(new Uri("http://10.1.2.3"), CancellationToken.None));
        Assert.True(await FetchHandler.Private(new Uri("http://[::1]/"), CancellationToken.None));
        Assert.False(await FetchHandler.Private(new Uri("http://8.8.8.8"), CancellationToken.None));
    }

    /// <summary>Scripts, styles and tags go away; entities and the visible text stay.</summary>
    [Fact]
    public void HtmlBecomesReadableText()
    {
        var text = FetchHandler.Readable("<html><head><style>x{}</style><script>var a=1;</script></head>" +
            "<body><h1>Olá</h1><p>mundo &amp; cia</p></body></html>");
        Assert.Contains("Olá", text);
        Assert.Contains("mundo & cia", text);
        Assert.DoesNotContain("<", text);
        Assert.DoesNotContain("var a", text);
    }

    /// <summary>Redirects resolve (absolute and relative) only while the limit allows, and a final response has none.</summary>
    [Fact]
    public void RedirectsAreResolvedUpToTheLimit()
    {
        var current = new Uri("https://example.com/a");
        Assert.Equal(new Uri("https://other.example/b"),
            FetchHandler.Next(current, System.Net.HttpStatusCode.Found, new Uri("https://other.example/b"), 0));
        Assert.Equal(new Uri("https://example.com/c"),
            FetchHandler.Next(current, System.Net.HttpStatusCode.MovedPermanently, new Uri("/c", UriKind.Relative), 1));
        Assert.Null(FetchHandler.Next(current, System.Net.HttpStatusCode.OK, current, 0));
        Assert.Null(FetchHandler.Next(current, System.Net.HttpStatusCode.Found, current, FetchHandler.MaxRedirects));
    }

    /// <summary>The answer carries the status, the media type and the readable body, cut at the limit.</summary>
    [Fact]
    public void AnswerCarriesStatusAndCutsTheBody()
    {
        Assert.Equal("HTTP 200 application/json. {\"a\":1}", FetchHandler.Answer(200, "application/json", "{\"a\":1}"));
        Assert.Equal("HTTP 301 text/html -> https://x/. movido", FetchHandler.Answer(301, "text/html", "<b>movido</b>", "https://x/"));
        var longAnswer = FetchHandler.Answer(200, "text/plain", new string('a', FetchHandler.MaxChars + 10));
        Assert.EndsWith("…", longAnswer);
    }

    /// <summary>The declared charset is used; an unknown one falls back to UTF-8.</summary>
    [Fact]
    public async Task LimitedUsesTheDeclaredCharset()
    {
        var latin = new ByteArrayContent(System.Text.Encoding.Latin1.GetBytes("olá"));
        latin.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain") { CharSet = "iso-8859-1" };
        Assert.Equal("olá", await FetchHandler.Limited(latin, TestContext.Current.CancellationToken));
        var unknown = new StringContent("olá");
        unknown.Headers.ContentType!.CharSet = "x-unknown";
        Assert.Equal("olá", await FetchHandler.Limited(unknown, TestContext.Current.CancellationToken));
    }

    /// <summary>At most MaxBytes of the body are read.</summary>
    [Fact]
    public async Task LimitedStopsAtMaxBytes()
    {
        var body = new StringContent(new string('a', FetchHandler.MaxBytes + 100));
        Assert.Equal(FetchHandler.MaxBytes,
            (await FetchHandler.Limited(body, TestContext.Current.CancellationToken)).Length);
    }

    /// <summary>JSON and plain text come back unchanged; only HTML is stripped.</summary>
    [Fact]
    public void OnlyHtmlIsStripped()
    {
        Assert.Equal("{\"a\":\"<b>\"}", FetchHandler.Readable("{\"a\":\"<b>\"}", "application/json"));
        Assert.Equal("a <b> c", FetchHandler.Readable("a <b> c", "text/plain"));
    }
}