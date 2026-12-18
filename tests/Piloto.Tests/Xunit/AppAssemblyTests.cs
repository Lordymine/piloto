// Piloto.exe carries no test code. The tests live in Piloto.Tests and Piloto.DesktopTests; the app only exposes
// its internals to them (InternalsVisibleTo) and keeps the injection points (LiveFactory, VoiceFactory…).
using System.Reflection;
using Piloto.App;
using Xunit;
namespace Piloto.Tests;
/// <summary>
/// Piloto.exe carries no test code; the tests only use the exposed internals and the injection points.
/// </summary>
public sealed class AppAssemblyTests
{
    static readonly string[] TestWords = ["Scenarios", "Tests", "TestMode", "TestPilot", "Fake", "Mock", "SandboxRules", "ISandboxView"];

    /// <summary>No app type has a test namespace or name, and BarWindow has no Test* methods.</summary>
    [Fact]
    public void AppHasNoTestTypes()
    {
        var app = typeof(BarWindow).Assembly;
        Assert.Equal("Piloto", app.GetName().Name);
        var types = app.GetTypes().Where(t => !t.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute)));
        var testTypes = types.Where(t => t.Namespace?.StartsWith("Piloto.Tests", StringComparison.Ordinal) == true
            || t.Namespace?.StartsWith("Piloto.DesktopTests", StringComparison.Ordinal) == true
            || TestWords.Any(w => t.Name.Contains(w, StringComparison.Ordinal))).Select(t => t.FullName).ToArray();
        Assert.Empty(testTypes);
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static
            | BindingFlags.DeclaredOnly;
        // The bar's test entry points (TestBar, TestApps, TestPaintDrag…) live in TestPilot now. (Settings keeps its
        // TestMicrophone: the microphone check is a feature of the app.)
        var testMethods = typeof(BarWindow).GetMethods(all).Where(m => m.Name.StartsWith("Test", StringComparison.Ordinal))
            .Select(m => m.Name).ToArray();
        Assert.Empty(testMethods);
    }
}
