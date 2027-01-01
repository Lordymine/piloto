using Piloto.Actions;
using Piloto.Models;
using System.Diagnostics;

namespace Piloto.DesktopTests.Modes;

/// <summary>Use an empty synthetic desktop for the model. Paint its response locally.</summary>
internal sealed class WritingMode : TestMode
{
    static readonly System.Text.Json.JsonSerializerOptions Json = new System.Text.Json.JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
    internal override string Flag => "--writing-live";
    protected override bool Isolated => false;
    protected override void Execute()
    {
        using var clock = new System.Windows.Forms.Timer { Interval = 50 };
        Task? running = null;
        clock.Tick += (_, _) =>
        {
            bool input = Args.Contains("--input") || Args.Contains("--form");
            bool deal = Args.Contains("--deal");
            bool timed = Args.Contains("--timed");
            bool panels = Args.Contains("--panels");
            bool score = Args.Contains("--score");
            bool tap = Args.Contains("--tap");
            bool track = tap || Args.Contains("--track");
            running ??= input || deal || timed || panels || track || Args.Contains("--cards") || Args.Contains("--interactive") || Args.Contains("--adaptive") || score ? CheckInteraction(input || deal || timed || panels || Args.Contains("--adaptive") || score || track, score, score && Args.Contains("--resume-score"), track, tap, Args.Contains("--cards"), panels, timed, deal, input, Args.Contains("--form")) : Check(Args.Contains("--backing") || Args.Contains("--drawing") || Args.Contains("--stroke") || Args.Contains("--pace") || Args.Contains("--caption"), Args.Contains("--stroke"), Args.Contains("--pace"), Args.Contains("--caption"), Args.Contains("--backing"));
            if (running.IsCompleted) Application.ExitThread();
        };
        clock.Start();
        Application.Run();
        running!.GetAwaiter().GetResult();
    }

