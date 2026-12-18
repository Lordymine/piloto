// The Gemini Live session (connection, retry on 503, setup, renewal and disconnection).
using System.Text.Json.Nodes;
using Piloto.Compat;
namespace Piloto.Models;

internal sealed partial class Gemini
{
    /// <summary>Connects (or reuses the connection in progress); fails with the reason.</summary>
    public override Task VoiceReady() => Connect();
    /// <summary>
    /// Opens the session once (the same task until disconnecting): socket, setup and the wait for "ready", with a 15 s limit and
    /// one retry on 503. Does nothing after closing.
    /// </summary>
    internal Task Connect()
    {
        if (Closed) return Task.CompletedTask;
        return connection ??= Open();
    }
    Task Open(bool retry = true)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ws = Ws = socket(Wire.Endpoint.AbsoluteUri, Wire.Headers);
        bool Current() => !Closed && ws == Ws;
        void Fail(string message)
        {
            if (!Current()) return;
            if (Ready) this.Fail(message);
            else { done.TrySetException(new InvalidOperationException(message)); Disconnect(); }
        }
        void Setup() => Send(Wire.Setup(handle));
        finishConnect = () => done.TrySetResult();
        var wait = timeout = new CancellationTokenSource();
        _ = After(15000, () => Fail("Gemini Live connection timed out."), wait.Token);
        ws.Opened += () => { if (Current() && Direct) Setup(); };
        ws.Errored += _ => Fail("Gemini Live connection failed. Check your network and API key.");
        ws.Refused += status =>
        {
            if (!Current()) return;
            if (retry && status == 503)
            {
                RetryOnce(done);
                return;
            }
            Fail(Refusal(status));
        };
        ws.Closed += code => Fail(code is 1008 or 1007 ? "Check your API key and access to " + cb.Model + "."
            : "Gemini Live disconnected. Start again to reconnect.");
        ws.Message += data =>
        {
            if (!Current()) return;
            OnMessage(data, Fail, Setup, done);
        };
        return done.Task;
    }
    // A 503 on the upgrade: one new attempt after 400 ms, which settles the same connection.
    void RetryOnce(TaskCompletionSource done)
    {
        // No session was established, so no input or action is replayed.
        finishConnect = null;
        Disconnect();
        Task? retrying = null;
        async Task Retry()
        {
            await Task.Delay(400);
            if (Closed || connection != retrying) return;
            await Open(false);
        }
        retrying = Retry();
        connection = retrying;
        _ = retrying.ContinueWith(t =>
        {
            if (t.IsFaulted) done.TrySetException(t.Exception!.InnerExceptions); else done.TrySetResult();
        }, TaskScheduler.Default);
    }
    // The message shown when the server refuses the upgrade.
    static string Refusal(int status) => status switch
    {
        401 => "Check your Gemini Live provider key.",
        402 => "OpenRouter needs more credits.",
        403 => "Check your API key and access to this Live model.",
        429 => "Gemini Live rate limit reached. Try again shortly.",
        503 => "Gemini Live is temporarily unavailable. Try again shortly.",
        _ => "Gemini Live refused the connection (" + status + ").",
    };
    // A message of the current socket: setup, "ready" (the screen video starts and Connect completes) or an event of the
    // session. fail is the Fail of this connection attempt.
    void OnMessage(string data, Action<string> fail, Action setup, TaskCompletionSource done)
    {
        JsonObject e;
        JsonNode? raw = null;
        try
        {
            raw = Js.Parse(data);
            e = Wire.Read(raw is JsonNode parsed ? parsed as JsonObject ?? new JsonObject() : throw new InvalidDataException());
        }
        catch (Exception) { fail("Invalid Gemini Live message."); return; }
        if (Truthy(e["error"])) { fail("Gemini Live request failed. Check model access and quota."); return; }
        // With the live conversation on, the spoken answer plays (otherwise the audio is dropped).
        if (Speak != null && raw is JsonObject message) foreach (var chunk in GeminiWire.AudioChunks(message)) Speak(chunk);
        if (Truthy(e["setup"])) { setup(); return; }
        if (Truthy(e["ready"]) && !Ready)
        {
            timeout?.Cancel();
            Ready = true;
            finishConnect = null;
            Screen = new ScreenStream(Frame, image => Send(Wire.Image(image)), ex => fail(ex.Message));
            if (Streaming) StartVideo();
            done.TrySetResult();
            return;
        }
        if (Ready) _ = Catch(Receive(e), fail);
    }
    static async Task Catch(Task work, Action<string> fail)
    {
        try { await work; } catch (Exception ex) { fail(ex.Message); }
    }
    /// <summary>Sends a protocol message if the socket is open (discards it otherwise).</summary>
    internal void Send(JsonObject message)
    {
        if (Ws?.ReadyState == 1) Ws.Send(Js.Stringify(message));
    }
    void StartVideo()
    {
        var screen = Screen!;
        screen.Continuous = true;
        _ = Catch(screen.Update(), message => { if (screen == Screen) Fail(message); });
    }
    void RenewIfIdle()
    {
        if (!renew || Current != null || Speaking || Closed) return;
        renew = false;
        Disconnect();
        _ = Catch(Connect(), Fail);
    }
    void Disconnect()
    {
        timeout?.Cancel();
        timer?.Cancel();
        Screen?.Close();
        Screen = null;
        Ready = false;
        connection = null;
        var ws = Ws;
        Ws = null;
        ws?.Close();
        finishConnect?.Invoke();
        finishConnect = null;
    }
}
