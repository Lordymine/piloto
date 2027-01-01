// OAuth for MCP servers: the tokens kept in mcp-auth.json and the authorization-code flow with PKCE.
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
namespace Piloto.Infrastructure;

/// <summary>The OAuth token of one MCP server, kept between sessions.</summary>
internal sealed record McpToken(string Access, string? Refresh, DateTimeOffset? Expires, string ClientId,
    string TokenEndpoint, string? Scope, string? Resource)
{
    /// <summary>Expired (or about to expire in a minute): it must be refreshed before use.</summary>
    internal bool Expired(DateTimeOffset now) => Expires is { } at && now >= at - TimeSpan.FromMinutes(1);
    internal JsonObject ToJson() => new()
    {
        ["access"] = Access, ["refresh"] = Refresh,
        ["expires"] = Expires?.ToString("o", CultureInfo.InvariantCulture),
        ["client"] = ClientId, ["tokenEndpoint"] = TokenEndpoint, ["scope"] = Scope, ["resource"] = Resource,
    };
    internal static McpToken? FromJson(JsonNode? node) => node is JsonObject o
        && (string?)o["access"] is { Length: > 0 } access && (string?)o["tokenEndpoint"] is { Length: > 0 } endpoint
        && (string?)o["client"] is { Length: > 0 } client
        ? new McpToken(access, (string?)o["refresh"],
            DateTimeOffset.TryParse((string?)o["expires"], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)
                ? at : null, client, endpoint, (string?)o["scope"], (string?)o["resource"]) : null;
}

/// <summary>The authorization endpoints discovered for one MCP server.</summary>
internal sealed record McpAuthMetadata(string AuthorizationEndpoint, string TokenEndpoint, string? RegistrationEndpoint,
    string? Scope, string? Resource);

