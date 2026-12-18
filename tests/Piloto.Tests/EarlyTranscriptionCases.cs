// Early transcription: gateway clients and LocalVision.
using System.Text;
using System.Text.Json;
using Piloto.Actions;
using Piloto.Models;
namespace Piloto.Tests;
/// <summary>
/// Early transcription in the gateway clients (Vercel, CustomGateway) and LocalVision: pause, resume, late
/// audio, retry.
/// </summary>
internal static partial class Scenarios
{
    sealed record Early(ILiveClient Client, Action<int, bool> Input, List<Step> Actions, List<CancellationToken> Signals,
        List<string> Errors, SpeechSegmenter Speech);
    static Early EarlySetup(string kind, Func<int, Task<string>> recognize)
    {
        var actions = new List<Step>();
        var signals = new List<CancellationToken>();
        var errors = new List<string>();
        frames = 0;
        wavSizes.Clear();
        var whisper = LocalServices.Endpoint("whisper");
        var cb = new ChatCallbacks
        {
            BaseUrl = "https://gateway.example.com/v1",
            Error = errors.Add,
            Frame = () => { frames++; throw new InvalidOperationException("frame"); },
            Act = (steps, local) => { Check(local, "local"); actions.AddRange(steps); return Task.FromResult(""); },
        };
        ChatRequest request = async (url, _, _, body, redirect, ct) =>
        {
            signals.Add(ct);
            if (body is MultipartFormDataContent form)
                foreach (var part in form) if (part.Headers.ContentDisposition?.Name?.Trim('"') == "file") wavSizes.Add(
                    (await part.ReadAsByteArrayAsync(CancellationToken.None)).Length);
            Check(url == whisper + "/inference", "only Whisper");
            var text = await recognize(signals.Count);
            return new HttpResponseMessage { Content =
                new StringContent(JsonSerializer.Serialize(new { text }), Encoding.UTF8, "application/json") };
        };
        ILiveClient client = kind switch
        {
            "Vercel" => new VercelClient("", cb, request),
            "CustomGateway" => new CustomGatewayClient("", cb, request),
            "LocalVision" => new LocalVision(cb, request),
            _ => new OpenRouterClient("", cb, request),
        };
        var speech = client is LocalVision local ? local.Speech : ((ChatClient)client).Speech;
        void Input(int n, bool loud)
        {
            var frame = Enumerable.Repeat(loud ? (byte)20 : (byte)0, speech.Rate / 25).ToArray();
            for (int i = 0; i < n; i++) client.Audio(frame);
        }
        Input(10, true);
        return new(client, Input, actions, signals, errors, speech);
    }
    static int frames;
    static readonly List<int> wavSizes = [];
    static Task Tick() => Ticks();
    static Task EarlyPause(string kind) => Serial(async () =>
    {
        var (_, input, actions, signals, errors, _) = EarlySetup(kind, _ => Task.FromResult("Scroll down."));
        input(5, false);
        Check(signals.Count == 0, "nothing before the pause");
        input(7, false);
        await Tick();
        Check(signals.Count == 1 && actions.Count == 0, "early request, no action");
        input(1, false);
        await Tick();
        Check(actions.SequenceEqual([new Step("scroll", dy: 600)]) && signals.Count == 1 && errors.Count == 0, "acts once the pause ends");
    });
    static Task EarlyResumed(string kind) => Serial(async () =>
    {
        var (_, input, actions, signals, errors, _) = EarlySetup(kind, n => Task.FromResult(n == 1 ? "Click." : "Scroll up."));
        input(12, false);
        await Tick();
        input(5, true);
        Check(signals[0].IsCancellationRequested, "first transcript dropped");
        input(13, false);
        await Tick();
        Check(actions.SequenceEqual([new Step("scroll", dy: -600)]) && signals.Count == 2 && errors.Count == 0, "second transcript acts");
    });
    static Task EarlyLate(string kind) => Serial(async () =>
    {
        foreach (var quiet in new[] { 6, 13 })
        {
            var late = new TaskCompletionSource<string>();
            var (client, input, actions, signals, errors, _) = EarlySetup(kind, _ => late.Task);
            input(quiet, false);
            client.Close();
            late.SetResult("Click.");
            await Tick();
            Check(signals.Count == 1 && signals[0].IsCancellationRequested && actions.Count == 0 && errors.Count == 0,
                "late transcript cancelled " + quiet);
        }
    });
    static Task EarlyTraditional() => Serial(async () =>
    {
        var (client, input, actions, _, errors, _) = EarlySetup("CustomGateway", _ => Task.FromResult("向下滚动。"));
        ((ChatClient)client).Language = "zh-Hant";
        input(13, false);
        await Tick();
        Check(errors.Count == 0 && actions.SequenceEqual([new Step("scroll", dy: 600)]),
            "Simplified transcript stays local: " + string.Join(",", errors));
    });
    static Task EarlyRemote() => Serial(async () =>
    {
        var (client, input, actions, signals, errors, speech) =
            EarlySetup("OpenRouter", _ => throw new InvalidOperationException("request"));
        input(speech.PauseBlocks - 1, false);
        await Tick();
        client.Close();
        Check(signals.Count == 0 && actions.Count == 0 && frames == 0 && errors.Count == 0, "no speculative request, capture or error");
    });
    static Task EarlyRetry() => Serial(async () =>
    {
        var (_, input, actions, signals, errors, _) =
            EarlySetup("LocalVision", n => n == 1 ? Task.FromException<string>(new InvalidOperationException("transient"))
            : Task.FromResult("Scroll down."));
        input(12, false);
        await Tick();
        Check(signals.Count == 1, "early request");
        input(1, false);
        await Tick();
        Check(signals.Count == 2 && actions.SequenceEqual([new Step("scroll", dy: 600)]) && errors.Count == 0,
            "retries the completed clip");
        Check(wavSizes.SequenceEqual([16 * 640 + 44, 23 * 640 + 44]), "early clip then the whole clip: " + string.Join(",", wavSizes));
    });
    static Task EarlyBounded() => Serial(async () =>
    {
        foreach (var longSpeech in new[] { true, false })
        {
            var (_, input, actions, signals, _, _) = EarlySetup("LocalVision", _ => Task.FromResult("Scroll up."));
            if (longSpeech) input(150, true);
            for (int pause = 0; pause < 4; pause++) { input(8, false); input(4, true); }
            await Tick();
            Check(signals.Count == (longSpeech ? 0 : 2) && signals.All(s => s.IsCancellationRequested) && actions.Count == 0,
                "bounded early work " + longSpeech);
            input(13, false);
            await Tick();
            Check(signals.Count == (longSpeech ? 1 : 3) && actions.SequenceEqual([new Step("scroll", dy: -600)]),
                "final request " + longSpeech);
        }
    });
    // The transcript of the early clip is already known when the last quiet block arrives; Close() right after it wins.
    static Task EarlyResolvedClose(string kind) => Serial(async () =>
    {
        var (client, input, actions, signals, errors, _) = EarlySetup(kind, _ => Task.FromResult("Scroll down."));
        input(12, false);
        await Tick();
        Check(signals.Count == 1 && actions.Count == 0, "early transcript resolved");
        input(1, false);
        client.Close();
        await Tick();
        Check(actions.Count == 0 && errors.Count == 0 && frames == 0, "Close after the last block prevents the action");
    });
}
