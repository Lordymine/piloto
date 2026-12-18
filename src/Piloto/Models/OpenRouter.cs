// OpenRouter: the client and catalog live in ChatClient.cs.
namespace Piloto.Models;
/// <summary>The OpenRouter API root constant; <c>Root</c> is the base URL (the client and the catalog live in ChatClient.cs).</summary>
internal static class OpenRouter
{
    /// <summary>The base URL of the OpenRouter API (chat/completions sits below it); used by ConnectionService and the tests.</summary>
    public const string Root = "https://openrouter.ai/api/v1";
}
