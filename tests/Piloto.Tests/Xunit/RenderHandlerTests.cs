// render: the command line of the hidden browser.
using Piloto.Actions.Handlers;
using Xunit;
namespace Piloto.Tests;
/// <summary>The pure parts of RenderHandler.</summary>
public sealed class RenderHandlerTests
{
    /// <summary>The rendered page is reduced to text; a local address is never rendered.</summary>
    [Fact]
    public async Task PageRendersAndReadsTheText()
    {
        var old = RenderHandler.Run;
        try
        {
            RenderHandler.Run = (exe, url, _) =>
            {
                Assert.Equal("fake.exe", exe);
                Assert.Equal("http://8.8.8.8/", url);
                return Task.FromResult("<html><body><h1>Olá</h1><script>var a=1;</script></body></html>");
            };
            Assert.Equal("Olá", await RenderHandler.Page("http://8.8.8.8/", "fake.exe", TestContext.Current.CancellationToken));
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                RenderHandler.Page("http://127.0.0.1/", "fake.exe", TestContext.Current.CancellationToken));
        }
        finally { RenderHandler.Run = old; }
    }

    /// <summary>The arguments ask for a one-shot headless render with a throwaway profile.</summary>
    [Fact]
    public void ArgumentsRenderTheUrlOnce()
    {
        var args = RenderHandler.Arguments("C:\\temp\\profile", "https://example.com/a");
        Assert.Contains("--headless=new", args);
        Assert.Contains("--dump-dom", args);
        Assert.Contains("--user-data-dir=C:\\temp\\profile", args);
        Assert.Equal("https://example.com/a", args[^1]);
    }
}