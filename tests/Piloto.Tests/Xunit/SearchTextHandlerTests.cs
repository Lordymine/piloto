// search_text: matching lines of a folder tree, bounded.
using Piloto.Actions.Handlers;
using Xunit;
namespace Piloto.Tests;
/// <summary>The walk, the line matches and the parsing of SearchTextHandler.</summary>
public sealed class SearchTextHandlerTests
{
    /// <summary>Matches come as relative path:line: text, ignoring case, from subfolders too.</summary>
    [Fact]
    public async Task FindsMatchingLinesRecursively()
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "piloto-search-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
        File.WriteAllText(System.IO.Path.Combine(root, "a.cs"), "primeira\n// todo: arrumar\nterceira");
        File.WriteAllText(System.IO.Path.Combine(root, "sub", "b.cs"), "nada\nTODO aqui");
        File.WriteAllText(System.IO.Path.Combine(root, "c.txt"), "TODO ignorado");
        var found = await SearchTextHandler.Search(root, "todo", "*.cs", TestContext.Current.CancellationToken);
        Assert.Equal(new[] { "a.cs:2: // todo: arrumar", "sub\\b.cs:2: TODO aqui" }, found);
    }

    /// <summary>The JSON needs a full path and a query; the pattern is a plain file name pattern.</summary>
    [Fact]
    public void ParsesOnlyAFullPathAndAQuery()
    {
        Assert.Equal(("C:\\temp", "TODO", "*.cs"),
            SearchTextHandler.Parse("{\"path\":\"C:\\\\temp\",\"query\":\"TODO\",\"pattern\":\"*.cs\"}"));
        Assert.Throws<InvalidDataException>(() => SearchTextHandler.Parse("{\"path\":\"rel\",\"query\":\"x\"}"));
        Assert.Throws<InvalidDataException>(() => SearchTextHandler.Parse("{\"path\":\"C:\\\\temp\"}"));
        Assert.Throws<InvalidDataException>(() => SearchTextHandler.Parse("not json"));
    }
}