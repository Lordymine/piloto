// Single instance: a second launch shows the running bar, or stops it with --stop.
namespace Piloto.App;

/// <summary>The pipe between a second launch and the bar that is already running (per user and session). Used by Program and BarWindow.</summary>
internal static class SingleInstance
{
    /// <summary>The name of this user's bar pipe in this session (hash of the user + session id).</summary>
    internal static string PipeName => "SkydiveWindows.Pilot."
        + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Environment.UserName)))[..12]
        + "." + System.Diagnostics.Process.GetCurrentProcess().SessionId;
    /// <summary>Sends "show" or "stop" to the running bar (waits up to 2 s; nothing happens when there is none).</summary>
    internal static void Signal(string message)
    {
        try
        {
            using var pipe = new System.IO.Pipes.NamedPipeClientStream(".", PipeName, System.IO.Pipes.PipeDirection.Out);
            pipe.Connect(2000);
            using var writer = new StreamWriter(pipe);
            writer.WriteLine(message);
        }
        catch (Exception e) when (e is TimeoutException or IOException) { }
    }
}
