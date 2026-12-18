// Where the tests run and what they may touch. Shared by Piloto.Tests and Piloto.DesktopTests.
// The repository root is found by walking up from the test executable to Piloto.sln (or .git), so the output folder of
// a test project can change without breaking the fixtures in tests/fixtures or the files written to obj/. The tests read
// and write those paths relative to the current directory, so the root becomes the current directory.
using Piloto.App;
using Piloto.Connection;
using Piloto.Models;
using Piloto.Voice;
namespace Piloto.Tests;
/// <summary>Where the tests run and what they may touch; shared by Piloto.Tests and Piloto.DesktopTests.</summary>
internal static class TestEnvironment
{
    /// <summary>The repository root, found by walking up from the test executable to Piloto.sln (or .git).</summary>
    internal static string RepoRoot { get; } = FindRoot(AppContext.BaseDirectory);

    static string FindRoot(string start)
    {
        for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
        {
            var git = Path.Combine(dir.FullName, ".git");
            if (File.Exists(Path.Combine(dir.FullName, "Piloto.sln")) || Directory.Exists(git) || File.Exists(git)) return dir.FullName;
        }
        throw new DirectoryNotFoundException("Repository root (Piloto.sln) not found above " + start);
    }

    /// <summary>Makes the repository root the current directory (relative paths such as tests/fixtures).</summary>
    internal static void UseRepoRoot() => Environment.CurrentDirectory = RepoRoot;

    /// <summary>
    /// The scenario isolation: no saved key, no real environment, no remote server, none of the user's
    /// preferences.
    /// </summary>
    internal static void IsolateScenarios()
    {
        UseRepoRoot();
        CloudSpeech.Key = "";
        CloudSpeech.GeminiKey = () => "";
        PilotContext.Isolated = true;
        Providers.IsolatedEnv = [];
        ChatRequests.LoopbackOnly = true;
    }
}
