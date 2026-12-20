using Piloto.Actions;
using Piloto.Local;
using Xunit;

namespace Piloto.Tests;

/// <summary>The local board and its input contract.</summary>
public sealed class BoardTests
{
    /// <summary>Center glyph outlines, not the nominal line height or the model's suggested origin.</summary>
    [Theory]
    [InlineData(960, 600, "Ligar gravidade")]
    [InlineData(1440, 900, "Opções")]
    [InlineData(2560, 1080, "Ação")]
    public void ButtonAlignment(int width, int height, string caption)
    {
        var size = new Size(width, height);
        InkMark[] marks = [new("fill", x: 520, y: 720, w: 180, h: 80),
            new("text", x: 532, y: 729, text: caption, size: 32),
            new("text", x: 440, y: 140, text: "Título", size: 34)];
        Interaction.Target target = new("botão", 514, 716, 192, 88);
        var preview = ButtonLabels.Layout(size, marks);
        var final = ButtonLabels.Layout(size, marks, [target]);
        Assert.Equal(preview, final);
        Assert.Same(marks[2], final[2]);
        var bounds = new InkDocument(size, [.. final]).Bounds(1);
        Assert.InRange(Math.Abs(bounds.Left + bounds.Width / 2 - width * .61f), 0, 1);
        Assert.InRange(Math.Abs(bounds.Top + bounds.Height / 2 - height * .76f), 0, 1);
        Assert.True(bounds.Width < width * .18f && bounds.Height < height * .08f);
        Assert.Equal(532, marks[1].x);
    }

    /// <summary>Validate panel-local indices and reserve each panel's input across future states.</summary>
    [Fact]
    public void IndependentPanels()
    {
        Interaction Panel(string? name, int x, int? next = null) => new(
            [new InkMark("text", x: x, y: 200, text: "Escolher")],
            [new Interaction.Target("Escolher", x, 200, 110, 80, next)], panel: name);
        static Interaction[] Parse(params Interaction[] panels) =>
            Interaction.Parse("interact:" + System.Text.Json.JsonSerializer.Serialize(panels))!;
        var a = Panel("A", 100, 1);
        var b = Panel("B", 600);
        var grouped = Interaction.Panels(Parse(a, b, Panel("A", 230)));
        Assert.Equal(2, grouped.Length);
        Assert.Equal(230, grouped[0][1].targets[0].x);
        Assert.Throws<InvalidDataException>(() => Parse(a, b));
        Assert.Throws<InvalidDataException>(() => Parse(a, b, Panel("A", 500)));
        Assert.Throws<InvalidDataException>(() => Parse(Panel(null, 200), b));
        Assert.Throws<InvalidDataException>(() => Parse(Panel(" ", 200), b));
        Assert.Throws<InvalidDataException>(() => Parse(Enumerable.Range(1, 5).Select(i => Panel($"P{i}", i * 150)).ToArray()));
    }

    /// <summary>Moving the background carries a centered caption above it and preserves other placements.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReplaceButtonFace(bool addressed)
    {
        var canvas = new Size(1400, 800);
        var face = new InkMark("fill", id: addressed ? null : "face", x: 100, y: 200, w: 200, h: 110);
        var original = ButtonLabels.Layout(canvas, [face, new("label", x: 112, y: 208, text: "Próximo")]);
        var replacement = face with { x = 600, y = 350, w = 300, h = 90, id = addressed ? "#1" : "face" };
        var updated = ButtonLabels.Compose(canvas, [.. original], [replacement], addressed);
        Assert.Equal("fill", updated[0].action);
        var bounds = new InkDocument(canvas, updated).Bounds(1);
        Assert.InRange(Math.Abs(bounds.Left + bounds.Width / 2 - 1050), 0, 1);
        Assert.InRange(Math.Abs(bounds.Top + bounds.Height / 2 - 316), 0, 1);
        Assert.Equal("Próximo", updated[1].text);
        var offset = original[1] with { x = 110 };
        Assert.Same(offset, ButtonLabels.Compose(canvas, [face, offset], [replacement], addressed)[0]);
    }

