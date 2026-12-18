// Vercel AI Gateway: the client and catalog live in ChatClient.cs.
namespace Piloto.Models;
/// <summary>The Vercel AI Gateway root constant; <c>Root</c> repeats VercelClient.Base (the client lives in ChatClient.cs).</summary>
internal static class Vercel
{
    /// <summary>The base URL of the Vercel AI Gateway (the same value as VercelClient.Base); used by ConnectionService.</summary>
    public const string Root = VercelClient.Base;
}
