// --agent-test: the agent loop of the bar with fake live clients — an automatic continuation until
// "STATUS: done", the plan shown, a question that stops the loop, the step and time limits, Stop during a pending
// continuation, and agent mode turned off. Only "wait" steps run; no review is ever answered here.
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Agent;
using Piloto.Infrastructure;
using Piloto.Models;
using Piloto.App;
namespace Piloto.DesktopTests;
/// <summary>The --agent-test part: the agent mode loop with fake live clients.</summary>
partial class TestPilot
{
    /// <summary>
    /// On Shown, runs the checks of the agent loop (continuation until STATUS: done and the plan panel, question, idle
    /// continuations, step limit, Stop with a pending continuation, time limit, mode off).
    /// </summary>
    public void TestAgent()
    {
        Func<ChatCallbacks, ILiveClient>? next = null;
        LiveFactory = cb => next?.Invoke(cb) ?? throw new InvalidOperationException("no fake client");
        Context.Config["provider"] = "custom";
        liveProvider = "custom";
        if (!PilotContext.Isolated) throw new InvalidOperationException("tests run isolated");
        Shown += async (_, _) =>
        {
            void Assert(bool ok, string name)
            {
                if (!ok) throw new TestFailureException(name + " • status=" + status.Text);
                Console.WriteLine("OK " + name);
            }
            static JsonNode Plan(params (string Title, string Status)[] items) =>
                new JsonArray(items.Select(i => (JsonNode)new JsonObject { ["title"] = i.Title, ["status"] = i.Status }).ToArray());
            async Task Settle(Func<bool> until) { for (int i = 0; i < 100 && !until(); i++) await Task.Delay(30); }
            async Task Run(string text) { input.Text = text; await Work(false); }
            try
            {
                await Task.Delay(120);
                StopAll();
                Freeze(); await Release(CancellationToken.None);

                // 1. The turn ends with work left: the bar starts the next turn on its own, and "STATUS: done" ends the goal.
                FakeLive? fake = null;
                ChatCallbacks? seen = null;
                next = cb =>
                {
                    seen = cb;
                    return fake = new FakeLive(cb, async (self, text) =>
                        {
                            var cb = self.Callbacks;
                            if (self.Asked.Count == 1)
                            {
                                cb.Plan!(Plan(("Abrir o app", "active"), ("Conferir a tela", "pending")));
                                await cb.Act([new Step("wait")], false);
                                cb.Done("Abri o app.");
                            }
                            else
                            {
                                cb.Plan!(Plan(("Abrir o app", "done"), ("Conferir a tela", "active")));
                                await cb.Act([new Step("wait")], false);
                                cb.Done("**Pronto.** Tudo conferido.\nSTATUS: done");
                            }
                        });
                };
                await Run("abra o app e confira");
                await Settle(() => fake?.Asked.Count >= 2 && !chatBusy);
                Assert(seen!.Agent && seen.AgentPrompt.Contains("Agent mode:") && seen.Rounds >= 30 && seen.Plan != null,
                    "agent connection");
                Assert(fake!.Asked.Count == 2 && fake.Asked[1]!.Contains("Continue working toward the goal")
                    && fake.Asked[1]!.Contains("\"abra o app e confira\""), "automatic continuation: " + string.Join(" | ", fake.Asked));
                Assert(status.Text == "**Pronto.** Tudo conferido." && agentGoal == null && !chatBusy,
                    "done ends the goal and hides the STATUS line");
                Assert(shownPlan.Length == 2 && shownPlan.All(p => p.Status == PlanStatus.Done),
                    "plan shown and closed: " + string.Join(", ", shownPlan.Select(p => p.Title + "=" + p.Status)));
                // The plan panel of the expanded bar, above the answer, inside the bar; the dismiss button hides both.
                await Task.Delay(200);
                var view = (PlanView)ribbon.Controls["plan"]!;
                var answer = ribbon.Controls["answer"]!;
                Assert(compact && view.Visible && view.Items.Length == 2 && view.Top > 0 && view.Bottom <= answer.Top
                    && answer.Bottom <= ClientSize.Height, $"plan panel above the answer: plan={view.Bounds} " +
                    $"answer={answer.Bounds} size={ClientSize}");
                using (var shot = new Bitmap(ClientSize.Width, ClientSize.Height))
                {
                    DrawToBitmap(shot, ClientRectangle);
                    shot.Save("obj/agent-plan.png");
                }
                ((Button)ribbon.Controls["dismiss"]!).PerformClick();
                Assert(!view.Visible && !answer.Visible, "dismiss hides the plan and the answer");
                // A new goal starts with an empty plan.
                BeginGoal("outro");
                Assert(shownPlan.Length == 0 && !view.Visible, "new goal clears the plan");
                EndGoal();

                StopAll();
                var originalFile = Context.PreferencesFile;
                var folder = Directory.CreateTempSubdirectory();
                try
                {
                    Context.PreferencesFile = new Preferences(Path.Combine(folder.FullName, "preferences.json"));
                    next = cb => fake = new FakeLive(cb, (self, _) =>
                    {
                        self.Callbacks.Plan!(Plan(("Primeira etapa", "done"), ("Segunda etapa", "active")));
                        return Task.CompletedTask;
                    });
                    await Run("confira o roteiro privado");
                    var old = fake;
                    await Run("pausar tarefa roteiro");
                    var saved = new PausedTasks(folder.FullName).Read().Single();
                    Assert(old.Closes > 0 && agentGoal == null && saved.Request == "confira o roteiro privado" &&
                        saved.Plan.Length == 2, "pause closes client and persists text and plan");
                    await Run("listar tarefas");
                    Assert(status.Text.Contains("roteiro") && old.Asked.Count == 1, "list stays local");
                    Context.Config["customBaseUrl"] = "https://changed.invalid";
                    await Run("retomar tarefa roteiro");
                    Assert(fake == old && status.Text.Contains("original"), "changed gateway cannot resume");
                    Context.Config.Remove("customBaseUrl");
                    next = cb => fake = new FakeLive(cb, (self, _) => Task.CompletedTask);
                    await Run("retomar tarefa roteiro");
                    Assert(fake != old && fake.Asked.Single()!.EndsWith(saved.Request, StringComparison.Ordinal) &&
                        agentGoal?.Request == saved.Request && shownPlan.SequenceEqual(saved.Plan), "fresh client restores plan");
                    await Run("pausar tarefa");
                    Assert(new PausedTasks(folder.FullName).Read().Single().Request == saved.Request, "second pause preserves original request");
                    await Run("retomar tarefa roteiro");
                    fake.Callbacks.Done("Pronto.\nSTATUS: done");
                    await Settle(() => agentGoal == null);
                    Assert(new PausedTasks(folder.FullName).Read().Length == 0, "done retires saved task");
                }
                finally { StopAll(); Context.PreferencesFile = originalFile; folder.Delete(true); }

                // 2. A question stops the loop even with steps left.
                StopAll();
                next = cb => fake = new FakeLive(cb, async (self, _) =>
                {
                    self.Callbacks.Plan!(Plan(("Escolher perfil", "active"), ("Abrir Gmail", "pending")));
                    await self.Callbacks.Act([new Step("wait")], false);
                    self.Callbacks.Done("Qual perfil devo usar?\nSTATUS: ask");
                });
                await Run("entre no Gmail");
                await Settle(() => !chatBusy);
                await Task.Delay(150);
                Assert(fake.Asked.Count == 1 && status.Text == "Qual perfil devo usar?" && agentGoal == null, "ask stops the loop");

                // 3. A model that ends turns without acting is continued at most twice, then its reply is shown.
                StopAll();
                next = cb => fake = new FakeLive(cb, (self, _) =>
                {
                    self.Callbacks.Plan!(Plan(("Algo", "active")));
                    self.Callbacks.Done("Ainda pensando.");
                    return Task.CompletedTask;
                });
                await Run("faça algo");
                await Settle(() => fake.Asked.Count >= 3 && !chatBusy);
                await Task.Delay(150);
                Assert(fake.Asked.Count == 3 && status.Text == "Ainda pensando." && agentGoal == null,
                    "idle continuations capped: " + fake.Asked.Count);

                // 4. The step limit: the batch over the limit never runs, and the request stops with the message.
                StopAll();
                Context.Config["agentSteps"] = 2;
                int ran = 0;
                next = cb => fake = new FakeLive(cb, async (self, _) =>
                {
                    try
                    {
                        for (int i = 0; i < 3; i++) { await self.Callbacks.Act([new Step("wait")], false); ran++; }
                        self.Callbacks.Done("não devia terminar");
                    }
                    catch (Exception e) { self.Fail(e.Message); }
                });
                await Run("três passos");
                await Settle(() => !chatBusy && source == null);
                Assert(ran == 2 && status.Text == I18n.Tr("Paused after {steps} steps. Ask to continue.", new Dictionary<string,
                    string> { ["steps"] = "2" }) && agentGoal == null, "step limit: ran=" + ran);
                Context.Config.Remove("agentSteps");

                // 5. Stop while a continuation is queued: nothing continues.
                StopAll();
                next = cb => fake = new FakeLive(cb, async (self, _) =>
                {
                    self.Callbacks.Plan!(Plan(("Passo 1", "done"), ("Passo 2", "pending")));
                    await self.Callbacks.Act([new Step("wait")], false);
                    self.Callbacks.Done("Passo 1 feito.");
                    StopAll("Parado.");
                });
                await Run("dois passos");
                await Task.Delay(300);
                Assert(fake.Asked.Count == 1 && status.Text == "Parado." && agentGoal == null && !chatBusy,
                    "Stop wins over a queued continuation");

                // 6. The time limit stops a goal while the model is still thinking.
                StopAll();
                long now = 0;
                AgentClock = () => now;
                var hold = new TaskCompletionSource();
                next = cb => fake = new FakeLive(cb, async (self, _) => { self.Callbacks.Status("Thinking…"); await hold.Task; });
                var thinking = Run("demore");
                await Settle(() => chatBusy);
                now = 5 * 60_000;
                await Settle(() => !chatBusy);
                hold.TrySetResult();
                await thinking;
                Assert(status.Text == I18n.Tr("Paused after {minutes} min. Ask to continue.", new Dictionary<string,
                    string> { ["minutes"] = "5" }) && agentGoal == null && fake.Closes > 0, "time limit stops the goal");
                AgentClock = null;

                // 7. Agent mode off: the plain client, no prompt, no continuation.
                StopAll();
                Context.Config["agentMode"] = false;
                next = cb =>
                {
                    seen = cb;
                    return fake = new FakeLive(cb, (self, _) => { self.Callbacks.Done("Feito."); return Task.CompletedTask; });
                };
                await Run("sem agente");
                await Settle(() => !chatBusy);
                Assert(!seen!.Agent && seen.Rounds == 20 && seen.Plan == null && fake.Asked.Count == 1 && status.Text == "Feito.",
                    "agent mode off");
                Context.Config.Remove("agentMode");
            }
            catch (Exception ex) { Console.WriteLine(ex); Environment.ExitCode = 1; }
            finally { LiveFactory = null; StopAll(); Close(); }
        };
    }
}
