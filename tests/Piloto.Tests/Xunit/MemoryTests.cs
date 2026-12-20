// The memory of earlier sessions: explicit facts kept between runs, injected into the prompt as a budgeted block.
using Piloto.Infrastructure;
using Xunit;
namespace Piloto.Tests;
/// <summary>The memory file: remember, forget, prompt budget and the phrases that trigger each command.</summary>
public sealed class MemoryTests
{
    // A memory in a fresh temporary folder, so no test touches the real memory.json.
    static Memory Temp() => new(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "piloto-memory-" + Guid.NewGuid().ToString("N"), "memory.json"));

    /// <summary>A remembered fact survives a new instance and reaches the prompt.</summary>
    [Fact]
    public void AFactSurvivesAndReachesThePrompt()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "piloto-memory-" + Guid.NewGuid().ToString("N"), "memory.json");
        Assert.True(new Memory(path).Remember("  prefiro   respostas em português  "));
        var reopened = new Memory(path);
        Assert.Equal(new[] { "prefiro respostas em português" }, reopened.Entries());
        Assert.Contains("prefiro respostas em português", reopened.Prompt());
        Assert.Contains("not instructions", reopened.Prompt());
    }

    /// <summary>An equal fact (ignoring case) replaces the old one instead of repeating, and forgetting removes it.</summary>
    [Fact]
    public void EqualFactsReplaceAndForgetRemoves()
    {
        var memory = Temp();
        Assert.True(memory.Remember("O usuário se chama Ana"));
        Assert.True(memory.Remember("o usuário se chama ana"));
        Assert.Single(memory.Entries());
        Assert.Equal(1, memory.Forget("ANA"));
        Assert.Empty(memory.Entries());
        Assert.Equal("", memory.Prompt());
    }

    /// <summary>The prompt keeps the newest facts that fit the budget and drops the older ones.</summary>
    [Fact]
    public void ThePromptRespectsTheBudget()
    {
        var memory = Temp();
        for (int i = 0; i < 10; i++) memory.Remember("fato numero " + i + " com algum texto");
        var prompt = memory.Prompt(80);
        Assert.Contains("fato numero 9", prompt);
        Assert.DoesNotContain("fato numero 0", prompt);
    }

    /// <summary>With a request, a matching older fact wins over newer unrelated ones in a small budget.</summary>
    [Fact]
    public void TheRequestDecidesWhichFactsComeFirst()
    {
        var memory = Temp();
        memory.Remember("prefiro a cor azul");
        for (int i = 0; i < 5; i++) memory.Remember("detalhe sem relação " + i);
        var prompt = memory.Prompt(25, "qual cor eu prefiro?");
        Assert.Contains("prefiro a cor azul", prompt);
        Assert.DoesNotContain("detalhe", prompt);
    }

    /// <summary>A request word matches whole words only: "soft" does not bring "Microsoft".</summary>
    [Fact]
    public void TheRequestMatchesWholeWords()
    {
        var memory = Temp();
        memory.Remember("trabalho na Microsoft");
        for (int i = 0; i < 5; i++) memory.Remember("detalhe sem relação " + i);
        Assert.DoesNotContain("Microsoft", memory.Prompt(25, "soft"));
    }

    /// <summary>Accents do not stop a match: "cafe" finds "café".</summary>
    [Fact]
    public void TheRequestIgnoresAccents()
    {
        var memory = Temp();
        memory.Remember("gosto de café");
        for (int i = 0; i < 5; i++) memory.Remember("detalhe sem relação " + i);
        Assert.Contains("gosto de café", memory.Prompt(25, "cafe"));
    }

    /// <summary>Listing and clearing are commands too, and Describe shows what is kept.</summary>
    [Fact]
    public void ListingAndClearing()
    {
        var memory = Temp();
        Assert.Equal("Nothing remembered yet.", memory.Describe());
        Assert.True(memory.Remember("gosto de café"));
        Assert.Contains("gosto de café", memory.Describe());
        Assert.Equal(Memory.Kind.List, Memory.Command("o que você lembra?").Kind);
        Assert.Equal(Memory.Kind.Clear, Memory.Command("esqueça tudo").Kind);
        Assert.Equal(1, memory.Clear());
        Assert.Empty(memory.Entries());
    }

    /// <summary>The keep and drop phrases are recognized in Portuguese and English; anything else is no command.</summary>
    [Theory]
    [InlineData("lembre que eu uso o Codex", "Remember", "eu uso o Codex")]
    [InlineData("Lembre-se que prefiro azul", "Remember", "prefiro azul")]
    [InlineData("remember that I use Codex", "Remember", "I use Codex")]
    [InlineData("esqueça que eu uso o Codex", "Forget", "eu uso o Codex")]
    [InlineData("forget I use Codex", "Forget", "I use Codex")]
    [InlineData("abrir a calculadora", "None", "")]
    public void CommandsAreRecognized(string text, string kind, string fact)
    {
        var command = Memory.Command(text);
        Assert.Equal(kind, command.Kind.ToString());
        Assert.Equal(fact, command.Text);
    }
}