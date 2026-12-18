using System.Text.Json.Nodes;
using Piloto.Actions;
namespace Piloto.Tests;
/// <summary>
/// A recorded desktop run (tests/fixtures/desktop-run): every spoken command, the order of the actions and the median
/// wait stay valid for the step validator.
/// </summary>
internal static partial class Scenarios
{
    const string desktopRun = "tests/fixtures/desktop-run";
    static JsonNode DemoRun() => JsonNode.Parse(File.ReadAllText($"{desktopRun}/run.json"))!;
    static void DemoRecording()
    {
        var run = DemoRun();
        var edit = JsonNode.Parse(File.ReadAllText($"{desktopRun}/cut.json"))!;
        var commands = run["commands"]!.AsArray();
        var lines = edit["lines"]!.AsArray();
        var spoken = lines.Skip(1).Take(lines.Count - 2).Select(l => (string?)l!["text"]).ToArray();
        Check(spoken.SequenceEqual(commands.Select(c => (string?)c!["speech"])), "cut matches speech");
        var waits = new List<int>();
        int duration = (int)run["durationMs"]!;
        for (int i = 0; i < commands.Count; i++)
        {
            var command = commands[i]!;
            int start = (int)command["startMs"]!, end = (int)command["endMs"]!;
            Check(start < end, "command span");
            int next = i + 1 < commands.Count ? (int)commands[i + 1]!["startMs"]! : duration;
            int previous = end;
            var actions = command["actions"]!.AsArray();
            foreach (var action in actions)
            {
                int at = (int)action!["atMs"]!;
                Check(at > previous && at < next, "action inside its turn");
                var plans = StepRules.Validate(action["steps"]!.DeepClone());
                Check(plans.Length == action["steps"]!.AsArray().Count, "recorded steps validate");
                previous = at;
            }
            waits.Add((int)actions[0]!["atMs"]! - end);
        }
        Check(waits.SequenceEqual(new[] { 2468, 3045, 3415, 3531, 4035, 3569 }), "recorded waits");
        waits.Sort();
        Check((waits[2] + waits[3]) / 2.0 == 3473, "median wait");
        var copy = commands[4]!["actions"]![0]!["steps"]!.AsArray();
        Check(copy.Select(s => (string?)s!["text"] ?? (string?)s["action"])
            .SequenceEqual(new[] { "click", "primary+c", "click", "primary+v" }), "copy order");
        var parsed = StepRules.Validate(copy.DeepClone());
        Check(parsed.Select(p => p.action).SequenceEqual(new[] { "click", "press", "click", "press" }), "copy validates as recorded");
    }
}