    /// <summary>Reopening a board at a different aspect ratio preserves centered captions.</summary>
    [Theory]
    [InlineData(800, 600)]
    [InlineData(2560, 1080)]
    public void RestoreButtonLayout(int width, int height)
    {
        var source = new Size(1600, 900);
        var size = new Size(width, height);
        var marks = ButtonLabels.Layout(source, [new("platter", x: 120, y: 200, w: 260, h: 140),
            new("text", x: 130, y: 210, size: 32, text: "Próxima etapa"),
            new("text", x: 140, y: 300, size: 22, text: "Conferir opções"),
            new("text", x: 760, y: 650, size: 32, text: "Nota")]);
        var archive = new InkArchive(1, "Exemplo", 0, 0, marks, source.Width, source.Height);
        var doc = new InkDocument(size, archive.ForCanvas(size));
        var bounds = RectangleF.Union(doc.Bounds(1), doc.Bounds(2));
        Assert.InRange(Math.Abs(bounds.Left + bounds.Width / 2 - width * .25f), 0, 1);
        Assert.InRange(Math.Abs(bounds.Top + bounds.Height / 2 - height * .27f), 0, 1);
        Assert.True(doc.Bounds(1).Bottom < doc.Bounds(2).Top);
        Assert.Equal(760, doc.Marks[3].x);
        Assert.Equal(marks, archive.ForCanvas(source));
        Assert.Equal(marks, (archive with { CanvasWidth = null, CanvasHeight = null }).ForCanvas(size));
    }

    /// <summary>Long names wrap within the face and the pen follows the same centered lines.</summary>
    [Theory]
    [InlineData("Escolher outro destino")]
    [InlineData("Próxima etapa\nagora")]
    [InlineData("Uma frase muito comprida que ultrapassa até mesmo três linhas de texto em um botão pequeno")]
    public void WrappedButton(string text)
    {
        var size = new Size(800, 600);
        var face = new Rectangle(400, 250, 154, 64);
        var mark = ButtonLabels.Center(new("text", x: 0, y: 0, text: text, size: 28), size, face);
        Assert.NotNull(mark.w);
        Assert.Equal(text, mark.text);
        var bounds = new InkDocument(size, [mark]).Bounds(0);
        Assert.True(face.Contains(Rectangle.Ceiling(bounds)), bounds.ToString());
        Assert.InRange(Math.Abs(bounds.Left + bounds.Width / 2 - 477), 0, 1);
        Assert.InRange(Math.Abs(bounds.Top + bounds.Height / 2 - 282), 0, 1);
        using var playback = new InkPlayback(size, [mark], 0);
        playback.At(playback.Duration * .42);
        Assert.True(face.Contains(Point.Round(playback.Tip)), playback.Tip.ToString());
    }

    /// <summary>Centering one caption must not change the next button or regular text.</summary>
    [Fact]
    public void AdjacentCaptions()
    {
        var size = new Size(1440, 900);
        InkMark label = new("text", text: "Voltar", x: 200, y: 100, size: 27);
        var first = ButtonLabels.Center(label, size, new Rectangle(80, 100, 245, 90));
        var middle = ButtonLabels.Center(label with { text = "Próxima etapa\nagora" }, size, new Rectangle(370, 100, 245, 90));
        var last = ButtonLabels.Center(label, size, new Rectangle(660, 100, 245, 90));
        var doc = new InkDocument(size, [first, middle, last, label]);
        for (int i = 0; i < 3; i++)
        {
            var bounds = doc.Bounds(i);
            Assert.InRange(Math.Abs(bounds.Left + bounds.Width / 2 - 202.5f - i * 290), 0, 1);
        }
        Assert.InRange(doc.Bounds(3).Left, 285, 295);
    }

    /// <summary>Do not move captions onto icons or collapse two lines of independent text.</summary>
    [Fact]
    public void ButtonCard()
    {
        var size = new Size(1000, 800);
        Interaction.Target card = new("Azul", 100, 100, 300, 350);
        InkMark[] marks = [new("ellipse", x: 210, y: 115, w: 80, h: 150),
            new("text", x: 140, y: 350, text: "Azul")];
        var layout = ButtonLabels.Layout(size, marks, [card]);
        var bounds = new InkDocument(size, [.. layout]).Bounds(1);
        Assert.InRange(bounds.Left + bounds.Width / 2, 249, 251);
        Assert.True(bounds.Top > 265 * .8f);
        InkMark[] rich = [.. marks, new("text", x: 120, y: 415, text: "Detalhe")];
        Assert.Equal(rich, ButtonLabels.Layout(size, rich, [card]));
    }

