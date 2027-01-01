// The MCP servers of mcp.json: names, commands and the errors of a bad file.
using System.Text.Json.Nodes;
using Piloto.Infrastructure;
using Xunit;
namespace Piloto.Tests;
/// <summary>The configuration and error messages of McpServers (no server process is started).</summary>
public sealed class McpServersTests
{
    static string Config(string json)
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "piloto-mcp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = System.IO.Path.Combine(dir, "mcp.json");
        File.WriteAllText(path, json);
        return path;
    }

    /// <summary>A local server (command) and a remote one (url and headers) are read; incomplete or non-http entries are ignored.</summary>
    [Fact]
    public void ReadsTheConfiguredServers()
    {
        var servers = new McpServers(Config("""{"servers":[{"name":"filesystem","command":"npx","args":["-y","server"]},{"name":"remote","url":"https://mcp.example.com/mcp","headers":{"Authorization":"Bearer x"}},{"name":"sem comando"},{"name":"url inválida","url":"file:///c:/a"},{"command":"x"}]}"""));
        var list = servers.Configured();
        Assert.Equal(2, list.Length);
        Assert.Equal("filesystem", list[0].Name);
        Assert.Equal("npx", list[0].Command);
        Assert.Equal(new[] { "-y", "server" }, list[0].Args);
        Assert.Null(list[0].Url);
        Assert.Equal("remote", list[1].Name);
        Assert.Equal("https://mcp.example.com/mcp", list[1].Url);
        Assert.Equal("Bearer x", list[1].Headers!["Authorization"]);
        Assert.Equal("Configured MCP servers: filesystem, remote.", servers.Names());
    }

    /// <summary>A server's env, cwd and headers are read, and ${NAME} is expanded in them.</summary>
    [Fact]
    public void ReadsEnvCwdAndExpandsVariables()
    {
        var servers = new McpServers(Config("""{"servers":[{"name":"filesystem","command":"npx","args":[],"env":{"HELLO":"${PILOTO_MCP_NOT_SET}"},"cwd":"C:\\temp","headers":{"Authorization":"Bearer ${PILOTO_MCP_NOT_SET}"}}]}"""));
        var server = Assert.Single(servers.Configured());
        Assert.Equal("${PILOTO_MCP_NOT_SET}", server.Env!["HELLO"]);
        Assert.Equal("C:\\temp", server.Cwd);
        Assert.Equal("Bearer ${PILOTO_MCP_NOT_SET}", server.Headers!["Authorization"]);
    }

    /// <summary>The list says which servers are signed in (a token is kept for them beside mcp.json).</summary>
    [Fact]
    public void NamesSayWhichServersAreSignedIn()
    {
        var path = Config("{\"servers\":[{\"name\":\"a\",\"command\":\"x\"},{\"name\":\"b\",\"url\":\"https://mcp.example.com/mcp\"}]}");
        new McpAuth(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, "mcp-auth.json"))
            .Save("b", new McpToken("t", null, null, "c", "https://auth/token", null, null));
        Assert.Equal("Configured MCP servers: a, b (signed in).", new McpServers(path).Names());
    }

    /// <summary>A saved OAuth token fills Authorization; the user's own header wins.</summary>
    [Fact]
    public void ATokenFillsTheAuthorizationHeader()
    {
        var token = new McpToken("a", null, null, "c", "https://auth/token", null, null);
        Assert.Equal("Bearer a", McpServers.WithToken(null, token)["Authorization"]);
        Assert.Equal("Bearer mine", McpServers.WithToken(
            new Dictionary<string, string> { ["Authorization"] = "Bearer mine" }, token)["Authorization"]);
        Assert.Empty(McpServers.WithToken(null, null));
    }
    /// <summary>${NAME} becomes the variable's value; a missing one keeps the placeholder.</summary>
    [Fact]
    public void ExpandsOnlyKnownVariables()
    {
        Assert.Equal("Bearer x/${MISSING}", McpServers.Expand("Bearer ${TOKEN}/${MISSING}",
            name => name == "TOKEN" ? "x" : null));
        Assert.Equal("a-b", McpServers.Expand("a-${NOPE}b", _ => ""));
    }

    /// <summary>Without the file nothing is configured and the model is told how to add servers.</summary>
    [Fact]
    public void WithoutTheFileThereIsNothing()
    {
        var servers = new McpServers(System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"), "mcp.json"));
        Assert.Empty(servers.Configured());
        Assert.Equal("No MCP servers are configured (add them to mcp.json).", servers.Names());
    }

    /// <summary>Invalid JSON is an error with the path; an unknown server names what is configured.</summary>
    [Fact]
    public async Task ABadFileOrAnUnknownServerSaysWhat()
    {
        var bad = new McpServers(Config("not json"));
        Assert.Throws<InvalidDataException>(() => bad.Configured());
        var servers = new McpServers(Config("""{"servers":[{"name":"filesystem","command":"npx"}]}"""));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            servers.Call("github", "x", new JsonObject(), TestContext.Current.CancellationToken));
        Assert.Contains("github", error.Message);
        Assert.Contains("filesystem", error.Message);
    }
}