using NAudio.Wave;
using Piloto.Actions;
using Windows.Media.SpeechSynthesis;

namespace Piloto.DesktopTests;

partial class TestPilot
{
    internal void TestBoardVoice()
    {
        LiveFactory = cb => new FakeLive(cb, (_, _) => Task.CompletedTask);
        Context.Config["provider"] = "custom";
        Context.Language = "pt-BR";
        liveProvider = "custom";
        Shown += async (_, _) =>
        {
            try
            {
                await Task.Delay(120);
                var client = (FakeLive)Connect();
                var owner = clientMic = new object();
                using var synth = new SpeechSynthesizer();
                synth.Voice = SpeechSynthesizer.AllVoices.First(v => v.Language == "pt-BR");
                async Task Feed(string phrase)
                {
                    using var stream = await synth.SynthesizeTextToStreamAsync(phrase);
                    using var audio = new WaveFileReader(stream.AsStreamForRead());
                    using var wave = new WaveFormatConversionStream(new WaveFormat(client.Rate, 16, 1), audio);
                    var block = new byte[client.Rate / 25];
                    void Push() => CaptureBlock(owner, client, block, ReviewToken)!();
                    for (int i = 0; i < 15; i++) Push();
                    for (;;)
                    {
                        int read = wave.Read(block, 0, block.Length);
                        if (read == 0) break;
                        Array.Clear(block, read, block.Length - read);
                        Push();
                    }
                    Array.Clear(block);
                    for (int i = 0; i < 24; i++) Push();
                }
                async Task Expect(Task<string> pending, string expected)
                {
                    var result = await pending.WaitAsync(TimeSpan.FromSeconds(24));
                    Console.WriteLine($"Heard {heard.Text} -> {result}");
                    if (!result.Contains(expected, StringComparison.OrdinalIgnoreCase) || client.AudioBlocks != 0 ||
                        client.Asked.Count != 0 || client.Interrupts != 0) throw new TestFailureException("wrong voice route");
                }
                const string quiz = """choose:{"question":"Qual cor?","options":["Verde","Azul","Vermelho"]}""";
                Task<string> Run(string text) => Acts.Execute([new Step("board", text)], false, CancellationToken.None);
                var quizTurn = Run(quiz);
                await Task.Delay(180);
                await WaitForInk(Application.OpenForms.OfType<ChoiceBoard>().Single());
                await Feed("Eu escolho a segunda opção.");
                await Expect(quizTurn, "Azul");
                const string scene = """interact:[{"marks":[{"action":"text","text":"Floresta","x":500,"y":400}],"targets":[{"id":"Floresta","x":500,"y":400,"w":200,"h":100}]}]""";
                var turn = Run(scene);
                await Task.Delay(160);
                await WaitForTargets(Application.OpenForms.OfType<InteractionBoard>().Single());
                await Feed("Eu escolho a floresta.");
                await Expect(turn, "Floresta");
                const string cards = """
                    interact:[{"marks":[{"action":"text","text":"Praia","x":150,"y":350},
                        {"action":"text","text":"Floresta","x":450,"y":350},
                        {"action":"text","text":"Cidade","x":750,"y":350}],
                        "targets":[{"id":"C","x":700,"y":310,"w":220,"h":110},
                            {"id":"A","x":100,"y":310,"w":220,"h":110},
                            {"id":"B","x":400,"y":310,"w":220,"h":110}]}]
                    """;
                async Task SpokenCard(string phrase, string id)
                {
                    var pending = Run(cards);
                    await Task.Delay(160);
                    var board = Application.OpenForms.OfType<InteractionBoard>().Single();
                    await WaitForTargets(board);
                    if (id == "A")
                    {
                        var previous = heard.Text;
                        await Feed("Eu escolho a montanha.");
                        for (int i = 0; i < 240 && heard.Text == previous && !pending.IsCompleted; i++) await Task.Delay(40);
                        Console.WriteLine($"Unknown option: {heard.Text}");
                        if (heard.Text == previous || pending.IsCompleted || board.Chosen != null)
                            throw new TestFailureException("unknown voice option was not rejected");
                    }
                    await Feed(phrase);
                    for (int i = 0; i < 240 && !pending.IsCompleted; i++) await Task.Delay(40);
                    if (!pending.IsCompleted || board.Chosen != id)
                        throw new TestFailureException($"voice selection {phrase} expected {id} got {board.Chosen}");
                    await Expect(pending, $"Selected option: \"{id}\"");
                }
                await SpokenCard("Eu escolho a segunda opção.", "B");
                await SpokenCard("Eu escolho a da direita.", "C");
                await SpokenCard("Eu quero o botão Praia.", "A");
                await Run("rock_paper_scissors");
                var hand = Application.OpenForms.OfType<ChoiceBoard>().Single();
                await WaitForInk(hand);
                await Feed("Eu escolho a tesoura.");
                for (int i = 0; i < 200 && hand.Picked == null; i++) await Task.Delay(50);
                if (hand.Picked != 2) throw new TestFailureException("wrong hand");
                Console.WriteLine(heard.Text);
                hand.Dispose();

                await Run("tic_tac_toe");
                var grid = Application.OpenForms.OfType<FloatingBoard>().Single(b => b.Interactive);
                await WaitForInk(grid);
                await Feed("Minha jogada é B dois.");
                for (int i = 0; i < 200 && grid.Cell(4) != 'X'; i++) await Task.Delay(50);
                if (grid.Cell(4) != 'X') throw new TestFailureException("wrong cell");
                Console.WriteLine(heard.Text);
                grid.Dispose();

                var first = Run(quiz);
                await Task.Delay(180);
                var old = Application.OpenForms.OfType<ChoiceBoard>().Single();
                await WaitForInk(old);
                await Feed("Eu escolho a segunda opção.");
                var row = old.Row(0);
                var point = WindowPointer.Pack(new Point(row.Left + row.Width / 2, row.Top + row.Height / 2));
                SendMessage(old.Handle, 0x201, 1, point);
                SendMessage(old.Handle, 0x202, 0, point);
                if (!old.Answer.IsCompleted) throw new TestFailureException("selection failed");
                await Expect(first, "Verde");
                var replacement = Run(quiz);
                await Task.Delay(180);
                await WaitForInk(Application.OpenForms.OfType<ChoiceBoard>().Single());
                await Task.Delay(600);
                if (replacement.IsCompleted) throw new TestFailureException("late answer");
                OnSpeech("Piloto, minha resposta é vermelho.");
                await Expect(replacement, "Vermelho");
                Console.WriteLine("OK local Whisper, games, stale answer and interactive target");
            }
            catch (Exception e) { Console.WriteLine($"Heard={heard.Text}, status={status.Text}"); Console.WriteLine(e); Environment.ExitCode = 1; }
            finally { Services.Voice.StopClientVoice(); Close(); }
        };
    }
}
