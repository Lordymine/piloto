// OAuth for MCP servers: discovery, PKCE, the code exchange, refresh and the token store.
using System.Net;
using System.Text;
using Piloto.Infrastructure;
using Xunit;
namespace Piloto.Tests;
/// <summary>McpAuth against fake authorization servers (no network, no browser).</summary>
public sealed class McpAuthTests
{
    static string TempFile() => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "piloto-auth-" + Guid.NewGuid().ToString("N"),
        "mcp-auth.json");

    static HttpResponseMessage Answer(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    /// <summary>The local callback answers the browser page and returns the code of the right state.</summary>
    [Fact]
    public async Task TheCallbackReadsTheCode()
    {
        using var callback = new McpAuth.Loopback();
        var wait = callback.Wait("state-1", TestContext.Current.CancellationToken);
        using var client = new System.Net.Sockets.TcpClient();
        var uri = new Uri(callback.RedirectUri);
        Assert.Equal("/callback", uri.AbsolutePath);
        await client.ConnectAsync(uri.Host, uri.Port, TestContext.Current.CancellationToken);
        using var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(
            "GET /callback?code=abc&state=state-1 HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n"), TestContext.Current.CancellationToken);
        Assert.Equal("abc", await wait);
        using var reader = new StreamReader(stream, Encoding.ASCII);
        var page = await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
        Assert.Contains("200 OK", page);
        Assert.Contains("signed in", page);
    }

    /// <summary>A redirect with another state is refused (never a code from another login).</summary>
    [Fact]
    public async Task TheCallbackChecksTheState()
    {
        using var callback = new McpAuth.Loopback();
        var wait = callback.Wait("state-1", TestContext.Current.CancellationToken);
        using var client = new System.Net.Sockets.TcpClient();
        var uri = new Uri(callback.RedirectUri);
        await client.ConnectAsync(uri.Host, uri.Port, TestContext.Current.CancellationToken);
        using var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(
            "GET /callback?code=abc&state=other HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n"), TestContext.Current.CancellationToken);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => wait);
        Assert.Contains("state", error.Message);
    }
    /// <summary>The metadata URLs come from the challenge when it says, otherwise from the well-known paths.</summary>
    [Fact]
    public void FindsTheMetadataUrls()
    {
        Assert.Equal("https://mcp.example.com/meta", McpAuth.ResourceMetadataUrl("https://mcp.example.com/mcp",
            "Bearer resource_metadata=\"https://mcp.example.com/meta\""));
        Assert.Equal("https://mcp.example.com/.well-known/oauth-protected-resource/mcp",
            McpAuth.ResourceMetadataUrl("https://mcp.example.com/mcp", null));
        Assert.Equal("https://auth.example.com/.well-known/oauth-authorization-server/tenant",
            McpAuth.AuthMetadataUrl("https://auth.example.com/tenant"));
    }

    /// <summary>The verifier is random and the challenge is its SHA-256, base64url without padding.</summary>
    [Fact]
    public void PkceIsS256()
    {
        var (verifier, challenge) = McpAuth.Pkce();
        Assert.NotEqual(verifier, McpAuth.Pkce().Verifier);
        Assert.DoesNotContain('=', challenge);
        var expected = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.Equal(expected, challenge);
    }

    /// <summary>The whole flow: discovery, registration, the browser URL, the code, the exchange and the saved token.</summary>
    [Fact]
    public async Task AuthorizesAndSavesTheToken()
    {
        var file = TempFile();
        string? opened = null, posted = null, challenge = null;
        var auth = new McpAuth(file, (request, ct) => request.RequestUri!.AbsolutePath switch
        {
            "/.well-known/oauth-protected-resource/mcp" => Task.FromResult(Answer(
                "{\"resource\":\"https://mcp.example.com/mcp\",\"authorization_servers\":[\"https://auth.example.com\"]}")),
            "/.well-known/oauth-authorization-server" => Task.FromResult(Answer(
                "{\"authorization_endpoint\":\"https://auth.example.com/authorize\",\"token_endpoint\":\"https://auth.example.com/token\"," +
                "\"registration_endpoint\":\"https://auth.example.com/register\",\"scopes_supported\":[\"read\"]}")),
            "/register" => Task.FromResult(Answer("{\"client_id\":\"client-1\"}")),
            "/token" => Exchange(request, ct),
            var path => throw new InvalidOperationException("unexpected " + path),
        }, url => { opened = url; return true; });
        async Task<HttpResponseMessage> Exchange(HttpRequestMessage request, CancellationToken ct)
        {
            posted = await request.Content!.ReadAsStringAsync(ct);
            return Answer("{\"access_token\":\"a\",\"refresh_token\":\"r\",\"expires_in\":3600,\"scope\":\"read\"}");
        }
        var token = await auth.Authorize("srv", "https://mcp.example.com/mcp", null, "http://127.0.0.1:9/callback",
            (state, _) =>
            {
                var url = new Uri(opened!);
                var query = url.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2))
                    .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
                Assert.Equal("client-1", query["client_id"]);
                Assert.Equal("http://127.0.0.1:9/callback", query["redirect_uri"]);
                Assert.Equal("S256", query["code_challenge_method"]);
                Assert.Equal("read", query["scope"]);
                Assert.Equal("https://mcp.example.com/mcp", query["resource"]);
                Assert.Equal(state, query["state"]);
                challenge = query["code_challenge"];
                return Task.FromResult("code-1");
            }, null, TestContext.Current.CancellationToken);
        Assert.Equal("a", token.Access);
        Assert.Equal("r", token.Refresh);
        Assert.Equal("client-1", token.ClientId);
        Assert.Equal("https://auth.example.com/token", token.TokenEndpoint);
        Assert.NotNull(token.Expires);
        Assert.Contains("grant_type=authorization_code", posted);
        Assert.Contains("code=code-1", posted);
        Assert.Contains("redirect_uri=" + Uri.EscapeDataString("http://127.0.0.1:9/callback"), posted);
        var verifier = Uri.UnescapeDataString(posted!.Split('&').Single(p => p.StartsWith("code_verifier=", StringComparison.Ordinal)).Split('=', 2)[1]);
        var computed = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.Equal(challenge, computed);
        Assert.Equal("a", auth.Token("srv")!.Access);
        Directory.Delete(System.IO.Path.GetDirectoryName(file)!, true);
    }

    /// <summary>A refresh replaces the saved token; without a refresh token it says to authorize again.</summary>
    [Fact]
    public async Task RefreshesOrAsksAgain()
    {
        var file = TempFile();
        var auth = new McpAuth(file, (request, ct) => Task.FromResult(Answer("{\"access_token\":\"b\",\"expires_in\":60}")));
        var expired = new McpToken("a", "r", DateTimeOffset.Now.AddMinutes(-5), "client-1", "https://auth.example.com/token",
            null, "https://mcp.example.com/mcp");
        auth.Save("srv", expired);
        var next = await auth.Refresh("srv", expired, TestContext.Current.CancellationToken);
        Assert.Equal("b", next.Access);
        Assert.Equal("b", auth.Token("srv")!.Access);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            auth.Refresh("srv", expired with { Refresh = null }, TestContext.Current.CancellationToken));
        Assert.Contains("Authorize", error.Message);
        Directory.Delete(System.IO.Path.GetDirectoryName(file)!, true);
    }

    /// <summary>Tokens are kept per server and an entry without its fields is ignored.</summary>
    [Fact]
    public void StoresTokensPerServer()
    {
        var file = TempFile();
        var auth = new McpAuth(file);
        Assert.Null(auth.Token("srv"));
        auth.Save("srv", new McpToken("a", null, null, "c", "https://auth/token", null, null));
        auth.Save("other", new McpToken("b", null, null, "c", "https://auth/token", null, null));
        Assert.Equal("a", auth.Token("srv")!.Access);
        Assert.Equal("b", auth.Token("other")!.Access);
        auth.Save("srv", null);
        Assert.Null(auth.Token("srv"));
        System.IO.File.WriteAllText(file, "{\"bad\":{\"access\":\"x\"}}");
        Assert.Null(auth.Token("bad"));
        Directory.Delete(System.IO.Path.GetDirectoryName(file)!, true);
    }
}