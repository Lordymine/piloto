// The behavior scenarios as xUnit tests: one test per Scenarios.Case block, in the order of Scenarios.Register().
// Each test writes its block and number of checks to the output, so the TRX of dotnet test shows how many checks ran.
// All blocks are in this one class, so they run one at a time, never in parallel.
using Xunit;
using Xunit.Sdk;
using Xunit.v3;

namespace Piloto.Tests;

/// <summary>
/// The behavior scenarios as xUnit tests: one test per block, in the order of Scenarios.Register(), one at a time (all in this class).
/// </summary>
[TestCaseOrderer(typeof(BlockOrder))]
public sealed class ScenarioTests
{
    readonly ITestOutputHelper output;

    /// <summary>Before each block: the repository root as the current directory (the runner may change it) and the isolation.</summary>
    public ScenarioTests(ITestOutputHelper output)
    {
        this.output = output;
        TestEnvironment.IsolateScenarios();
    }

    /// <summary>
    /// The theory data: the index of each block, displayed with the block's name. Some static fields of the scenarios read
    /// fixtures (tests/fixtures) when the class loads, so the root comes first here too.
    /// </summary>
    public static IEnumerable<TheoryDataRow<int>> Blocks()
    {
        TestEnvironment.IsolateScenarios();
        return Scenarios.Blocks.Select(b => new TheoryDataRow<int>(b.Index) { TestDisplayName = b.Name }).ToArray();
    }

    /// <summary>Runs a block and writes the "block:", "checks:" and "error:" lines to the test output (and to the TRX).</summary>
    [Theory]
    [MemberData(nameof(Blocks))]
    public async Task Block(int index)
    {
        var ran = await Scenarios.Run(Scenarios.Blocks[index]);
        output.WriteLine("block: " + ran.Name);
        output.WriteLine("checks: " + ran.Checks);
        if (ran.Error != null) output.WriteLine("error: " + ran.Error);
        Assert.True(ran.Error == null, ran.Error);
    }

    /// <summary>Runs the blocks in the order they were registered (not in xUnit's stable shuffle).</summary>
    public sealed class BlockOrder : ITestCaseOrderer
    {
        /// <summary>Orders the cases by the block index (the first argument); anything that isn't a block goes to the end.</summary>
        public IReadOnlyCollection<TTestCase> OrderTestCases<TTestCase>(IReadOnlyCollection<TTestCase> testCases)
            where TTestCase : notnull, ITestCase =>
            testCases.OrderBy(Index).ToArray();

        static int Index<TTestCase>(TTestCase testCase) where TTestCase : notnull, ITestCase =>
            testCase is XunitTestCase { TestMethodArguments: [int index, ..] } ? index : int.MaxValue;
    }
}
