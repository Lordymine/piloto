// clipboard: copy or read text without touching the screen.
using Piloto.Actions.Handlers;
using Xunit;
namespace Piloto.Tests;
/// <summary>The read/write rule of ClipboardHandler.</summary>
public sealed class ClipboardHandlerTests
{
    /// <summary>With text it writes and says so; without text it returns what is copied.</summary>
    [Fact]
    public void WritesWithTextAndReadsWithoutIt()
    {
        string? written = null;
        Assert.Equal("Copied.", ClipboardHandler.Run("olá", () => "antigo", t => written = t));
        Assert.Equal("olá", written);
        Assert.Equal("antigo", ClipboardHandler.Run(null, () => "antigo", _ => { }));
        Assert.Equal("(empty clipboard)", ClipboardHandler.Run("", () => null, _ => { }));
    }

    /// <summary>A long clipboard is cut at the limit, like every other tool result.</summary>
    [Fact]
    public void CutsLongText()
    {
        var read = ClipboardHandler.Run(null, () => new string('a', ClipboardHandler.MaxChars + 5), _ => { });
        Assert.Equal(ClipboardHandler.MaxChars + 1, read.Length);
        Assert.EndsWith("…", read);
    }
}