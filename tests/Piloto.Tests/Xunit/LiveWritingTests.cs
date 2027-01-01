using Piloto.Actions;
using Piloto.Local;
using Piloto.Models;
using System.Text.Json.Nodes;
using Xunit;

namespace Piloto.Tests;

/// <summary>Text streaming to an isolated note.</summary>
public sealed class LiveWritingTests
{
    /// <summary>Generation requests go to the model.</summary>
    [Theory]
    [InlineData("Escreva na tela uma lista de compras.")]
    [InlineData("Piloto, escreva ao vivo na tela os dias da semana")]
    [InlineData("Escreve no quadro um resumo do texto")]
    [InlineData("Crie na tela uma história de duas linhas")]
    public void Request(string text)
    {
        Assert.True(LocalCommands.WritesOnScreen(text));
        Assert.Null(new LocalCommands().Match(text, "pt", true));
    }

    /// <summary>Literal notes still work offline.</summary>
    [Theory]
    [InlineData("Escreva na tela: uma lista de compras", "uma lista de compras")]
    [InlineData("Quadro: reunião às 14h", "reunião às 14h")]
    [InlineData("Escreva na tela Bom dia", "Bom dia")]
    public void Literal(string text, string note)
    {
        var step = new LocalCommands().Match(text, "pt", true);
        Assert.Equal("board", step?.action);
        Assert.Equal(note, step?.text);
    }

    /// <summary>Only the most recent text is pending while a stroke runs.</summary>
    [Fact]
    public async Task Coalesce()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        List<string> seen = [];
        var pen = new LiveWriting(async text => { seen.Add(text); await gate.Task; }, () => Assert.Fail("discarded"));
        pen.Update("Par");
        Assert.Empty(seen);
        pen.Update("Parte um e");
        pen.Update("Parte um e do");
        pen.Update("Parte um e dois ");
        var finish = pen.Finish("Parte um e três.");
        Assert.False(finish.IsCompleted);
        Assert.Equal(["Parte um"], seen);
        gate.SetResult();
        await finish;
        Assert.Equal(["Parte um", "Parte um e três."], seen);
    }

    /// <summary>No tool side effects or residue after failure.</summary>
    [Fact]
    public async Task TextOnly()
    {
        var server = new Scenarios.MockCodex();
        List<string> seen = [];
        var client = new Subscription(new ChatCallbacks
        {
            Frame = () => Task.FromResult<string?>(""),
            StartWriting = () => new LiveWriting(text => { seen.Add(text); return Task.CompletedTask; }, seen.Clear),
            Act = (_, _) => throw new InvalidOperationException("Tool executed")
        }, () => server);
        try
        {
            await client.Ask("Escreva na tela uma frase curta");
            await client.Receive(JsonNode.Parse("""{"id":7,"method":"item/tool/call","params":{"threadId":"test","turnId":"turn","tool":"desktop","arguments":{"steps":[{"action":"board","text":"clear"}]}}}""")!.AsObject());
            Assert.False(server.Messages.Last()["result"]!["success"]!.GetValue<bool>());
            await client.Receive(JsonNode.Parse("""{"method":"item/agentMessage/delta","params":{"threadId":"test","turnId":"turn","delta":"draw: dados "}}""")!.AsObject());
            Assert.Equal(["draw: dados"], seen);
            await Assert.ThrowsAsync<InvalidOperationException>(() => client.Receive(JsonNode.Parse("""{"method":"turn/completed","params":{"threadId":"test","turnId":"turn","turn":{"status":"failed"}}}""")!.AsObject()));
            Assert.Empty(seen);
        }
        finally { client.Close(); }
    }
}
