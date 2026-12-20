using Piloto.Actions;

namespace Piloto.DesktopTests.Modes;

/// <summary>Show the same progressive ink used by board actions or export frames for visual checks.</summary>
internal sealed class PenDemoMode : TestMode
{
    internal override string Flag => "--pen-demo";

    static IEnumerable<InkMark[]> WritingSteps()
    {
        var header = new InkMark("text", id: "title", text: "Antes da apresentação", x: 95, y: 110, size: 36, color: "#86EED3");
        var line = new InkMark("line", x: 95, y: 258, x2: 875, y2: 258, color: "#4EA7D2", width: 2);
        var list = new InkMark("text", id: "list", text: "1. Conferir os gráficos", x: 95, y: 330, size: 30);
        foreach (string more in new[] { "", "\n2. Revisar a conclusão", "\n3. Enviar a versão final" })
        {
            list = list with { text = list.text + more };
            yield return [header, line, list];
        }
    }

    static async Task ShowWriting(FloatingBoard board)
    {
        bool initial = true;
        foreach (var marks in WritingSteps())
        {
            if (board.IsDisposed) return;
            await board.DrawAsync(initial ? marks : [marks[^1]], CancellationToken.None);
            initial = false;
            Console.WriteLine($"Text step: {board.InkFrames} frames");
            await Task.Delay(750);
        }
    }

    // Prefix lengths recorded by --writing-live --stroke. Replay uses the local pen clock.
    static IEnumerable<InkMark[]> StrokeSteps()
    {
        var wave = InkMark.Parse("draw:" + File.ReadAllText("docs/onda.json"))!.Single();
        foreach (int count in new[] { 2, 4, 12, 20, 24, 32, 40, 44, 52, 61 })
            yield return [wave with { points = wave.points![..count] }];
    }

    // Text lengths observed in --writing-live --caption. Reuse the production clock.
    static IEnumerable<InkMark[]> CaptionSteps()
    {
        var poem = InkMark.Parse("draw:" + File.ReadAllText("docs/poema.json"))!.Single();
        foreach (var length in new[] { 1, 32, poem.text!.Length })
            yield return [poem with { text = poem.text[..length] }];
    }

    static async Task ShowStroke(FloatingBoard board, bool caption)
    {
        foreach (var marks in caption ? CaptionSteps() : StrokeSteps())
        {
            if (board.IsDisposed) return;
            await board.DrawAsync(marks, CancellationToken.None, snapshot: true);
            Console.WriteLine($"{marks[0].points?.Length ?? marks[0].text!.Length} samples, {board.InkFrames} frames");
            if (board.WaitingPen is not { Opacity: 1 }) throw new TestFailureException("Missing pen between batches");
        }
        await Task.Delay(750);
        if (board.WaitingPen != null) throw new TestFailureException("Pen stayed after end of stroke");
    }

