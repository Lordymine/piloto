// wait: the optional duration is bounded and a window wait polls until it appears.
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Actions.Handlers;
using Xunit;
namespace Piloto.Tests;
/// <summary>The seconds of a wait step and waiting for a window.</summary>
public sealed class WaitHandlerTests
{
    /// <summary>A wait takes the seconds it was given (1–30) and refuses more.</summary>
    [Fact]
    public void WaitsTheGivenSecondsWithinTheLimit()
    {
        var step = Assert.Single(StepRules.Validate(JsonNode.Parse("[{\"action\":\"wait\",\"seconds\":5}]"), _ => false));
        Assert.Equal(5, step.seconds);
        Assert.Throws<InvalidDataException>(() =>
            StepRules.Validate(JsonNode.Parse("[{\"action\":\"wait\",\"seconds\":60}]"), _ => false));
    }

    /// <summary>A long or multi-line window text is refused like any invalid text.</summary>
    [Fact]
    public void TheWindowTextIsValidated()
    {
        var step = Assert.Single(StepRules.Validate(JsonNode.Parse("[{\"action\":\"wait\",\"text\":\"Chrome\"}]"), _ => false));
        Assert.Equal("Chrome", step.text);
        Assert.Throws<InvalidDataException>(() => StepRules.Validate(
            JsonNode.Parse("[{\"action\":\"wait\",\"text\":\"a\\u0007b\"}]"), _ => false));
        Assert.Throws<InvalidDataException>(() => StepRules.Validate(
            JsonNode.Parse("[{\"action\":\"wait\",\"text\":\"" + new string('a', WaitHandler.MaxTitle + 1) + "\"}]"), _ => false));
    }

    /// <summary>The window wait returns the first matching title, or null after polling the whole limit.</summary>
    [Fact]
    public async Task WaitsForAWindowOrGivesUp()
    {
        var found = await WaitHandler.WaitForWindow("chrome", 10, () => [("Notes", ""), ("Chrome - Start", "chrome")],
            _ => Task.CompletedTask, TestContext.Current.CancellationToken);
        Assert.Equal("Chrome - Start", found);
        int delays = 0;
        var missing = await WaitHandler.WaitForWindow("Edge", 2, () => [("Notes", "")],
            _ => { delays++; return Task.CompletedTask; }, TestContext.Current.CancellationToken);
        Assert.Null(missing);
        Assert.Equal(19, delays);
    }
}