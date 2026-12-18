// Credentials and settings of onboarding, Vercel and the custom gateway, plus the preferences file.
using System.Text;
using System.Text.Json.Nodes;
using Piloto.Connection;
using Piloto.Infrastructure;
using Piloto.Models;
namespace Piloto.Tests;
/// <summary>
/// Credentials and settings of onboarding, Vercel and the custom gateway, plus the preferences file.
/// </summary>
internal static partial class Scenarios
{
    sealed class PlainStore(string? backend = null, bool available = true) : IKeyStore
    {
        public bool IsEncryptionAvailable() => available;
        public string? Backend => backend;
        public byte[] Encrypt(string value) => Encoding.UTF8.GetBytes(value);
        public string Decrypt(byte[] value) => Encoding.UTF8.GetString(value);
    }
    static readonly IKeyStore storage = new PlainStore();
    static readonly Dictionary<string, string?> NoEnv = [];
    static Dictionary<string, string?> Env(params (string, string)[] pairs) => pairs.ToDictionary(p => p.Item1, p => (string?)p.Item2);
    static JsonObject With(JsonObject source, object changes)
    {
        var next = (JsonObject)source.DeepClone();
        foreach (var (k, v) in JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(changes))!.AsObject()) next[k] = v?.DeepClone();
        return next;
    }
    static void Throws(Action body, string pattern, string name)
    {
        try { body(); Check(false, name + " aceito"); }
        catch (InvalidOperationException e)
        {
            Check(System.Text.RegularExpressions.Regex.IsMatch(e.Message, pattern), name + ": " + e.Message);
        }
    }
    static string? Get(JsonObject config, string key) => LocalServices.Text(config[key]);
    // Strict: the field must exist as a boolean, like assert.equal(value, false).
    static bool Bool(JsonObject config, string key) => config[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b
        : throw new InvalidOperationException("missing boolean " + key);

    static void GeminiDefaults()
    {
        var env = Env(("GEMINI_API_KEY", "google"), ("AI_GATEWAY_API_KEY", "gateway"));
        Check(Providers.AvailableKey([], env) == "gemini", "gemini first");
        Check(Providers.AvailableKey([], Env(("AI_GATEWAY_API_KEY", "only"))) == "vercel", "vercel only");
        Check(Providers.AvailableKey([], NoEnv) == null, "no key");
        Check(Providers.AvailableKey(new JsonObject { ["geminiSecret"] = "saved" }, NoEnv) == "gemini", "saved gemini");
        var models = Providers.ModelSettings([], NoEnv);
        Check(models["gemini"] == "gemini-4-live" && models["vercel"] == "google/gemini-4-neon-fast"
            && models["openrouter"] == "google/gemini-4-neon", "defaults");
        var saved = new JsonObject { ["vercel"] = "openai/gpt-5.4-mini", ["gemini"] = "gemini-3.8-live",
            ["openrouter"] = "google/gemini-3.5-flash" };
        var merged = Providers.ModelSettings(new JsonObject { ["models"] = saved }, env);
        var expected = new Dictionary<string,
            string>(models) { ["vercel"] = "openai/gpt-5.4-mini", ["gemini"] = "gemini-3.8-live",
            ["openrouter"] = "google/gemini-3.5-flash" };
        Check(merged.Count == expected.Count && expected.All(p => merged[p.Key] == p.Value), "explicit choices");
    }

    static readonly JsonObject sample =
        new() { ["provider"] = "api", ["key"] = "openai-test", ["preferences"] = "", ["model"] = "gpt-realtime", ["autoListen"] = true };

    static void LocalVoiceOptIn()
    {
        var prefs = new JsonObject { ["provider"] = "chatgpt", ["model"] = "mock", ["preferences"] = "" };
        var initial = Providers.SaveConfig([], prefs, storage, NoEnv);
        Check(!Bool(initial, "localVoice") && initial["localVoice"] != null, "opt-in");
        var enabled = Providers.SaveConfig(initial, With(prefs, new { localVoice = true }), storage, NoEnv);
        var switched = Providers.SaveConfig(enabled, With(sample, new { localVoice = false }), storage, NoEnv);
        Check(Bool(Providers.SaveConfig(switched, prefs, storage, NoEnv), "localVoice"), "survives switching");
        Check(!Bool(Providers.SaveConfig(switched, With(prefs, new { localVoice = false }), storage, NoEnv), "localVoice"), "explicit off");
    }

    static void SecretsIndependent()
    {
        var a = Providers.SaveConfig([], sample, storage, NoEnv);
        var b = Providers.SaveConfig(a, With(sample, new { provider = "openrouter", key = "sk-or-test", model = "google/example" }),
            storage, NoEnv);
        Check(Providers.ReadKey("api", b, storage, NoEnv) == "openai-test", "api key");
        Check(Providers.ReadKey("openrouter", b, storage, Env(("OPENAI_API_KEY", "other"))) == "sk-or-test", "router key");
        Check(Providers.ReadKey("chatgpt", b, storage, NoEnv) == null, "no chatgpt slot");
        Check(Providers.ModelSettings(b, NoEnv)["api"] == "gpt-realtime"
            && Providers.ModelSettings(b, NoEnv)["openrouter"] == "google/example", "models");
        Check(!System.Text.Json.JsonSerializer.Serialize(Providers.Credentials(b, NoEnv)).Contains("sk-or-test"), "credentials hide keys");
        var c = Providers.SaveConfig(b, With(sample, new { remove = true, key = "" }), storage, NoEnv);
        Check(!Bool(c, "autoListen"), "remove stops listening");
        Check(Providers.ReadKey("openrouter", c, storage, NoEnv) == "sk-or-test" && Providers.ReadKey("api", c, storage, NoEnv) == "",
            "remove only own");
    }

    static void KeyMixups()
    {
        Throws(() => Providers.SaveConfig([], With(sample, new { key = "sk-or-invalid" }), storage, NoEnv), "OpenRouter",
            "router key on api");
        Throws(() => Providers.SaveConfig([], With(sample, new { provider = "openrouter" }), storage, NoEnv), "OpenRouter",
            "api key on router");
        Throws(() => Providers.SaveConfig([], sample, new PlainStore("basic_text"), NoEnv), "key store", "basic_text");
        Throws(() => Providers.SaveConfig([], sample, new PlainStore(available: false), NoEnv), "key store", "no encryption");
        Throws(() => Providers.SaveConfig([], With(sample, new { key = "" }), storage, NoEnv), "OpenAI", "missing key");
    }

    static void Catalogs()
    {
        JsonObject Router(string id) => new() { ["id"] = id,
            ["architecture"] = new JsonObject { ["input_modalities"] = new JsonArray("audio", "image") },
            ["supported_parameters"] = new JsonArray("tools") };
        var bad = Router("bad"); bad["supported_parameters"] = new JsonArray();
        var router = Providers.RouterModels([Router("abc"), Router("abc:batch"), bad]);
        Check(router is [{ Id: "abc", Audio: true }], "router catalog");
        var list = Providers.CodexModels(JsonNode.Parse("""
            [{"model":"a","inputModalities":["image"],"isDefault":true},{"model":"b","inputModalities":["audio","image"]},{"model":"c","inputModalities":["text"]}]
            """)!.AsArray());
        Check(list.Select(m => m.Id).SequenceEqual(["b", "a"]), "codex catalog");
    }

    static void VercelCredential()
    {
        var prefs = new JsonObject { ["provider"] = "vercel", ["key"] = "vck_example", ["preferences"] = "", ["model"] = "google/example" };
        var before = new JsonObject { ["secret"] = Convert.ToBase64String(Encoding.UTF8.GetBytes("other")) };
        var config = Providers.SaveConfig(before, prefs, storage, NoEnv);
        Check(Get(config, "secret") == Get(before, "secret"), "other slot kept");
        Check(Providers.ReadKey("vercel", config, storage, NoEnv) == "vck_example", "own key");
        var env = Env(("AI_GATEWAY_API_KEY", "ephemeral"));
        Check(Providers.ReadKey("vercel", config, storage, env) == "ephemeral", "env override");
        Check(Providers.Credentials(config, env)["vercel"] == new Providers.Credential(true, "AI_GATEWAY_API_KEY"), "credential state");
        Throws(() => Providers.SaveConfig([], With(prefs, new { provider = "api" }), storage, NoEnv), "Vercel", "vck on api");
        Throws(() => Providers.SaveConfig([], With(prefs, new { key = "sk-or-other" }), storage, NoEnv), "Vercel", "router key on vercel");
        var after = Providers.SaveConfig(config, With(prefs, new { key = "", remove = true }), storage, NoEnv);
        Check(Providers.ReadKey("vercel", after, storage, NoEnv) == "" && Get(after, "secret") == Get(before, "secret"), "remove own only");
    }

    const string root = "https://gateway.example.com/team/v1";
    static JsonObject SaveCustom(JsonObject config, object? changes = null, Dictionary<string, string?>? env = null)
    {
        var prefs = new JsonObject { ["provider"] = "custom", ["model"] = "@org/vision+local", ["baseUrl"] = root, ["autoListen"] = true,
            ["preferences"] = "" };
        return Providers.SaveConfig(config, changes == null ? prefs : With(prefs, changes), storage, env ?? NoEnv);
    }
    static string? CustomKey(JsonObject config, Dictionary<string, string?>? env = null) =>
        Providers.ReadKey("custom", config, storage, env ?? NoEnv);

    static void GatewayChange()
    {
        var initial = SaveCustom([], new { key = "saved-key" });
        var same = SaveCustom(initial, new { baseUrl = "https://GATEWAY.example.com:443/team/v1/" });
        Check(CustomKey(same) == "saved-key" && Bool(same, "autoListen"), "same root keeps key");
        Check(CustomKey(SaveCustom(initial, new { remove = true })) == "", "remove");
        foreach (var baseUrl in new[] { "https://other.example.com/team/v1", root + "/other", "http://localhost:3000/v1" })
        {
            var next = SaveCustom(initial, new { baseUrl });
            Check(!Bool(next, "autoListen") && next["customSecret"] == null && CustomKey(next) == "", "new root clears " + baseUrl);
            Check(CustomKey(With(initial, new { customBaseUrl = baseUrl })) == "", "edited root " + baseUrl);
            Check(CustomKey(SaveCustom(initial, new { baseUrl, key = "replacement" })) == "replacement", "replacement");
            Check(Bool(SaveCustom(next, new { baseUrl }), "autoListen"), "listen again");
        }
    }

    static void CustomEnvironment()
    {
        var env = Env(("PILOTO_CUSTOM_API_KEY", "only-for-team"), ("PILOTO_CUSTOM_BASE_URL", root + "/"),
            ("OPENAI_API_KEY", "other-provider"));
        var config = SaveCustom([], null, env);
        Check(CustomKey(config, env) == "only-for-team", "env key");
        Check(Providers.Credentials(config, env)["custom"].Env == "PILOTO_CUSTOM_API_KEY", "env credential");
        Check(!System.Text.Json.JsonSerializer.Serialize(Providers.Credentials(config, env)).Contains("only-for-team"), "hidden");
        Throws(() => SaveCustom(config, new { key = "override" }, env), "environment", "env active");
        foreach (var baseUrl in new[] { root + "/other", "https://another.example.com/v1" })
        {
            var other = SaveCustom(config, new { baseUrl }, env);
            Check(CustomKey(other, env) == "" && Providers.Credentials(other, env)["custom"].Env == null, "other root " + baseUrl);
            Check(CustomKey(SaveCustom(other, new { baseUrl, key = "own-key" }, env), env) == "own-key", "own key " + baseUrl);
        }
        foreach (var bad in new string?[] { null, "invalid", "http://gateway.example.com/team/v1" })
            Check(CustomKey(config, new Dictionary<string, string?>(env) { ["PILOTO_CUSTOM_BASE_URL"] = bad }) == "", "bad env root");
    }

    static void StoredPreferences()
    {
        var file = Path.Combine(Path.GetTempPath(), "skydive-prefs-" + Guid.NewGuid().ToString("N"), "preferences.json");
        var prefs = new Preferences(file);
        Check(prefs.Load().Count == 0, "missing file");
        var real = new WindowsKeyStore();
        Check(real.IsEncryptionAvailable(), "DPAPI available");
        var saved = Providers.SaveConfig([], With(sample, new { key = "sk-proj-secret-value" }), real, NoEnv);
        prefs.Save(saved);
        var text = File.ReadAllText(file);
        Check(!text.Contains("sk-proj-secret-value") && !text.Contains("secret-value"), "no plain key on disk");
        Check(Providers.ReadKey("api", prefs.Load(), real, NoEnv) == "sk-proj-secret-value", "DPAPI round trip");
        File.WriteAllText(file, "{broken");
        Check(prefs.Load().Count == 0, "corrupt file ignored");
        var long_ = Providers.SaveConfig([], With(sample, new { preferences = new string('x', 3100) }), storage, NoEnv);
        Check(Get(long_, "preferences")!.Length == 3000, "preferences truncated");
        Check(ConnectionService.ProviderIds.Length == 10 && ConnectionService.ProviderIds.All(Providers.Defaults.ContainsKey),
            "connection list matches the expected ids");
        Directory.Delete(Path.GetDirectoryName(file)!, true);
    }
}