/// <summary>
/// OAuth 2.1 for an MCP server: discovers the authorization server from the server address and its 401 challenge
/// (RFC 9728 and RFC 8414), registers a public client, opens the browser with PKCE and exchanges the code. The
/// tokens live in mcp-auth.json, beside mcp.json.
/// </summary>
internal sealed class McpAuth(string file,
    Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? send = null, Func<string, bool>? open = null)
{
    /// <summary>The default token file: %LOCALAPPDATA%\SkydiveWindows\mcp-auth.json.</summary>
    internal static readonly string File = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkydiveWindows", "mcp-auth.json");
    /// <summary>Where the protected-resource metadata of a server lives when it does not say (RFC 9728).</summary>
    internal const string ResourceWellKnown = "/.well-known/oauth-protected-resource";
    /// <summary>Where the authorization server metadata lives (RFC 8414).</summary>
    internal const string AuthWellKnown = "/.well-known/oauth-authorization-server";
    /// <summary>The path of the local callback.</summary>
    internal const string CallbackPath = "/callback";

    static readonly HttpClient Client = new(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false })
        { Timeout = Timeout.InfiniteTimeSpan };
    static readonly object StoreGate = new();

    readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send = send
        ?? ((request, ct) => Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct));
    readonly Func<string, bool> open = open ?? (url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }) != null);

    /// <summary>The saved token of a server, or null.</summary>
    internal McpToken? Token(string server)
    {
        lock (StoreGate) return McpToken.FromJson(Read()[server]);
    }

    /// <summary>Saves (or with null removes) the token of a server.</summary>
    internal void Save(string server, McpToken? token)
    {
        lock (StoreGate)
        {
            var all = Read();
            if (token == null) all.Remove(server); else all[server] = token.ToJson();
            var text = all.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            System.IO.File.WriteAllText(file, text);
        }
    }

    // The stored tokens (an unreadable file counts as none).
    JsonObject Read()
    {
        try { return JsonNode.Parse(System.IO.File.ReadAllText(file)) as JsonObject ?? new JsonObject(); }
        catch (Exception e) when (e is System.IO.IOException or System.Text.Json.JsonException) { return new JsonObject(); }
    }

    /// <summary>The protected-resource metadata URL: the challenge's resource_metadata, or the well-known path of the server.</summary>
    internal static string ResourceMetadataUrl(string serverUrl, string? challenge)
    {
        if (challenge != null && System.Text.RegularExpressions.Regex.Match(challenge, "resource_metadata=\"([^\"]+)\"") is { Success: true } match)
            return match.Groups[1].Value;
        var uri = new Uri(serverUrl);
        return uri.GetLeftPart(UriPartial.Authority) + ResourceWellKnown + uri.AbsolutePath.TrimEnd('/');
    }

    /// <summary>The authorization server metadata URL of an issuer (RFC 8414: the path comes after the well-known part).</summary>
    internal static string AuthMetadataUrl(string issuer)
    {
        var uri = new Uri(issuer);
        return uri.GetLeftPart(UriPartial.Authority) + AuthWellKnown + uri.AbsolutePath.TrimEnd('/');
    }

    /// <summary>Discovers the authorization endpoints of a server (resource metadata, then the authorization server).</summary>
    internal async Task<McpAuthMetadata> Discover(string serverUrl, string? challenge, CancellationToken ct)
    {
        var resource = await ReadJson(HttpMethod.Get, ResourceMetadataUrl(serverUrl, challenge), null, ct);
        var issuer = (resource["authorization_servers"] as JsonArray)?.OfType<JsonValue>().Select(v => (string?)v)
            .FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? new Uri(serverUrl).GetLeftPart(UriPartial.Authority);
        JsonObject auth;
        try { auth = await ReadJson(HttpMethod.Get, AuthMetadataUrl(issuer), null, ct); }
        catch (InvalidDataException)
        {
            auth = await ReadJson(HttpMethod.Get, issuer.TrimEnd('/') + "/.well-known/openid-configuration", null, ct);
        }
        var authorization = (string?)auth["authorization_endpoint"];
        var token = (string?)auth["token_endpoint"];
        if (string.IsNullOrWhiteSpace(authorization) || string.IsNullOrWhiteSpace(token))
            throw new InvalidDataException("The MCP server's authorization server has no authorization or token endpoint.");
        return new McpAuthMetadata(authorization, token, (string?)auth["registration_endpoint"],
            (auth["scopes_supported"] as JsonArray)?.OfType<JsonValue>().Select(v => (string?)v)
                .FirstOrDefault(s => !string.IsNullOrEmpty(s)),
            (string?)resource["resource"] ?? serverUrl);
    }

    /// <summary>PKCE: a random verifier and its S256 challenge (base64url, no padding).</summary>
    internal static (string Verifier, string Challenge) Pkce()
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        return (verifier, Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
    }

    static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>The browser URL that asks for the code.</summary>
    internal static string AuthorizeUrl(McpAuthMetadata metadata, string clientId, string redirect, string challenge,
        string state, string? scope)
    {
        var query = new Dictionary<string, string?>
        {
            ["response_type"] = "code", ["client_id"] = clientId, ["redirect_uri"] = redirect,
            ["code_challenge"] = challenge, ["code_challenge_method"] = "S256", ["state"] = state,
            ["scope"] = scope ?? metadata.Scope, ["resource"] = metadata.Resource,
        };
        return metadata.AuthorizationEndpoint + (metadata.AuthorizationEndpoint.Contains('?') ? '&' : '?')
            + string.Join("&", query.Where(p => !string.IsNullOrEmpty(p.Value))
                .Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value!)));
    }

    /// <summary>
    /// The whole flow: discovers, registers a client, opens the browser, waits for the code (the callback) and
    /// exchanges it. Saves and returns the token.
    /// </summary>
    internal async Task<McpToken> Authorize(string server, string serverUrl, string? challenge, string redirect,
        Func<string, CancellationToken, Task<string>> wait, Action<string>? status, CancellationToken ct)
    {
        status?.Invoke("Reading the MCP server's authorization...");
        var metadata = await Discover(serverUrl, challenge, ct);
        var client = metadata.RegistrationEndpoint is { Length: > 0 } registration
            ? await Register(registration, redirect, ct) : "piloto";
        var (verifier, challengeCode) = Pkce();
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));
        var url = AuthorizeUrl(metadata, client, redirect, challengeCode, state, null);
        status?.Invoke("Waiting for the browser...");
        if (!open(url)) throw new InvalidDataException("Could not open the browser for the MCP server's login.");
        var code = await wait(state, ct);
        status?.Invoke("Finishing the MCP server's login...");
        var token = await TokenRequest(metadata.TokenEndpoint, new Dictionary<string, string?>
        {
            ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = redirect,
            ["client_id"] = client, ["code_verifier"] = verifier, ["resource"] = metadata.Resource,
        }, client, metadata.Resource, ct);
        Save(server, token);
        return token;
    }

    /// <summary>Refreshes an expired token (saving it); without a refresh token it fails and the server must be authorized again.</summary>
    internal async Task<McpToken> Refresh(string server, McpToken token, CancellationToken ct)
    {
        if (token.Refresh is not { Length: > 0 } refresh)
            throw new InvalidDataException("The MCP server's login expired. Authorize it again.");
        var next = await TokenRequest(token.TokenEndpoint, new Dictionary<string, string?>
        {
            ["grant_type"] = "refresh_token", ["refresh_token"] = refresh, ["client_id"] = token.ClientId,
            ["resource"] = token.Resource,
        }, token.ClientId, token.Resource, ct);
        Save(server, next);
        return next;
    }

    // Dynamic client registration (a public client with the local callback).
    async Task<string> Register(string endpoint, string redirect, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["client_name"] = "Piloto", ["redirect_uris"] = new JsonArray(redirect),
            ["grant_types"] = new JsonArray("authorization_code", "refresh_token"),
            ["response_types"] = new JsonArray("code"), ["token_endpoint_auth_method"] = "none",
        };
        var answer = await ReadJson(HttpMethod.Post, endpoint, body, ct);
        return (string?)answer["client_id"] ?? throw new InvalidDataException("The authorization server registered no client.");
    }

    // The token endpoint (form encoded), keeping what a later refresh needs.
    async Task<McpToken> TokenRequest(string endpoint, Dictionary<string, string?> fields, string client, string? resource,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new FormUrlEncodedContent(fields.Where(f => !string.IsNullOrEmpty(f.Value))
                .Select(f => new KeyValuePair<string, string>(f.Key, f.Value!))),
        };
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        using var response = await send(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode) throw new InvalidDataException("The MCP server's login failed (" +
            (int)response.StatusCode + ")" + Error(text));
        JsonObject answer;
        try { answer = JsonNode.Parse(text) as JsonObject ?? throw new System.Text.Json.JsonException(); }
        catch (System.Text.Json.JsonException) { throw new InvalidDataException("The MCP server's login returned no JSON."); }
        var access = (string?)answer["access_token"];
        if (string.IsNullOrEmpty(access)) throw new InvalidDataException("The MCP server's login returned no access token." + Error(text));
        var expires = answer["expires_in"] is JsonValue v && v.TryGetValue<double>(out var seconds)
            ? DateTimeOffset.Now.AddSeconds(seconds) : (DateTimeOffset?)null;
        return new McpToken(access, (string?)answer["refresh_token"], expires, client, endpoint,
            (string?)answer["scope"], resource);
    }

    // The error description of a failed answer (never the whole body, which could hold a token).
    static string Error(string text)
    {
        try
        {
            if (JsonNode.Parse(text) is JsonObject o && ((string?)o["error_description"] ?? (string?)o["error"]) is { } error)
                return ": " + error;
        }
        catch (System.Text.Json.JsonException) { }
        return "";
    }

    // One JSON request (metadata GET or registration POST).
    async Task<JsonObject> ReadJson(HttpMethod method, string url, JsonNode? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        if (body != null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await send(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode) throw new InvalidDataException("The MCP server's authorization returned "
            + (int)response.StatusCode + " for " + url);
        try { return JsonNode.Parse(text) as JsonObject ?? throw new System.Text.Json.JsonException(); }
        catch (System.Text.Json.JsonException) { throw new InvalidDataException("The MCP server's authorization returned no JSON for " + url); }
    }

    /// <summary>
    /// The whole flow with the real browser and a local callback: opens the browser and waits for the redirect.
    /// </summary>
    internal async Task<McpToken> AuthorizeInteractive(string server, string serverUrl, string? challenge,
        Action<string>? status, CancellationToken ct)
    {
        using var callback = new Loopback();
        return await Authorize(server, serverUrl, challenge, callback.RedirectUri, callback.Wait, status, ct);
    }

    /// <summary>The local callback: one HTTP request on a free loopback port, answered with a short page.</summary>
    internal sealed class Loopback : IDisposable
    {
        readonly TcpListener listener = new(IPAddress.Loopback, 0);
        internal Loopback() => listener.Start();
        internal string RedirectUri => "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + CallbackPath;
        /// <summary>Waits for the redirect and returns the code (checking the state); fails with the server's error.</summary>
        internal async Task<string> Wait(string state, CancellationToken ct)
        {
            using var client = await listener.AcceptTcpClientAsync(ct);
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            var request = await reader.ReadLineAsync(ct) ?? "";
            while (await reader.ReadLineAsync(ct) is { Length: > 0 }) { }
            var target = request.Split(' ') is [_, var path, ..] ? path : "";
            var query = target.Split('?', 2) is [_, var q] ? q.Split('&').Select(part => part.Split('=', 2))
                .Where(p => p.Length == 2).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]))
                : new Dictionary<string, string>();
            var page = query.TryGetValue("error", out var error)
                ? "<p>Piloto could not sign in: " + WebUtility.HtmlEncode(error) + ".</p>"
                : "<p>Piloto is signed in. You can close this page.</p>";
            var html = Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8><title>Piloto</title>" + page);
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: "
                + html.Length + "\r\nConnection: close\r\n\r\n"), ct);
            await stream.WriteAsync(html, ct);
            if (query.TryGetValue("error", out var failure))
                throw new InvalidDataException("The MCP server's login was refused: " + failure);
            if (!query.TryGetValue("state", out var got) || got != state)
                throw new InvalidDataException("The MCP server's login came back with another state.");
            return query.TryGetValue("code", out var code) ? code
                : throw new InvalidDataException("The MCP server's login returned no code.");
        }
        public void Dispose() => listener.Stop();
    }
}