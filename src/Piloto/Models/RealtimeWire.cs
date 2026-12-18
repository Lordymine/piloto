// The OpenAI Realtime models offered in Settings. The key is read by the connection on use.
namespace Piloto.Models;

/// <summary>The list of OpenAI Realtime models offered in Settings.</summary>
internal static class RealtimeWire
{
    /// <summary>The Realtime model IDs, in the order they appear in the model choice; the first is the suggested default.</summary>
    internal static readonly string[] Models = ["gpt-realtime-2.1", "gpt-realtime-2.1-mini", "gpt-realtime", "gpt-realtime-mini"];
}
