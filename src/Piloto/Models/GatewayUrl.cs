// The base URL of an OpenAI-compatible gateway.
using System.Text.RegularExpressions;
using Piloto.Compat;
namespace Piloto.Models;
/// <summary>Validation and normalization of the base URL of an OpenAI-compatible gateway.</summary>
internal static class GatewayUrl
{
    /// <summary>
    /// Normalizes the base URL of a custom gateway: requires http(s) with a host, no credentials, query or fragment,
    /// HTTPS outside localhost, and removes a /chat/completions suffix. Returns origin + path without a trailing slash.
    /// </summary>
    /// <remarks>Throws ArgumentException with the message to show the user when the URL is invalid.</remarks>
    public static string Normalize(string? value){
        var raw=Js.Trim(value??"");
        if(!Regex.IsMatch(raw,@"^https?://[^/]",RegexOptions.IgnoreCase)||Regex.IsMatch(raw,"["+Js.Space[1..^1]+@"\\?#]")||
           // url.username || url.password: only an empty user and password (":" or nothing) pass.
           !Uri.TryCreate(raw,UriKind.Absolute,out var url)||
           url.UserInfo is not (""or":")||url.Host.Length==0)
            throw new ArgumentException("Enter a base URL like https://gateway.example.com/v1 without credentials, a query or a fragment.");
        if(url.Scheme=="http" && url.Host is not ("localhost" or "127.0.0.1" or "[::1]"))
            throw new ArgumentException("Use HTTPS for remote gateways. HTTP is only allowed on this computer.");
        string path=Regex.Replace(url.AbsolutePath.TrimEnd('/'),"/+chat/completions$","");
        if(path.EndsWith("/chat/completions",StringComparison.Ordinal))throw new ArgumentException(
            "Enter the base URL without repeated /chat/completions paths.");
        // url.origin + path: scheme, host and port only, never user info.
        return Origin(url)+path;
    }
    // url.origin: scheme, host (punycode for an IDN host) and port, never user info.
    static string Origin(Uri url){
        var origin=url.GetComponents(UriComponents.SchemeAndServer,UriFormat.UriEscaped);
        return url.Host!=url.IdnHost&&!url.HostNameType.Equals(UriHostNameType.IPv6)?origin.Replace(url.Host,url.IdnHost):origin;
    }
}
