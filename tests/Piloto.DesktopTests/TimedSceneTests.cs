using Piloto.Actions;

namespace Piloto.DesktopTests;

partial class TestPilot
{
    static async Task CheckDrive()
    {
        var states = Interaction.Parse("interact:" + File.ReadAllText("docs/impulso.json"))!;
        using var scene = new InteractionBoard(new Rectangle(80, 80, 1050, 600), states);
        await scene.Reveal(CancellationToken.None);
        var turn = scene.ReplyTurn;
        var sprite = Application.OpenForms.OfType<MotionLayer.Sprite>().Single();
        var start = sprite.Left;
        nint Center(string id)
        {
            var box = states[0].targets.Single(t => t.id == id).Bounds(scene.Size);
            return WindowPointer.Pack(new Point(box.Left + box.Width / 2, box.Top + box.Height / 2));
        }
        var right = Center("Direita");
        var left = Center("Esquerda");
        SendMessage(scene.Input.Handle, 0x201, 1, right);
        await Task.Delay(310);
        if (sprite.Left < start + 10 || !scene.Input.Capture || scene.ReplyTurn != null)
            throw new TestFailureException("drive did not accelerate " + (sprite.Left - start));
        SendMessage(scene.Input.Handle, 0x202, 0, right);
        var velocity = scene.SaveTurn().Physics!.Bodies.Single().Vx;
        var released = sprite.Left;
        await Task.Delay(160);
        if (sprite.Left <= released || scene.SaveTurn().Physics!.Bodies.Single().Vx >= velocity ||
            scene.ReplyTurn != turn || scene.Answer.IsCompleted)
            throw new TestFailureException("drive did not coast");
        SendMessage(scene.Input.Handle, 0x201, 1, left);
        await Task.Delay(550);
        SendMessage(scene.Input.Handle, 0x200, 1, right);
        if (scene.Input.Capture || scene.SaveTurn().Physics!.Bodies.Single().Vx >= 0)
            throw new TestFailureException("drive reverse or pointer exit failed");
        SendMessage(scene.Input.Handle, 0x201, 1, right);
        scene.Input.Capture = false;
        if (scene.ReplyTurn != turn || !scene.Command("Direita"))
            throw new TestFailureException("drive capture cancellation or voice pulse failed");
        await Task.Delay(230);
        if (scene.Answer.IsCompleted || !scene.Command("Concluir") || !scene.Answer.IsCompletedSuccessfully)
            throw new TestFailureException("drive finish failed");
        Console.WriteLine("OK held thrust, release, coast, reverse, pointer exit, lost capture, label and finish");
    }

