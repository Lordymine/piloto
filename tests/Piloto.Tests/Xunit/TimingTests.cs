// Timing: per-phase counts and durations for the diagnostic log.
using Piloto.Infrastructure;
using Xunit;
namespace Piloto.Tests;
/// <summary>The aggregation, the periodic report and the measuring scope.</summary>
public sealed class TimingTests
{
    /// <summary>Each phase keeps its count, average and worst case, and the report names them.</summary>
    [Fact]
    public void ReportAggregatesByPhase()
    {
        var timing = new Timing();
        timing.Record("a", 10); timing.Record("a", 30); timing.Record("b", 5);
        var report = timing.Report();
        Assert.Contains("a n=2 avg=20.0ms max=30.0ms", report);
        Assert.Contains("b n=1 avg=5.0ms max=5.0ms", report);
    }

    /// <summary>Due is true exactly on each multiple of the interval.</summary>
    [Fact]
    public void DueComesEveryNFrames()
    {
        var timing = new Timing();
        for (int i = 1; i <= 8; i++) Assert.Equal(i % 4 == 0, timing.Due("a", 4));
    }

    /// <summary>A measured scope records its phase once, when disposed.</summary>
    [Fact]
    public void MeasureRecordsItsPhase()
    {
        var timing = new Timing();
        using (timing.Measure("x")) { }
        Assert.Contains("x n=1", timing.Report());
    }
}