using Piloto.Actions;

namespace Piloto.DesktopTests;

partial class TestPilot
{
    async Task CheckTurnRecovery(string id, bool resume)
    {
        var path = Path.Combine(Path.GetTempPath(), "piloto-turn-" + Guid.Parse(id).ToString("N"));
        var driver = Acts.Driver;
        driver.StartSession(path);
        Task Ask(string text) { input.Text = text; return Work(false); }
        async Task<InteractionBoard> Ready()
        {
            for (int i = 0; i < 180; i++)
            {
                if (Application.OpenForms.OfType<InteractionBoard>().SingleOrDefault() is { ReplyTurn: not null } scene) return scene;
                await Task.Delay(40);
            }
            throw new TestFailureException("missing waiting turn " + status.Text);
        }

        if (!resume)
        {
            const string scenes = """
                interact:[
                  {"marks":[{"action":"text","text":"Abrir","x":450,"y":450}],
                   "targets":[{"id":"Abrir","x":400,"y":400,"w":200,"h":200,"next":1,"points":7}]},
                  {"marks":[{"action":"text","text":"Vez {turn} · Pontos {score}","x":440,"y":350},
                            {"action":"text","text":"Azul","x":450,"y":450}],
                   "targets":[{"id":"Azul","x":400,"y":400,"w":200,"h":200,"points":2}]}]
                """;
            Acts.RequestText = "pedido privado";
            var play = Acts.Execute([new Step("board", scenes)], false, CancellationToken.None);
            var scene = await Ready();
            driver.FlushSession();
            if (Directory.Exists(path)) throw new TestFailureException("automatic storage without consent");
            await Ask("lembrar partidas");
            if (driver.LastGame() is not { Index: 0, Request: null }) throw new TestFailureException("first checkpoint");
            if (!scene.Command("Abrir")) throw new TestFailureException("first choice");
            scene = await Ready();
            for (int i = 0; i < 40 && driver.LastGame()?.Turn != 2; i++) await Task.Delay(50);
            if (driver.LastGame() is not { Index: 1, Turn: 2, Score: 7, History: ["Abrir"], Request: null } ||
                play.IsCompleted || scene.ShowingResult) throw new TestFailureException("turn not saved before exit");
            Console.WriteLine("OK opt-in, waiting turn and score saved without original request");
            // The enclosing mode closes the application while the interaction is still pending.
            return;
        }

        if (driver.HasBoard || driver.LastGame() is not { Turn: 2, Score: 7 })
            throw new TestFailureException("recovery lost or auto-started");
        var restored = Ask("retomar última partida");
        var board = await Ready();
        if (board.Artwork[0].text != "Vez 2 · Pontos 7" || board.Score != 7 || restored.IsCompleted)
            throw new TestFailureException("restored incorrect state");
        await Ask("pausar partida");
        await restored.WaitAsync(TimeSpan.FromSeconds(4));
        if (!board.IsDisposed || driver.LastGame()?.Score != 7) throw new TestFailureException("pause lost checkpoint");
        restored = Ask("continuar última partida");
        board = await Ready();
        if (!board.Command("Azul")) throw new TestFailureException("restored choice refused");
        board = await Ready();
        if (!board.ShowingResult || board.Score != 9 || driver.LastGame() != null || !board.Command("Concluir"))
            throw new TestFailureException("completion did not clear checkpoint");
        await restored.WaitAsync(TimeSpan.FromSeconds(4));
        Console.WriteLine("OK fresh process restored waiting turn, pause, replay and finish at 9 points");
        var other = Acts.Execute([new Step("board", """interact:[{"marks":[{"action":"text","text":"Fim","x":450,"y":450}],"targets":[{"id":"Fim","x":400,"y":400,"w":200,"h":200}]}]""")], false, CancellationToken.None);
        board = await Ready();
        driver.FlushSession();
        if (driver.LastGame() == null) throw new TestFailureException("preference not retained");
        var close = board.Dismiss!;
        var middle = WindowPointer.Pack(new Point(close.Width / 2, close.Height / 2));
        SendMessage(close.Handle, 0x201, 1, middle);
        SendMessage(close.Handle, 0x202, 0, middle);
        try { await other.WaitAsync(TimeSpan.FromSeconds(4)); }
        catch (OperationCanceledException) { }
        if (!board.IsDisposed || driver.LastGame() != null) throw new TestFailureException("closed turn retained");
        await Ask("esquecer partidas");
        if (Directory.EnumerateFileSystemEntries(path).Any()) throw new TestFailureException("forget left data");
        const string once = """interact:[{"marks":[{"action":"text","text":"Olá","x":410,"y":310}],"targets":[{"id":"Olá","x":400,"y":300,"w":200,"h":160}]}]""";
        var paused = Acts.Execute([new Step("board", once)], false, CancellationToken.None);
        await Ready();
        await Ask("pausar partida");
        try { await paused.WaitAsync(TimeSpan.FromSeconds(4)); }
        catch (OperationCanceledException) { }
        if (!driver.HasRecovery || Directory.GetFiles(path).Length != 1)
            throw new TestFailureException("one-time pause incorrectly enabled autosave");
        SetupTray();
        input.Text = "rascunho";
        tray!.ContextMenuStrip!.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == Tr("Resume last game")).PerformClick();
        board = await Ready();
        if (input.Text != "rascunho" || board.Artwork[0].text != "Olá" || !board.Command("Olá"))
            throw new TestFailureException("tray recovery or draft lost");
        board = await Ready();
        if (!board.Command("Concluir")) throw new TestFailureException("cannot end tray game");
        for (int i = 0; i < 80 && Acts.WorkPending; i++) await Task.Delay(40);
        if (Acts.WorkPending || driver.HasRecovery) throw new TestFailureException("pending game not retired");
        Console.WriteLine("OK one-time pause and offline tray resume preserved draft");
        Directory.Delete(path);
        Console.WriteLine("OK X removes game and forgetting removes preference");
    }
}