    static void ExportWriting(bool stroke, bool caption)
    {
        var directory = Directory.CreateDirectory(caption ? "obj/caption-frames" : stroke ? "obj/stroke-frames" : "obj/writing-frames");
        using var frame = new Bitmap(800, 450);
        InkMark[]? previous = null;
        int number = 0;
        InkPlayback.Cursor? incoming = null;
        foreach (var marks in caption ? CaptionSteps() : stroke ? StrokeSteps() : WritingSteps())
        {
            using var playback = new InkPlayback(frame.Size, marks, 0, previous: previous, stream: stroke || caption, incoming: incoming);
            double hold = caption ? (marks[0].text!.Length > 32 ? 1.5 : 0) : stroke ? (marks[0].points!.Length == 61 ? 1.2 : 0) : .75;
            for (int i = 0; i < (playback.Duration + hold) * 30; i++)
            {
                using (var g = Graphics.FromImage(frame))
                {
                    g.Clear(Color.FromArgb(21, 29, 43));
                    var seconds = i / 30d;
                    var image = playback.At(seconds);
                    if ((stroke || caption) && playback.Finished)
                        image = playback.Rest(InkPlayback.FadeAfter((seconds - playback.Duration) * 1000));
                    g.DrawImageUnscaled(image, Point.Empty);
                }
                frame.Save(Path.Combine(directory.FullName, $"{number++:D4}.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            playback.At(playback.Duration);
            incoming = playback.Tail;
            previous = marks;
        }
        Console.WriteLine($"Exported {number} frames of incremental ink");
    }

    static void ExportHighlights()
    {
        var directory = Directory.CreateDirectory("obj/highlight-frames");
        using var frame = new Bitmap(800, 450);
        using var ink = new Bitmap(frame.Width, frame.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var title = new Font("Segoe UI", 23, FontStyle.Bold, GraphicsUnit.Pixel);
        using var body = new Font("Segoe UI", 19, GraphicsUnit.Pixel);
        Step[] steps = [new("label", "Atlas.pdf", 219, 541), new("box", "Prazo", 695, 554, 204, 96)];
        for (int i = 0; i < 102; i++)
        {
            using (var g = Graphics.FromImage(frame))
            {
                g.Clear(Color.FromArgb(21, 29, 43));
                g.DrawString("Documentos", title, Brushes.White, 60, 36);
                g.DrawString("Entrega", body, Brushes.LightSteelBlue, 570, 76);
                for (int row = 0; row < 3; row++)
                {
                    int y = 133 + row * 122;
                    g.DrawLine(Pens.SlateGray, 60, y - 13, 738, y - 13);
                    g.DrawString(new[] { "Roteiro.docx", "Atlas.pdf", "Orçamento.xlsx" }[row], body, Brushes.White, 130, y);
                    g.DrawString(new[] { "12 de maio", "15 de maio", "20 de maio" }[row], body, Brushes.White, 570, y);
                }
                int index = i < 35 ? 0 : 1;
                float phase = index == 0 ? i / 20f : (i - 35) / 32f;
                Annotation.PaintSteps(ink, steps.Take(index + 1), false, steps[index], Math.Min(1, phase));
                g.DrawImageUnscaled(ink, Point.Empty);
            }
            frame.Save(Path.Combine(directory.FullName, $"{i:D4}.png"), System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    static void ExportInteraction(bool adaptive)
    {
        var directory = Directory.CreateDirectory(adaptive ? "obj/adaptive-frames" : "obj/adventure-frames");
        using var frame = new Bitmap(1440, 900);
        InkMark[]? previous = null;
        int number = 0;
        for (int turn = 0; turn < 2; turn++)
        {
            string prefix = adaptive ? "adaptive" : "interaction";
            var page = Interaction.Parse("interact:" + File.ReadAllText($"obj/{prefix}-{turn}.json"))![0];
            var layout = ButtonLabels.Layout(frame.Size, page.marks, page.targets);
            using var playback = new InkPlayback(frame.Size, layout, 0, previous: previous);
            double pace = turn == 0 ? 1 : Math.Max(1, playback.Duration / 2.5);
            int last = (int)Math.Ceiling(playback.Duration * 30 / pace);
            for (int i = 0; i <= last + 45; i++)
            {
                using (var g = Graphics.FromImage(frame))
                {
                    g.Clear(Color.FromArgb(30, 30, 34));
                    g.DrawImageUnscaled(playback.At(i / 30d * pace), Point.Empty);
                }
                frame.Save(Path.Combine(directory.FullName, $"{number++:D4}.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            Console.WriteLine($"Turn {turn + 1}: retained {playback.RetainedCount} of {page.marks.Length} marks");
            previous = layout;
        }
        Console.WriteLine($"Frames: {number}");
    }

    static void ExportMotion(bool track)
    {
        var directory = Directory.CreateDirectory(track ? "obj/flight-frames" : "obj/motion-frames");
        var scene = Interaction.Parse("interact:" + File.ReadAllText(track ? "docs/voo.json" : "docs/movimento.json"))![0];
        var canvas = track ? new Size(1440, 900) : new Size(1600, 900);
        var world = new MotionWorld(scene.motion!, canvas);
        var layout = ButtonLabels.Layout(canvas, scene.marks, scene.targets);
        using var playback = new InkPlayback(canvas, layout, 0, world: world);
        using var stage = InkMark.Render(canvas, layout);
        using var frame = new Bitmap(track ? canvas.Width : 800, 900);
        int last = (int)Math.Ceiling(playback.Duration * 30);
        for (int i = 0; i <= last + (track ? 240 : 120); i++)
        {
            using (var g = Graphics.FromImage(frame))
            {
                g.Clear(Color.FromArgb(21, 29, 43));
                if (!track) g.TranslateTransform(-812, 0);
                if (i <= last) g.DrawImageUnscaled(playback.At(i / 30d), Point.Empty);
                else
                {
                    world.Advance(1d / 30);
                    g.DrawImageUnscaled(stage, Point.Empty);
                    foreach (var disc in world.Discs)
                    {
                        using var sprite = disc.Render();
                        g.DrawImageUnscaled(sprite, Point.Empty + disc.FrameOffset);
                    }
                }
            }
            frame.Save(Path.Combine(directory.FullName, $"{i:D4}.png"), System.Drawing.Imaging.ImageFormat.Png);
        }
        Console.WriteLine($"Physics starts after frame {last}.");
    }

    static void ExportTurns()
    {
        var directory = Directory.CreateDirectory("obj/turn-frames");
        var screen = new Rectangle(0, 0, 1600, 1000);
        using var board = new FloatingBoard(screen, true);
        using var choices = new ChoiceBoard(screen, null);
        using var image = new Bitmap(720, 720);
        int frame = 0;
        void Clip(Size size, List<InkMark> marks, int keep, double seconds, double hold, Point offset)
        {
            using var playback = new InkPlayback(size, marks, keep);
            for (int i = 0; i < (seconds + hold) * 30; i++)
            {
                using (var g = Graphics.FromImage(image))
                {
                    g.Clear(Color.FromArgb(21, 29, 43));
                    g.DrawImageUnscaled(playback.At(Math.Min(1, i / (30 * seconds)) * playback.Duration), offset);
                }
                image.Save(Path.Combine(directory.FullName, $"{frame++:D4}.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        var match = new TicTacToe();
        void Grid(double hold) => Clip(screen.Size, board.GameMarks(out int keep, match), keep,
            FloatingBoard.TurnDuration(match), hold, new Point(-919, -161));
        Grid(.55);
        match.Play(0);
        Grid(.83);
        match.Reply();
        Grid(1.2);
        Clip(choices.Size, choices.TurnMarks(), 0, choices.TurnDuration, 1.2, new Point(192, 173));
        Console.WriteLine($"Exported {frame} frames.");
    }

    static void ExportButtons()
    {
        var size = new Size(1440, 900);
        using var proof = new Bitmap(1000, 575);
        using var g = Graphics.FromImage(proof);
        g.Clear(Color.FromArgb(21, 29, 43));
        foreach (var (name, y, top) in new[] { ("gravidade", 800, 0), ("voo", 848, 110), ("bolas", 765, 213) })
        {
            var page = Interaction.Parse("interact:" + File.ReadAllText($"docs/{name}.json"))![0];
            var labels = ButtonLabels.Layout(size, page.marks, page.targets);
            using var playback = new InkPlayback(size, labels, 0);
            var frame = playback.At(playback.Duration);
            g.DrawImage(frame, new Rectangle(0, top, 1000, 103), new Rectangle(220, y * 9 / 10, 1000, 103), GraphicsUnit.Pixel);
        }
        InkMark[] buttons = [
            new("platter", x: 225, y: 400, w: 170, h: 100, color: "#126D79"),
            new("text", x: 232, y: 415, size: 27, text: "Escolher outro destino"),
            new("platter", x: 435, y: 400, w: 170, h: 100, color: "#494778"),
            new("text", x: 445, y: 420, size: 27, text: "Próxima etapa\nagora"),
            new("platter", x: 645, y: 400, w: 170, h: 100, color: "#276B5D"),
            new("text", x: 665, y: 420, size: 27, text: "Voltar")];
        using var sample = InkMark.Render(size, ButtonLabels.Layout(size, buttons));
        g.DrawImage(sample, new Rectangle(0, 330, 1000, 115), new Rectangle(249, 348, 1000, 115), GraphicsUnit.Pixel);
        InkMark[] cards = [
            new("platter", x: 225, y: 400, w: 170, h: 115, color: "#126D79"),
            new("text", x: 230, y: 410, size: 28, text: "Praia"),
            new("text", x: 269, y: 465, size: 18, text: "Sol e mar", color: "#ACEFED"),
            new("platter", x: 435, y: 400, w: 170, h: 115, color: "#494778"),
            new("text", x: 440, y: 420, size: 28, text: "Cidade"),
            new("text", x: 465, y: 465, size: 18, text: "Museus e cafés", color: "#D5CEFF"),
            new("platter", x: 645, y: 400, w: 170, h: 115, color: "#276B5D"),
            new("text", x: 667, y: 420, size: 28, text: "Serra"),
            new("text", x: 650, y: 460, size: 18, text: "Trilhas e cachoeiras", color: "#B1FAD8")];
        using var stack = InkMark.Render(size, ButtonLabels.Layout(size, cards));
        g.DrawImage(stack, new Rectangle(0, 445, 1000, 130), new Rectangle(249, 348, 1000, 130), GraphicsUnit.Pixel);
        proof.Save("obj/botoes.png", System.Drawing.Imaging.ImageFormat.Png);
    }

    static void ShowCursor()
    {
        var overlay = CursorOverlay.Shared;
        var work = Screen.FromPoint(Cursor.Position).WorkingArea;
        Point At(double x, double y) => new(work.Left + (int)(work.Width * x), work.Top + (int)(work.Height * y));
        Point[] route = [At(.48, .35), At(.65, .48), At(.48, .61), At(.33, .44), At(.48, .35)];
        using var timer = new System.Windows.Forms.Timer { Interval = 16 };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int clicked = -1;
        overlay.ShowAt(route[0]);
        overlay.SetStatus("Piloto");
        timer.Tick += (_, _) =>
        {
            double elapsed = watch.Elapsed.TotalSeconds;
            int segment = (int)(elapsed / 1.6);
            if (segment >= route.Length - 1)
            {
                overlay.HideOverlay();
                Application.ExitThread();
                return;
            }
            double t = elapsed - segment * 1.6;
            var b = route[segment + 1];
            if (t >= .35 && clicked != segment) overlay.Follow(b);
            if (t >= .65 && clicked != segment) { overlay.PressAt(b); clicked = segment; }
        };
        timer.Start();
        Application.Run();
    }

    protected override void Execute()
    {
        if (Args.Contains("--pointer-demo")) { ShowCursor(); return; }
        if (Args.Contains("--export-panels"))
        {
            var size = new Size(1440, 900);
            using var image = new Bitmap(size.Width, 450);
            using var graphics = Graphics.FromImage(image);
            graphics.Clear(Color.FromArgb(23, 28, 40));
            var states = Interaction.Parse("interact:" + File.ReadAllText("obj/panels-live.json"))!;
            foreach (var group in Interaction.Panels(states))
            {
                var opening = group[0];
                using var painted = InkMark.Render(size, ButtonLabels.Layout(size, opening.marks, opening.targets));
                graphics.DrawImageUnscaled(painted, 0, -170);
            }
            image.Save("obj/paineis.png", System.Drawing.Imaging.ImageFormat.Png);
            return;
        }
        if (Args.Contains("--export-buttons")) { ExportButtons(); return; }
        if (Args.Contains("--export-writing")) { ExportWriting(Args.Contains("--stroke"), Args.Contains("--caption")); return; }
        if (Args.Contains("--export-highlights")) { ExportHighlights(); return; }
        if (Args.Contains("--export-interaction")) { ExportInteraction(Args.Contains("--adaptive")); return; }
        if (Args.Contains("--export-motion")) { ExportMotion(Args.Contains("--track")); return; }
        if (Args.Contains("--export-turns")) { ExportTurns(); return; }
        bool pace = Args.Contains("--pace");
        bool lighthouse = Args.Contains("--lighthouse");
        bool brushes = Args.Contains("--brushes");
        bool flow = Args.Contains("--flow") && Args.Contains("--export-frames");
        bool trip = Args.Contains("--trip");
        var page = trip ? Interaction.Parse("interact:" + File.ReadAllText("docs/viagem.json"))![0] : null;
        var marks = page != null ? ButtonLabels.Layout(new Size(1440, 900), page.marks, page.targets) :
            InkMark.Parse("draw:" + File.ReadAllText(Args.Contains("--backing") ? "docs/lembretes.json" : pace ? "docs/ritmo.json" : lighthouse ? "docs/farol.json" : flow ? "obj/flow-steps.json" : brushes ? "docs/canetas.json" : "docs/caneta.json"))!;
        if (Args.Contains("--export-frames"))
        {
            var size = trip || pace ? new Size(1440, 900) : lighthouse ? new Size(960, 600) : flow ? new Size(1000, 700) : new Size(900, 600);
            using var playback = new InkPlayback(size, marks, 0);
            var directory = Directory.CreateDirectory(pace ? "obj/pace-frames" : trip ? "obj/trip-frames" : lighthouse ? "obj/lighthouse-frames" : flow ? "obj/flow-frames" : brushes ? "obj/brush-frames" : "obj/pen-frames");
            using var image = new Bitmap(size.Width, size.Height);
            using var ending = trip ? new InkPlayback(size,
                InteractionResult.Layout("Você escolheu Serra!", size, new Rectangle(Point.Empty, size),
                    new Point(size.Width / 2, size.Height / 2)).marks, 0, previous: marks) : null;
            var change = playback.Duration + 1.4;
            var duration = change + (ending == null ? 0 : ending.Duration + 2);
            for (int i = 0; i < duration * 30; i++)
            {
                using (var g = Graphics.FromImage(image))
                {
                    g.Clear(Color.FromArgb(21, 29, 43));
                    var time = i / 30d;
                    g.DrawImageUnscaled(ending != null && time >= change ? ending.At(time - change) : playback.At(time), Point.Empty);
                }
                image.Save(Path.Combine(directory.FullName, $"{i:D4}.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            Console.WriteLine($"Duration {duration:F2} s");
            return;
        }
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        int width = Math.Min(900, Math.Min(area.Width, area.Height * 3 / 2));
        var box = new Rectangle(area.Right - width, area.Top + (area.Height - width * 2 / 3) / 2, width, width * 2 / 3);
        if (lighthouse || pace) box = new Rectangle(area.Right - width, area.Top + (area.Height - width * 5 / 8) / 2, width, width * 5 / 8);
        if (Args.Contains("--backing")) box = area;
        using var board = new FloatingBoard(box, false);
        using var timer = new System.Windows.Forms.Timer { Interval = 50 };
        Task? run = null;
        timer.Tick += (_, _) =>
        {
            run ??= Args.Contains("--stroke") || Args.Contains("--caption") ? ShowStroke(board, Args.Contains("--caption")) : Args.Contains("--writing") ? ShowWriting(board) : board.DrawAsync(marks, CancellationToken.None);
            if (board.IsDisposed || run.IsFaulted || run.IsCompleted && Args.Contains("--verify-pen"))
                Application.ExitThread();
        };
        timer.Start();
        Application.Run();
        if (run?.IsFaulted == true) throw run.Exception!;
        Console.WriteLine($"Painted {board.InkFrames} frames.");
    }
}
