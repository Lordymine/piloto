using Piloto.Actions;
using Piloto.Local;
using Piloto.Models;
using System.Text.Json.Nodes;
using Xunit;

namespace Piloto.Tests;

/// <summary>Streaming is restricted to a new declarative drawing with complete shapes.</summary>
public sealed class LiveDrawingTests
{
    const string Line = """{"action":"line","x":100,"y":200,"x2":500,"y2":600}""";
    const string Label = """{"action":"text","x":110,"y":200,"text":"A } \" { árvore 🌳"}""";

    /// <summary>A model-chosen follow-up stays declarative even without a delta stream.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FollowUp(bool valid)
    {
        var server = new Scenarios.MockCodex();
        int boards = 0, captures = 0, previews = 0;
        const string page = """[{"marks":[{"action":"text","text":"A","x":150,"y":200}],"targets":[{"id":"A","x":150,"y":200,"w":80,"h":50}]}]""";
        var client = new Subscription(new ChatCallbacks
        {
            Frame = () => { captures++; return Task.FromResult<string?>(""); },
            StartInteraction = () => new LiveDrawing(_ => { previews++; return Task.CompletedTask; }, () => { }, true),
            Act = (steps, _) =>
            {
                Assert.Equal("interact:" + page, Assert.Single(steps).text);
                boards++;
                return Task.FromResult("A");
            }
        }, () => server);
        Task Send(string method, JsonObject args)
        {
            args["threadId"] = "test";
            args["turnId"] = "turn";
            return client.Receive(new JsonObject { ["method"] = method, ["params"] = args });
        }
        Task Full(string text) => Send("item/completed", new JsonObject
            { ["item"] = new JsonObject { ["type"] = "agentMessage", ["text"] = text } });
        Task End() => Send("turn/completed", new JsonObject { ["turn"] = new JsonObject { ["status"] = "completed" } });
        try
        {
            await client.Ask("Crie um desafio interativo na tela");
            await Full(page);
            await End();
            await client.Receive(JsonNode.Parse("""{"id":7,"method":"item/tool/call","params":{"threadId":"test","turnId":"turn","tool":"desktop","arguments":{"steps":[{"action":"board","text":"clear"}]}}}""")!.AsObject());
            Assert.False(server.Messages.Last()["result"]!["success"]!.GetValue<bool>());
            await Full(valid ? page : """[{"action":"click","x":200,"y":200}]""");
            if (valid) await End();
            else await Assert.ThrowsAsync<InvalidDataException>(End);
            Assert.Equal(valid ? 2 : 1, boards);
            Assert.Equal(boards, previews);
            Assert.Equal(1, captures);
        }
        finally { client.Close(); }
    }

    /// <summary>Changing the prompt does not clear a grid while the next option labels arrive.</summary>
    [Fact]
    public void PendingBoard()
    {
        InkMark title = new("text", text: "Praia", x: 50, y: 50);
        InkMark box = new("box", x: 20, y: 120, w: 140, h: 80);
        InkMark grid = new("line", id: "grid", x: 10, y: 110, x2: 190, y2: 110);
        InkMark[] prior = [title, title with { text = "Destino" }, box, title, grid];
        var next = Piloto.Desktop.InteractionBoard.PreviewArtwork([title], prior);
        Assert.Equal([title, box, grid], next);
        var subtitle = title with { text = "Passeio" };
        Assert.Equal([title, subtitle, box, grid], Piloto.Desktop.InteractionBoard.PreviewArtwork([title, subtitle], prior));
        var update = Piloto.Desktop.InteractionBoard.PreviewArtwork([title, box], prior);
        Assert.Equal(next, update);
        var moved = grid with { x = 40 };
        Assert.Equal([title, moved], Piloto.Desktop.InteractionBoard.PreviewArtwork([title, moved], next));
    }

    /// <summary>Only the latest 32 moves travel with a choice. Truncating history never loses points.</summary>
    [Fact]
    public void RoundProgress()
    {
        var progress = new InteractionProgress();
        for (int i = 1; i <= 50; ++i) progress.Record($"move{i}", i % 2 == 0 ? -1 : 2);
        Assert.Equal(32, progress.History.Length);
        Assert.Equal("move19", progress.History[0]);
        Assert.Equal("move50", progress.History[^1]);
        Assert.True(progress.Scored);
        Assert.Equal(25, progress.Score);
        InkMark[] template = [new("text", text: "{turn} / {score}")];
        Assert.Equal("51 / 25", progress.Format(template)[0].text);
        Assert.Equal("1 / 0", new InteractionProgress().Format(template)[0].text);
    }

