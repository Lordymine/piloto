// Connection settings, key slots and model catalogs, kept as a JSON document.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Piloto.Infrastructure;
using Piloto.Models;
using Piloto.Compat;
namespace Piloto.Connection;

/// <summary>Equivalent to safeStorage. On Windows it uses the current user's DPAPI (WindowsKeyStore); tests pass a fake.</summary>
internal interface IKeyStore
{
    /// <summary>Whether encryption works right now; without it no key is saved.</summary>
    bool IsEncryptionAvailable();
    /// <summary>The safeStorage backend ("basic_text" refuses to save keys); null on Windows.</summary>
    string? Backend => null;
    /// <summary>Encrypts the text to write into the preferences.</summary>
    byte[] Encrypt(string value);
    /// <summary>Decrypts what Encrypt wrote; throws CryptographicException when it does not belong to the current user.</summary>
    string Decrypt(byte[] value);
}
/// <summary>The current user's DPAPI (ProtectedData), with the app's own entropy.</summary>
internal sealed class WindowsKeyStore : IKeyStore
{
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("SkydiveWindows.preferences");
    /// <summary>Does a test round trip with DPAPI.</summary>
    public bool IsEncryptionAvailable()
    {
        try { return Decrypt(Encrypt("probe")) == "probe"; }
        catch (CryptographicException) { return false; }
    }
    /// <inheritdoc/>
    public byte[] Encrypt(string value) => ProtectedData.Protect(Encoding.UTF8.GetBytes(value), Entropy, DataProtectionScope.CurrentUser);
    /// <inheritdoc/>
    public string Decrypt(byte[] value) =>
        Encoding.UTF8.GetString(ProtectedData.Unprotect(value, Entropy, DataProtectionScope.CurrentUser));
}

/// <summary>
/// The connection providers, the key slots in the preferences, the environment variables, the default models and the rules
/// for saving the connection.
/// </summary>
internal static class Providers
{
    // The providers whose key alone makes a connection usable, in the order AvailableKey tries them.
    static readonly string[] KeyedProviders = ["gemini", "api", "openrouter", "vercel"];
    /// <summary>The display name of each keyed provider.</summary>
    internal static readonly Dictionary<string, string> Names = new()
    {
        ["api"] = "OpenAI", ["vercel"] = "Vercel AI Gateway", ["custom"] = "OpenAI-compatible API",
        ["openrouter"] = "OpenRouter", ["routerlive"] = "OpenRouter", ["gemini"] = "Google Gemini",
    };
    /// <summary>The preferences key where each provider stores its encrypted key (DPAPI base64).</summary>
    internal static readonly Dictionary<string, string> Slots = new()
    {
        ["api"] = "secret", ["vercel"] = "gatewaySecret", ["custom"] = "customSecret",
        ["openrouter"] = "routerSecret", ["routerlive"] = "routerSecret", ["gemini"] = "geminiSecret",
    };
    /// <summary>Each provider's environment variable, which wins over the saved key.</summary>
    internal static readonly Dictionary<string, string> Variables = new()
    {
        ["api"] = "OPENAI_API_KEY", ["vercel"] = "AI_GATEWAY_API_KEY", ["custom"] = "PILOTO_CUSTOM_API_KEY",
        ["openrouter"] = "OPENROUTER_API_KEY", ["routerlive"] = "OPENROUTER_API_KEY", ["gemini"] = "GEMINI_API_KEY",
    };
    /// <summary>The Gemini Live models accepted per connection (the first is the default).</summary>
    internal static readonly Dictionary<string, string[]> LiveModels = new()
    {
        ["gemini"] = ["gemini-4-live", "gemini-3.8-live"],
        ["routerlive"] = ["google/gemini-3.8-live"],
    };
    /// <summary>Each connection's default model; also the list of connection ids SaveConfig accepts.</summary>
    internal static readonly Dictionary<string, string> Defaults = new()
    {
        ["api"] = "gpt-realtime-2.1", ["vercel"] = "google/gemini-4-neon-fast", ["custom"] = "",
        ["openrouter"] = "google/gemini-4-neon", ["gemini"] = LiveModels["gemini"][0], ["routerlive"] = LiveModels["routerlive"][0],
        ["ollama"] = "qwen3-vl:2b-instruct", ["studio"] = "", ["minicpm"] = "MiniCPM-o 4.5", ["chatgpt"] = "",
    };

    /// <summary>Test and tool runs read no real credentials: only what a test puts here. Null in the real app.</summary>
    internal static Dictionary<string, string?>? IsolatedEnv;

