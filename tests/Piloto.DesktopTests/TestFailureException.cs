// The failure of a desktop test check (a dedicated type instead of a bare System.Exception, CA2201). Nothing catches it by type:
// a mode reports it like any other exception and exits with a failure code.
namespace Piloto.DesktopTests;

/// <summary>A check of a desktop test mode failed; the message says which one and what was seen.</summary>
internal sealed class TestFailureException : Exception
{
    /// <summary>Creates the failure with its message.</summary>
    public TestFailureException(string message) : base(message) { }

    /// <summary>Creates the failure with the message and the exception that caused it.</summary>
    public TestFailureException(string message, Exception inner) : base(message, inner) { }

    /// <summary>Creates a failure without a message (required by the exception pattern; not used).</summary>
    public TestFailureException() { }
}
