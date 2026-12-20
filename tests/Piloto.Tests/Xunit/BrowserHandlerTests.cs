// browser: the JSON step, the reusable page and the script limit.
using Piloto.Actions.Handlers;
using Xunit;
namespace Piloto.Tests;
/// <summary>The parsing of BrowserHandler.</summary>
public sealed class BrowserHandlerTests
{
    /// <summary>Private browser input requires one selector and cannot mix with scripts.</summary>
    [Fact]
    public void PrivateBrowserInput()
    {
        var input = BrowserHandler.Parse("""{"click":"#city","insert":"São José"}""").Input;
        Assert.Equal("#city", input?.Selector);
        Assert.Equal("São José", input?.Insert);
        Assert.Null(BrowserHandler.Parse("""{"click":"button"}""").Input?.Insert);
        foreach (var invalid in new[] { """{"insert":"x"}""", """{"click":" "}""", """{"click":"a","script":"1"}""",
            """{"click":"a","insert":3}""", """{"click":"a","insert":null}""" })
            Assert.Throws<InvalidDataException>(() => BrowserHandler.Parse(invalid));
    }

    /// <summary>The URL is optional (without it the open page is reused) and the script is optional (blank means none).</summary>
    [Fact]
    public void ParsesTheOptionalUrlScriptAndClose()
    {
        var (url, script, close, _) = BrowserHandler.Parse("{\"url\":\"https://example.com/a\",\"script\":\"document.title\"}");
        Assert.Equal("https://example.com/a", url!.AbsoluteUri);
        Assert.Equal("document.title", script);
        Assert.False(close);
        Assert.Null(BrowserHandler.Parse("{\"url\":\"https://example.com\",\"script\":\" \"}").Script);
        var reuse = BrowserHandler.Parse("{\"script\":\"document.title\"}");
        Assert.Null(reuse.Url);
        Assert.Equal("document.title", reuse.Script);
        var closing = BrowserHandler.Parse("{\"close\":true}");
        Assert.Null(closing.Url);
        Assert.Null(closing.Script);
        Assert.True(closing.Close);
        Assert.False(BrowserHandler.Parse("{\"close\":false}").Close);
    }

    /// <summary>Something other than a JSON object, another scheme or a too long script is refused.</summary>
    [Fact]
    public void RefusesWhatItCannotRun()
    {
        Assert.Throws<InvalidDataException>(() => BrowserHandler.Parse("not json"));
        Assert.Throws<InvalidDataException>(() => BrowserHandler.Parse("[]"));
        Assert.Throws<InvalidDataException>(() => BrowserHandler.Parse("{\"url\":\"file:///C:/a.txt\"}"));
        Assert.Throws<InvalidDataException>(() => BrowserHandler.Parse("{\"url\":\"https://example.com\",\"script\":\""
            + new string('a', BrowserHandler.MaxScript + 1) + "\"}"));
    }
}