    /// <summary>Natural overlay requests work without a special live keyword.</summary>
    [Theory]
    [InlineData("Piloto, pode desenhar uma ponte na minha tela?", true, false)]
    [InlineData("Por favor, desenhe sobre a tela um fluxograma", true, false)]
    [InlineData("Quero que você crie um menu clicável na tela", false, true)]
    [InlineData("Crie um jogo interativo na tela. Depois do terceiro clique encerre.", false, true)]
    [InlineData("Crie um quiz na tela e em seguida envie o resultado", false, false)]
    [InlineData("Crie uma animação de um avião na tela", false, true)]
    [InlineData("Anime na minha tela um sol", false, true)]
    [InlineData("Desenhe na tela uma bola quicando", true, true)]
    [InlineData("Crie uma animação no PowerPoint", false, false)]
    [InlineData("Escreva na tela com fundo azul um lembrete", true, false)]
    [InlineData("Escreva na tela do Word com fundo azul", false, false)]
    [InlineData("Monte no quadro um desafio com botões", false, true)]
    [InlineData("Desenhe na tela uma seta para o arquivo", false, false)]
    [InlineData("Desenhe na tela do Paint um coelho", false, false)]
    [InlineData("Desenhe na tela uma caixa e depois abra o navegador", false, false)]
    [InlineData("Desenhe no quadro anterior um sol", false, false)]
    [InlineData("Crie um jogo no navegador", false, false)]
    [InlineData("Vamos jogar forca?", false, true)]
    [InlineData("Piloto, bora brincar de adivinhar o animal?", false, true)]
    [InlineData("Que tal uma partida de batalha naval?", false, true)]
    [InlineData("Quero jogar um quiz de capitais com você", false, true)]
    [InlineData("Invente um jogo pra gente jogar", false, true)]
    [InlineData("Vamos jogar fora os papéis velhos", false, false)]
    [InlineData("Vamos jogar um quiz no navegador", false, false)]
    [InlineData("Vamos jogar no site que já está aberto", false, false)]
    [InlineData("Vamos jogar só por voz", false, false)]
    [InlineData("Vamos jogar, abra a Steam", false, false)]
    [InlineData("Vamos jogar e depois envie o resultado", false, false)]
    [InlineData("Vamos jogar em tempo real", false, true)]
    [InlineData("Crie uma contagem regressiva na tela", false, true)]
    [InlineData("Monte um temporizador no quadro", false, true)]
    [InlineData("Crie uma contagem regressiva no PowerPoint", false, false)]
    public void OverlayIntent(string request, bool drawing, bool interactive)
    {
        Assert.Equal(drawing, LocalCommands.DrawsLive(request));
        Assert.Equal(interactive, LocalCommands.InteractsLive(request));
    }

    /// <summary>Explicit pen requests remain available.</summary>
    [Fact]
    public void Intent()
    {
        Assert.True(LocalCommands.DrawsLive("Piloto, desenhe ao vivo uma árvore"));
        Assert.True(LocalCommands.DrawsLive("Desenha na tela em tempo real um farol."));
        Assert.False(LocalCommands.DrawsLive("Crie um jogo da velha na tela"));
        Assert.False(LocalCommands.DrawsLive("Pesquise como desenhar ao vivo"));
    }

    /// <summary>Only completed marks in the opening frame are eligible for speculative painting.</summary>
    [Fact]
    public async Task PreviewOnly()
    {
        Assert.True(LocalCommands.InteractsLive("Crie ao vivo um quiz interativo"));
        Assert.True(LocalCommands.InteractsLive("Desenhe na tela em tempo real três botões"));
        Assert.False(LocalCommands.InteractsLive("Desenhe ao vivo um farol"));
        var batches = new List<InkMark[]>();
        var pen = new LiveDrawing(m => { batches.Add(m); return Task.CompletedTask; }, () => Assert.Fail("discard"), true);
        string page = """{"targets":[{"id":"Clique","x":100,"y":200,"w":100,"h":100,"next":1}],"marks":[""" + Line + "]}";
        string end = """{"marks":[""" + Label + """],"targets":[{"id":"Fim","x":100,"y":200,"w":100,"h":100}]}""";
        string command = "[" + page + "," + end + "]";
        for (int i = 1; i <= command.Length; i++) pen.Update(command[..i]);
        Assert.Null(pen.Scene);
        Assert.Equal("line", Assert.Single(Assert.Single(batches)).action);
        await pen.Finish(command);
        Assert.Equal("board", pen.Scene?.action);
        Assert.Equal(2, Interaction.Parse(pen.Scene!.text!)!.Length);
        Assert.Single(batches);
    }