    /// <summary>Preserve the authored drawing order and center the visible title and subtitle as one block.</summary>
    [Theory]
    [InlineData(960, 600)]
    [InlineData(1440, 900)]
    [InlineData(2560, 1080)]
    public void CompoundButton(int width, int height)
    {
        var size = new Size(width, height);
        InkMark[] source = [new("platter", x: 300, y: 400, w: 220, h: 120),
            new("text", x: 315, y: 462, size: 18, text: "Museus e cafés"),
            new("text", x: 410, y: 410, size: 28, text: "Cidade")];
        Interaction.Target[] targets = [new("Cidade", 300, 400, 220, 120)];
        var layout = ButtonLabels.Layout(size, source, targets);
        Assert.Equal(layout, ButtonLabels.Layout(size, source));
        var doc = new InkDocument(size, [.. layout]);
        var title = doc.Bounds(2);
        var sub = doc.Bounds(1);
        Assert.True(sub.Top - title.Bottom >= 4);
        Assert.InRange(Math.Abs((title.Top + sub.Bottom) / 2 - height * .46f), 0, 1);
        foreach (var line in new[] { title, sub })
            Assert.InRange(Math.Abs(line.Left + line.Width / 2 - width * .41f), 0, 1);
        source[1] = source[1] with { y = 410 };
        Assert.Equal(source, ButtonLabels.Layout(size, source, targets));
    }

    /// <summary>Use curved hit regions only where artwork and the target agree.</summary>
    [Theory]
    [InlineData("platter")]
    [InlineData("ellipse")]
    public void ButtonContour(string action)
    {
        var size = new Size(1000, 800);
        Interaction.Target target = new("A", 200, 300, 200, 150);
        InkMark background = new(action, x: 200, y: 300, w: 200, h: 150, radius: 32);
        Interaction page = new([background], [target]);
        Assert.Null(page.Hit(new Point(201, 241), size));
        Assert.Equal(target, page.Hit(new Point(300, 300), size));
        Assert.Null(page.Hit(new Point(400, 300), size));
        var icon = page with { marks = [background with { w = 50 }] };
        Assert.Equal(target, icon.Hit(new Point(201, 241), size));
        var drag = target with { carry = ["A"] };
        Assert.Equal(drag, (page with { targets = [drag] }).Hit(new Point(201, 241), size));
    }

    /// <summary>Result labels and their hit regions stay on the selected monitor.</summary>
    [Fact]
    public void ResultLayout()
    {
        var size = new Size(2560, 1080);
        var work = new Rectangle(1600, 40, 320, 210);
        var page = InteractionResult.Layout(string.Concat(Enumerable.Repeat("👋🏽", 160)), size, work, new Point(-50, 2500));
        Assert.EndsWith("…", page.marks[^3].text);
        Assert.DoesNotContain("�", page.marks[^3].text);
        Assert.Equal(new[] { "Outra rodada", "Concluir" }, page.targets.Select(t => t.id));
        Assert.False(page.targets[0].Bounds(size).IntersectsWith(page.targets[1].Bounds(size)));
        foreach (var t in page.targets)
        {
            var face = t.Bounds(size);
            var bounds = new InkDocument(size, [.. page.marks]).Bounds(Array.FindIndex(page.marks, m => m.text == t.id));
            Assert.InRange(Math.Abs(bounds.Left + bounds.Width / 2 - face.Left - face.Width / 2f), 0, 1);
            Assert.InRange(Math.Abs(bounds.Top + bounds.Height / 2 - face.Top - face.Height / 2f), 0, 1);
        }
        Assert.All(page.targets, t => Assert.True(work.Contains(t.Bounds(size))));
        Assert.All(page.marks, m => Assert.True(work.Contains((int)(m.x!.Value * size.Width / 1000), (int)(m.y!.Value * size.Height / 1000))));
    }

