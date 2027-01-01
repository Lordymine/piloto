using System.Text.Json.Nodes;
using Piloto.Models;
using Piloto.Actions;

namespace Piloto.DesktopTests;

partial class TestPilot
{
    internal void TestWriting()
    {
        var server = new CountingCodex();
        Subscription? bot = null;
        LiveFactory = cb =>
        {
            cb.Frame = () => Task.FromResult<string?>("data:image/jpeg;base64,AA==");
            cb.Observe = null;
            cb.Arm = () => { };
            return bot = new Subscription(cb, () => server);
        };
        Context.Config["provider"] = "chatgpt";
        liveProvider = "chatgpt";
        Shown += async (_, _) =>
        {
            try
            {
                await Task.Delay(120);
                Acts.ApplyPointerMode("independent");
                async Task Begin()
                {
                    input.Text = "Escreva na tela uma lista de três cores";
                    await Work(false);
                    if (bot == null || server.TurnId == "turn") throw new TestFailureException("missing writing turn");
                }
                Task Event(string method, JsonObject data, string? turn = null)
                {
                    data["threadId"] = server.Thread;
                    data["turnId"] = turn ?? server.TurnId;
                    return bot!.Receive(new JsonObject { ["method"] = method, ["params"] = data });
                }
                Task Delta(string delta, string? turn = null) =>
                    Event("item/agentMessage/delta", new JsonObject { ["delta"] = delta }, turn);
                Task End() => Event("turn/completed", new JsonObject { ["turn"] = new JsonObject { ["status"] = "completed" } });
                static FloatingBoard? Board() => Application.OpenForms.OfType<FloatingBoard>().SingleOrDefault();
                await Begin();
                await Delta("Azul e ");
                await Task.Delay(140);
                var board = Board() ?? throw new TestFailureException("missing pen");
                if (!board.Visible || board.InkFrames < 2) throw new TestFailureException("missing stream");
                var close = board.Dismiss!;
                var at = WindowPointer.Pack(new Point(close.Width / 2, close.Height / 2));
                SendMessage(close.Handle, 0x201, 1, at);
                SendMessage(close.Handle, 0x202, 0, at);
                await Delta("verde e vermelho");
                await End();
                if (Board() != null || !board.IsDisposed) throw new TestFailureException("reopened after X");
                await Begin();
                await Delta("Laranja e ");
                var old = server.TurnId;
                await Begin();
                await Delta("atrasada ", old);
                if (Board() != null) throw new TestFailureException("stale overlay");
                await Delta("Verde, ");
                await Delta("branco e azul");
                await End();
                var done = Board() ?? throw new TestFailureException("missing final");
                if (done.Archive("Teste").Marks.Single().text != "Verde, branco e azul" || done.Busy)
                    throw new TestFailureException("wrong final text");
                done.Dispose();
                await Begin();
                await Delta("Violeta e ");
                if (Board() == null || escapeHook == null) throw new TestFailureException("missing cancel target");
                SendMessage(escapeHook.Handle, 0x0312, 0x1B1B, 0);
                await Task.Delay(100);
                await Delta("amarelo ");
                if (Board() != null) throw new TestFailureException("reopened after Esc");
                Console.WriteLine("OK writing from bar, X, replacement, final and Esc");
                async Task Draw()
                {
                    input.Text = "Desenhe na minha tela uma árvore e uma legenda";
                    await Work(false);
                    await Delta("""[{"action":"arrow","x":620,"y":340,"x2":850,"y2":600},{"action":"text","text":"Al""");
                    await Task.Delay(150);
                }
                const string suffix = """vo","x":820,"y":640}]""";
                await Draw();
                var preview = Board() ?? throw new TestFailureException("missing drawing");
                if (preview.InkFrames < 2 || !preview.Streaming) throw new TestFailureException("missing preview frames");
                await Delta(suffix);
                await End();
                if (preview.Busy || preview.Archive("Teste").Marks is not [{ action: "arrow" }, { text: "Alvo" }])
                    throw new TestFailureException("wrong shape count or final label");
                await Draw();
                var newer = Application.OpenForms.OfType<FloatingBoard>().Single(b => b != preview);
                var x = newer.Dismiss!;
                SendMessage(x.Handle, 0x201, 1, at);
                SendMessage(x.Handle, 0x202, 0, at);
                await Delta(suffix);
                await End();
                if (!newer.IsDisposed || Board() != preview || preview.IsDisposed)
                    throw new TestFailureException("drawing reappeared or earlier board affected");
                preview.Dispose();
                Console.WriteLine("OK streamed shapes before completion, correction and X");
                input.Text = "Desenhe na tela duas setas independentes";
                await Work(false);
                await Delta("""[{"action":"arrow","group":"a","x":120,"y":340,"x2":260,"y2":600},{"action":"text","group":"a","x":120,"y":630,"text":"Aqui"},{"action":"arrow","group":"b","x":610,"y":340,"x2":760,"y2":600}]""");
                await End();
                var grouped = Board()!;
                static AnnotationClose[] Handles() => Application.OpenForms.OfType<AnnotationClose>().Where(h => h.Visible).OrderBy(h => h.Left).ToArray();
                if (Handles().Length != 2 || grouped.Busy) throw new TestFailureException("missing two handles");
                var left = Handles()[0];
                var before = grouped.Target;
                SendMessage(left.Handle, 0x201, 1, at);
                SendMessage(left.Handle, 0x200, 1, WindowPointer.Pack(new Point(54,14)));
                SendMessage(left.Handle, 0x202, 0, at);
                if (grouped.Target == before || grouped.Marks is not [{ x: > 120 }, { x: > 120 }, { x: 610 }])
                    throw new TestFailureException("group drag");
                var savedArrows = grouped.Archive("Setas");
                grouped.Dispose();
                using var implicitBoard = new FloatingBoard(Screen.PrimaryScreen!.Bounds, false);
                implicitBoard.Display("""draw:[{"action":"ellipse","x":100,"y":100,"w":180,"h":220},{"action":"text","x":120,"y":360,"text":"Lua"},{"action":"ellipse","x":710,"y":100,"w":180,"h":220}]""");
                if (Handles().Length != 2) throw new TestFailureException("missing inferred regions");
                void ChangeGroups(string command, int expected)
                {
                    var button = Handles()[0];
                    SendMessage(button.Handle, 0x204, 2, at);
                    SendMessage(button.Handle, 0x205, 0, at);
                    var editor = implicitBoard.Editor ?? throw new TestFailureException("group editor not opened");
                    editor.Document.Select(0, true);
                    editor.Document.Select(1, true);
                    var menu = editor.ContextMenuStrip!;
                    menu.Show(editor, editor.Work.Location);
                    var background = menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Fundo do texto selecionado");
                    background.DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Text == "Escuro").PerformClick();
                    if (editor.Document.Marks[0].Backed || editor.Document.Marks[1].backing != "#151A21")
                        throw new TestFailureException("failed to apply label background");
                    menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == command).PerformClick();
                    menu.Close();
                    implicitBoard.EndEditing();
                    if (Handles().Length != expected) throw new TestFailureException("group editor " + command);
                }
                ChangeGroups("Um X por objeto selecionado", 3);
                ChangeGroups("Um X para a seleção", 2);
                var inferred = Handles()[0];
                SendMessage(inferred.Handle, 0x201, 1, at);
                SendMessage(inferred.Handle, 0x202, 0, at);
                if (implicitBoard.Marks is not [{ x: 710 }] || Handles().Length != 1)
                    throw new TestFailureException("wrong inferred region closed");
                implicitBoard.Dispose();
                Console.WriteLine("OK automatic close regions");
                using var reopened = new FloatingBoard(Screen.PrimaryScreen!.Bounds, false);
                reopened.LoadArchive(savedArrows);
                if (Handles().Length != 2) throw new TestFailureException("missing restored handles");
                left = Handles()[0];
                SendMessage(left.Handle, 0x201, 1, at);
                SendMessage(left.Handle, 0x202, 0, at);
                if (reopened.Marks is not [{ group: "b" }] || Handles().Length != 1)
                    throw new TestFailureException("group close");
                var remaining = Handles()[0];
                SendMessage(remaining.Handle, 0x201, 1, at);
                SendMessage(remaining.Handle, 0x202, 0, at);
                if (!reopened.IsDisposed || Handles().Length != 0) throw new TestFailureException("group cleanup");
                Console.WriteLine("OK independent drag, restore and close with captions");
                var dir = Directory.CreateTempSubdirectory("piloto-boards-");
                var session = Path.Combine(dir.FullName, "open-boards.json");
                var archiveFile = Path.Combine(dir.FullName, "base.pilotoquadro");
                try
                {
                    var driver = Acts.Driver;
                    driver.StartSession(dir.FullName);
                    new InkArchive(1, "Escolha", 0, 0, [new("fill", x: 300, y: 350, w: 280, h: 115)]).Write(archiveFile);
                    driver.OpenArchive(archiveFile);
                    var button = Board()!;
                    void CheckCenter(FloatingBoard board)
                    {
                        var bounds = new InkDocument(board.Size, [.. board.Marks]).Bounds(1);
                        if (Math.Abs(bounds.Left + bounds.Width / 2 - board.Width * .44) > 1 ||
                            Math.Abs(bounds.Top + bounds.Height / 2 - board.Height * .4075) > 1)
                            throw new TestFailureException("caption offset " + bounds);
                    }
                    button.Display("""add:[{"action":"text","x":310,"y":363,"text":"Início"}]""");
                    CheckCenter(button);
                    await button.DrawAsync([new("text", id: "#2", x: 315, y: 362, text: "Próxima etapa")], CancellationToken.None, addressed: true);
                    CheckCenter(button);
                    await button.DrawAsync([new("fill", id: "#1", x: 270, y: 360, w: 340, h: 95)], CancellationToken.None, addressed: true);
                    CheckCenter(button);
                    if (button.Marks[1].text != "Próxima etapa") throw new TestFailureException("covered caption");
                    if (File.Exists(session)) throw new TestFailureException("unexpected autosave");
                    input.Text = "lembrar desenhos";
                    await Work(false);
                    savedArrows.Write(archiveFile);
                    driver.OpenArchive(archiveFile);
                    driver.EndSession();
                    driver.CloseBoard();
                    driver.StartSession(dir.FullName);
                    var restoredBoards = Application.OpenForms.OfType<FloatingBoard>().ToArray();
                    if (restoredBoards.Length != 2) throw new TestFailureException("session restore");
                    CheckCenter(restoredBoards.Single(b => b.Marks.Count == 2));
                    var dismissButton = restoredBoards.Single(b => b.Marks.Count == 2).Dismiss!;
                    SendMessage(dismissButton.Handle, 0x201, 1, at);
                    SendMessage(dismissButton.Handle, 0x202, 0, at);
                    await Task.Delay(650);
                    driver.FlushSession();
                    if (InkArchive.ReadSession(session) is not [{ Title: "Setas" }])
                        throw new TestFailureException("closed drawing saved");
                    input.Text = "esquecer desenhos";
                    await Work(false);
                    if (File.Exists(session) || !driver.HasBoard) throw new TestFailureException("forget session");
                    driver.CloseBoard();
                    Console.WriteLine("OK incremental button layout, restore, dismiss and forget");
                }
                finally
                {
                    Acts.Driver.EndSession();
                    File.Delete(archiveFile);
                    File.Delete(session);
                    dir.Delete();
                }
                async Task<InteractionBoard> Preview()
                {
                    input.Text = "Vamos jogar um quiz em tempo real?";
                    await Work(false);
                    await Delta("""[{"marks":[{"action":"text","text":"Vez {turn} · Pontos {score}","x":500,"y":200},{"action":"text","text":"Azul","x":500,"y":400}],""");
                    await Task.Delay(170);
                    var scene = Application.OpenForms.OfType<InteractionBoard>().Single();
                    if (!scene.Previewing || scene.Input.Visible || scene.ReplyTurn != null ||
                        scene.Command("Azul") || scene.InkFrames < 2 || scene.Answer.IsCompleted)
                        throw new TestFailureException("early interaction");
                    var guard = scene.Guard;
                    var label = new Point(scene.Width / 2 + 9, scene.Height * 4 / 10 + 11);
                    if (!guard.Visible || WindowFromPoint(scene.PointToScreen(label)) != guard.Handle ||
                        WindowFromPoint(scene.PointToScreen(new Point(20, 20))) == guard.Handle)
                        throw new TestFailureException("preview hit area");
                    var focus = GetForegroundWindow();
                    if (SendMessage(guard.Handle, 0x21, 0, 0) != 4)
                        throw new TestFailureException("preview allowed activation");
                    SendMessage(guard.Handle, 0x201, 1, WindowPointer.Pack(label));
                    SendMessage(guard.Handle, 0x202, 0, WindowPointer.Pack(label));
                    if (focus != GetForegroundWindow() || scene.Answer.IsCompleted || scene.Input.Visible)
                        throw new TestFailureException("early click acted");
                    var home = scene.Location;
                    scene.Location += new Size(95, 15);
                    if (WindowFromPoint(scene.PointToScreen(label)) != guard.Handle ||
                        WindowFromPoint(home + (Size)label) == guard.Handle)
                        throw new TestFailureException("misaligned preview");
                    scene.Location = home;
                    var button = scene.Dismiss!;
                    if (WindowFromPoint(button.PointToScreen(new Point(button.Width / 2, button.Height / 2))) != button.Handle)
                        throw new TestFailureException("blocked preview X");
                    return scene;
                }
                const string targets = """ "targets":[{"id":"Azul","points":5,"x":490,"y":385,"w":150,"h":75}]}]""";
                var scene = await Preview();
                var handle = scene.Handle;
                var priorTurn = server.TurnId;
                await Delta(targets);
                var waiting = End();
                for (int i = 0; i < 150 && !scene.Input.Visible && !waiting.IsCompleted; i++) await Task.Delay(40);
                if (waiting.IsCompleted) await waiting;
                if (scene.Guard.Visible || !scene.Input.Visible || scene.Handle != handle || scene.Answer.IsCompleted || waiting.IsCompleted)
                    throw new TestFailureException("lost preview or missing wait");
                var click = WindowPointer.Pack(new Point(scene.Width * 540 / 1000, scene.Height * 420 / 1000));
                SendMessage(scene.Input.Handle, 0x201, 1, click);
                SendMessage(scene.Input.Handle, 0x202, 0, click);
                await waiting.WaitAsync(TimeSpan.FromSeconds(5));
                if (scene.Score != 5 || scene.Artwork[0].text != "Vez 1 · Pontos 5") throw new TestFailureException("missing immediate points");
                var feedback = server.Messages.Last(m => m["method"]!.ToString() == "turn/start")["p"]!["input"]!.AsArray();
                if (priorTurn == server.TurnId || feedback.Count != 1 || feedback[0]!["type"]!.ToString() != "text" ||
                    !feedback[0]!["text"]!.ToString().Contains("Azul", StringComparison.Ordinal))
                    throw new TestFailureException("missing click in follow-up");
                await Delta("  [");
                await Delta("""{"marks":[{"action":"text","text":"Vez {turn} · Pontos {score}","x":500,"y":200},""");
                await Task.Delay(160);
                if (!scene.Previewing || scene.ReplyTurn != null || scene.Handle != handle || scene.Command("Azul"))
                    throw new TestFailureException("adaptive turn accepted early input");
                await Delta("""{"action":"text","text":"Claro","x":500,"y":400}],"targets":[{"id":"opcao_b","points":-2,"x":490,"y":385,"w":150,"h":75}]}]""");
                var next = End();
                async Task Ready()
                {
                    for (int i = 0; i < 150 && scene.ReplyTurn == null && !scene.IsDisposed; i++) await Task.Delay(40);
                    if (scene.IsDisposed || scene.ReplyTurn == null || scene.Handle != handle)
                        throw new TestFailureException("missing result or new round");
                }
                await Ready();
                if (scene.Artwork[0].text != "Vez 2 · Pontos 5") throw new TestFailureException("lost turn and points");
                const string archivePath = "obj/restore-bar.pilotopartida";
                scene.SaveTurn().Write(archivePath);
                if (next.IsCompleted || scene.Command("Azul"))
                    throw new TestFailureException("adaptive turn did not wait for a fresh choice");
                input.Text = "Eu escolho Claro";
                await Work(false);
                if (scene.Chosen != "opcao_b") throw new TestFailureException("visible caption did not resolve to id");
                await next.WaitAsync(TimeSpan.FromSeconds(4));
                var secondEvent = server.Messages.Last(m => m["method"]!.ToString() == "turn/start")["p"]!["input"]!.AsArray();
                if (scene.Score != 3 || !secondEvent[0]!["text"]!.ToString().Contains("Azul", StringComparison.Ordinal) ||
                    !secondEvent[0]!["text"]!.ToString().Contains("Final score: 3.", StringComparison.Ordinal))
                    throw new TestFailureException("missing history or wrong total");
                if (secondEvent.Count != 1 || !secondEvent[0]!["text"]!.ToString().Contains("opcao_b", StringComparison.Ordinal))
                    throw new TestFailureException("missing second choice");
                Console.WriteLine("OK streaming next turn based on first gesture, new targets, same board");
                await Delta("Você escolheu azul.");
                var result = End();
                await Ready();
                if (result.IsCompleted || scene.Artwork.All(m => m.text != "Pontos 3 · Você escolheu azul.") ||
                    server.TurnId == priorTurn || scene.Artwork.All(m => m.text != "Outra rodada"))
                    throw new TestFailureException("result did not wait");
                string resultTurn = server.TurnId;
                if (!scene.Command("Sim")) throw new TestFailureException("replay refused");
                await result.WaitAsync(TimeSpan.FromSeconds(4));
                if (server.TurnId == resultTurn) throw new TestFailureException("no new request");
                await Delta("""[{"marks":[{"action":"text","text":"Verde","x":510,"y":300}],"targets":[{"id":"Verde","x":500,"y":290,"w":150,"h":75}]}]""");
                var round = End();
                await Ready();
                if (scene.Score != 0) throw new TestFailureException("replay carried old score");
                if (!scene.Command("Verde")) throw new TestFailureException("missing second selection");
                await round.WaitAsync(TimeSpan.FromSeconds(4));
                await Delta("Você escolheu verde.");
                var last = End();
                await Ready();
                if (!scene.Command("Concluir")) throw new TestFailureException("finish refused");
                await last.WaitAsync(TimeSpan.FromSeconds(4));
                if (!scene.IsDisposed) throw new TestFailureException("completed scene leaked");
                Console.WriteLine("OK on-screen results, explicit replay on same window and finish");
                input.Text = "Crie na tela três painéis interativos independentes";
                await Work(false);
                await Delta("""
                    [{"marks":[{"action":"text","x":100,"y":320,"text":"Iniciar"}],"targets":[{"id":"Iniciar","x":90,"y":300,"w":180,"h":90,"next":1,"points":4}],"panel":"Jogo"},
                     {"marks":[{"action":"text","x":430,"y":320,"text":"Azul"}],"targets":[{"id":"Azul","x":420,"y":300,"w":180,"h":90}],"panel":"Cor"},
                     {"marks":[{"action":"text","x":730,"y":320,"text":"Azul"}],"targets":[{"id":"Azul","x":720,"y":300,"w":180,"h":90}],"panel":"Extra"},
                     {"marks":[{"action":"text","x":100,"y":320,"text":"Fim {score}"}],"targets":[{"id":"Fim","x":90,"y":300,"w":180,"h":90}],"panel":"Jogo"}]
                    """);
                var batch = End();
                static InteractionBoard[] ActivePanels() => Application.OpenForms.OfType<InteractionBoard>().Where(b => b.ReplyTurn != null).ToArray();
                for (int i = 0; i < 220 && ActivePanels().Length < 3 && !batch.IsCompleted; i++) await Task.Delay(40);
                if (ActivePanels().Length != 3 || !Acts.Driver.AnswerChoice("Azul") || ActivePanels().Length != 3)
                    throw new TestFailureException("ambiguous panel reply");
                input.Text = "No painel inexistente, iniciar";
                await Work(false);
                if (ActivePanels().Length != 3 || ActivePanels().Any(p => p.Score != 0))
                    throw new TestFailureException("wrong panel accepted");
                var extra = ActivePanels().Single(b => b.SaveTurn().Scenes[0].panel == "Extra").Dismiss!;
                SendMessage(extra.Handle, 0x201, 1, at);
                SendMessage(extra.Handle, 0x202, 0, at);
                var colorPanel = ActivePanels().Single(b => b.SaveTurn().Scenes[0].panel == "Cor");
                var panelClick = WindowPointer.Pack(new Point(colorPanel.Width / 2, colorPanel.Height / 3));
                SendMessage(colorPanel.Input.Handle, 0x201, 1, panelClick);
                SendMessage(colorPanel.Input.Handle, 0x202, 0, panelClick);
                input.Text = "No painel Jogo, eu escolho Iniciar";
                await Work(false);
                if (!colorPanel.Answer.IsCompletedSuccessfully || batch.IsCompleted || input.Text.Length != 0)
                    throw new TestFailureException("independent panel selection");
                for (int i = 0; i < 150 && ActivePanels().Length == 0; i++) await Task.Delay(40);
                if (ActivePanels().Single().Score != 4 || colorPanel.Score != 0 || !Acts.Driver.AnswerChoice("Fim"))
                    throw new TestFailureException("independent panel score");
                await batch.WaitAsync(TimeSpan.FromSeconds(5));
                var report = server.Messages.Last(m => m["method"]!.ToString() == "turn/start")["p"]!["input"]![0]!["text"]!.ToString();
                if (!report.Contains("Azul") || !report.Contains("Fim") || !report.Contains("Extra") || !report.Contains("\"closed\":true"))
                    throw new TestFailureException("missing panel event");
                await Delta("Você escolheu Azul.");
                var panelResult = End();
                for (int i = 0; i < 160 && ActivePanels().Length == 0; i++) await Task.Delay(40);
                if (ActivePanels().Single().Score != 0 || !Acts.Driver.AnswerChoice("Concluir"))
                    throw new TestFailureException("panel summary");
                await panelResult.WaitAsync(TimeSpan.FromSeconds(5));
                if (Acts.Driver.HasBoard) throw new TestFailureException("panel cleanup");
                Console.WriteLine("OK independent simultaneous panels, X, speech routing, local transition and grouped feedback");
                var dismissed = await Preview();
                var dismiss = dismissed.Dismiss!;
                SendMessage(dismiss.Handle, 0x201, 1, at);
                SendMessage(dismiss.Handle, 0x202, 0, at);
                await Delta(targets);
                await End().WaitAsync(TimeSpan.FromSeconds(3));
                if (!dismissed.IsDisposed || !dismissed.Guard.IsDisposed || Application.OpenForms.OfType<InteractionBoard>().Any())
                    throw new TestFailureException("closed scene reopened");
                Console.WriteLine("OK guarded preview, focus, free space, move, same window, delayed click, text-only follow-up and close");
                foreach (bool online in new[] { false, true })
                {
                    var saved = Piloto.Actions.InteractionArchive.Read(archivePath);
                    var priorId = server.TurnId;
                    var restoring = Acts.Driver.RestoreGame(saved, online, CancellationToken.None);
                    scene = Application.OpenForms.OfType<InteractionBoard>().Single();
                    handle = scene.Handle;
                    await Ready();
                    if (scene.Score != 5 || scene.Artwork[0].text != "Vez 2 · Pontos 5" || server.TurnId != priorId ||
                        !scene.Command("Claro")) throw new TestFailureException("wrong restored turn");
                    if (online)
                    {
                        await restoring.WaitAsync(TimeSpan.FromSeconds(4));
                        if (server.TurnId == priorId) throw new TestFailureException("missing restored model turn");
                        await Delta("Partida retomada.");
                        restoring = End();
                    }
                    await Ready();
                    if (scene.Score != 3 || !scene.Command("Concluir")) throw new TestFailureException("wrong restored score");
                    await restoring.WaitAsync(TimeSpan.FromSeconds(4));
                    if (!scene.IsDisposed || !online && server.TurnId != priorId)
                        throw new TestFailureException("restore leaked window or model turn");
                }
                Console.WriteLine("OK saved game, offline and online resume, score and cleanup");
                var original = Interaction.Parse("interact:" + File.ReadAllText("docs/bolas.json"))![0];
                var arena = original.motion!;
                var firstBall = arena.bodies[0] with { tap = new Motion.Tap(1, 3) };
                var lastBall = arena.bodies[1] with { tap = new Motion.Tap(points: 2) };
                Interaction[] stages = [
                    original with { motion = arena with { bodies = [firstBall, arena.bodies[1]] } },
                    original with { motion = arena with { resume = true, bodies = [arena.bodies[0], lastBall] } }];
                using var moving = new InteractionBoard(Screen.PrimaryScreen!.WorkingArea, stages);
                await moving.Reveal(CancellationToken.None);
                var finish = original.targets.Single().Bounds(moving.Size);
                var middle = new Point(finish.Left + finish.Width / 2, finish.Top + finish.Height / 2);
                var corner = finish.Location + new Size(1, 1);
                var inputWindow = moving.Input.Handle;
                SendMessage(inputWindow, 0x200, 0, WindowPointer.Pack(middle));
                if (WindowFromPoint(moving.PointToScreen(middle)) != inputWindow ||
                    WindowFromPoint(moving.PointToScreen(corner)) == inputWindow)
                    throw new TestFailureException("rounded hover area");
                SendMessage(inputWindow, 0x201, 1, WindowPointer.Pack(middle));
                SendMessage(inputWindow, 0x202, 0, WindowPointer.Pack(corner));
                if (moving.Answer.IsCompleted || moving.ReplyTurn == null)
                    throw new TestFailureException("release outside button accepted");
                Console.WriteLine("OK rounded hit contour, hover and cancel outside");
                var blue = Application.OpenForms.OfType<MotionLayer.Sprite>().Single(s => s.AccessibleName == "Azul");
                var center = WindowPointer.Pack(new Point(50, 50));
                SendMessage(blue.Handle, 0x201, 1, center);
                if (moving.Command("Verde") || moving.ReplyTurn != null) throw new TestFailureException("two simultaneous choices");
                blue.Capture = false;
                SendMessage(blue.Handle, 0x202, 0, center);
                SendMessage(blue.Handle, 0x201, 1, center);
                SendMessage(blue.Handle, 0x200, 1, WindowPointer.Pack(new Point(65, 50)));
                SendMessage(blue.Handle, 0x202, 0, center);
                if (moving.Score != 0 || moving.ReplyTurn == null) throw new TestFailureException("cancelled tap scored");
                SendMessage(blue.Handle, 0x201, 1, center);
                SendMessage(blue.Handle, 0x202, 0, center);
                for (int i = 0; i < 120 && moving.ReplyTurn == null; i++) await Task.Delay(40);
                if (blue.IsDisposed || moving.Score != 3 || moving.SaveTurn().Index != 1 || !moving.Command("eu escolho verde"))
                    throw new TestFailureException("missing local tap transition");
                var tapFeedback = await moving.Answer.WaitAsync(TimeSpan.FromSeconds(1));
                if (moving.Score != 5 || !tapFeedback.Contains("Azul") || moving.Chosen != "Verde" || moving.Command("Azul"))
                    throw new TestFailureException("incorrect moving choices");
                Console.WriteLine("OK tap cancellation, moving choice, local transition, label and score");
            }
            catch (Exception e) { Console.WriteLine($"turn={server.TurnId} status={status.Text}"); Console.WriteLine(e); Environment.ExitCode = 1; }
            finally { Close(); }
        };
    }
}
