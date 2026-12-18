// Codex environment: the Codex process starts without the API keys of the environment.
using Piloto.Models;
namespace Piloto.Tests;
/// <summary>
/// The Codex process starts without the API keys of the environment (the spawn is replaced; nothing runs).
/// </summary>
internal static partial class Scenarios
{
    static void CodexEnvironmentTests()
    {
        // Let Command() find a placeholder CLI. Spawn is replaced, so nothing runs.
        var dir = Directory.CreateTempSubdirectory("piloto-codex-");
        File.WriteAllBytes(Path.Combine(dir.FullName, "codex.exe"), []);
        string[] keys = ["OPENAI_API_KEY", "CODEX_API_KEY", "OPENROUTER_API_KEY", "GEMINI_API_KEY", "AI_GATEWAY_API_KEY",
            "PILOTO_CUSTOM_API_KEY", "GROQ_API_KEY"];
        var saved = keys.Append("PATH").ToDictionary(k => k, Environment.GetEnvironmentVariable);
        var spawn = CodexServer.Spawn;
        Dictionary<string, string?>? env = null;
        try
        {
            foreach (var key in keys) Environment.SetEnvironmentVariable(key, "sample-" + key);
            Environment.SetEnvironmentVariable("PATH", dir.FullName + Path.PathSeparator + saved["PATH"]);
            CodexServer.Spawn = info =>
            {
                env = new Dictionary<string, string?>(info.Environment, StringComparer.OrdinalIgnoreCase);
                return null;
            };
            new CodexServer().Dispose();
            Check(env != null, "spawned");
            foreach (var key in keys) Check(!env!.ContainsKey(key), key);
        }
        finally
        {
            CodexServer.Spawn = spawn;
            foreach (var (k, v) in saved) Environment.SetEnvironmentVariable(k, v);
            dir.Delete(true);
        }
    }
}