    /// <summary>Small controls intercept early clicks, open artwork leaves empty space usable.</summary>
    [Fact]
    public void GuardMask()
    {
        InkMark[] marks = [new("box", x: 100, y: 100, w: 800, h: 800),
            new("box", x: 200, y: 200, w: 200, h: 100),
            new("polyline", points: [[200, 400], [200, 800], [800, 800]]),
            new("fill", x: 600, y: 200, w: 150, h: 100)];
        using var image = Piloto.Desktop.PreviewGuard.Mask(new Size(1000, 1000), marks, [new Rectangle(600, 600, 100, 100)]);
        Assert.Equal(1, image.GetPixel(100, 500).A);
        Assert.Equal(1, image.GetPixel(300, 250).A);
        Assert.Equal(1, image.GetPixel(675, 250).A);
        Assert.Equal(1, image.GetPixel(200, 550).A);
        Assert.Equal(1, image.GetPixel(650, 650).A);
        Assert.Equal(0, image.GetPixel(500, 500).A);
        Assert.Equal(0, image.GetPixel(20, 20).A);
    }

    /// <summary>Aliases are resolved against the same immutable snapshot for the whole edit.</summary>
    [Fact]
    public void AddressedDrawing()
    {
        InkMark[] marks = [new("text", id: "private-id", text: "private-text", x: 10, y: 20),
            new("box", x: 100, y: 200, w: 100, h: 100), new("ellipse", x: 400, y: 300, w: 30, h: 30)];
        string hints = InkTarget.Describe([.. marks], new Size(1000, 500), new Size(-100, 5));
        Assert.Contains("offset=-100,10", hints);
        Assert.Contains("#2 box 100,200,100,100", hints);
        Assert.DoesNotContain("private", hints);
        const string edit = """add@1.9:[{"action":"erase","id":"#2"},{"action":"text","id":"#1","x":10,"y":20,"text":"new"}]""";
        Assert.Equal(new InkTarget(1, 9), InkTarget.Parse(edit));
        var result = InkTarget.Apply(marks, InkMark.Parse(edit)!);
        Assert.Same(marks[2], result[0]);
        Assert.Equal("private-id", result[1].id);
        Assert.Equal("new", result[1].text);
        Assert.Throws<InvalidDataException>(() => InkTarget.Apply(marks, [new("erase", "#4")]));
        Assert.Throws<InvalidDataException>(() => InkTarget.Apply(marks, [new("erase", "#1"), new("erase", "#1")]));
        Assert.Throws<InvalidDataException>(() => InkMark.Parse("add@1.0:[]"));
        Assert.Throws<InvalidDataException>(() => InkMark.Parse("add@bad"));
    }

    /// <summary>Game requests route to the local board.</summary>
    [Theory]
    [InlineData("Vamos jogar um jogo da velha?")]
    [InlineData("Bora jogar jogo da velha comigo!")]
    [InlineData("Piloto, jogo da velha")]
    [InlineData("Quero jogar uma partida de jogo da velha na tela")]
    [InlineData("play tic-tac-toe")]
    public void PlayLocally(string text)
    {
        var step = new LocalCommands().Match(text, "pt", true);
        Assert.Equal("board", step?.action);
        Assert.Equal("tic_tac_toe", step?.text);
    }

