using System.Reflection;
namespace Piloto.Infrastructure;

/// <summary>The Piloto version, from &lt;Version&gt; in Directory.Build.props.</summary>
internal static class AppVersion
{
    /// <summary>
    /// The assembly's informational version, without the "+commit" suffix (e.g. "0.0.1-alpha"). Shown in Settings › General and
    /// sent in the Codex handshake.
    /// </summary>
    internal static readonly string Current = Read();

    static string Read()
    {
        var version = typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
        int plus = version.IndexOf('+');
        return plus < 0 ? version : version[..plus];
    }
}
