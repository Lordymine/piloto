// Timing: how long the repeated parts of a request take, for the diagnostic log.
using System.Diagnostics;
namespace Piloto.Infrastructure;

/// <summary>
/// Aggregates the duration of named phases (capture, encode...) so a slow machine can be measured instead of
/// guessed. Only counts and milliseconds are kept, never content. The app instance is <see cref="Shared"/>.
/// </summary>
internal sealed class Timing
{
    /// <summary>The app's timing, written to the diagnostic log every few samples.</summary>
    internal static readonly Timing Shared = new();
    readonly Dictionary<string, (int Count, double Total, double Max)> phases = [];
    readonly Dictionary<string, int> since = [];
    readonly object gate = new();

    /// <summary>Measures a phase until the returned scope is disposed (nested scopes are independent).</summary>
    internal IDisposable Measure(string phase) => new Scope(this, phase, Stopwatch.StartNew());

    /// <summary>Adds one duration to a phase.</summary>
    internal void Record(string phase, double milliseconds)
    {
        lock (gate)
        {
            var (count, total, max) = phases.TryGetValue(phase, out var old) ? old : (0, 0.0, 0.0);
            phases[phase] = (count + 1, total + milliseconds, Math.Max(max, milliseconds));
        }
    }

    /// <summary>True once every <paramref name="every"/> records of the phase: the caller writes the report then.</summary>
    internal bool Due(string phase, int every = 20)
    {
        lock (gate)
        {
            var count = since.TryGetValue(phase, out var n) ? n + 1 : 1;
            since[phase] = count % every;
            return count % every == 0;
        }
    }

    /// <summary>One line per phase with its count, average and worst case, in milliseconds.</summary>
    internal string Report()
    {
        lock (gate)
            return string.Join(" · ", phases.OrderBy(p => p.Key).Select(p => string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"{p.Key} n={p.Value.Count} avg={p.Value.Total / p.Value.Count:0.0}ms max={p.Value.Max:0.0}ms")));
    }

    sealed class Scope(Timing owner, string phase, Stopwatch watch) : IDisposable
    {
        public void Dispose() => owner.Record(phase, watch.Elapsed.TotalMilliseconds);
    }
}