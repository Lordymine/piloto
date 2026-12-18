// --realtime-test: the OpenAI Realtime client through connect() — a fake socket, the real review panel, no network.
using System.Text.Json.Nodes;
using Piloto.Models;
using Piloto.Tests;
using Piloto.App;
namespace Piloto.DesktopTests;
/// <summary>The --realtime-test part: the OpenAI Realtime client with a fake socket.</summary>
partial class TestPilot
{
    /// <summary>
    /// On Shown, checks the typed request with an image, the review, the audio blocked during the review, the interruption, the empty id,
    /// Stop and the refusal without a key; no network.
    /// </summary>
    public void TestRealtime()
    {
        Scenarios.FakeRealtimeSocket? socket = null;
        LiveFactory = cb => new RealtimeLive("fake", cb, (_, _) => socket = new Scenarios.FakeRealtimeSocket());
        Context.Config["provider"] = "api";
        liveProvider = "api";
        if (!PilotContext.Isolated) throw new InvalidOperationException("tests run isolated");
        Piloto.Connection.Providers.IsolatedEnv!["OPENAI_API_KEY"] = "sk-test";
        Shown += async (_, _) =>
        {
            try
            {
                static JsonObject Ev(object value) => System.Text.Json.JsonSerializer.SerializeToNode(value)!.AsObject();
                await Task.Delay(120);
                StopAll();
                Freeze(); await Release(CancellationToken.None);
                // A typed request takes the common command path: connect(), then ask with a fresh frame.
                input.Text = "What is on this screen?";
                var typed = Work(false);
                for (int i = 0; i < 60 && socket == null; i++) await Task.Delay(25);
                var first = socket ?? throw new TestFailureException("no connection: " + status.Text + " | " + liveProvider + " | "
                    + Context.Config["provider"]);
                first.Open();
                await typed;
                for (int i = 0; i < 80 && !first.Sent.Any(s => (string?)s["type"] == "response.create"); i++) await Task.Delay(25);
                if (!first.Sent.Any(s => (string?)s["type"] == "conversation.item.create"
                    && s["item"]?["content"]?[0]?["type"]?.ToString() == "input_image")) throw new TestFailureException(
                    "request without an image");
                var session = (RealtimeLive)liveClient!;
                // A completed call starts at once and opens the shared review.
                session.Audio(new byte[960]);
                await session.Receive(Ev(new { type = "input_audio_buffer.speech_started" }));
                await session.Receive(Ev(new { type = "input_audio_buffer.committed" }));
                for (int i = 0; i < 80 && !first.Sent.Any(s => (string?)s["type"] == "response.create"
                    && (string?)s["response"]?["metadata"]?["turn"] == session.Generation.ToString(
                    System.Globalization.CultureInfo.InvariantCulture)); i++) await Task.Delay(25);
                await session.Receive(Ev(new { type = "response.created",
                    response = new { id = "r", metadata = new {
                    turn = session.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture) } } }));
                // Audio blocked during the review, in three steps: blocks captured before the review but delivered after it opens,
                // captured during it, or delivered after it closed never reach the socket.
                var owner = new object();
                clientMic = owner;
                int Appended() => first.Sent.Count(m => (string?)m["type"] == "input_audio_buffer.append");
                var beforeOpen = CaptureBlock(owner, session, new byte[480], ReviewToken);
                var beforeClose = CaptureBlock(owner, session, new byte[480], ReviewToken);
                int appended = Appended();
                var call = new { type = "function_call", name = "desktop", call_id = "abc",
                    arguments = """{"steps":[{"action":"type","text":"Amostra"}]}""", status = "completed" };
                await session.Receive(Ev(new { type = "response.output_item.done", response_id = "r", item = call }));
                for (int i = 0; i < 60 && reviewPanel == null; i++) await Task.Delay(50);
                if (reviewPanel is not { Visible: true }
                    || plan?.value != "Amostra") throw new TestFailureException("panel missing " + status.Text);
                beforeOpen!();
                if (CaptureBlock(owner, session, new byte[480], ReviewToken) != null
                    || Appended() != appended) throw new TestFailureException("audio during the review");
                // An empty response id never starts a tool.
                await session.Receive(Ev(new { type = "input_audio_buffer.speech_started" }));
                await Task.Delay(120);
                if (plan != null || reviewPanel != null
                    || approval != null) throw new TestFailureException("review active after interruption");
                if (first.Sent.Any(s => (string?)s["item"]?["type"] == "function_call_output")) throw new TestFailureException(
                    "result sent after interruption");
                beforeClose!();
                if (Appended() != appended) throw new TestFailureException("block crossed the review");
                CaptureBlock(owner, session, new byte[480], ReviewToken)!();
                if (Appended() != appended + 1) throw new TestFailureException("audio after the review");
                clientMic = null;
                await session.Receive(Ev(new { type = "input_audio_buffer.committed" }));
                for (int i = 0; i < 80 && !first.Sent.Any(s => (string?)s["type"] == "response.create"
                    && (string?)s["response"]?["metadata"]?["turn"] == session.Generation.ToString(
                    System.Globalization.CultureInfo.InvariantCulture)); i++) await Task.Delay(25);
                await session.Receive(Ev(new { type = "response.created",
                    response = new { id = "", metadata = new {
                    turn = session.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture) } } }));
                await session.Receive(Ev(new { type = "response.output_item.done", response_id = "", item = call }));
                await Task.Delay(150);
                if (reviewPanel != null || plan != null) throw new TestFailureException("tool with an empty id");
                // Stop closes the client.
                StopAll();
                if (first.ReadyState != 3 || liveClient != null) throw new TestFailureException("session still active");
                // Without a key, connect() refuses before any socket opens.
                socket = null;
                // A sentinel: any transport created without a key fails the test instead of reaching the network.
                LiveFactory = _ => throw new TestFailureException("transport created without a key");
                Piloto.Connection.Providers.IsolatedEnv!.Remove("OPENAI_API_KEY");
                Context.Config.Remove("secret");
                try { Connect(); throw new TestFailureException("connected without a key"); }
                catch (InvalidOperationException e) when (e.Message == Tr(
                    "Add an OpenAI API key in Settings for voice and screen requests.")) { }
                if (socket != null || liveClient != null) throw new TestFailureException("socket without a key");
                Console.WriteLine(
                    "OK Realtime • connect(), typed request, review, audio blocked in three steps, interruption, empty id, stop, no key");
            }
            catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
            finally { StopAll(); Close(); }
        };
    }
}
