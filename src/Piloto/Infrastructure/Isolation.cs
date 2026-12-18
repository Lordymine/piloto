// The test-isolation switch, kept here so Infrastructure (DiagnosticLog) does not depend on App/PilotContext.
namespace Piloto.Infrastructure;

/// <summary>
/// The switch for the tests' isolated mode: turned on by the test projects (through the <c>PilotContext.Isolated</c> property) before the
/// bar is built; with it on, nothing real is read or written (preferences, keys, logs, services).
/// </summary>
internal static class Isolation
{
    /// <summary>On: the tests' isolated mode. Read by <c>DiagnosticLog</c> and, through <c>PilotContext.Isolated</c>, by the rest.</summary>
    internal static bool Active;
}
