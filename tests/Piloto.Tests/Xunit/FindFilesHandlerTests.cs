// find_files: a bounded walk of a folder tree.
using Piloto.Actions.Handlers;
using Xunit;
namespace Piloto.Tests;
/// <summary>The walk, the pattern filter and the parsing of FindFilesHandler.</summary>
public sealed class FindFilesHandlerTests
{
    /// <summary>Only matching files come back, relative to the root and sorted, from subfolders too.</summary>
    [Fact]
    public void FindsMatchingFilesRecursively()
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "piloto-find-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
        File.WriteAllText(System.IO.Path.Combine(root, "b.cs"), "");
        File.WriteAllText(System.IO.Path.Combine(root, "a.txt"), "");
        File.WriteAllText(System.IO.Path.Combine(root, "sub", "c.cs"), "");
        Assert.Equal(new[] { "b.cs", "sub\\c.cs" }, FindFilesHandler.Find(root, "*.cs"));
        Assert.Equal("No files found in " + root + ".", FindFilesHandler.Format(root, []));
    }

    /// <summary>The walk stops at the visited limit, even with no matches in the subfolders.</summary>
    [Fact]
    public void TheWalkIsBounded()
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "piloto-find-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
        File.WriteAllText(System.IO.Path.Combine(root, "a.txt"), "");
        File.WriteAllText(System.IO.Path.Combine(root, "sub", "b.txt"), "");
        Assert.Equal(new[] { "a.txt" }, FindFilesHandler.Find(root, "*", maxResults: 10, maxVisited: 1));
        Assert.Equal(new[] { "a.txt", "sub\\b.txt" }, FindFilesHandler.Find(root, "*", maxResults: 10, maxVisited: 10));
    }

    /// <summary>The JSON needs a full path; the pattern is a plain file name pattern.</summary>
    [Fact]
    public void ParsesOnlyAFullPathAndASimplePattern()
    {
        Assert.Equal(("C:\\temp", "*.cs"), FindFilesHandler.Parse("{\"path\":\"C:\\\\temp\",\"pattern\":\"*.cs\"}"));
        Assert.Equal(("C:\\temp", "*"), FindFilesHandler.Parse("{\"path\":\"C:\\\\temp\"}"));
        Assert.Throws<InvalidDataException>(() => FindFilesHandler.Parse("{\"path\":\"rel\"}"));
        Assert.Throws<InvalidDataException>(() => FindFilesHandler.Parse("{\"path\":\"C:\\\\temp\",\"pattern\":\"a/b\"}"));
    }
}