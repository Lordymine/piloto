// focus_window: the title matching rule.
using Piloto.Actions.Handlers;
using Xunit;
namespace Piloto.Tests;
/// <summary>The pure matching of FocusWindowHandler.</summary>
public sealed class FocusWindowHandlerTests
{
    /// <summary>The listing keeps title and app, skips empty titles and says so when there is nothing.</summary>
    [Fact]
    public void FormatListsWindows()
    {
        Assert.Equal("Chrome (chrome)\nNotas", FocusWindowHandler.Format([("Chrome", "chrome"), ("", "x"), ("Notas", "")]));
        Assert.Equal("No visible windows.", FocusWindowHandler.Format([]));
    }

    /// <summary>The match ignores case, skips empty titles and returns null when nothing contains the text.</summary>
    [Fact]
    public void MatchIgnoresCaseAndEmptyTitles()
    {
        Assert.Equal("Notas - Beta", FocusWindowHandler.Match(["", "Chrome", "Notas - Beta"], "notas"));
        Assert.Null(FocusWindowHandler.Match(["Chrome"], "Edge"));
    }
}