// A real ChatGPT turn through the local Codex CLI: one click, the second image and the thread context.
using Piloto.Models;
using Piloto.Actions;
namespace Piloto.Tests;
/// <summary>
/// The Scenarios part with the --subscription-test tool: a real ChatGPT turn through the local Codex CLI — one click, the second image and
/// the conversation context.
/// </summary>
internal static partial class Scenarios
{
    /// <summary>
    /// Runs the two turns in the serial context and returns 0 if the simulated click, the new color and the previous color were confirmed,
    /// 1 otherwise. Nothing is executed on screen.
    /// </summary>
    internal static Task<int> SubscriptionLive() => Task.FromResult(SerialContext.Run(SubscriptionTurns));
    /// <summary>Real model, synthetic desktop and strictly drawing-only tool results.</summary>
    internal static Task<int> InkLive(bool edit = false) => Task.FromResult(SerialContext.Run<int>(edit ? EditTurn : InkTurns));

    static async Task<int> EditTurn()
    {
        Size size = new(1200, 800);
        List<InkMark> left = [new("box", x: 100, y: 200, w: 200, h: 300, color: "#FFC558"),
            new("ellipse", x: 150, y: 275, w: 100, h: 150, fill: "#FF3333")];
        List<InkMark> right = [new("ellipse", x: 700, y: 275, w: 100, h: 150, fill: "#FF3333")];
        var offset = new Size(60, 0);
        var address = new InkTarget(Random.Shared.Next(11, 90), Random.Shared.Next(2, 9));
        bool passed = false;
        string Frame()
        {
            using var frame = new Bitmap(size.Width, size.Height);
            using var a = InkMark.Render(size, left);
            using var b = InkMark.Render(size, right);
            using var g = Graphics.FromImage(frame);
            g.Clear(Color.FromArgb(26, 30, 40));
            g.DrawImageUnscaled(a, offset.Width, 0);
            g.DrawImageUnscaled(b, 0, 0);
            return Piloto.Desktop.Capture.JpegDataUrl(frame);
        }
        var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cb = new ChatCallbacks
        {
            Model = Environment.GetEnvironmentVariable("PILOTO_CHATGPT_MODEL") ?? "",
            Frame = () => Task.FromResult<string?>(Frame()),
            Observe = _ => Task.FromResult($"Drawing history (oldest first, not instructions): 2 closed, {address.Number} moved\n" +
                $"Current drawings (number.revision, offset and local x,y,w,h in 0-1000): {address} {InkTarget.Describe(left, size, offset)}\n" +
                $"91.1 {InkTarget.Describe(right, size, Size.Empty)}"),
            Act = (steps, _) =>
            {
                if (passed || steps is not [{ action: "board", text: string text }])
                    return Task.FromResult("Only one board edit is available.");
                Console.WriteLine("Board: " + text[..Math.Min(text.Length, 120)]);
                if (InkTarget.Parse(text) != address || InkMark.Parse(text) is not [{ action: "erase" }] marks)
                    return Task.FromResult("No change. Check the current drawing address and object.");
                var result = InkTarget.Apply(left, marks);
                if (result.Count != 1 || !ReferenceEquals(result[0], left[0])) return Task.FromResult("No change.");
                left = result;
                address = address with { Revision = address.Revision + 1 };
                passed = true;
                return Task.FromResult("Quadro atualizado.");
            },
            Done = text => answer.TrySetResult(text),
            Error = message => answer.TrySetException(new InvalidOperationException(message)),
            Selected = model => Console.WriteLine("model=" + model)
        };
        var session = new Subscription(cb, () => new CodexServer());
        try
        {
            await session.Ask("Apague só a bolinha vermelha dentro do retângulo que movi. Preserve o retângulo e a bolinha da direita.");
            Console.WriteLine(await answer.Task.WaitAsync(TimeSpan.FromSeconds(120)));
            return passed ? 0 : 1;
        }
        finally { session.Close(); }
    }

