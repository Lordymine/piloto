using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Local;
namespace Piloto.Tests;
/// <summary>
/// The local shortcuts against the cases of tests/fixtures/shortcut-cases.json, with the Windows differences (block "shortcuts").
/// </summary>
internal static partial class Scenarios
{
    static void ShortcutTests()
    {
        var cases = JsonNode.Parse(File.ReadAllText("tests/fixtures/shortcut-cases.json"))!.AsArray();
        var commands = new LocalCommands();
        List<string> errors = [];
        foreach (var row in cases)
        {
            var q = (string)row!["q"]!;
            var step = row["step"];
            var plan = commands.Match(q, (string)row["lang"]!, extras: false);
            // A function key is a valid Windows chord, so "press f5" is a local press.
            if (row["step"] == null && !(bool)row["invalid"]!
                && System.Text.RegularExpressions.Regex.Match(q, @"press (f(?:1[0-2]|[1-9]))\b",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } fkey)
            {
                if (plan is not { action: "press" }
                    || !string.Equals(plan.text, fkey.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) errors.Add(q + " => " + plan
                    + " expected press " + fkey.Groups[1].Value);
                else Check(true, "reference shortcut");
                continue;
            }
            bool Valid(Step candidate)
            {
                try
                {
                    StepRules.Validate(System.Text.Json.JsonSerializer.SerializeToNode(new[] { candidate }, ActionService.StepJson));
                    return true;
                }
                catch (InvalidDataException) { return false; }
            }
            bool same;
            if ((bool)row["invalid"]!) same = plan == null || plan.action == "answer" || !Valid(plan);
            else if (step == null) same = plan == null;
            else
            {
                double? N(string key) => step[key] is JsonValue v ? (double)v : null;
                string? text = (string?)step["text"];
                same = plan != null && plan.action == (string?)step["action"] && plan.x == N("x") && plan.y == N("y") && plan.w == N("w")
                    && plan.h == N("h")
                    && plan.dy == (int?)N("dy") && plan.seconds == (int?)N("seconds")
                    && (plan.action == "press" ? Native.Chord(text!).SequenceEqual(Native.Chord(plan.text!)) : plan.text == text);
            }
            if (!same) errors.Add(q + " => " + plan + " expected " + step);
            else Check(true, "reference shortcut");
        }
        Check(errors.Count == 0, string.Join(Environment.NewLine, errors.Take(12)));
        long now = 10;
        var history = new LocalCommands(() => now);
        var scroll = history.Match("Scroll down a bit.", "en", extras: false)!;
        Check(history.Match("A little more.", "en", extras: false) == null, "not completed");
        history.Completed(scroll); now += 14999;
        Check(history.Match("A little more.", "en", extras: false) == scroll, "short follow up");
        Check(history.Match("A bit more.", "en", extras: false) == null, "single use");
        history.Completed(scroll); now += 15000;
        Check(history.Match("A little more.", "en", extras: false) == null, "expired");
        // Only a local scroll reaches Completed; a model batch never does.
        history.Reset();
        Check(history.Match("mais um pouco", "pt-BR", extras: true) == null, "no model follow up");
        foreach (var interrupt in new[] { "open chrome", "clique", "qual é a página?", "próxima aba" })
        {
            history.Completed(scroll); history.Match(interrupt, "pt-BR", extras: true);
            Check(history.Match("mais um pouco", "pt-BR", extras: true) == null, "interrupted");
        }
        history.Completed(history.Match("role para cima", "pt-BR", extras: true)!);
        Check(history.Match("mais um pouco", "pt-BR", extras: true) is { action: "scroll", dy: -200 }, "up in Portuguese");
        history.Completed(scroll); history.Reset();
        Check(history.Match("a bit more", "en", extras: false) == null, "reset");
    }
}
