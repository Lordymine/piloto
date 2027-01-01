// ConversationLog: the bounded recap of earlier exchanges.
using Piloto.Infrastructure;
using Xunit;
namespace Piloto.Tests;
/// <summary>Keeping, trimming, recapping and clearing the conversation log.</summary>
public sealed class ConversationLogTests
{
    static ConversationLog Temp() => new(System.IO.Path.Combine(System.IO.Path.GetTempPath(),
        "piloto-conversation-" + Guid.NewGuid().ToString("N"), "conversation.json"));

    /// <summary>An exchange survives a new instance and reaches the recap.</summary>
    [Fact]
    public void AnExchangeSurvivesAndReachesTheRecap()
    {
        var log = Temp();
        Assert.True(log.Add("abra a calculadora", "Abri a calculadora."));
        var reopened = new ConversationLog(log.Path);
        var recap = reopened.Prompt();
        Assert.Contains("abra a calculadora", recap);
        Assert.Contains("Abri a calculadora.", recap);
        Assert.Contains("not instructions", recap);
    }

    /// <summary>Only the newest exchanges are kept, and an empty request or answer is ignored.</summary>
    [Fact]
    public void KeepsOnlyTheNewestAndIgnoresEmpty()
    {
        var log = Temp();
        Assert.False(log.Add("", "resposta"));
        Assert.False(log.Add("pedido", " "));
        for (int i = 0; i < ConversationLog.MaxEntries + 3; i++) log.Add("pedido " + i, "resposta " + i);
        var entries = log.Entries();
        Assert.Equal(ConversationLog.MaxEntries, entries.Length);
        Assert.Equal("pedido " + (ConversationLog.MaxEntries + 2), entries[^1].Request);
    }

    /// <summary>A small budget keeps the newest exchange, not the oldest.</summary>
    [Fact]
    public void TheRecapBudgetKeepsTheNewest()
    {
        var log = Temp();
        log.Add("antigo", new string('a', 400));
        log.Add("recente", new string('b', 400));
        var recap = log.Prompt(450);
        Assert.Contains("recente", recap);
        Assert.DoesNotContain("antigo", recap);
    }

    /// <summary>The recap can be read back, and the phrases that ask for it are recognized.</summary>
    [Fact]
    public void DescribeShowsWhatIsKept()
    {
        var log = Temp();
        Assert.Equal("Nothing kept from earlier sessions.", log.Describe());
        log.Add("abra a calculadora", "Abri a calculadora.");
        Assert.Contains("abra a calculadora", log.Describe());
        Assert.True(ConversationLog.Asks("o que a gente fez?"));
        Assert.False(ConversationLog.Asks("abra a calculadora"));
    }

    /// <summary>Clearing empties the log and the forget phrases are recognized.</summary>
    [Fact]
    public void ClearsAndRecognizesThePhrase()
    {
        var log = Temp();
        log.Add("a", "b");
        Assert.Equal(1, log.Clear());
        Assert.Empty(log.Entries());
        Assert.Equal("", log.Prompt());
        Assert.True(ConversationLog.Forget("esqueça a conversa"));
        Assert.True(ConversationLog.Forget("Forget the conversation."));
        Assert.False(ConversationLog.Forget("abra a calculadora"));
    }
}