// The prompt's clock line.
using Piloto.Models;
using Xunit;
namespace Piloto.Tests;
/// <summary>The date and time line added to every prompt.</summary>
public sealed class ChatCallbacksTests
{
    /// <summary>Only low, medium and high are accepted; anything else is low.</summary>
    [Theory]
    [InlineData(null, "low")]
    [InlineData("", "low")]
    [InlineData("low", "low")]
    [InlineData("medium", "medium")]
    [InlineData("high", "high")]
    [InlineData("HIGH", "low")]
    public void EffortIsNormalized(string? value, string expected) =>
        Assert.Equal(expected, ChatCallbacks.NormalizeEffort(value));

    /// <summary>The line is unambiguous: sortable date, local time and the zone id.</summary>
    [Fact]
    public void TheClockLineHasDateAndZone() =>
        Assert.Equal("Current date and time: 2026-12-19 14:05 (America/Sao_Paulo).",
            ChatCallbacks.Clock(new DateTimeOffset(2026, 12, 19, 14, 5, 0, TimeSpan.FromHours(-3)), "America/Sao_Paulo"));
}