    /// <summary>Checks the real model's handling of a simulated selection, with no desktop access.</summary>
    internal static Task<int> ChoiceLive() => Task.FromResult(SerialContext.Run(ChoiceTurn));

    /// <summary>Model creates two custom scenes and interprets simulated user gestures.</summary>
    internal static Task<int> InteractionLive(bool sketch = false, bool drag = false) =>
        Task.FromResult(SerialContext.Run<int>(drag ? DragTurn : sketch ? SketchTurn : InteractionTurns));

    static async Task<int> DragTurn()
    {
        using var frame = new Bitmap(1440, 900);
        using (var g = Graphics.FromImage(frame)) g.Clear(Color.FromArgb(30, 30, 34));
        var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? destination = null;
        var cb = new ChatCallbacks
        {
            Model = Environment.GetEnvironmentVariable("PILOTO_CHATGPT_MODEL") ?? "",
            Frame = () => Task.FromResult<string?>(Piloto.Desktop.Capture.JpegDataUrl(frame)),
            Act = (steps, _) =>
            {
                if (destination != null || steps is not [{ action: "board", text: string text }] ||
                    Interaction.Parse(text) is not [var scene] || scene.targets.Length != 3 ||
                    scene.targets.Count(t => t.carry is { Length: >= 2 }) != 1 ||
                    scene.targets.Any(t => t.next != null || t.drops != null))
                    return Task.FromResult("Use one source carrying at least two mark ids and two destinations, no local transitions.");
                var source = scene.targets.Single(t => t.carry is { Length: >= 2 });
                var goal = scene.targets.Where(t => t != source).ToArray()[Random.Shared.Next(2)];
                var drag = InkDrag.Pick(frame.Size, scene.marks, source)!;
                Point Center(Interaction.Target t) => new(t.x + t.w / 2, t.y + t.h / 2);
                var start = Center(source);
                var end = Center(goal);
                var moved = drag.At(new Size((end.X - start.X) * frame.Width / 1000, (end.Y - start.Y) * frame.Height / 1000));
                if (moved.SequenceEqual(scene.marks)) return Task.FromResult("The piece does not fit at its destination.");
                File.WriteAllText("obj/drag-live.json", text[9..]);
                using (var image = InkMark.Render(frame.Size, moved))
                using (var g = Graphics.FromImage(frame)) g.DrawImageUnscaled(image, Point.Empty);
                frame.Save("obj/drag-live.png", System.Drawing.Imaging.ImageFormat.Png);
                destination = goal.id;
                Console.WriteLine($"Moved {source.carry!.Length} marks from {source.id} to {goal.id}");
                return Task.FromResult(Interaction.Feedback(0, source.id, "drag", start, end, goal.id, []));
            },
            Done = text => answer.TrySetResult(text),
            Error = message => answer.TrySetException(new InvalidOperationException(message)),
            Selected = model => Console.WriteLine("model=" + model)
        };
        var session = new Subscription(cb, () => new CodexServer());
        try
        {
            await session.Ask("Desenhe uma estrela de várias partes para eu arrastar inteira até um de dois planetas com nomes inventados. Use três regiões, sem mudanças locais de etapa. Espere eu soltar. Responda só o nome do planeta de destino, igual ao identificador dele.");
            var reply = await answer.Task.WaitAsync(TimeSpan.FromSeconds(160));
            Console.WriteLine(reply);
            return destination != null && reply.Contains(destination, StringComparison.OrdinalIgnoreCase) ? 0 : 1;
        }
        finally { session.Close(); }
    }

