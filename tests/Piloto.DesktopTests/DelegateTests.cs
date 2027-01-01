// --delegate-test: the delegate action end to end on the bar with fake live clients: two delegated sub-agents
// run at the same time, their answers come back, their tool is the parallel read-only one and a click or an MCP
// tool is refused; no network, no real input.
using Piloto.Actions;
using Piloto.Models;
using Piloto.App;
namespace Piloto.DesktopTests;
/// <summary>The --delegate-test part: delegated sub-agent turns through the bar's own services.</summary>
partial class TestPilot
{
    /// <summary>
    /// On Shown, runs two delegate steps of one batch: the main fake asks for both, each sub fake waits until both
    /// are running (so a sequential run would fail), reads a file, tries a click and an MCP tool (refused) and answers.
    /// </summary>
    public void TestDelegate()
    {
        Func<ChatCallbacks, ILiveClient>? next = null;
        LiveFactory = cb => next?.Invoke(cb) ?? throw new InvalidOperationException("no fake client");
        Context.Config["provider"] = "custom";
        liveProvider = "custom";
        if (!PilotContext.Isolated) throw new InvalidOperationException("tests run isolated");
        Shown += async (_, _) =>
        {
            void Assert(bool ok, string name) { if (!ok) throw new TestFailureException(name + " • status=" + status.Text); }
            var file = Path.GetFullPath(Path.Combine("obj", "delegate-test.txt"));
            var written = Path.GetFullPath(Path.Combine("obj", "delegate-written.txt"));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "conteudo do arquivo delegado");
            File.Delete(written);
            // The reads would each wait for the person; the acting step below turns the reviews on and confirms its own.
            bool reviews = StepGuard.Confirm;
            StepGuard.Confirm = false;
            try
            {
                await Task.Delay(120);
                StopAll();
                Freeze(); await Release(CancellationToken.None);
                FakeLive? main = null;
                var subs = new List<FakeLive>();
                var subCallbacks = new List<ChatCallbacks>();
                var reads = new List<string?>();
                string? delegated = null, refused = null, mcpRefused = null, first = null, second = null, acted = null;
                int started = 0;
                var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                next = cb =>
                {
                    if (main == null)
                        return main = new FakeLive(cb, async (self, _) =>
                        {
                            delegated = await self.Callbacks.Act([new Step("delegate", "leia " + file),
                                new Step("delegate", "leia de novo " + file)], false);
                            // A named teammate keeps its client between two later tasks (each its own batch).
                            first = await self.Callbacks.Act(
                                [new Step("delegate", "{\"name\":\"t\",\"task\":\"leia " + file + "\"}")], false);
                            second = await self.Callbacks.Act(
                                [new Step("delegate", "{\"name\":\"t\",\"task\":\"leia de novo " + file + "\"}")], false);
                            // An acting sub-agent writes a file: its step opens the bar's review, confirmed here.
                            var confirm = StepGuard.Confirm;
                            StepGuard.Confirm = true;
                            try
                            {
                                var running = self.Callbacks.Act(
                                    [new Step("delegate", "{\"name\":\"w\",\"act\":true,\"task\":\"escreva o arquivo\"}")], false);
                                for (int i = 0; i < 200 && approval == null; i++) await Task.Delay(20);
                                Assert(approval != null && reviewPanel is { Visible: true }, "the acting step asks for confirmation");
                                await Work(true);
                                acted = await running;
                                Assert(plan == null && reviewPanel == null, "the review closes");
                            }
                            finally { StepGuard.Confirm = confirm; }
                            cb.Done("pronto");
                        });
                    subCallbacks.Add(cb);
                    int id = subs.Count;
                    var sub = new FakeLive(cb, async (self, _) =>
                    {
                        // The fourth one may act: it writes a file through the guard.
                        if (id == 3)
                        {
                            self.Callbacks.Done("escrevi: " + await self.Callbacks.Act([new Step("write_file",
                                "{\"path\":\"" + written.Replace('\\', '/') + "\",\"content\":\"escrito pelo subagente\"}")], false));
                            return;
                        }
                        // The third one is the named teammate, asked twice.
                        if (id == 2)
                        {
                            self.Callbacks.Done("colega diz: " + await self.Callbacks.Act([new Step("read_file", file)], false));
                            return;
                        }
                        if (Interlocked.Increment(ref started) == 2) both.TrySetResult();
                        // A sequential run would wait here alone and time out.
                        await both.Task.WaitAsync(TimeSpan.FromSeconds(5));
                        var read = await self.Callbacks.Act([new Step("read_file", file)], false);
                        reads.Add(read);
                        try { await self.Callbacks.Act([new Step("click", x: 10, y: 10)], false); }
                        catch (InvalidDataException e) { refused = e.Message; }
                        try { await self.Callbacks.Act([new Step("mcp", "{\"server\":\"x\",\"tool\":\"y\"}")], false); }
                        catch (InvalidDataException e) { mcpRefused = e.Message; }
                        self.Callbacks.Done("o arquivo diz: " + read);
                    });
                    subs.Add(sub);
                    return sub;
                };
                input.Text = "delegue a leitura";
                await Work(false);
                for (int i = 0; i < 100 && (delegated == null || !delegated.Contains("o arquivo diz")); i++) await Task.Delay(30);
                Assert(delegated != null && delegated.Split("o arquivo diz").Length - 1 == 2,
                    "both answers come back: " + delegated);
                Assert(subs.Count == 2 && subs.All(s => s.Asked.Count == 1), "one task each");
                Assert(subCallbacks.All(c => c.Rounds == SubagentRunner.Rounds
                    && c.Preferences.Contains("read-only research sub-agent")), "the sub-agents' prompt and rounds");
                for (int i = 0; i < subCallbacks.Count; i++)
                {
                    var actions = subCallbacks[i].Tool["parameters"]!["properties"]!["steps"]!["items"]!["properties"]!["action"]!["enum"]!
                        .AsArray().Select(a => (string)a!).ToArray();
                    if (i < 2) Assert(actions.Order().SequenceEqual(Subagent.ParallelAllowed.Order()),
                        "the filtered parallel tool: " + string.Join(",", actions));
                    else if (i == 2) Assert(actions.Order().SequenceEqual(Subagent.Allowed.Order()),
                        "the named sub-agent's tool: " + string.Join(",", actions));
                    else Assert(actions.Contains("click") && !actions.Contains("delegate"),
                        "the acting sub-agent's tool: " + string.Join(",", actions));
                }
                Assert(reads.Count == 2 && reads.All(t => t != null && t.Contains("conteudo do arquivo delegado")),
                    "the nested reads ran");
                Assert(refused != null && refused.Contains("can only read"), "a click is refused: " + refused);
                Assert(mcpRefused != null && mcpRefused.Contains("only read MCP"), "an MCP tool is refused: " + mcpRefused);
                Assert(subs.All(s => s.Closes >= 1), "the sub-agents' clients are closed");
                Assert(subs.Count == 3, "the named sub-agent is created once: " + subs.Count);
                Assert(subs[2].Asked.Count == 2, "both tasks went to the same sub-agent: " + subs[2].Asked.Count);
                Assert(first != null && first.Contains("colega diz") && second != null && second.Contains("colega diz"),
                    "the teammate answers twice: " + first + " / " + second);
                Assert(acted != null && acted.Contains("escrevi"), "the acting sub-agent answers: " + acted);
                Assert(File.Exists(written) && File.ReadAllText(written) == "escrito pelo subagente",
                    "the acting sub-agent wrote the file");
                Console.WriteLine("OK delegate");
            }
            finally
            {
                StepGuard.Confirm = reviews;
                File.Delete(file); File.Delete(written);
                LiveFactory = null; StopAll(); Close();
            }
        };
    }
}