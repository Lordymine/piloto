// The Chat Completions clients of OpenRouter, the Vercel AI Gateway and a
// custom gateway (ChatClient is in ChatClient.cs).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Piloto.Connection;
using Piloto.Compat;
namespace Piloto.Models;

/// <summary>The OpenRouter client: streamed chat with audio straight to the model, and the model catalog.</summary>
internal sealed class OpenRouterClient(string key, ChatCallbacks callbacks, ChatRequest request) : ChatClient(key, callbacks, request)
{
    /// <summary>The URL of the OpenRouter model catalog.</summary>
    internal const string ModelsUrl = "https://openrouter.ai/api/v1/models";
    /// <inheritdoc/>
    internal override string Label => "OpenRouter";
    /// <inheritdoc/>
    internal override string StaticEndpoint => "https://openrouter.ai/api/v1/chat/completions";
    /// <inheritdoc/>
    internal override bool Stream => true;
    /// <inheritdoc/>
    internal override int StaticRate => 24000;
    /// <inheritdoc/>
    internal override IReadOnlyDictionary<string, string> Headers => new Dictionary<string, string> { ["X-Title"] = "Piloto" };
    /// <summary>Reasoning effort "low" for the Gemini models that accept it; an empty object for the others.</summary>
    internal override JsonObject? Options() => cb.Model is "google/gemini-3.5-flash" or "google/gemini-4-neon"
        ? new JsonObject { ["reasoning"] = new JsonObject { ["effort"] = "low" } } : new JsonObject();
    /// <summary>Fails with guidance for the user when the chosen model does not accept audio.</summary>
    public override Task VoiceReady() => cb.AudioEnabled ? Task.CompletedTask
        : Task.FromException(new InvalidDataException("Choose an OpenRouter model with audio input in Settings."));
    /// <summary>Downloads the OpenRouter model catalog (8 s limit) and filters the usable ones (Providers.RouterModels).</summary>
    internal static async Task<Providers.RouterModel[]> Catalog(ChatRequest request, CancellationToken ct = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(8000);
        using var response = await request(ModelsUrl, HttpMethod.Get, null, null, "error", limit.Token);
        if (!response.IsSuccessStatusCode) throw new InvalidDataException("OpenRouter model list unavailable.");
        var data = Js.Parse(await Js.Utf8(response.Content, limit.Token));
        return Providers.RouterModels(((data as JsonObject)?["data"] as JsonArray)
            ?? throw new InvalidDataException("Cannot read properties of undefined (reading 'filter')"));
    }
}

/// <summary>
/// WhisperGateway: local Whisper turns speech into text; the gateway never receives audio. The subclass only
/// sets Label and the endpoint.
/// </summary>
internal abstract class WhisperGateway : ChatClient
{
    /// <inheritdoc/>
    internal override int StaticRate => 16000;
    readonly LocalServices services;
    /// <summary>Builds the client at 16 kHz and wires transcription: the cloud when chosen, otherwise the local whisper-server.</summary>
    protected WhisperGateway(string key, ChatCallbacks callbacks, ChatRequest request) : base(key, callbacks, request, 16000)
    {
        services = new LocalServices((message, ct) =>
            request(message.RequestUri!.AbsoluteUri, message.Method, null, message.Content, "error", ct));
        if (cb.CloudTranscribe != null) Speech.Early = false;
        Speech.UseLocalTranscription(async (audio, signal) =>
        {
            var wav = Convert.FromBase64String(audio.Split(',')[1]);
            // The cloud transcriber when chosen; otherwise local Whisper (whisper-server).
            return cb.CloudTranscribe != null ? await cb.CloudTranscribe(wav[44..], cb.Language ?? "auto", signal)
                : await services.Transcribe(wav, cb.Language ?? "auto", signal);
        });
    }
    /// <summary>Ready at once with a cloud transcriber; otherwise waits for the local whisper-server.</summary>
    public override Task VoiceReady() => cb.CloudTranscribe != null ? Task.CompletedTask
        : services.Ready("whisper", CancellationToken.None);
}
/// <summary>The Vercel AI Gateway client: streamed chat with locally transcribed voice, and the catalog.</summary>
internal sealed class VercelClient(string key, ChatCallbacks callbacks, ChatRequest request) : WhisperGateway(key, callbacks, request)
{
    /// <summary>The base URL of the Vercel AI Gateway API.</summary>
    internal const string Base = "https://ai-gateway.vercel.sh/v1";
    /// <inheritdoc/>
    internal override string Label => "Vercel AI Gateway";
    /// <inheritdoc/>
    internal override string StaticEndpoint => Base + "/chat/completions";
    /// <inheritdoc/>
    internal override bool Stream => true;
    /// <summary>A model from the gateway catalog (the id only).</summary>
    internal sealed record GatewayModel(string Id);
    /// <summary>
    /// Downloads the gateway catalog (8 s limit) and returns, sorted, the language models with image input,
    /// text output and tools, without the batch variants.
    /// </summary>
    internal static async Task<GatewayModel[]> GatewayModels(ChatRequest request, CancellationToken ct = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(8000);
        using var response = await request(Base + "/models", HttpMethod.Get, null, null, "error", limit.Token);
        if (!response.IsSuccessStatusCode) throw new InvalidDataException("Vercel AI Gateway model list unavailable.");
        var json = Js.Parse(await Js.Utf8(response.Content, limit.Token));
        if (json is not JsonObject) throw new InvalidDataException(
            "Cannot destructure property 'data' of '(intermediate value)' as it is null.");
        var data = json["data"] as JsonArray ?? throw new InvalidDataException("Cannot read properties of undefined (reading 'filter')");
        // Array.prototype.includes, or String.prototype.includes on a string.
        bool Has(JsonNode? list, string value) => list is JsonArray a
            ? a.Any(x => x is JsonValue v && v.TryGetValue<string>(out var t) && t == value) : list is JsonValue s
            && s.TryGetValue<string>(out var text) && text.Contains(value, StringComparison.Ordinal);
        if (data.Any(m => m is null)) throw new InvalidDataException("Cannot read properties of null (reading 'type')");
        return data.OfType<JsonObject>().Where(m => (string?)m["type"] == "language" && Has(m["modalities"]?["input"], "image")
            && Has(m["modalities"]?["output"], "text") &&
                (m["supported_parameters"] is JsonArray or JsonValue ? Has(m["supported_parameters"], "tools")
                    : Has(m["tags"], "tool-use")) &&
                (string?)m["id"] is string id && !Regex.IsMatch(id, @"(?:-|:|/)batch\z"))
            .Select(m => new GatewayModel((string)m["id"]!)).OrderBy(m => m.Id, StringComparer.CurrentCulture).ToArray();
    }
}
/// <summary>The client of an OpenAI-compatible gateway chosen by the user (base URL in Settings), voice through Whisper.</summary>
internal sealed class CustomGatewayClient : WhisperGateway
{
    /// <inheritdoc/>
    internal override string Label => "Custom gateway";
    /// <summary>Creates the client with the endpoint &lt;normalized base&gt;/chat/completions; throws if the base URL is invalid.</summary>
    internal CustomGatewayClient(string key, ChatCallbacks callbacks, ChatRequest request) : base(key, callbacks, request)
        => Endpoint = GatewayUrl.Normalize(callbacks.BaseUrl) + "/chat/completions";
}