    /// <summary>Wait for the width of a button caption while drawing its background immediately.</summary>
    [Fact]
    public async Task StableButton()
    {
        var batches = new List<InkMark[]>();
        var pen = new LiveDrawing(m => { batches.Add(m); return Task.CompletedTask; }, () => Assert.Fail("discard"), true);
        var prefix = """[{"marks":[{"action":"platter","x":500,"y":150,"w":280,"h":80},{"action":"text","x":510,"y":160,"text":"Escolher outra """;
        pen.Update(prefix);
        Assert.Equal("platter", Assert.Single(Assert.Single(batches)).action);
        await pen.Finish(prefix + """cor"}],"targets":[{"id":"Cor","x":500,"y":150,"w":280,"h":80}]}]""");
        Assert.Equal("Escolher outra cor", batches[^1][1].text);
    }

    /// <summary>A chunk boundary between two button captions cannot move the title mid-stroke.</summary>
    [Fact]
    public async Task PairedButtonLabels()
    {
        var batches = new List<InkMark[]>();
        var pen = new LiveDrawing(m => { batches.Add(m); return Task.CompletedTask; }, () => Assert.Fail("discard"), true);
        var prefix = """[{"marks":[{"action":"fill","x":100,"y":310,"w":220,"h":115},""";
        var title = prefix + """{"action":"text","text":"Serra","x":130,"y":320},""";
        var pair = title + """{"action":"text","text":"Trilhas","x":140,"y":380}]""";
        pen.Update(prefix);
        pen.Update(title);
        Assert.Single(Assert.Single(batches));
        pen.Update(pair);
        Assert.Equal(3, batches[^1].Length);
        await pen.Finish(pair + ""","targets":[{"id":"Serra","x":100,"y":310,"w":220,"h":115}]}]""");
        Assert.Equal(2, batches.Count);
    }

    /// <summary>A bad transition never activates a preview.</summary>
    [Fact]
    public async Task RejectBadInteraction()
    {
        bool removed = false;
        var pen = new LiveDrawing(_ => Task.CompletedTask, () => removed = true, true);
        var text = """[{"marks":[""" + Line + """],"targets":[{"id":"A","x":50,"y":50,"w":80,"h":80,"next":9}]}]""";
        pen.Update(text);
        Assert.Equal(1, pen.Count);
        await Assert.ThrowsAsync<InvalidDataException>(() => pen.Finish(text));
        Assert.True(removed);
        Assert.Null(pen.Scene);
    }

    /// <summary>Every character is a separate delta, including braces in strings and split surrogate pairs.</summary>
    [Fact]
    public async Task PartialObjects()
    {
        List<InkMark[]> seen = [];
        var pen = new LiveDrawing(marks => { seen.Add(marks); return Task.CompletedTask; }, () => Assert.Fail("discard"));
        string input = $"[{Line},{Label}]";
        for (int i = 1; i < input.Length; i++)
        {
            pen.Update(input[..i]);
            if (i < Line.Length + 1) Assert.Empty(seen);
            else if (seen.Count > 1)
            {
                Assert.Equal(2, seen[^1].Length);
                Assert.StartsWith(seen[^1][1].text!, "A } \" { árvore 🌳");
            }
        }
        await pen.Finish(input);
        Assert.True(seen.Count > 2);
        Assert.Equal("A } \" { árvore 🌳", seen.Last()[1].text);
    }