    /// <summary>The prefix of Piloto's environment variables (PILOTO_CUSTOM_API_KEY, PILOTO_MODEL, PILOTO_&lt;SERVICE&gt;_PORT).</summary>
    internal const string EnvPrefix = "PILOTO_";
    /// <summary>Reads a variable from the process environment.</summary>
    internal static string? ReadEnvironment(string name) => Environment.GetEnvironmentVariable(name);

    /// <summary>
    /// The environment variables that matter (keys, PILOTO_CUSTOM_BASE_URL, PILOTO_MODEL), or a copy of IsolatedEnv.
    /// </summary>
    internal static IReadOnlyDictionary<string, string?> ProcessEnv()
    {
        if (IsolatedEnv != null) return new Dictionary<string, string?>(IsolatedEnv);
        var env = new Dictionary<string, string?>();
        foreach (var name in Variables.Values.Append("PILOTO_CUSTOM_BASE_URL").Append("PILOTO_MODEL").Distinct())
            env[name] = ReadEnvironment(name);
        return env;
    }
    static string? Env(IReadOnlyDictionary<string, string?> env, string name) =>
        env.TryGetValue(name, out var v) && !string.IsNullOrEmpty(v) ? v : null;
    static string? Str(JsonNode? node) => LocalServices.Text(node);
    static bool Has(JsonObject config, string key) => !string.IsNullOrEmpty(Str(config[key]));
    static bool True(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    /// <summary>
    /// Keeps an explicit choice, including a subscription or local model, across runs. Returns the first provider with a key
    /// (environment or saved), or null.
    /// </summary>
    internal static string? AvailableKey(JsonObject config, IReadOnlyDictionary<string, string?> env) =>
        KeyedProviders.FirstOrDefault(id => Env(env, Variables[id]) != null || Has(config, Slots[id]));

    /// <summary>Each connection's model: the defaults, overridden by those saved in "models" (and by PILOTO_MODEL for the
    /// OpenAI API).</summary>
    internal static Dictionary<string, string> ModelSettings(JsonObject config, IReadOnlyDictionary<string, string?> env)
    {
        var models = new Dictionary<string, string>(Defaults)
        {
            ["ollama"] = Str(config["model"]) is { Length: > 0 } m ? m : Defaults["ollama"],
            ["api"] = Env(env, "PILOTO_MODEL") ?? Defaults["api"],
        };
        if (config["models"] is JsonObject saved)
            foreach (var (id, value) in saved)
                if (Str(value) is string model) models[id] = model;
        return models;
    }

    // A custom key only applies to its configured root, including any tenant path.
    static string CustomEnvRoot(IReadOnlyDictionary<string, string?> env)
    {
        if (Env(env, "PILOTO_CUSTOM_API_KEY") == null || Env(env, "PILOTO_CUSTOM_BASE_URL") is not string root) return "";
        try { return GatewayUrl.Normalize(root); } catch (ArgumentException) { return ""; }
    }
    static string? ActiveVariable(string id, JsonObject config, IReadOnlyDictionary<string, string?> env)
    {
        if (id == "custom" && (Str(config["customBaseUrl"]) is not { Length: > 0 } baseUrl || baseUrl != CustomEnvRoot(env))) return null;
        return Env(env, Variables[id]) != null ? Variables[id] : null;
    }
    /// <summary>
    /// A provider's key state for Settings: whether it is saved, the active environment variable and its root (custom).
    /// </summary>
    internal sealed record Credential(bool Saved, string? Env, string? EnvBaseUrl = null);
    /// <summary>Each provider's key state, without decrypting anything.</summary>
    internal static Dictionary<string, Credential> Credentials(JsonObject config, IReadOnlyDictionary<string, string?> env)
    {
        var result = Slots.Keys.ToDictionary(id => id, id => new Credential(Has(config, Slots[id]), ActiveVariable(id, config, env)));
        result["custom"] = result["custom"] with { EnvBaseUrl = CustomEnvRoot(env) };
        return result;
    }
    /// <summary>
    /// A provider's key: the active environment variable, else the decrypted saved one ("" when none; null for an id without a slot).
    /// Throws if decryption fails.
    /// </summary>
    internal static string? ReadKey(string id, JsonObject config, IKeyStore storage, IReadOnlyDictionary<string, string?> env)
    {
        if (!Slots.TryGetValue(id, out var slot)) return null;
        if (ActiveVariable(id, config, env) is string variable) return env[variable];
        if (Str(config[slot]) is not { Length: > 0 } value) return "";
        var secret = storage.Decrypt(Convert.FromBase64String(value));
        if (id != "custom") return secret;
        // Also check at use time in case the preferences file was edited directly.
        var prefix = Str(config["customBaseUrl"]) + "\n";
        return secret.StartsWith(prefix, StringComparison.Ordinal) ? secret[prefix.Length..] : "";
    }

    /// <summary>Whether the connection accepts the model (id format; Studio, MiniCPM and custom have their own rules).</summary>
    internal static bool ValidModel(string id, string? model)
    {
        if (model == null) return false;
        if (id == "studio") return LocalServices.StudioId(model);
        if (id == "minicpm") return model == Defaults["minicpm"];
        // A custom ID is sent as a JSON string. Gateways can use names like @org/model+vision.
        if (id == "custom") // /^[^\p{Cc}]{1,256}$/u counts code points, and trim() is JavaScript's.
            return Js.Trim(model).Length > 0 && !Regex.IsMatch(model, @"\p{Cc}") && model.EnumerateRunes().Count() is >= 1 and <= 256;
        return Regex.IsMatch(model, @"\A[~a-zA-Z0-9._:/-]{1,160}\z");
    }

    sealed class SettingsException(string message) : InvalidOperationException(message);

    /// <summary>
    /// prefs: provider, model, key, remove, slow, shareControls, localVoice, speed, language, preferences, autoListen, baseUrl. Returns
    /// the new config without writing it, with the new key encrypted; throws with the message to show when something is refused.
    /// </summary>
    internal static JsonObject SaveConfig(JsonObject config, JsonObject prefs, IKeyStore storage, IReadOnlyDictionary<string, string?> env)
    {
        var id = Str(prefs["provider"]) ?? "";
        var model = Str(prefs["model"]);
        var key = Str(prefs["key"]) ?? "";
        bool Flag(string name) => True(prefs[name]);
        bool remove = Flag("remove");
        if (!Defaults.ContainsKey(id)) throw new SettingsException("Unknown connection.");
        if (!ValidModel(id, model)) throw new SettingsException("Choose a model first.");
        if (id == "ollama" && !LocalServices.Model(model)) throw new SettingsException("Use a locally installed model.");
        if (LiveModels.TryGetValue(id, out var live)
            && !live.Contains(model)) throw new SettingsException("Select a supported Gemini Live model.");

        var next = (JsonObject)config.DeepClone();
        next["provider"] = id;
        var models = config["models"] is JsonObject m ? (JsonObject)m.DeepClone() : new JsonObject();
        models[id] = model;
        next["models"] = models;
        next["slow"] = Flag("slow");
        next["shareControls"] = id != "minicpm" && Flag("shareControls");
        next["localVoice"] = id == "chatgpt" && prefs["localVoice"] is JsonValue lv && lv.TryGetValue<bool>(out var local)
            ? local : True(config["localVoice"]);
        if (id == "chatgpt") next["speed"] = Str(prefs["speed"]) is "priority" or "ultrafast" ? Str(prefs["speed"]) : "";
        next["language"] = Languages.Code(Str(prefs["language"]) ?? Str(config["language"]));
        var text = Str(prefs["preferences"]) ?? "";
        next["preferences"] = text.Length > 3000 ? text[..3000] : text;
        next["onboarded"] = true;
        next["autoListen"] = Flag("autoListen");

        if (id == "custom")
        {
            var baseUrl = GatewayUrl.Normalize(Str(prefs["baseUrl"]));
            next["customBaseUrl"] = baseUrl;
            var previous = Str(config["customBaseUrl"]);
            if (previous != baseUrl)
            {
                next.Remove(Slots["custom"]);
                if (!string.IsNullOrEmpty(previous)) { next["shareControls"] = false; next["autoListen"] = false; }
            }
        }
        if (Slots.TryGetValue(id, out var slot)) SaveKey(next, id, slot, key, remove, storage, env);
        return next;
    }

    // The key slot of the connection: removed, replaced by the new key (encrypted) or required when there is none.
    static void SaveKey(JsonObject next, string id, string slot, string key, bool remove, IKeyStore storage,
        IReadOnlyDictionary<string, string?> env)
    {
        if (remove) next.Remove(slot);
        if (key.Length > 0)
        {
            if (ActiveVariable(id, next, env) != null) throw new SettingsException("The environment key is active.");
            RefuseMismatchedKey(id, slot, key);
            if (!storage.IsEncryptionAvailable() || storage.Backend == "basic_text")
                throw new SettingsException(id == "custom"
                    ? "Unlock the system key store or set both PILOTO_CUSTOM_BASE_URL and PILOTO_CUSTOM_API_KEY."
                    : "Unlock the system key store or set " + Variables[id] + ".");
            var secret = id == "custom" ? Str(next["customBaseUrl"]) + "\n" + key : key;
            next[slot] = Convert.ToBase64String(storage.Encrypt(secret));
        }
        if (id != "custom" && Env(env, Variables[id]) == null && !Has(next, slot) && !remove)
            throw new SettingsException("Enter your " + Names[id] + " API key.");
        if (remove && key.Length == 0) next["autoListen"] = false;
    }

    // A key of another provider typed into this connection is refused with the connection it belongs to.
    static void RefuseMismatchedKey(string id, string slot, string key)
    {
        if (id != "vercel" && id != "custom"
            && Regex.IsMatch(key, "^vck[_-]")) throw new SettingsException("Choose Vercel AI Gateway for this key.");
        if (id == "vercel" && Regex.IsMatch(key, @"^(sk-|AIza|AQ\.|vcp_)")) throw new SettingsException(
            "Use a Vercel AI Gateway API key.");
        if (id == "api" && key.StartsWith("sk-or-", StringComparison.Ordinal)) throw new SettingsException(
            "Choose OpenRouter for this key.");
        if (slot == "routerSecret" && !key.StartsWith("sk-or-", StringComparison.Ordinal)) throw new SettingsException(
            "Use an OpenRouter key beginning with sk-or-.");
        if (id == "gemini" && key.StartsWith("sk-", StringComparison.Ordinal)) throw new SettingsException(
            "Use a Gemini API key from Google AI Studio.");
        if (id == "api" && Regex.IsMatch(key, @"^(AIza|AQ\.)")) throw new SettingsException(
            "Choose Gemini Live · Google for this key.");
    }

    /// <summary>A ChatGPT account model (Codex): whether it accepts audio, whether it is the account default, and the speed
    /// tiers.</summary>
    internal sealed record CodexModel(string Id, bool Audio, bool Preferred, (string Id, string? Name)[] Tiers);
    /// <summary>The vision models of Codex's model/list response, audio first and then the account default.</summary>
    internal static CodexModel[] CodexModels(JsonArray data) =>
        (data.Any(m => m is null) ? throw new InvalidDataException("Cannot read properties of null (reading 'inputModalities')")
        : data).OfType<JsonObject>()
        .Where(m => m["inputModalities"] is JsonArray io && io.Any(x => Str(x) == "image") && !True(m["hidden"]) && Str(m["model"]) != null)
        .Select(m =>
        {
            var io = (JsonArray)m["inputModalities"]!;
            var tiers = (m["serviceTiers"] as JsonArray ?? []).OfType<JsonObject>()
                .Where(t => Str(t["id"]) is "priority" or "ultrafast").Select(t => (Str(t["id"])!, Str(t["name"]))).ToArray();
            return new CodexModel(Str(m["model"])!, io.Any(x => Str(x) == "audio"), True(m["isDefault"]), tiers);
        })
        // Stable like Array.prototype.sort: audio first, then the account default.
        .OrderByDescending(m => m.Audio).ThenByDescending(m => m.Preferred).ToArray();

    /// <summary>A model of the OpenRouter catalog and whether it accepts audio.</summary>
    internal sealed record RouterModel(string Id, bool Audio);
    /// <summary>The OpenRouter models with vision and tools, audio first and then by name.</summary>
    internal static RouterModel[] RouterModels(JsonArray data) =>
        (data.Any(m => m is null) ? throw new InvalidDataException("Cannot read properties of null (reading 'architecture')")
        : data).OfType<JsonObject>()
        .Where(m => Str(m["id"]) is string id && !id.EndsWith(":batch", StringComparison.Ordinal)
            && m["architecture"]?["input_modalities"] is JsonArray io && io.Any(x => Str(x) == "image")
            && m["supported_parameters"] is JsonArray p && p.Any(x => Str(x) == "tools"))
        .Select(m => new RouterModel(Str(m["id"])!, ((JsonArray)m["architecture"]!["input_modalities"]!).Any(x => Str(x) == "audio")))
        .OrderByDescending(m => m.Audio).ThenBy(m => m.Id, StringComparer.CurrentCulture).ToArray();
}