    /// <summary>Each hand is fixed before the player's first choice and ignores subsequent picks.</summary>
    [Fact]
    public void HandRounds()
    {
        var round = new HandRound();
        int before = round.Agent;
        Assert.False(round.Pick(-1));
        Assert.True(round.Pick((before + 1) % 3));
        Assert.False(round.Pick(before));
        Assert.Equal(before, round.Agent);
        Assert.Equal(1, round.Outcome);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(0, HandRound.Compare(i, i));
            Assert.Equal(1, HandRound.Compare((i + 1) % 3, i));
            Assert.Equal(-1, HandRound.Compare((i + 2) % 3, i));
        }
        Assert.Equal("rock_paper_scissors", new LocalCommands().Match("Pedra, papel e tesoura!", "pt", true)?.text);
    }

    /// <summary>Reject ambiguous or invalid choices and commands queued in the same batch.</summary>
    [Fact]
    public void ChoiceValidation()
    {
        Assert.Throws<InvalidDataException>(() => ChoicePrompt.Parse("""choose:{"question":"Q","options":["Sim","sim!"]}"""));
        Assert.Throws<InvalidDataException>(() => ChoicePrompt.Parse("""choose:{"question":"Q","options":["a"]}"""));
        Assert.Throws<InvalidDataException>(() => ChoicePrompt.Parse("""choose:{"question":"Q","options":[null,"B"]}"""));
        const string choice = """choose:{"question":"Q","options":["A","B"]}""";
        Assert.Contains("B", ChoicePrompt.Parse(choice)!.Feedback(1));
        Assert.Throws<InvalidDataException>(() => StepRules.Validate(StepRules.Nodes([new Step("board", choice), new Step("wait")])));
    }

    /// <summary>Only bounded, unambiguous data is accepted. No desktop commands can run in a scene.</summary>
    [Fact]
    public void InteractionValidation()
    {
        const string target = """{"id":"A","x":0,"y":0,"w":100,"h":100,"next":0}""";
        const string scene = """interact:[{"marks":[{"action":"text","text":"A","x":5,"y":10}],"targets":[""" + target + "]}]";
        var page = Assert.Single(Interaction.Parse(scene)!);
        Assert.Equal("A", page.Hit(new Point(99, 4), new Size(1000, 1000))?.id);
        Assert.Null(page.Hit(new Point(100, 4), new Size(1000, 1000)));
        foreach (var invalid in new[] { "interact:[]", "interact:[null]", scene.Replace("next", "execute"),
            scene.Replace("next\":0", "next\":1"), scene.Replace("100", "1001"), scene.Replace("action\":\"text", "action\":\"click"),
            scene.Replace(target, target + "," + target.Replace("A", "B")) })
            Assert.Throws<InvalidDataException>(() => Interaction.Parse(invalid));
        Assert.Throws<InvalidDataException>(() => StepRules.Validate(StepRules.Nodes([new Step("board", scene), new Step("wait")])));
    }

    /// <summary>A piece moves as one group without taking the background along.</summary>
    [Fact]
    public void DragGroup()
    {
        var size = new Size(800, 400);
        InkMark[] marks = [new("box", x: 0, y: 0, w: 500, h: 500),
            new("ellipse", id: "face", x: 100, y: 100, w: 100, h: 200, fill: "#FFFFFF"),
            new("polyline", id: "line", points: [[120, 150], [180, 200]]),
            new("text", text: "B", x: 130, y: 120, size: 14)];
        var source = new Interaction.Target("A", 80, 80, 200, 300, carry: ["line", "face"]);
        var drag = InkDrag.Pick(size, marks, source)!;
        Assert.Equal(new[] { marks[0], marks[3] }, drag.Stationary);
        using var piece = drag.PaintPiece();
        Assert.Equal(255, piece.GetPixel(120 - drag.Clip.X, 80 - drag.Clip.Y).A);
        var next = drag.At(new Size(200, 20));
        Assert.Equal(350f, next[1].x);
        Assert.Equal(200f, next[2].points![0][1]);
        Assert.Same(marks[0], next[0]);
        Assert.Same(marks[3], next[3]);
        Assert.Equal(marks, drag.At(new Size(-400, -20)));
        Assert.Equal(100f, marks[1].x);
        var legacy = InkDrag.Pick(size, marks, source with { carry = null, drops = new() })!;
        Assert.Same(marks[0], Assert.Single(legacy.Stationary));
        Assert.Null(InkDrag.Pick(size, marks, source with { carry = null }));
    }

    /// <summary>Carry references cannot be ambiguous or silently ignored.</summary>
    [Fact]
    public void ValidateDrag()
    {
        const string scene = """
            interact:[{"marks":[{"id":"ball","action":"text","text":"A","x":5,"y":5}],
            "targets":[{"id":"A","x":0,"y":0,"w":100,"h":100,"carry":["ball"]},
            {"id":"B","x":100,"y":0,"w":100,"h":100}]}]
            """;
        Assert.NotNull(Interaction.Parse(scene));
        foreach (var wrong in new[] { "[]", "[null]", """["X"]""", """["ball","ball"]""" })
            Assert.Throws<InvalidDataException>(() => Interaction.Parse(scene.Replace("""["ball"]""", wrong)));
        Assert.Throws<InvalidDataException>(() => Interaction.Parse(scene.Replace(
            "\"id\":\"B\"", "\"carry\":[\"ball\"],\"id\":\"B\"")));
    }

    /// <summary>A drop can branch immediately without a model or application-specific logic.</summary>
    [Fact]
    public void DropTransitions()
    {
        const string scene = """
            interact:[{"marks":[{"action":"text","text":"A","x":5,"y":5}],
            "targets":[{"id":"A","x":0,"y":0,"w":100,"h":100,"drops":{"B":0}},
            {"id":"B","x":100,"y":0,"w":100,"h":100}]}]
            """;
        var source = Interaction.Parse(scene)![0].targets[0];
        Assert.Equal(0, source.Transition("B"));
        Assert.Null(source.Transition(null));
        Assert.Null(source.Transition("A"));
        Assert.Throws<InvalidDataException>(() => Interaction.Parse(scene.Replace("\"B\":0", "\"C\":0")));
        Assert.Throws<InvalidDataException>(() => Interaction.Parse(scene.Replace("\"B\":0", "\"B\":1")));
    }

    /// <summary>Other intents keep their original route.</summary>
    [Fact]
    public void DoesNotInterceptOtherRequests()
    {
        foreach (var text in new[] { "não quero jogar jogo da velha", "explique jogo da velha", "abra jogo da velha no navegador" })
            Assert.NotEqual("board", new LocalCommands().Match(text, "pt", true)?.action);
    }

    /// <summary>Board content cannot execute desktop actions.</summary>
    [Fact]
    public void DrawingRejectsDesktopActions()
    {
        Assert.Throws<InvalidDataException>(() => InkMark.Parse("""draw:[{"action":"click","x":15,"y":30}]"""));
        Assert.Throws<InvalidDataException>(() => InkMark.Parse("""draw:[{"action":"board","text":"draw:[]"}]"""));
        Assert.Throws<InvalidDataException>(() => InkMark.Parse("""draw:[{"action":"label","text":"a"}]"""));
        Assert.Single(InkMark.Parse("""draw:[{"action":"label","text":"a","x":25,"y":50}]""")!);
    }

    /// <summary>Occupied cells and finished games reject moves.</summary>
    [Fact]
    public void GameRejectsOccupiedCellsAndStopsAfterWinOrDraw()
    {
        var game = new TicTacToe();
        Assert.True(game.Play(0));
        Assert.True(game.Thinking);
        Assert.Equal('\0', game[4]);
        Assert.False(game.Play(1));
        Assert.True(game.Reply());
        Assert.False(game.Reply());
        Assert.Equal('O', game[4]);
        Assert.False(game.Play(4));
        Assert.True(game.Play(1));
        Assert.True(game.Reply());
        Assert.Equal('O', game[2]);
        Assert.True(game.Play(3));
        Assert.True(game.Reply());
        Assert.Equal('O', game.Result);
        Assert.False(game.Play(8));
        game = new TicTacToe();
        foreach (var i in new[] { 0, 8, 7, 2, 3 }) { Assert.True(game.Play(i)); game.Reply(); }
        Assert.Equal('=', game.Result);
    }

    /// <summary>Editing an id replaces only that mark and transparent regions stay transparent.</summary>
    [Fact]
    public void InkUpdatesAndRenders()
    {
        var marks = InkMark.Parse("""draw:[{"action":"arrow","x":800,"y":400,"x2":200,"y2":400,"id":"a"},{"action":"text","x":200,"y":200,"text":"Aqui","color":"#19ADFF"},{"action":"polyline","points":[[0,0],[100,100],[0,200]]}]""")!;
        using var image = InkMark.Render(new Size(500,500), marks);
        Assert.Equal(0, image.GetPixel(495,495).A);
        Assert.True(image.GetPixel(250,200).A > 0);
        var revised = InkMark.Update(marks, InkMark.Parse("""add:[{"action":"ellipse","x":250,"y":150,"w":300,"h":300,"id":"a"}]""")!);
        Assert.Equal(3, revised.Count);
        Assert.Equal("ellipse", revised[^1].action);
        Assert.Equal(2, InkMark.Update(revised, [new InkMark("erase", "a")]).Count);
        Assert.Throws<InvalidDataException>(() => InkMark.Parse("""draw:[{"action":"arrow","x":0,"y":0,"x2":1001,"y2":3}]"""));
    }

    /// <summary>Match the whole visible line and reject weak or duplicate readings.</summary>
    [Fact]
    public void VisualFile()
    {
        var target = Map.PointTarget("Piloto, me mostra com uma seta onde está o arquivo Relatório ponto PDF?", "pt", false);
        Assert.Equal("Relatório.PDF", target?.Label);
        var a = new Pointing.Word("Relatorio", .91, new Rectangle(12,10,64,18), false);
        var b = new Pointing.Word(".pdf", .95, new Rectangle(76,10,35,18), true);
        Assert.Equal(new Rectangle(12,10,99,18), Pointing.VisibleLabel([a,b], target!.Label));
        Assert.Null(Pointing.VisibleLabel([a,b,a,b], target.Label));
        Assert.Null(Pointing.VisibleLabel([a,b with { Confidence = .6 }], target.Label));
        Assert.Null(Pointing.VisibleLabel([a,b], "Relatório"));
        Assert.Null(Pointing.VisibleLabel([a,b], "Relatorio-pdf"));
    }

    /// <summary>Whole selection phrases, ordinals only for ordered choices, and no compound commands.</summary>
    [Fact]
    public void SpokenReplies()
    {
        string[] names = ["Tesoura", "Papel", "Pedra"];
        Assert.Equal(2, BoardReply.Match("Eu quero o botão Pedra.", names));
        Assert.Equal(-1, BoardReply.Match("Eu quero o botão Pedra.", ["Pedra", "pedra"]));
        Assert.Equal(-1, BoardReply.Match("Eu quero o botão Pedra e abra o navegador.", names));
        Assert.Equal(-1, BoardReply.Match("Eu escolho a montanha.", names));
        Assert.Null(BoardReply.Vocabulary(["!", "A", "um\ndois", new string('x', 33)]));
        Assert.Equal(BoardReply.Vocabulary(["Praia"]), BoardReply.Vocabulary([" Praia ", "praia", "a/b"]));
        Assert.Equal(0, BoardReply.Match("Eu escolho a tesoura!", names));
        Assert.Equal(1, BoardReply.Match("Minha resposta é papel.", names));
        Assert.Equal(2, BoardReply.Match("Opção número três", names, true));
        Assert.Equal(1, BoardReply.Match("A segunda opção", names, true));
        Assert.Equal(-1, BoardReply.Match("A segunda opção", names));
        Assert.Equal(-1, BoardReply.Match("Eu escolho pedra ou papel", names));
        Assert.Equal(-1, BoardReply.Match("Papel e abra o navegador", names));
        Assert.Equal(2, BoardReply.Match("Dois", ["Três","Um","Dois"], true));
        Assert.Equal(-1, BoardReply.Match("dois", ["1", "4", "9"], true));
        Assert.Equal(1, BoardReply.Match("quatro", ["1", "4", "9"], true));
        Assert.Equal("a segunda", BoardReply.InPanel("cores: a segunda", "Cores"));
        Assert.Null(BoardReply.InPanel("cores: a segunda", "Cor"));
        Assert.Null(BoardReply.InPanel("cores", "Cores"));
        Assert.Equal(4, BoardReply.Cell("Minha jogada é bê dois."));
        Assert.Equal(8, BoardReply.Cell("Eu escolho a casa C três"));
        Assert.Equal(-1, BoardReply.Cell("B dois ou A três"));
    }

    /// <summary>Visible names and positions resolve to original ids even if the model reverses its array.</summary>
    [Fact]
    public void SceneReplies()
    {
        Size size = new(1000, 800);
        Interaction.Target[] targets = [new("right", 700, 200, 200, 100),
            new("left", 100, 200, 200, 100), new("center", 400, 200, 200, 100)];
        int Pick(string text, string right = "Mar", string left = "São Paulo", string middle = "Sol")
        {
            InkMark[] marks = [new("text", text: right, x: 750, y: 230),
                new("text", text: left, x: 120, y: 230), new("text", text: middle, x: 450, y: 230)];
            return BoardReply.Scene(text, new(marks, targets), ButtonLabels.Layout(size, marks, targets), size);
        }
        Assert.Equal(1, Pick("Eu escolho São Paulo!"));
        Assert.Equal(2, Pick("A segunda opção"));
        Assert.Equal(0, Pick("Eu prefiro a da direita"));
        Assert.Equal(1, Pick("a primeira"));
        Assert.Equal(2, Pick("a do meio"));
        Assert.Equal(-1, Pick("a de baixo"));
        Assert.Equal(-1, Pick("Sol e abra o navegador"));
        Assert.Equal(-1, Pick("Sol", "Sol"));
        Assert.Equal(-1, Pick("right", left: "right"));
        Assert.Equal(0, Pick("seis", "6", "4", "3"));
        Assert.Equal(-1, Pick("dois", "6", "4", "3"));
        Assert.Equal(2, Pick("opção dois", "6", "4", "3"));
        targets[0] = targets[0] with { y = 550 };
        Assert.Equal(-1, Pick("a segunda opção"));
    }

    /// <summary>Visible Explorer names include list items. Refuse ambiguous stems.</summary>
    [Fact]
    public void PointAtFile()
    {
        var query = Map.PointTarget("Piloto, me mostra onde está o arquivo Relatorio na tela?", "pt", false)!;
        Assert.Equal("Relatorio", query.Label);
        Map.Entry[] files = [new("a", "Relatorio.pdf", "listitem", new(10, 10, 60, 15)),
            new("b", "Relatorio.txt", "listitem", new(10, 35, 60, 15))];
        var items = Map.Build("Explorer", files, new Rectangle(0,0,100,100), true);
        Assert.Null(Map.Find(items, query));
        Assert.Equal("Relatorio.pdf", Map.Find(items.Take(1), query)?.Name);
        Assert.Equal("Relatorio.txt", Map.Find(items, new Map.Query("Relatorio.txt"))?.Name);
    }

    /// <summary>Spoken Portuguese descriptions can omit accents and include a control role.</summary>
    [Fact]
    public void SpokenFileAndButton()
    {
        Map.Entry[] entries = [new("a", "Relatório.pdf", "listitem", new(10, 10, 60, 15)),
            new("b", "Salvar", "button", new(10, 35, 60, 15)), new("c", "Relatório.doc", "listitem", new(10, 60, 60, 15))];
        var items = Map.Build("Docs", entries, new Rectangle(0,0,100,100), true);
        Assert.Null(Map.Find(items, new Map.Query("relatorio")));
        Assert.Equal("Relatório.pdf", Map.Find(items, new Map.Query("relatorio.pdf"))?.Name);
        Assert.Equal("Salvar", Map.Find(items, Map.PointTarget("Aponte para o botão Salvar", "pt", false)!)?.Name);
        Assert.Null(Map.Find(items, new Map.Query("botão Relatório.pdf")));
        Assert.Equal("Relatório.pdf", Map.PointTarget("Mostra pra mim onde estava o arquivo Relatório.pdf?", "pt", false)?.Label);
        Assert.Equal("Salvar", Map.PointTarget("Aponta pra Salvar", "pt", false)?.Label);
    }

    /// <summary>A diagram background can be solid or translucent.</summary>
    [Fact]
    public void PanelsAndFills()
    {
        var marks = InkMark.Parse("""draw:[{"action":"platter","x":50,"y":50,"w":350,"h":350,"color":"#123456"},{"action":"rect","x":550,"y":550,"w":350,"h":350,"fill":"#00FF00"}]""")!;
        using var frame = InkMark.Render(new Size(200,200), marks);
        Assert.InRange((int)frame.GetPixel(50,50).A, 1, 254);
        Assert.Equal(Color.Lime.ToArgb(), frame.GetPixel(150,150).ToArgb());
        Assert.Null(Map.PointTarget("Me mostre um fluxograma", "pt", false));
    }

    /// <summary>Mouse messages preserve negative coordinates.</summary>
    [Fact]
    public void SignedCoordinatesFitInMouseMessages()
    {
        Assert.Equal(0x0002ffff, (int)WindowPointer.Pack(new Point(-1, 2)));
        Assert.Throws<PausedException>(() => WindowPointer.Pack(new Point(35000, 2)));
    }
}
