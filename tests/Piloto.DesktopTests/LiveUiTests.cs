// --live-test: the connect() wiring with fake live clients: a second command, late events of a
// replaced turn, Stop during a batch, takeover with a pending or an early-returning ask, and execute() disarming.
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Models;
using Piloto.Tests;
namespace Piloto.DesktopTests;
/// <summary>The --live-test part: the connect() wiring with fake live clients.</summary>
partial class TestPilot
{
    sealed class FakeLive(ChatCallbacks cb, Func<FakeLive, string?, Task> ask) : ILiveClient
    {
        public readonly ChatCallbacks Callbacks = cb;
        public readonly List<string?> Asked = [];
        public int Interrupts, Closes, AudioBlocks;
        public Task Ask(string? text) { Asked.Add(text); return ask(this, text); }
        public void Audio(byte[] data) => AudioBlocks++;
        public void Interrupt() { Interrupts++; Callbacks.Cancel(); }
        public void Close() => Closes++;
        public void Fail(string message) { Close(); Callbacks.Error(message); }
        public Task VoiceReady() => Task.CompletedTask;
        public int Rate => 24000;
    }
    // A Codex transport whose turns get new ids, so a replaced turn's late events are recognizable.
    sealed class CountingCodex : Scenarios.MockCodex
    {
        int turns;
        public override Task<JsonNode?> Request(string method, object? parameters = null)
        {
            if (method == "turn/start") TurnId = "turn" + ++turns;
            return base.Request(method, parameters);
        }
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern nint SendMessage(nint window, int message, nint w, nint l);
    /// <summary>
    /// On Shown, checks voice routes, second command, late events, Stop during a batch, takeover (moves the real mouse), global Esc
    /// and the disarming in execute(), and then the live conversation; returns the pointer at the end.
    /// </summary>
    public void TestLive()
    {
        // Installed before Shown: warm() and every command reach only fake clients, never a saved real connection.
        Func<ChatCallbacks, ILiveClient>? next = null;
        LiveFactory = cb => next?.Invoke(cb) ?? throw new InvalidOperationException("no fake client");
        Context.Config["provider"] = "custom";
        liveProvider = "custom";
        Shown += async (_, _) =>
        {
            void Assert(bool ok, string name) { if (!ok) throw new TestFailureException(name + " • status=" + status.Text); }
            var home = Cursor.Position;
            // A point well inside the primary screen, so the move is never clipped at an edge.
            var area = Screen.PrimaryScreen!.WorkingArea;
            var center = new Point(area.Left + area.Width / 2, area.Top + area.Height / 2);
            async Task Takeover(Func<bool> pending)
            {
                Cursor.Position = center;
                await Task.Delay(120);
                Cursor.Position = new Point(center.X + 220, center.Y + 120);
                for (int i = 0; i < 40 && pending(); i++) await Task.Delay(25);
                Cursor.Position = center;
            }
            try
            {
                await Task.Delay(120);
                StopAll();
                screen.Checked = true;
                Freeze(); await Release(CancellationToken.None);
                // The transcribing path exists only with the wake word on a Whisper connection.
                var saved = Context.Config.DeepClone().AsObject(); var savedProvider = liveProvider;
                foreach (var (id, local, wake, expected) in new[] { ("custom", false, true, true), ("custom", false, false, false),
                    ("chatgpt", true, true, true), ("chatgpt", false, true, false), ("gemini", false, true, false),
                    ("api", false, true, false), ("minicpm", false, true, false), ("ollama", false, true, true) })
                {
                    liveProvider = id; Context.Config["localVoice"] = local; Context.Config["wakeWord"] = wake;
                    Assert(TranscribedVoice == expected, $"voice route {id} local={local} wake={wake}");
                }
                Context.Config = saved; liveProvider = savedProvider;
                // 1. A second command interrupts the first and runs: it must not cancel itself.
                var hold = new TaskCompletionSource();
                FakeLive? fake = null;
                next = cb => fake = new FakeLive(cb, async (self, text) =>
                {
                    self.Callbacks.Status("Thinking…");
                    if (text == "first") await hold.Task;
                    else self.Callbacks.Done("second done");
                });
                input.Text = "first";
                var first = Work(false);
                for (int i = 0; i < 40 && !(fake?.Asked.Count > 0); i++) await Task.Delay(20);
                Assert(fake != null && fake.Asked.SequenceEqual(["first"]) && chatBusy, "first running");
                input.Text = "second";
                await Work(false);
                Assert(fake!.Asked.SequenceEqual(["first", "second"]) && fake.Interrupts == 1 && status.Text == "second done" && !chatBusy,
                    "second replaces the first");
                hold.SetResult();
                await first;
                Assert(status.Text == "second done", "the first request stays quiet");
                // Late callbacks of a stopped client change nothing: no status, busy state, error, frame or action.
                var stale = fake!.Callbacks;
                StopAll();
                status.Text = "idle";
                stale.Status("late status"); stale.Done("late done"); stale.Error("late error"); stale.Arm();
                bool acted = true;
                try
                {
                    await stale.Act([new Piloto.Actions.Step("scroll", dy: 200)], true);
                }
                catch (OperationCanceledException) { acted = false; }
                Assert(status.Text == "idle" && !chatBusy && liveWatch == null && plan == null && !acted && liveClient == null,
                    "late callbacks after Stop");
                var turn = liveTurn;
                stale.Cancel(); stale.Prepare?.Invoke(); stale.Preview?.Invoke("x");
                Assert(await stale.Frame() == "" && (stale.FrameWith == null || await stale.FrameWith(true) == "")
                    && (stale.Point == null || !await stale.Point("Point to the Save button"))
                    && (stale.Observe == null || await stale.Observe("u") == "")
                    && !turn.IsCancellationRequested && liveTurn == turn, "late frame, point, observe and cancel do nothing");
                // A late rejection of a replaced request never fails the client now serving the next one.
                var reject = new TaskCompletionSource();
                var serving = new TaskCompletionSource();
                FakeLive? same = null;
                next = cb => same = new FakeLive(cb, async (self, text) =>
                {
                    self.Callbacks.Status("Thinking…");
                    if (text == "a") { await reject.Task; throw new InvalidOperationException("turn/start failed"); }
                    await serving.Task;
                });
                input.Text = "a";
                var workA = Work(false);
                for (int i = 0; i < 40 && !(same?.Asked.Count > 0); i++) await Task.Delay(20);
                input.Text = "b";
                var workB = Work(false);
                for (int i = 0; i < 40 && same!.Asked.Count < 2; i++) await Task.Delay(20);
                reject.SetResult();
                await workA;
                Assert(same!.Closes == 0 && liveClient == same && status.Text != "turn/start failed",
                    "the late rejection of A stays quiet while B runs");
                serving.SetResult();
                await workB;
                StopAll();
                // 2. Late events of a replaced ChatGPT turn are dropped by its generation.
                StopAll();
                var codex = new CountingCodex();
                Subscription? bot = null;
                next = cb => bot = new Subscription(cb, () => codex);
                input.Text = "first turn";
                await Work(false);
                for (int i = 0; i < 250 && codex.TurnId != "turn1"; i++) await Task.Delay(20);
                input.Text = "second turn";
                await Work(false);
                for (int i = 0; i < 250 && !(codex.TurnId == "turn2" && codex.Messages.Any(m => (string?)m["method"] == "turn/interrupt"));
                    i++) await Task.Delay(20);
                Assert(codex.TurnId == "turn2" && codex.Messages.Any(m => (string?)m["method"] == "turn/interrupt"),
                    "the first turn was interrupted [turn=" + codex.TurnId + " methods="
                    + string.Join(",", codex.Messages.Select(m => (string?)m["method"])) + "]");
                codex.OnEvent!(
                    JsonNode.Parse(
                    """{"method":"item/agentMessage/delta","params":{"threadId":"test","turnId":"turn1","delta":"late"}}""")!.AsObject());
                codex.OnEvent!(
                    JsonNode.Parse(
                    """{"method":"turn/completed","params":{"threadId":"test","turn":{"id":"turn1","status":"completed"}}}""")!.AsObject());
                await Task.Delay(50);
                Assert(status.Text != "late" && status.Text != Tr("Done") && chatBusy, "late events of the replaced turn are ignored");
                codex.OnEvent!(
                    JsonNode.Parse(
                    """{"method":"turn/completed","params":{"threadId":"test","turn":{"id":"turn2","status":"completed"}}}""")!.AsObject());
                await Task.Delay(50);
                Assert(status.Text == Tr("Done") && !chatBusy, "the current turn finishes");
                // 3. Stop ends the batch the client is running.
                StopAll();
                Task<string>? batch = null;
                next = cb => fake = new FakeLive(cb, async (self, _) =>
                {
                    self.Callbacks.Arm();
                    batch = self.Callbacks.Act([new Step("wait"), new Step("wait"), new Step("wait"), new Step("wait")], false);
                    try { await batch; } catch (Exception) { }
                });
                input.Text = "wait please";
                var running = Work(false);
                for (int i = 0; i < 40 && batch == null; i++) await Task.Delay(20);
                Assert(batch != null && liveWatch == null, "batch started with the monitor disarmed");
                var stopped = Environment.TickCount64;
                StopAll();
                try { await batch!.WaitAsync(TimeSpan.FromSeconds(1)); Assert(false, "batch finished after Stop"); }
                catch (OperationCanceledException) { }
                Assert(Environment.TickCount64 - stopped < 700, "Stop cancels the batch at once");
                await running;
                // 4. Physical input while the model decides is a takeover, with the command still pending.
                StopAll();
                var waitTakeover = new TaskCompletionSource();
                next = cb => fake = new FakeLive(cb, async (self, _) =>
                {
                    self.Callbacks.Status("Thinking…");
                    self.Callbacks.Arm();
                    await waitTakeover.Task;
                });
                input.Text = "look";
                var looking = Work(false);
                await Takeover(() => chatBusy);
                Assert(status.Text == Tr("Paused · You took control") && !chatBusy && fake!.Interrupts >= 1, "takeover finishes");
                waitTakeover.SetResult();
                await looking;
                // 5. ... and after ask() has returned (ChatGPT): the monitor and Esc still apply.
                StopAll();
                next = cb => fake = new FakeLive(cb, (self, _) =>
                {
                    self.Callbacks.Status("Thinking…");
                    self.Callbacks.Arm();
                    return Task.CompletedTask;
                });
                input.Text = "early";
                await Work(false);
                Assert(source == null && chatBusy && EscapeStops && liveWatch != null
                    && escapeHook?.Registered == true, $"busy turn after the command returned: the Esc hook is registered " +
                    $"(source={source != null} busy={chatBusy} stops={EscapeStops} watch={liveWatch != null} " +
                        $"hook={escapeHook?.Registered})");
                await Takeover(() => chatBusy);
                Assert(status.Text == Tr("Paused · You took control") && !chatBusy && fake!.Interrupts >= 1,
                    "takeover after an early return");
                // watchEscape(): a first press pauses and keeps Esc for 1050 ms; a second one closes; then the hook is released.
                input.Text = "esc";
                await Work(false);
                Assert(chatBusy && escapeHook?.Registered == true, "registered while busy");
                // The global shortcut fires through its window message, like a physical press.
                SendMessage(escapeHook!.Handle, 0x0312, 0x1B1B, 0);
                await Task.Delay(50);
                Assert(!chatBusy && status.Text == Tr("Paused · Esc again to close") && escapeHook?.Registered == true,
                    "first Esc pauses and stays registered");
                EscapePressed();
                Assert(!Visible && escapeHook?.Registered == false, "second Esc hides the bar and releases Esc at once");
                Show();
                // A first press arms the second for 1050 ms only; Stop ends it too.
                await Task.Delay(1100);
                EscapePressed();
                Assert(escapeHook?.Registered == true, "armed after one press");
                StopAll();
                Assert(escapeHook?.Registered == false, "Stop releases Esc at once");
                // 6. execute() disarms: the batch's own pointer motion is not a takeover.
                StopAll();
                Task<string>? acting = null;
                Cursor.Position = center;
                next = cb => fake = new FakeLive(cb, async (self, _) =>
                {
                    self.Callbacks.Status("Thinking…");
                    self.Callbacks.Arm();
                    await Task.Delay(120);
                    acting = self.Callbacks.Act([new Step("move", x: 300, y: 300), new Step("wait"), new Step("move", x: 700, y: 650),
                        new Step("wait")], false);
                    await acting;
                    self.Callbacks.Done("acted");
                });
                input.Text = "act";
                var acts = Work(false);
                await acts;
                for (int i = 0; i < 80 && status.Text != "acted" && !status.Text.Contains("Paused") && !status.Text.Contains("Pausado");
                    i++) await Task.Delay(25);
                Assert(status.Text == "acted" && fake!.Interrupts == 0, "no takeover during execute()");
                Console.WriteLine(
                    "OK live • second command, late events, Stop during a batch, takeover pending and early, Esc gate, disarm during " +
                    "execute");
                // The live conversation (Gemini in front, the agent behind), off by default.
                await ConversationChecks(Assert, Takeover);
                Console.WriteLine(
                    "OK live conversation • off by default, delegation, progress, state, desktop blocked, busy, result, " +
                    "local stop, parar_agente, Esc, takeover, echo, review, end, idle, hide");
            }
            catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
            finally { Cursor.Position = home; LiveFactory = null; StopAll(); Close(); }
        };
    }
}
