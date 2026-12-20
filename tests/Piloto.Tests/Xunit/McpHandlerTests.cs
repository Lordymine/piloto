// mcp: the JSON step that selects a server, its tools or one call.
using Piloto.Actions;
using Piloto.Actions.Handlers;
using Xunit;
namespace Piloto.Tests;
/// <summary>The parsing of McpHandler.</summary>
public sealed class McpHandlerTests
{
    /// <summary>list, a server alone, its resources, one resource and a call with arguments come back in their fields.</summary>
    [Fact]
    public void ParsesTheForms()
    {
        var all = McpHandler.Parse("{\"list\":true}");
        Assert.True(all.List);
        var tools = McpHandler.Parse("{\"server\":\"filesystem\"}");
        Assert.False(tools.List);
        Assert.Equal("filesystem", tools.Server);
        Assert.Null(tools.Tool);
        var call = McpHandler.Parse("{\"server\":\"fs\",\"tool\":\"read\",\"arguments\":{\"path\":\"C:\\\\a\"}}");
        Assert.Equal("read", call.Tool);
        Assert.Equal("C:\\a", (string?)call.Arguments["path"]);
        Assert.Empty(McpHandler.Parse("{\"server\":\"fs\",\"tool\":\"read\"}").Arguments);
        // Resources are listed with resources: true or read by their uri.
        var resources = McpHandler.Parse("{\"server\":\"fs\",\"resources\":true}");
        Assert.True(resources.Resources);
        Assert.Null(resources.Resource);
        var read = McpHandler.Parse("{\"server\":\"fs\",\"resource\":\"test://doc\"}");
        Assert.Equal("test://doc", read.Resource);
        Assert.False(read.Resources);
        // Prompts are listed with prompts: true or filled by name with arguments.
        Assert.True(McpHandler.Parse("{\"server\":\"fs\",\"prompts\":true}").Prompts);
        var filled = McpHandler.Parse("{\"server\":\"fs\",\"prompt\":\"review\",\"arguments\":{\"code\":\"x\"}}");
        Assert.Equal("review", filled.Prompt);
        Assert.Equal("x", (string?)filled.Arguments["code"]);
        Assert.Null(McpHandler.Parse("{\"server\":\"fs\"}").Prompt);
        // authorize asks for the OAuth login of the server.
        Assert.True(McpHandler.Parse("{\"server\":\"fs\",\"authorize\":true}").Authorize);
        Assert.False(McpHandler.Parse("{\"server\":\"fs\"}").Authorize);
    }

    /// <summary>The list only reads the file (no review); a server start or a call is reviewed; invalid text is reviewed too.</summary>
    [Fact]
    public void OnlyTheListsSkipReview()
    {
        var handler = new McpHandler();
        Assert.False(handler.NeedsReview(new Step("mcp", "{\"list\":true}")));
        Assert.True(handler.NeedsReview(new Step("mcp", "{\"server\":\"filesystem\"}")));
        Assert.True(handler.NeedsReview(new Step("mcp", "{\"server\":\"filesystem\",\"tool\":\"read\"}")));
        Assert.True(handler.NeedsReview(new Step("mcp", "{\"server\":\"filesystem\",\"authorize\":true}")));
        Assert.True(handler.NeedsReview(new Step("mcp", "not json")));
    }

    /// <summary>Something other than a JSON object, or no server and no list, is refused with a message.</summary>
    [Fact]
    public void RefusesWhatItCannotRun()
    {
        Assert.Throws<InvalidDataException>(() => McpHandler.Parse("not json"));
        Assert.Throws<InvalidDataException>(() => McpHandler.Parse("[]"));
        Assert.Throws<InvalidDataException>(() => McpHandler.Parse("{}"));
        Assert.Throws<InvalidDataException>(() => McpHandler.Parse("{\"list\":false}"));
    }
}