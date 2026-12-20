// The idle timeout: minutes from the settings, clamped.
using Piloto.Connection;
using Xunit;
namespace Piloto.Tests;
/// <summary>The idle timeout computation.</summary>
public sealed class IdleTests
{
    /// <summary>Minutes become milliseconds, always between one minute and one hour.</summary>
    [Theory]
    [InlineData(0, 60000)]
    [InlineData(5, 300000)]
    [InlineData(60, 3600000)]
    [InlineData(999, 3600000)]
    public void TheTimeoutIsClamped(int minutes, int expected) =>
        Assert.Equal(expected, ConnectionService.IdleMilliseconds(minutes));
}