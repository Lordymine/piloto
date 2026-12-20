// open_url: only http(s) addresses are accepted.
using Piloto.Actions.Handlers;
using Xunit;
namespace Piloto.Tests;
/// <summary>The URL rule of OpenUrlHandler.</summary>
public sealed class OpenUrlHandlerTests
{
    /// <summary>Absolute http(s) addresses pass; a path, another scheme or a bare host does not.</summary>
    [Theory]
    [InlineData("https://example.com/a", true)]
    [InlineData("http://example.com", true)]
    [InlineData("file:///C:/a.txt", false)]
    [InlineData("example.com", false)]
    [InlineData("", false)]
    public void OnlyHttpAndHttpsAreAccepted(string text, bool ok)
    {
        if (ok) Assert.Equal("example.com", OpenUrlHandler.Parse(text).Host);
        else Assert.Throws<InvalidDataException>(() => OpenUrlHandler.Parse(text));
    }
}