    static async Task CheckTimedScene()
    {
        var cards = InteractionArchive.Read("docs/tres-cartas.pilotopartida");
        using (var board = new InteractionBoard(Monitors.All, cards.Scenes))
        {
            await board.RestoreTurn(cards, CancellationToken.None);
            var drawn = new HashSet<string>();
            for (int i = 0; i < 4; i++)
            {
                var current = board.SaveTurn();
                var button = cards.Scenes[current.Index].targets.Single(t => t.id == (i < 3 ? "Sortear" : "Fim"));
                var rect = button.Bounds(board.Size);
                var point = WindowPointer.Pack(new Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2));
                var prior = board.ReplyTurn;
                PostMessage(board.Input.Handle, 0x201, 1, point);
                PostMessage(board.Input.Handle, 0x202, 0, point);
                for (int j = 0; j < 200 && !board.Answer.IsCompleted &&
                    (board.ReplyTurn == null || board.ReplyTurn == prior); j++) await Task.Delay(40);
                if (i < 3 && !drawn.Add(board.Artwork.Single(m => m.text is "Sol" or "Lua" or "Mar").text!))
                    throw new TestFailureException("repeated card");
            }
            if (!board.Answer.IsCompletedSuccessfully || board.Chosen != "Fim")
                throw new TestFailureException("card game did not finish");
            Console.WriteLine("OK saved model deck via mouse clicks: " + string.Join(", ", drawn));
        }
        var demo = InteractionArchive.Read("docs/memoria-cores.pilotopartida");
        using (var memory = new InteractionBoard(Monitors.All, demo.Scenes))
        {
            await memory.RestoreTurn(demo, CancellationToken.None);
            var colors = new HashSet<string>();
            for (int round = 0; round < 3; round++)
            {
                if (!memory.Command(round == 0 ? "Começar" : "Repetir")) throw new TestFailureException("deal missing");
                await WaitForTargets(memory);
                string color = memory.Artwork[2].fill switch
                {
                    "#F4BE44" => "Amarelo", "#4DCCFF" => "Azul", "#73E3A8" => "Verde",
                    _ => throw new TestFailureException("middle color")
                };
                if (!colors.Add(color)) throw new TestFailureException("duplicate memory round");
                var initial = memory.ReplyTurn;
                if (round > 0 && !memory.Command("Já memorizei")) throw new TestFailureException("skip missing");
                for (int i = 0; i < 200 && (memory.ReplyTurn == null || initial == memory.ReplyTurn); i++) await Task.Delay(45);
                if (!memory.Command(color)) throw new TestFailureException("memory cards did not turn over");
                await WaitForTargets(memory);
                if (memory.Score != round + 1) throw new TestFailureException("memory score");
            }
            if (!memory.Command("Terminar")) throw new TestFailureException("memory exit");
            Console.WriteLine("OK three different memory rounds, timer, skip and score: " + string.Join(", ", colors));
        }
        const string data = """
            interact:[
              {"marks":[{"action":"text","text":"Espere {seconds}","x":210,"y":200,"size":24},
                        {"action":"text","text":"Pular","x":210,"y":400}],
               "targets":[{"id":"Pular","x":180,"y":370,"w":200,"h":100}],
               "after":{"ms":1700,"next":1,"points":-1}},
              {"marks":[{"action":"text","text":"Sua vez · {score}","x":210,"y":200,"size":24},
                        {"action":"text","text":"Jogar","x":210,"y":400}],
               "targets":[{"id":"Jogar","x":180,"y":370,"w":200,"h":100,"points":3}],
               "after":{"ms":1100,"points":-2}}]
            """;
        var states = Interaction.Parse(data)!;
        var area = new Rectangle(350, 180, 680, 390);
        using var scene = new InteractionBoard(area, states);
        await scene.Reveal(CancellationToken.None);
        var first = scene.ReplyTurn;
        if (first == null || scene.Artwork[0].text != "Espere 2") throw new TestFailureException("timer not armed");
        var close = scene.Dismiss?.Location;
        for (int i = 0; i < 35 && scene.Artwork[0].text != "Espere 1"; i++) await Task.Delay(35);
        if (scene.Artwork[0].text != "Espere 1" || close == null || scene.Dismiss?.Location != close)
            throw new TestFailureException("countdown or close button moved");
        var saved = scene.SaveTurn();
        if (saved.RemainingMs is not (> 0 and <= 1000)) throw new TestFailureException("remaining time missing");
        if (!scene.WithPausedTurn(snapshot =>
        {
            var end = Environment.TickCount64 + 1150;
            while (Environment.TickCount64 < end) { Application.DoEvents(); Thread.Sleep(15); }
            if (scene.Answer.IsCompleted || scene.Score != 0 || scene.Command("Pular"))
                throw new TestFailureException("timer or input escaped pause");
        })) throw new TestFailureException("pause refused");
        for (int i = 0; i < 150 && (scene.ReplyTurn == null || scene.ReplyTurn == first); i++) await Task.Delay(35);
        if (scene.Artwork[0].text != "Sua vez · -1" || scene.Command("Pular") || !scene.Command("Jogar"))
            throw new TestFailureException("timed transition failed");
        var response = await scene.Answer.WaitAsync(TimeSpan.FromSeconds(2));
        await Task.Delay(1250);
        if (!response.Contains("Jogar") || scene.Score != 2 || scene.Answer.Result != response)
            throw new TestFailureException("late timeout replaced selection");
        scene.Dispose();
        using var restored = new InteractionBoard(area, states);
        await restored.RestoreTurn(saved, CancellationToken.None);
        if (restored.Artwork[0].text != "Espere 1") throw new TestFailureException("timer restarted");
        string timeout = await restored.Answer.WaitAsync(TimeSpan.FromSeconds(7));
        if (!timeout.Contains("without a user selection") || timeout.Contains("Selected option") ||
            restored.Score != -3 || restored.Command("Jogar") || restored.Artwork[0].text != "Sua vez · -3")
            throw new TestFailureException("timeout forged a gesture or repeated score");
        Console.WriteLine("OK timed scene countdown, paused save, local transition, choice wins, resumed timeout without a click");
    }
}
