using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Infrastructure;
namespace Piloto.Tests;
/// <summary>
/// The command examples of each language (tests/fixtures/language-examples.json): the language is supported, the
/// <c>label</c> example becomes the label action and, in the languages with local phrases, some example becomes a scroll.
/// </summary>
internal static partial class Scenarios
{
    static void LanguageIndex()
    {
        var languages = JsonNode.Parse(File.ReadAllText("tests/fixtures/language-examples.json"))!.AsArray();
        Check(languages.Count > 0, "language examples");
        foreach (var language in languages)
        {
            var id = (string)language!["id"]!;
            var examples = language["examples"]!.AsArray().Select(e => (string)e!).ToArray();
            Check(Languages.Code(id) == id, "supported " + id);
            Check(StepRules.Local((string)language["label"]!, id)?.action == "label", "label example " + id);
            if (Languages.Phrases().Any(p => p.Id == id))
                Check(examples.Any(e => StepRules.Local(e, id)?.action == "scroll"), "scroll example " + id);
        }
    }
}