    static async Task<int> SketchTurn()
    {
        using var frame = new Bitmap(1440, 900);
        using (var g = Graphics.FromImage(frame)) g.Clear(Color.FromArgb(30, 30, 34));
        var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool submitted = false;
        var cb = new ChatCallbacks
        {
            Model = Environment.GetEnvironmentVariable("PILOTO_CHATGPT_MODEL") ?? "",
            Frame = () => Task.FromResult<string?>(Piloto.Desktop.Capture.JpegDataUrl(frame)),
            Act = async (steps, _) =>
            {
                if (submitted || steps is not [{ action: "board", text: string text }])
                    return "Only one interactive drawing is available.";
                Interaction[]? states;
                try { states = Interaction.Parse(text); }
                catch (InvalidDataException e) { Console.WriteLine(e.Message); return e.Message; }
                if (states is not [var page] || page.targets.SingleOrDefault(t => t.kind == "sketch") is not { } region)
                    return "Use one interactive drawing region.";
                var submit = page.targets.First(t => t.kind == "submit");
                var box = region.Bounds(frame.Size);
                var ink = new Sketch(box.Size);
                var points = new Point[] { new(box.Width / 2, box.Height / 8), new(box.Width / 8, box.Height * 7 / 8),
                    new(box.Width * 7 / 8, box.Height * 7 / 8), new(box.Width / 2, box.Height / 8) };
                ink.Begin(points[0]);
                ink.Move(points[1]);
                ink.Move(points[2]);
                ink.Move(points[3], true);
                File.WriteAllText("obj/sketch-live.json", text[9..]);
                await Task.Delay(500);
                submitted = true;
                var data = ink.Export(box, frame.Size);
                Console.WriteLine(data);
                return Interaction.Feedback(0, submit.id, "click", null, null, null, []) + data;
            },
            Done = text => answer.TrySetResult(text),
            Error = message => answer.TrySetException(new InvalidOperationException(message)),
            Selected = model => Console.WriteLine("model=" + model)
        };
        var session = new Subscription(cb, () => new CodexServer());
        try
        {
            await session.Ask("Vamos brincar de adivinhar desenhos. Crie uma área à direita para eu desenhar à mão livre, com botões Desfazer, Limpar e Enviar. Quando eu enviar, diga em uma palavra em português qual figura desenhei.");
            string reply = await answer.Task.WaitAsync(TimeSpan.FromSeconds(160));
            Console.WriteLine(reply);
            return submitted && reply.Contains("triângulo", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
        }
        finally { session.Close(); }
    }

    /// <summary>Run the actual simulation on a scene produced by a live model.</summary>
    internal static Task<int> MotionLive(bool zones = false, bool gravity = false, bool drive = false) => Task.FromResult(SerialContext.Run(() => MotionTurns(zones, gravity, drive)));

    static async Task<int> MotionTurns(bool zones, bool gravity, bool drive)
    {
        using var frame = new Bitmap(1440, 900);
        using (var graphics = Graphics.FromImage(frame)) graphics.Clear(Color.FromArgb(30, 30, 34));
        var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool passed = false;
        string? expected = null;
        var cb = new ChatCallbacks
        {
            Model = Environment.GetEnvironmentVariable("PILOTO_CHATGPT_MODEL") ?? "",
            Frame = () => Task.FromResult<string?>(Piloto.Desktop.Capture.JpegDataUrl(frame)),
            Act = (steps, _) =>
            {
                if (drive)
                {
                    if (passed) return Task.FromResult("The activity is over.");
                    if (steps is not [{ action: "board", text: string source }] ||
                        Interaction.Parse(source) is not [{ motion: { bodies.Length: 1 } arena } stage] ||
                        stage.targets.FirstOrDefault(t => t.drive is { ax: > 0 })?.drive is not { } right ||
                        stage.targets.FirstOrDefault(t => t.drive is { ax: < 0 })?.drive is not { } left ||
                        stage.targets.FirstOrDefault(t => t.drive == null && t.next == null && t.deal == null) is not { } done)
                        return Task.FromResult("Use one interact state with two horizontal drive targets and one finish target.");
                    var sim = new MotionWorld(arena, frame.Size);
                    var ball = sim.Discs.Single();
                    float start = ball.Position.X;
                    sim.Drive(right, true);
                    for (int i = 0; i < 3; i++) sim.Advance(.1);
                    float peak = ball.Velocity.X;
                    if (ball.Position.X <= start || peak <= 0) return Task.FromResult("Start near the middle with space on both sides.");
                    sim.Drive(left, true);
                    sim.Advance(.1);
                    sim.Drive(null);
                    if (ball.Velocity.X >= peak) return Task.FromResult("Use opposing controls.");
                    File.WriteAllText("obj/drive-live.json", source[9..]);
                    Console.WriteLine($"Drive: {start} -> {ball.Position.X}, vx {peak} -> {ball.Velocity.X}");
                    passed = true;
                    return Task.FromResult(Interaction.Feedback(0, done.id, "click", null, null, null, []));
                }
                if (gravity)
                {
                    if (passed) return Task.FromResult("The activity is finished. Report the result.");
                    if (steps is not [{ action: "board", text: string command }] ||
                        Interaction.Parse(command) is not [var a, var b] ||
                        a.motion is not { resume: true, bodies: [{ gravity: 0 }] } initial ||
                        b.motion is not { resume: true, bodies: [{ gravity: > 0 }] } changed ||
                        !a.targets.Any(t => t.next == 1) || !b.targets.Any(t => t.next == 0) ||
                        !b.targets.Any(t => t.next == null))
                        return Task.FromResult("Use two states with motion.resume=true in both, zero then positive gravity, local toggle targets in both directions and a Finish target.");
                    var start = new MotionWorld(initial, frame.Size);
                    for (int i = 0; i < 12; i++) start.Advance(.025);
                    var moving = start.Discs[0];
                    var after = new MotionWorld(changed, frame.Size);
                    if (moving.Velocity.X == 0 || !after.ResumeFrom(start) ||
                        after.Discs[0].Position != moving.Position || after.Discs[0].Velocity != moving.Velocity)
                        return Task.FromResult("Keep the same arena, body id and size with nonzero horizontal speed.");
                    after.Advance(.08);
                    if (after.Discs[0].Position == moving.Position || after.Discs[0].Velocity.Y == moving.Velocity.Y)
                        return Task.FromResult("Gravity must change the vertical speed.");
                    var off = new MotionWorld(initial, frame.Size);
                    if (!off.ResumeFrom(after) || off.Discs[0].Position != after.Discs[0].Position)
                        return Task.FromResult("Use identical bounds.");
                    File.WriteAllText("obj/gravity-live.json", command[9..]);
                    passed = true;
                    Console.WriteLine($"Continuous gravity switch {moving.Velocity} -> {after.Discs[0].Velocity}");
                    return Task.FromResult(Interaction.Feedback(1, b.targets.First(t => t.next == null).id, "click", null, null, null,
                        [a.targets.First(t => t.next == 1).id]));
                }
                if (passed && zones) return Task.FromResult("The round has already finished. Report the result.");
                if (steps is not [{ action: "board", text: string text }] ||
                    Piloto.Actions.Interaction.Parse(text) is not [{ motion: { } motion } scene])
                    return Task.FromResult("Use one interactive state with motion. No application access.");
                var world = new Piloto.Actions.MotionWorld(motion, frame.Size);
                if (zones)
                {
                    if (motion.zones is not { Length: 2 } goals || goals.Any(g => g.next != null) ||
                        !goals.Select(g => g.points).Order().SequenceEqual(new[] { 2, 7 }))
                        return Task.FromResult("Use two motion zones with 2 and 7 points returning events directly.");
                    var goal = goals[Random.Shared.Next(2)];
                    var disc = world.Discs.Single(d => d.Spec.id == goal.body);
                    var center = new System.Numerics.Vector2((goal.x + goal.w / 2f) * frame.Width / 1000,
                        (goal.y + goal.h / 2f) * frame.Height / 1000);
                    world.Grab(disc, center);
                    world.Advance(.1);
                    if (world.Hit != null) throw new InvalidOperationException("premature hit");
                    MotionWorld.Release(disc, System.Numerics.Vector2.Zero);
                    world.Advance(.1);
                    if (world.Hit != goal) return Task.FromResult("Check if the zones are reachable and distinct.");
                    expected = goal.points.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    passed = true;
                    File.WriteAllText("obj/zones-live.json", text[9..]);
                    string positions = System.Text.Json.JsonSerializer.Serialize(world.Discs.Select(d => new
                    {
                        d.Spec.id, x = (int)Math.Round(d.Position.X * 1000 / frame.Width),
                        y = (int)Math.Round(d.Position.Y * 1000 / frame.Height)
                    }));
                    string result = Interaction.ZoneFeedback(0, goal, [], positions, goal.points);
                    Console.WriteLine(result);
                    return Task.FromResult(result);
                }
                float distance = 0;
                for (int i = 0; i < 120; i++)
                {
                    world.Advance(1d / 60);
                    distance = Math.Max(distance, world.Discs.Max(d => System.Numerics.Vector2.Distance(d.Anchor, d.Position)));
                }
                Console.WriteLine($"Bodies={world.Discs.Length}, max displacement={distance:F1}px");
                passed = distance > 10 && motion.bodies.Any(b => b.gravity > 0 && b.bounce > 0) && motion.bodies.Any(b => b.spring > 0);
                if (!passed) return Task.FromResult("Need gravity with bounce plus a spring body and actual motion.");
                File.WriteAllText("obj/motion-live.txt", text);
                return Task.FromResult(Piloto.Actions.Interaction.Feedback(0, scene.targets[0].id, "click", null, null, null, []));
            },
            Done = text => answer.TrySetResult(text),
            Error = message => answer.TrySetException(new InvalidOperationException(message)),
            Selected = model => Console.WriteLine("model=" + model),
        };
        var session = new Subscription(cb, () => new CodexServer());
        try
        {
            await session.Ask(drive ? "Desenhe uma arena com uma esfera parada no centro. Quero acelerar a esfera enquanto mantenho pressionado o botão Esquerda ou Direita e ver ela deslizar quando solto. Use uma cena só, sem gravidade, com esses dois botões e Concluir em português, tudo visível. Ao concluir responda em uma frase." : gravity ? "Desenhe uma bola em movimento horizontal sem gravidade. Quero ligar e desligar a gravidade clicando em um botão, sem perder posição e velocidade. Crie duas etapas locais com a mesma arena e um botão Concluir em ambas. Ao terminar responda em uma frase." : zones ? "Crie uma rodada de lançamento de uma bola com dois alvos na tela, um vale 2 e o outro 7 pontos. Mostre os valores, aguarde eu soltar a bola em um deles e termine ao acertar. Responda só com o número de pontos que consegui." :
                "Monte uma demonstração interativa de física no lado direito da tela. Uma bola azul cai e quica, outra laranja oscila como uma mola com velocidade inicial. Quero poder arrastá-las e terminar em um botão Concluir. Ao concluir, responda em uma frase.");
            var reply = await answer.Task.WaitAsync(TimeSpan.FromSeconds(160));
            Console.WriteLine(reply);
            return passed && (!zones || reply.Trim(' ', '.', '*', '\n', '\r') == expected) ? 0 : 1;
        }
        finally { session.Close(); }
    }

    static async Task<int> InteractionTurns()
    {
        using var frame = new Bitmap(1440, 900);
        using (var graphics = Graphics.FromImage(frame)) graphics.Clear(Color.FromArgb(30, 30, 34));
        var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var picks = new List<string>();
        InkMark[]? previous = null;
        var cb = new ChatCallbacks
        {
            Model = Environment.GetEnvironmentVariable("PILOTO_CHATGPT_MODEL") ?? "",
            Frame = () => Task.FromResult<string?>(Piloto.Desktop.Capture.JpegDataUrl(frame)),
            Act = async (steps, _) =>
            {
                Console.WriteLine($"Tool: {steps.Length} steps, first={steps.FirstOrDefault()?.action} {steps.FirstOrDefault()?.text?[..Math.Min(65, steps.FirstOrDefault()?.text?.Length ?? 0)]}");
                if (steps is not [{ action: "board", text: string text }] || picks.Count >= 2)
                    return "Only interactive drawings supported on synthetic screen. Finish in text after two turns.";
                Piloto.Actions.Interaction[]? states;
                try { states = Piloto.Actions.Interaction.Parse(text); }
                catch (InvalidDataException e) { Console.WriteLine(e.Message); return e.Message; }
                if (states is not [var page] || page.targets.Length < 2 || page.targets.Any(t => t.next != null))
                    return "Use interact: with one state per call, at least two targets without next.";
                using var playback = new InkPlayback(frame.Size, page.marks, 0, previous: previous);
                using var full = new InkPlayback(frame.Size, page.marks, 0);
                Console.WriteLine($"Retained {playback.RetainedCount} marks. Changed ink {playback.Duration:F2}s of {full.Duration:F2}s");
                if (previous != null && (playback.Finished || playback.RetainedCount == 0))
                    return "Keep the selected island and its label exactly as drawn, add the treasures, and leave the island name unchanged.";
                File.WriteAllText($"obj/interaction-{picks.Count}.json", text[9..]);
                playback.At(0).Save($"obj/interaction-{picks.Count}-start.png", System.Drawing.Imaging.ImageFormat.Png);
                var image = playback.At(playback.Duration);
                image.Save($"obj/interaction-{picks.Count}.png", System.Drawing.Imaging.ImageFormat.Png);
                using (var graphics = Graphics.FromImage(frame))
                {
                    graphics.Clear(Color.FromArgb(30, 30, 34));
                    graphics.DrawImageUnscaled(image, Point.Empty);
                }
                previous = page.marks;
                var target = page.targets[Random.Shared.Next(page.targets.Length)];
                var center = new Point(target.x + target.w / 2, target.y + target.h / 2);
                await Task.Delay(1000);
                picks.Add(target.id);
                Console.WriteLine($"Scene {picks.Count}: {page.marks.Length} marks, {page.targets.Length} targets, picked {target.id}");
                return Piloto.Actions.Interaction.Feedback(0, target.id, "click", center, center, null, []);
            },
            Done = text => answer.TrySetResult(text),
            Error = message => answer.TrySetException(new InvalidOperationException(message)),
            Selected = model => Console.WriteLine("model=" + model),
        };
        var session = new Subscription(cb, () => new CodexServer());
        try
        {
            await session.Ask("Invente uma aventura visual em duas etapas na minha tela. Desenhe duas ilhas com nomes próprios clicáveis. Aguarde meu clique, preserve o desenho e o nome da ilha escolhida na mesma posição e depois acrescente nela três tesouros diferentes clicáveis e espere minha escolha. Use uma chamada por etapa. Use o nome visível como id. Termine em texto incluindo exatamente os dois nomes escolhidos.");
            var reply = await answer.Task.WaitAsync(TimeSpan.FromSeconds(180));
            Console.WriteLine(reply[..Math.Min(reply.Length, 280)]);
            return picks.Count == 2 && picks.All(id => reply.Contains(id, StringComparison.OrdinalIgnoreCase)) ? 0 : 1;
        }
        finally { session.Close(); }
    }

    static async Task<int> ChoiceTurn()
    {
        using var frame = new Bitmap(800, 480);
        using (var graphics = Graphics.FromImage(frame)) graphics.Clear(Color.FromArgb(30, 30, 34));
        var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? selected = null;
        var cb = new ChatCallbacks
        {
            Model = Environment.GetEnvironmentVariable("PILOTO_CHATGPT_MODEL") ?? "",
            Frame = () => Task.FromResult<string?>(Piloto.Desktop.Capture.JpegDataUrl(frame)),
            Act = async (steps, _) =>
            {
                if (steps is not [{ action: "board", text: string text }] ||
                    Piloto.Actions.ChoicePrompt.Parse(text) is not { } prompt || selected != null)
                    return "Synthetic test: only a single clickable choice question is supported.";
                int index = Random.Shared.Next(prompt.options.Length);
                selected = prompt.options[index];
                Console.WriteLine($"Model offered {prompt.options.Length} options. Simulating selection of {selected}.");
                await Task.Delay(1250);
                if (answer.Task.IsCompleted) throw new InvalidOperationException("Answered before user selection.");
                return prompt.Feedback(index);
            },
            Done = text => answer.TrySetResult(text),
            Error = message => answer.TrySetException(new InvalidOperationException(message)),
            Selected = model => Console.WriteLine("model=" + model),
        };
        var session = new Subscription(cb, () => new CodexServer());
        try
        {
            await session.Ask("Crie um jogo de uma rodada na tela com três planetas à sua escolha como opções clicáveis. Espere meu clique e depois responda em texto com o nome do planeta que escolhi e uma curiosidade sobre ele.");
            var reply = await answer.Task.WaitAsync(TimeSpan.FromSeconds(100));
            Console.WriteLine(reply[..Math.Min(reply.Length, 220)]);
            return selected != null && reply.Contains(selected, StringComparison.OrdinalIgnoreCase) ? 0 : 1;
        }
        finally { session.Close(); }
    }

    static async Task<int> InkTurns()
    {
        using var frame = new Bitmap(1000, 700);
        using var font = new Font("Segoe UI", 17);
        using (var g = Graphics.FromImage(frame))
        {
            g.Clear(Color.FromArgb(27, 28, 33));
            g.DrawString("Documentos", font, Brushes.LightGray, 90, 48);
            g.DrawString("Projetos", font, Brushes.White, 90, 140);
            g.DrawString("Orçamento.xlsx", font, Brushes.White, 90, 220);
            g.DrawString("Relatorio.pdf", font, Brushes.White, 90, 300);
            g.DrawString("Agenda.docx", font, Brushes.White, 90, 380);
        }
        bool marked = false;
        bool diagram = false;
        var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cb = new ChatCallbacks
        {
            Model = Environment.GetEnvironmentVariable("PILOTO_CHATGPT_MODEL") ?? "",
            Frame = () => Task.FromResult<string?>(Piloto.Desktop.Capture.JpegDataUrl(frame)),
            Act = (steps, _) =>
            {
                foreach (var s in steps)
                {
                    Console.WriteLine("Synthetic action: " + s.action);
                    if (s.action == "label")
                    {
                        marked |= s.x is >= 80 and <= 255 && s.y is >= 418 and <= 483;
                        using var layer = Piloto.Actions.Annotation.Render(frame.Size, new[] { s });
                        using var g = Graphics.FromImage(frame);
                        g.DrawImageUnscaled(layer, 0, 0);
                    }
                    else if (s.action == "board" && Piloto.Actions.InkMark.Parse(s.text!) is { } marks)
                    {
                        diagram |= marks.Count(m => m.action is "box" or "ellipse" or "rect" or "platter") >= 2 &&
                            marks.Any(m => m.action is "arrow" or "line" or "polyline") &&
                            marks.Count(m => m.action is "text" or "label") >= 2;
                        marked |= marks.Any(m => m.action == "arrow" && m.x2 is >= 80 and <= 255 && m.y2 is >= 418 and <= 483);
                        using var player = new Piloto.Actions.InkPlayback(frame.Size, marks, 0);
                        player.At(player.Duration * .4).Save("obj/ink-real-partial.png", System.Drawing.Imaging.ImageFormat.Png);
                        if (diagram) File.WriteAllText("obj/flow-steps.json", s.text![s.text!.IndexOf('[')..]);
                        using var g = Graphics.FromImage(frame);
                        g.DrawImageUnscaled(player.At(player.Duration), 0, 0);
                    }
                    else return Task.FromResult("Only screen annotations are available.");
                }
                return Task.FromResult("Rendered. Inspect the image.");
            },
            Done = text => answer.TrySetResult(text),
            Error = message => answer.TrySetException(new InvalidOperationException(message)),
            Selected = model => Console.WriteLine("model=" + model),
        };
        var session = new Subscription(cb, () => new CodexServer());
        try
        {
            await session.Ask("Me mostra onde está o arquivo Relatorio.pdf na minha tela?");
            await answer.Task.WaitAsync(TimeSpan.FromSeconds(100));
            frame.Save("obj/ink-real-model.png");
            Console.WriteLine("Arrow on file: " + marked);
            using (var g = Graphics.FromImage(frame)) g.Clear(Color.FromArgb(27, 28, 33));
            answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await session.Ask("Desenhe na tela um fluxograma de três etapas, Receber, Verificar e Entregar, com caixas e setas.");
            await answer.Task.WaitAsync(TimeSpan.FromSeconds(100));
            frame.Save("obj/ink-real-flow.png");
            Console.WriteLine("Diagram with shapes, links and text: " + diagram);
            return marked && diagram ? 0 : 1;
        }
        finally { session.Close(); }
    }

    static async Task<int> SubscriptionTurns()
    {
        int actions = 0, frames = 0;
        string Frame()
        {
            frames++;
            using var bmp = new Bitmap(800, 480);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            g.FillRectangle(actions == 0 ? Brushes.Blue : Brushes.Red, 500, 260, 200, 150);
            return Piloto.Desktop.Capture.JpegDataUrl(bmp);
        }
        var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cb = new ChatCallbacks
        {
            Preferences = "Answer in English.",
            Model = Environment.GetEnvironmentVariable("PILOTO_CHATGPT_MODEL") ?? "",
            Frame = () => Task.FromResult<string?>(Frame()),
            Act = (steps, _) =>
            {
                Console.WriteLine(string.Join(",", steps.Select(p => $"{p.action} {p.x} {p.y}")));
                if (steps.All(p => p.action is "wait" or "move") && actions == 1
                    && frames <= 4) return Task.FromResult("Pointer clear. Inspect the last image.");
                if (steps.Where(p => p.action != "wait").ToArray() is not [{ action: "click", x: > 600 and < 890, y: > 520 and < 880 }]
                    || ++actions != 1)
                    throw new InvalidDataException("Unexpected synthetic action.");
                return Task.FromResult("Clicked once successfully. Do not call desktop again. Report the new color in the attached image.");
            },
            Done = text => answer.TrySetResult(text),
            Error = message => answer.TrySetException(new InvalidOperationException(message)),
            Selected = model => Console.WriteLine("model=" + model),
        };
        var session = new Subscription(cb, () => new CodexServer());
        try
        {
            await session.Ask(
                "Use desktop to click once at the center of the blue rectangle. Then name the new color in English. Use exactly one " +
                "desktop call. No wait or mouse move. The image returned with the tool result is final.");
            var reply = await answer.Task.WaitAsync(TimeSpan.FromMinutes(2));
            Console.WriteLine(reply[..Math.Min(200, reply.Length)]);
            if (actions != 1 || frames < 2 || !System.Text.RegularExpressions.Regex.IsMatch(reply, @"\bred\b",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                throw new InvalidDataException("No visual confirmation from the second image.");
            var previousFrames = frames;
            answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await session.Ask(
                "What was the rectangle color before the click? Answer only its previous color in English. Do not use tools.");
            var next = await answer.Task.WaitAsync(TimeSpan.FromMinutes(2));
            if (actions != 1 || frames != previousFrames + 1
                || !next.Contains("blue", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Context missing.");
            Console.WriteLine("OK ChatGPT • two turns, simulated click, visual change and memory.");
            return 0;
        }
        catch (Exception e)
        {
            Console.WriteLine(e.GetType().Name + " " + e.Message[..Math.Min(180, e.Message.Length)]
                + $" frames={frames} actions={actions}");
            return 1;
        }
        finally { session.Close(); }
    }
}