    static async Task CheckInteraction(bool adaptive, bool score, bool resume, bool track, bool tap, bool cards, bool panels, bool timed, bool deal, bool input, bool form)
    {
        using var frame = new Bitmap(1440, 900);
        using (var g = Graphics.FromImage(frame)) g.Clear(Color.FromArgb(23, 28, 40));
        var completed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        using var scene = new InteractionBoard(new Rectangle(area.Left, area.Top,
            Math.Min(960, area.Width), Math.Min(600, area.Height)), []);
        int snapshots = 0, frames = 0, captures = 0, rounds = 0;
        string? selection = null, other = null;
        int choices = 0;
        int expected = 0;
        int count = input ? 1 : deal ? 3 : timed ? 0 : track ? 1 : score ? 3 : 2;
        nint original = scene.Handle;
        bool visibleDuringGeneration = false;
        var cb = new ChatCallbacks
        {
            Model = Environment.GetEnvironmentVariable("PILOTO_CHATGPT_MODEL") ?? "",
            Frame = () => { captures++; return Task.FromResult<string?>(Capture.JpegDataUrl(frame)); },
            Status = text =>
            {
                if ((text.StartsWith("Desenhando na tela", StringComparison.Ordinal) ||
                    text.StartsWith("Escrevendo na tela", StringComparison.Ordinal)) && scene.Visible && frames > 0)
                    visibleDuringGeneration = true;
            },
            StartInteraction = () => new LiveDrawing(async marks =>
            {
                if (scene.Answer.IsCompletedSuccessfully)
                {
                    scene.BeginPreview();
                }
                await scene.Preview(marks);
                if (scene.Input.Visible || scene.ReplyTurn != null) throw new TestFailureException("input in preview");
                snapshots++;
                frames += scene.InkFrames;
                Console.WriteLine($"Preview: {marks.Length} marks, {frames} cumulative pen frames");
            }, scene.Dispose, interactive: true),
            InteractionResult = async text =>
            {
                if (selection == null || panels && (other == null || !text.Contains(other, StringComparison.OrdinalIgnoreCase)) || !score && (!track || tap) && !text.Contains(selection, StringComparison.OrdinalIgnoreCase))
                    throw new TestFailureException("wrong answer");
                var handle = scene.Handle;
                var choice = scene.Result(text, CancellationToken.None);
                for (int i = 0; i < 150 && scene.ReplyTurn == null; i++) await Task.Delay(40);
                if (choice.IsCompleted || scene.Handle != handle || scene.ReplyTurn == null)
                    throw new TestFailureException("result did not wait");
                if (score && (expected != 6 || scene.Score != expected ||
                    !scene.Artwork.Any(m => m.text?.StartsWith("Pontos 6", StringComparison.Ordinal) == true)))
                    throw new TestFailureException("missing local final score");
                bool repeat = rounds++ == 0 && !adaptive;
                string id = repeat ? "Outra rodada" : "Concluir";
                var label = scene.Artwork.Single(m => m.text == id);
                var center = WindowPointer.Pack(new Point((int)(label.x!.Value * scene.Width / 1000) + 18,
                    (int)(label.y!.Value * scene.Height / 1000) + 10));
                Win32.PostMessage(scene.Input.Handle, 0x201, 1, center);
                Win32.PostMessage(scene.Input.Handle, 0x202, 0, center);
                if (await choice.WaitAsync(TimeSpan.FromSeconds(3)) != repeat) throw new TestFailureException("wrong click");
                Console.WriteLine($"Result {rounds}: {text} → {id}");
                return repeat;
            },
            Act = async (steps, _) =>
            {
                if (input)
                {
                    if (choices != 0 || steps is not [{ action: "board", text: string payloadInput }] ||
                        Interaction.Parse(payloadInput) is not [var page] generatedInput ||
                        page.targets.Length != (form ? 2 : 1) || page.targets.Any(t => t.kind != "input"))
                        throw new TestFailureException("missing native answer field");
                    File.WriteAllText(form ? "obj/form-live.json" : "obj/input-live.json", payloadInput[9..]);
                    scene.ActivatePreview(generatedInput);
                    await scene.Reveal(CancellationToken.None);
                    var field = scene.Fields[^1];
                    var number = Random.Shared.Next(500, 900);
                    int difference = Random.Shared.Next(110, 400);
                    var initial = form ? scene.Fields.Single(f => f.Id == "inicio") : field;
                    initial.Editor.Text = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    if (form)
                    {
                        if (field.Send.Enabled) throw new TestFailureException("partial submission enabled");
                        scene.Fields.Single(f => f.Id == "gasto").Editor.Text = difference.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        Console.WriteLine($"Gasto {difference}");
                    }
                    selection = (form ? number - difference : 2 * number).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    await Task.Delay(300);
                    if (scene.Answer.IsCompleted) throw new TestFailureException("early feedback");
                    if (form)
                    {
                        // Composite only the synthetic board and generated test answers.
                        using var snapshot = new Bitmap(scene.Width, scene.Height);
                        using var ink = InkMark.Render(scene.Size, scene.Artwork);
                        using (var g = Graphics.FromImage(snapshot))
                        {
                            g.Clear(Color.FromArgb(23, 28, 40));
                            g.DrawImageUnscaled(ink, Point.Empty);
                            foreach (var box in scene.Fields)
                            {
                                using var overlay = new Bitmap(box.Width, box.Height);
                                box.DrawToBitmap(overlay, box.ClientRectangle);
                                g.DrawImageUnscaled(overlay, box.Left - scene.Left, box.Top - scene.Top);
                            }
                        }
                        snapshot.Save("obj/form-live.png", System.Drawing.Imaging.ImageFormat.Png);
                    }
                    Console.WriteLine($"Typed {number}, expected {selection}");
                    field.Send.PerformClick();
                    if (field.Send.Enabled || scene.Fields.Any(f => !f.Editor.ReadOnly || f.Editor.Text.Length != 0 || !f.Visible))
                        throw new TestFailureException("unprotected input while waiting");
                    choices++;
                    return await scene.Answer.WaitAsync(TimeSpan.FromSeconds(2));
                }
                if (deal)
                {
                    if (steps is not [{ action: "board", text: string generated }] ||
                        Interaction.Parse(generated) is not { Length: 4 } game || game[0].targets.All(t => t.deal?.Length != 3))
                        throw new TestFailureException("missing generated draw");
                    File.WriteAllText("obj/deal-live.json", generated[9..]);
                    scene.ActivatePreview(game);
                    await scene.Reveal(CancellationToken.None);
                    var seen = new HashSet<string>();
                    for (int i = 0; i < 3; i++)
                    {
                        var prior = scene.ReplyTurn;
                        if (!scene.Command("Eu escolho Sortear")) throw new TestFailureException("missing draw button");
                        for (int j = 0; j < 200 && (scene.ReplyTurn == null || prior == scene.ReplyTurn); j++) await Task.Delay(40);
                        var card = scene.Artwork.SingleOrDefault(m => m.text is "Sol" or "Lua" or "Mar")?.text;
                        if (card == null || !seen.Add(card)) throw new TestFailureException("missing or repeated card");
                        choices++;
                    }
                    Console.WriteLine("Generated deck: " + string.Join(", ", seen));
                    selection = "Fim";
                    if (!scene.Command("Fim")) throw new TestFailureException("cannot finish draw");
                    return await scene.Answer;
                }
                if (timed)
                {
                    if (steps is not [{ action: "board", text: string data }] ||
                        Interaction.Parse(data) is not [{ after: { ms: 3000, next: null } } timedState] parsedTimer ||
                        !timedState.marks.Any(m => m.text?.Contains("{seconds}") == true))
                        throw new TestFailureException("missing generated countdown");
                    File.WriteAllText("obj/timed-live.json", data[9..]);
                    scene.ActivatePreview(parsedTimer);
                    await scene.Reveal(CancellationToken.None);
                    var clock = Stopwatch.StartNew();
                    var feedback = await scene.Answer.WaitAsync(TimeSpan.FromSeconds(8));
                    if (clock.ElapsedMilliseconds < 2800 || !feedback.Contains("without a user selection") ||
                        !scene.Artwork.Any(m => m.text?.Contains('0') == true))
                        throw new TestFailureException("early or invalid timer response");
                    selection = "Tempo esgotado";
                    Console.WriteLine($"Timer without input: {clock.ElapsedMilliseconds} ms");
                    return feedback;
                }
                if (panels)
                {
                    if (steps is not [{ action: "board", text: string payload }] || Interaction.Parse(payload) is not { } parsed)
                        throw new TestFailureException("missing panel array");
                    var groups = Interaction.Panels(parsed);
                    File.WriteAllText("obj/panels-live.json", payload[9..]);
                    if (groups.Length != 2 || groups.Any(g => g.Length != 1 || g[0].targets.Length != 2))
                        throw new TestFailureException("expected two panels with two buttons each");
                    scene.ActivatePreview(groups[0]);
                    using var second = new InteractionBoard(scene.Bounds, groups[1]);
                    await Task.WhenAll(scene.Reveal(CancellationToken.None), second.Reveal(CancellationToken.None));
                    var labels = new[] { groups[0][0].targets[0].id, groups[1][0].targets[1].id };
                    async Task<string> ClickPanel(InteractionBoard board, Interaction.Target target)
                    {
                        var box = target.Bounds(board.Size);
                        var point = WindowPointer.Pack(new Point(box.Left + box.Width / 2, box.Top + box.Height / 2));
                        Win32.PostMessage(board.Input.Handle, 0x201, 1, point);
                        Win32.PostMessage(board.Input.Handle, 0x202, 0, point);
                        choices++;
                        return await board.Answer.WaitAsync(TimeSpan.FromSeconds(4));
                    }
                    string right = await ClickPanel(second, groups[1][0].targets[1]);
                    if (scene.ReplyTurn == null || scene.Answer.IsCompleted) throw new TestFailureException("first panel stopped");
                    string left = await ClickPanel(scene, groups[0][0].targets[0]);
                    selection = labels[0];
                    other = labels[1];
                    Console.WriteLine($"Two panels selected in reverse order: {other}, {selection}");
                    return DesktopDriver.PanelFeedback(groups, [left, right], [2, 1]);
                }
                if (tap)
                {
                    if (steps is not [{ action: "board", text: string content }] ||
                        Interaction.Parse(content) is not [{ motion.bodies: { Length: 2 } bodies }] moving ||
                        bodies.Any(b => b.track == null || b.tap == null || b.tap.next != null))
                        throw new TestFailureException("missing moving targets");
                    File.WriteAllText("obj/tap-live.json", content[9..]);
                    scene.ActivatePreview(moving);
                    await scene.Reveal(CancellationToken.None);
                    var ball = Application.OpenForms.OfType<MotionLayer.Sprite>().Single(s => s.AccessibleName == "Azul");
                    var initial = ball.Location;
                    await Task.Delay(625);
                    var center = new Point(ball.Width / 2, ball.Height / 2);
                    if (ball.Location == initial || Win32.WindowFromPoint(ball.PointToScreen(center)) != ball.Handle ||
                        Win32.WindowFromPoint(ball.PointToScreen(new Point(1, 1))) == ball.Handle)
                        throw new TestFailureException("moving hit region");
                    selection = ball.AccessibleName;
                    choices++;
                    Win32.PostMessage(ball.Handle, 0x201, 1, WindowPointer.Pack(center));
                    Win32.PostMessage(ball.Handle, 0x202, 0, WindowPointer.Pack(center));
                    var feedback = await scene.Answer.WaitAsync(TimeSpan.FromSeconds(4));
                    if (scene.Chosen != selection || !feedback.Contains("Moving body")) throw new TestFailureException("moving selection");
                    Console.WriteLine("OK click on moving " + selection + " and transparent corners");
                    return feedback;
                }
                if (track)
                {
                    if (steps is not [{ action: "board", text: string data }] ||
                        Interaction.Parse(data) is not [{ targets.Length: 1, motion.bodies: [{ track: { } route }] } first] animation ||
                        route.points.Length < 4 || route.facing == null || route.mode != "loop")
                        throw new TestFailureException("missing animated route");
                    File.WriteAllText("obj/track-live.json", data[9..]);
                    scene.ActivatePreview(animation);
                    await scene.Reveal(CancellationToken.None);
                    var start = scene.SaveTurn().Physics!.Bodies.Single();
                    await Task.Delay(900);
                    var end = scene.SaveTurn().Physics!.Bodies.Single();
                    Console.WriteLine($"Route: {route.points.Length} waypoints, {scene.Frames} ticks, ({start.X},{start.Y}) to ({end.X},{end.Y})");
                    if (scene.Frames < 4 || start == end || Math.Abs(start.X - end.X) + Math.Abs(start.Y - end.Y) < 10)
                        throw new TestFailureException("no movement");
                    selection = first.targets.Single().id;
                    choices++;
                    if (!scene.Command(selection)) throw new TestFailureException("finish");
                    return await scene.Answer;
                }
                if (steps is not [{ action: "board", text: string text }] ||
                    Interaction.Parse(text) is not [{ targets.Length: 3 } state] states ||
                    state.targets.Any(t => t.next != null || t.kind != null))
                    throw new TestFailureException("expected three terminal options");
                if (adaptive && (scene.Handle != original || choices >= count || !score && choices == 1 &&
                    !state.marks.Any(m => m.text?.Contains(selection!, StringComparison.OrdinalIgnoreCase) == true)))
                    throw new TestFailureException("second scene did not reflect previous selection");
                File.WriteAllText(cards ? $"obj/cards-{rounds}.json" : score ? $"obj/score-{choices}.json" : adaptive ? $"obj/adaptive-{choices}.json" : $"obj/interactive-round-{rounds}.json", text[9..]);
                var handle = scene.Handle;
                scene.ActivatePreview(states);
                if (resume && choices == 1)
                    await scene.RestoreTurn(InteractionArchive.Read("obj/score-test.pilotopartida"), CancellationToken.None);
                else await scene.Reveal(CancellationToken.None);
                if (cards)
                {
                    var doc = new InkDocument(scene.Size, [.. scene.Artwork]);
                    foreach (var button in state.targets)
                    {
                        var rect = button.Bounds(scene.Size);
                        var rows = Enumerable.Range(0, scene.Artwork.Count)
                            .Where(i => scene.Artwork[i].text != null).Select(doc.Bounds)
                            .Where(b => rect.Contains(Point.Round(new PointF(b.Left + b.Width / 2, b.Top + b.Height / 2))))
                            .OrderBy(b => b.Top).ToArray();
                        if (rows.Length != 2 || rows[0].Bottom >= rows[1].Top ||
                            rows.Any(b => Math.Abs(b.Left + b.Width / 2 - rect.Left - rect.Width / 2f) > 2) ||
                            Math.Abs((rows[0].Top + rows[1].Bottom) / 2 - rect.Top - rect.Height / 2f) > 2)
                            throw new TestFailureException("card layout " + button.id);
                    }
                    Console.WriteLine("OK 3 centered title/subtitle pairs");
                    using var proof = InkMark.Render(scene.Size, scene.Artwork);
                    proof.Save($"obj/cards-{rounds}.png", System.Drawing.Imaging.ImageFormat.Png);
                }
                if (score && !resume && choices == 1)
                    scene.SaveTurn().Write("obj/score-test.pilotopartida");
                await Task.Delay(280);
                if (scene.Handle != handle || scene.Answer.IsCompleted || !scene.Input.Visible)
                    throw new TestFailureException("scene did not wait");
                if (score && (scene.Score != expected || scene.Artwork.All(m => m.text?.Contains($"Pontos {expected}", StringComparison.OrdinalIgnoreCase) != true)))
                    throw new TestFailureException("wrong score before gesture");
                var target = score ? state.targets.Single(t => t.points == choices + 1) : state.targets[choices];
                choices++;
                selection = target.id;
                if (adaptive)
                {
                    var rect = target.Bounds(scene.Size);
                    var center = WindowPointer.Pack(new Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2));
                    Win32.PostMessage(scene.Input.Handle, 0x201, 1, center);
                    Win32.PostMessage(scene.Input.Handle, 0x202, 0, center);
                    await scene.Answer.WaitAsync(TimeSpan.FromSeconds(3));
                    if (scene.Chosen != selection) throw new TestFailureException("wrong simulated click");
                }
                else if (!scene.Command(selection)) throw new TestFailureException("selection failed");
                if (score)
                {
                    expected += target.points;
                    if (scene.Score != expected || scene.Artwork.All(m => m.text?.Contains($"Pontos {expected}", StringComparison.OrdinalIgnoreCase) != true))
                        throw new TestFailureException("wrong score after gesture");
                    Console.WriteLine($"Turn {choices}, scored {target.points}, total {scene.Score}");
                }
                Console.WriteLine($"Simulated selection: {selection}");
                return await scene.Answer;
            },
            Done = text => completed.TrySetResult(text),
            Error = message => completed.TrySetException(new InvalidOperationException(message)),
            Selected = model => Console.WriteLine("model=" + model)
        };
        var client = new Subscription(cb, () => new CodexServer());
        try
        {
            var request = form ? "Crie na tela um desafio de matemática com dois campos de resposta no mesmo painel, um abaixo do outro. Desenhe uma moeda dourada e um título. No primeiro campo (id inicio) pergunte quantas moedas eu tinha e no segundo (id gasto) quantas gastei. Receba as duas respostas juntas. Diga quantas sobraram em algarismos e encerre."
                : input ? "Crie na tela um desafio com um campo de texto para eu digitar qualquer número. Desenhe uma estrela azul, um título e a pergunta. Ao receber a resposta, diga o dobro do número que digitei e encerre."
                : deal ? "Vamos jogar um jogo de sortear três cartas sem repetir, sem consultar o modelo a cada clique. A primeira tela tem título e botão Sortear. Crie mais três telas, cada uma com o nome de uma carta, Sol, Lua ou Mar, escrito exatamente assim em uma marca de texto. Todas as cartas têm os botões Sortear e Fim, com esses IDs. Sortear em qualquer tela sorteia entre as mesmas três cartas sem reposição. Ao clicar em Fim, encerre dizendo Fim. Use apenas textos coloridos curtos e botões."
                : timed ? "Crie na tela um desafio de reação com contagem regressiva de 3 segundos. Desenhe um título curto, o tempo restante atualizado a cada segundo e um único botão azul com o texto Tocar. Aguarde até três segundos por um clique, sem trocar de cena. Se o prazo terminar sem clique, finalize dizendo Tempo esgotado. Se eu clicar a tempo, diga Acertei."
                : panels ? "Crie na tela dois painéis interativos simultâneos e independentes para montar um lanche. À esquerda dois botões Pão e Bolo. À direita dois botões Chá e Suco. Cada painel tem uma etapa. Use os nomes dos botões como IDs. Aguarde uma escolha em cada painel e diga os dois nomes exatos selecionados."
                : cards ? "Crie um menu interativo na tela para escolher uma viagem. Faça três botões coloridos lado a lado com altura 140 na escala de 0 a 1000, um para Praia, um para Serra e um para Cidade. Para cada botão desenhe primeiro o fundo, depois o nome como título e depois um subtítulo curto inventado por você em fonte menor, em outra marca de texto dentro do botão. Use os nomes como IDs dos alvos e a mesma área do fundo. Sem ícones. Uma etapa, aguarde o clique e finalize dizendo o nome escolhido."
                : tap ? "Crie na tela uma animação interativa de duas bolas preenchidas, uma azul e outra verde. Cada bola vai e volta na horizontal em sua própria faixa, em 3 segundos, usando trajetórias. Quero clicar em qualquer bola em movimento e você me diz a cor escolhida. Use IDs Azul e Verde. Inclua um título curto, a moldura e o botão Concluir fora da área. Só uma etapa sem pontuação. Aguarde meu clique e depois encerre dizendo a cor."
                : track ? "Crie na tela uma animação de um avião de papel azul percorrendo uma trajetória em oito horizontal continuamente, com 16 pontos ou mais em 8 segundos por volta. Desenhe um avião de papel com linhas e um fundo transparente. Quero que o nariz do avião acompanhe a direção do voo durante as curvas. Um único avião, um título, a moldura e um único botão Concluir. Ao concluir, encerre com uma frase curta."
                : score
                ? "Crie um jogo interativo na tela em 3 turnos de recolher tesouros. Em cada turno invente três tesouros diferentes, um vale 1 ponto, outro 2 e outro 3. Mostre o valor nos rótulos curtos e inclua points em cada alvo. Use só texto colorido. Em cada turno escreva também o texto literal Pontos {score}. Gere apenas uma etapa por resposta, sem next. Espere meu clique antes de inventar os tesouros seguintes. Depois do terceiro clique encerre com uma frase curta."
                : adaptive
                ? "Crie um menu interativo na tela para planejar uma viagem em duas escolhas. Desenhe apenas um turno por resposta, sem next. Primeiro mostre três destinos com IDs Praia, Serra, Cidade e espere o clique. Só após meu clique desenhe o destino escolhido como título e invente três passeios adequados a esse lugar. Espere meu segundo clique. Use textos curtos coloridos, IDs iguais aos rótulos, sem ícones. Após o segundo clique finalize dizendo o destino e o nome exato do passeio escolhido."
                : "Crie na minha tela um menu interativo para escolher uma viagem. Crie três botões coloridos simples, sem ícones, com nomes Praia, Serra e Cidade. Use os mesmos nomes como IDs. Use uma única etapa e aguarde a escolha. No fim diga o nome escolhido.";
            scene.OriginalRequest = request;
            if (resume)
            {
                var saved = InteractionArchive.Read("obj/score-test.pilotopartida");
                if (saved.Turn != 2 || saved.Score != 1 || saved.Request != request)
                    throw new TestFailureException("wrong saved game");
                choices = expected = 1;
                var data = System.Text.Json.JsonSerializer.Serialize(saved.Scenes, Json);
                var feedback = await cb.Act([new Step("board", "interact:" + data)], false);
                await client.ResumeGame(saved, feedback);
            }
            else await client.Ask(request);
            var reply = await completed.Task.WaitAsync(TimeSpan.FromSeconds(145));
            Console.WriteLine($"Preview during generation={visibleDuringGeneration}, captures={captures}, reply={reply}");
            if (choices != count || rounds != (adaptive ? 1 : 2) || captures != (resume ? 0 : 1) || !visibleDuringGeneration || snapshots < 2 || selection == null ||
                !score && (!track || tap) && !reply.Contains(selection, StringComparison.OrdinalIgnoreCase)) throw new TestFailureException("incomplete streamed interaction");
        }
        finally { client.Close(); }
    }

    static async Task Check(bool drawing, bool stroke, bool pace, bool caption, bool backing)
    {
        using var frame = new Bitmap(1440, 900);
        using (var g = Graphics.FromImage(frame)) g.Clear(Color.FromArgb(23, 28, 40));
        var completed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var board = new FloatingBoard(Screen.FromPoint(Cursor.Position).WorkingArea, false);
        var time = Stopwatch.StartNew();
        int deltas = 0, first = 0, writes = 0;
        bool visibleBeforeEnd = false;
        int drawn = 0, firstPoints = 0, finalPoints = 0, continuations = 0;
        var cb = new ChatCallbacks
        {
            Model = Environment.GetEnvironmentVariable("PILOTO_CHATGPT_MODEL") ?? "",
            Frame = () => Task.FromResult<string?>(Capture.JpegDataUrl(frame)),
            Status = text =>
            {
                if (drawing && text.Contains("action", StringComparison.Ordinal)) throw new InvalidOperationException("raw JSON status");
                if (text.Length < 15) return;
                deltas++;
                if (board.Visible && (board.InkFrames > 1 || drawn > 0)) visibleBeforeEnd = true;
            },
            Act = (_, _) => throw new InvalidOperationException("Unrequested action"),
            StartDrawing = () => new LiveDrawing(async marks =>
            {
                if (writes++ == 0) first = marks.Length;
                if (caption)
                {
                    string label = marks.Single().text!;
                    if (writes == 1) first = label.Length;
                    Console.WriteLine($"Caption: {label.Length} characters at {time.ElapsedMilliseconds}ms");
                }
                else if (stroke)
                {
                    if (board.WaitingPen is { Opacity: > 0 }) continuations++;
                    finalPoints = marks.Single().points!.Length;
                    if (writes == 1) firstPoints = finalPoints;
                    Console.WriteLine($"Stroke: {finalPoints} points at {time.ElapsedMilliseconds}ms");
                }
                else Console.WriteLine($"Start painting {marks.Length} marks at {time.ElapsedMilliseconds}ms");
                board.Streaming = true;
                await board.DrawAsync(marks, CancellationToken.None, snapshot: true);
                drawn = marks.Length;
                File.WriteAllText(backing ? "obj/backing-live.json" : caption ? "obj/caption-live.json" : pace ? "obj/pace-live.json" : stroke ? "obj/stroke-live.json" : "obj/drawing-live.json", System.Text.Json.JsonSerializer.Serialize(marks, Json));
            }, board.Dispose),
            StartWriting = () => new LiveWriting(async text =>
            {
                if (writes++ == 0) first = text.Length;
                Console.WriteLine($"Start painting {text.Length} chars at {time.ElapsedMilliseconds}ms");
                await board.DrawAsync([new InkMark("text", "note", text, 520, 130)], CancellationToken.None, liveText: true);
            }, board.Dispose),
            Done = text => completed.TrySetResult(text),
            Error = message => completed.TrySetException(new InvalidOperationException(message)),
            Selected = model => Console.WriteLine("model=" + model)
        };
        var client = new Subscription(cb, () => new CodexServer());
        try
        {
            await client.Ask(backing ? "Escreva na tela com fundo azul escuro um lembrete de duas linhas sobre fazer uma pausa. Abaixo, com fundo creme claro, escreva outra dica curta sobre respirar. Quero dois textos separados com fundos arredondados que acompanhem cada texto." : caption ? "Desenhe na tela uma única legenda de texto em azul claro, sem moldura, com um poema original de seis versos curtos sobre o céu estrelado. Use apenas uma marca text com quebras de linha, tamanho 30, x 220 e y 200." : pace ? "Desenhe na tela duas estrelas de cinco pontas iguais, grandes e lado a lado, sem preenchimento. Trace cada uma com uma única linha contínua de 11 pontos fechando o contorno. Desenhe primeiro a dourada bem devagar, depois a azul bem rápido. Escreva Devagar e Rápido sob elas. Quero mover e fechar cada estrela junto com sua legenda separadamente." : stroke ? "Desenhe na tela uma onda senoidal azul com três ciclos, em um único traço contínuo de 61 pontos igualmente espaçados na horizontal. Use uma única polyline, com cor e largura antes de points e sem legendas." : drawing ? "Desenhe na tela um farol à beira-mar à noite, com feixe de luz, lua, ondas e duas estrelas. Use pelo menos dez formas coloridas." : "Escreva na tela uma lista de seis dicas curtas para aprender a desenhar. Numere as linhas.");
            var answer = await completed.Task.WaitAsync(TimeSpan.FromSeconds(100));
            Console.WriteLine($"Updates={deltas} writes={writes} visible during generation={visibleBeforeEnd} final={answer.Length}");
            if (backing)
            {
                board.Streaming = false;
                if (board.Marks.Count != 2 || board.Marks.Any(m => !m.Backed) || board.Marks[0].backing == board.Marks[1].backing)
                    throw new TestFailureException("missing distinct text backgrounds");
                using var proof = InkMark.Render(frame.Size, board.Marks);
                proof.Save("obj/backing-live.png", System.Drawing.Imaging.ImageFormat.Png);
                Console.WriteLine("OK two live captions with independent backgrounds");
            }
            if (stroke)
            {
                Console.WriteLine($"Visible tip at {continuations}/{writes - 1} transitions");
                if (board.WaitingPen == null) throw new TestFailureException("Missing final cursor");
                await Task.Delay(750);
                if (board.WaitingPen != null) throw new TestFailureException("Cursor has not faded");
                if (!board.Visible || !visibleBeforeEnd || writes < 2 || firstPoints < 2 || firstPoints >= finalPoints ||
                    board.Archive("Teste").Marks.Single().points?.Length != finalPoints || answer != "Desenho concluído.")
                    throw new InvalidOperationException("Missing partial stroke");
                return;
            }
            if (caption)
            {
                var label = board.Archive("Teste").Marks.Single().text!;
                if (!board.Visible || !visibleBeforeEnd || writes < 2 || first >= label.Length || !label.Contains('\n'))
                    throw new TestFailureException("missing incremental caption");
                return;
            }
            if (pace)
            {
                board.Streaming = false;
                var groups = board.Marks.GroupBy(m => m.group).ToArray();
                if (groups.Length != 2 || groups.Any(g => !g.Any(m => m.action == "text") || !g.Any(m => m.action == "polyline")) ||
                    Application.OpenForms.OfType<AnnotationClose>().Count(h => h.Visible) != 2)
                    throw new TestFailureException("missing independent handles");
                Console.WriteLine("OK two independent stars with captions");
                var stars = board.Archive("Teste").Marks.Where(m => m.action == "polyline").ToArray();
                if (stars.Length != 2 || stars[0].speed is not < 1 || stars[1].speed is not > 1)
                    throw new TestFailureException("missing distinct slow and fast speeds");
                foreach (var star in stars)
                    Console.WriteLine($"Speed {star.speed}x, {star.points!.Length} points, {new InkStroke(star, frame.Size).Seconds:F2}s");
            }
            if (drawing)
            {
                if (!board.Visible || !visibleBeforeEnd || first == 0 || first >= drawn || writes < 2 ||
                    board.Archive("Teste").Marks.Length != drawn || answer != "Desenho concluído.")
                    throw new InvalidOperationException("Missing live drawing");
                return;
            }
            if (!board.Visible || first == 0 || first >= answer.Length || writes < 2 ||
                board.Archive("Teste").Marks.Single().text != answer.Trim() || !visibleBeforeEnd)
                throw new InvalidOperationException("Missing streamed pen frames");
        }
        finally { client.Close(); }
    }
}