    /// <summary>Split unicode escapes and embedded punctuation never become controls.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CaptionStream(bool interactive)
    {
        List<InkMark[]> seen = [];
        var pen = new LiveDrawing(m => { seen.Add(m); return Task.CompletedTask; }, () => Assert.Fail("discard"), interactive);
        var prefix = (interactive ? """[{"marks":""" : "") +
            """[{"action":"text","x":100,"y":150,"size":30,"text": "Ol\u00e1 \"lua\" \uD83C""";
        pen.Update(prefix);
        Assert.Equal("Olá \"lua\"", Assert.Single(Assert.Single(seen)).text);
        pen.Update(prefix + @"\uDF19 e");
        Assert.Equal("Olá \"lua\" 🌙", seen[^1][0].text);
        Assert.Null(pen.Scene);
        await pen.Finish(prefix + """\uDF19 e sol"}]""" + (interactive ?
            ""","targets":[{"id":"OK","x":50,"y":150,"w":200,"h":60}]}]""" : ""));
        Assert.Equal("Olá \"lua\" 🌙 e sol", seen[^1][0].text);
        Assert.Equal(interactive, pen.Scene != null);
    }

    /// <summary>Coordinates and complete data are mandatory, even after partial display.</summary>
    [Fact]
    public async Task AbandonedCaption()
    {
        bool removed = false;
        var pen = new LiveDrawing(_ => Task.CompletedTask, () => removed = true);
        pen.Update("""[{"action":"text","text":"sem posição agora """);
        Assert.Equal(0, pen.Count);
        var first = """[{"action":"text","x":50,"y":40,"text":"Com posição na tela """;
        pen.Update(first);
        Assert.Equal(1, pen.Count);
        await Assert.ThrowsAsync<InvalidDataException>(() => pen.Finish(first));
        Assert.True(removed);
    }

    /// <summary>Long strokes are visible before the closing brace, including inside interactive scenes.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StrokeInFlight(bool interactive)
    {
        List<InkMark[]> seen = [];
        var pen = new LiveDrawing(m => { seen.Add(m); return Task.CompletedTask; }, () => Assert.Fail("discard"), interactive);
        var prefix = (interactive ? """[{"marks":""" : "") + "[" + Line + """,{"action":"polyline","color":"#44FF55","points":[[100,100],""";
        pen.Update(prefix);
        Assert.Single(Assert.Single(seen));
        pen.Update(prefix + "[500,100],[600,");
        Assert.Equal(2, seen.Count);
        Assert.Equal(2, seen[^1][1].points!.Length);
        Assert.Null(pen.Scene);
        var final = prefix + "[500,100],[600,500]]}]" + (interactive ?
            ""","targets":[{"id":"OK","x":450,"y":100,"w":150,"h":50}]}]""" : "");
        await pen.Finish(final);
        Assert.Equal(3, seen.Count);
        using var play = new InkPlayback(new Size(1000, 500), seen[^1], 0, previous: seen[^2]);
        var first = play.At(0);
        Assert.Equal(new PointF(500, 50), play.Tip);
        Assert.True(first.GetPixel(200, 50).A > 0);
        Assert.Equal(0, first.GetPixel(600, 250).A);
        Assert.True(play.At(play.Duration).GetPixel(600, 250).A > 0);
    }

    /// <summary>Only the newest authoritative scene is queued behind the active stroke.</summary>
    [Fact]
    public async Task FinalCorrection()
    {
        List<InkMark[]> seen = [];
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pen = new LiveDrawing(async marks => { seen.Add(marks); await gate.Task; }, () => Assert.Fail("discard"));
        pen.Update($"[{Line},");
        pen.Update($"[{Line},{Label},");
        var final = pen.Finish($"[{Label}]");
        Assert.Single(seen);
        gate.SetResult();
        await final;
        Assert.Equal(2, seen.Count);
        Assert.Equal("text", Assert.Single(seen.Last()).action);
    }

    /// <summary>Unfinished, malformed, excessive or non-drawing instructions revoke the preview.</summary>
    [Theory]
    [InlineData(",")]
    [InlineData(",{\"action\":\"erase\",\"id\":\"old\"}]")]
    [InlineData(",{\"action\":\"click\",\"x\":1,\"y\":1}]")]
    [InlineData(",{\"action\":\"text\",\"x\":1001,\"y\":1,\"text\":\"X\"}]")]
    [InlineData("] trailing")]
    public async Task Revoke(string tail)
    {
        int discard = 0, rendered = 0;
        var pen = new LiveDrawing(_ => { rendered++; return Task.CompletedTask; }, () => discard++);
        pen.Update($"[{Line},");
        await Assert.ThrowsAsync<InvalidDataException>(() => pen.Finish("[" + Line + tail));
        pen.Update($"[{Label}]");
        Assert.Equal(1, rendered);
        Assert.Equal(1, discard);
    }
}
