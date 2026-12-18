// Filter only the child process, leaving the Piloto environment intact.
using System.Diagnostics;
namespace Piloto.Models;

/// <summary>Filters the provider keys out of the environment of the Codex child process.</summary>
internal static class CodexEnvironment
{
    /// <summary>The provider keys removed by exact name; the other variables pass (case-insensitive comparison).</summary>
    internal static readonly string[] Keys =
        ["OPENAI_API_KEY", "CODEX_API_KEY", "OPENROUTER_API_KEY", "GEMINI_API_KEY", "AI_GATEWAY_API_KEY", "PILOTO_CUSTOM_API_KEY",
        // Nor does the Groq key of the voice route.
        "GROQ_API_KEY"];
    /// <summary>Removes the <c>Keys</c> variables from <c>info.Environment</c>; Piloto's own environment stays intact.</summary>
    internal static void Filter(ProcessStartInfo info)
    {
        foreach (var name in info.Environment.Keys.ToArray())
            if (Keys.Contains(name, StringComparer.OrdinalIgnoreCase)) info.Environment.Remove(name);
    }
}

/// <summary>
/// Helper processes (FFmpeg for recording, ffprobe in the tests) receive a minimal environment: none of the app's
/// credentials reach them.
/// </summary>
internal static class HelperEnvironment
{
    static readonly string[] Kept = ["SystemRoot", "windir", "SystemDrive", "TEMP", "TMP", "PATH", "PATHEXT", "ComSpec",
        "NUMBER_OF_PROCESSORS", "PROCESSOR_ARCHITECTURE"];
    /// <summary>Clears the environment of <c>info</c> and puts back only the existing system variables listed in <c>Kept</c>.</summary>
    internal static void Minimal(ProcessStartInfo info)
    {
        var keep = Kept.Select(name => (name, value: Environment.GetEnvironmentVariable(name))).Where(p => p.value != null).ToArray();
        info.Environment.Clear();
        foreach (var (name, value) in keep) info.Environment[name] = value;
    }
}
