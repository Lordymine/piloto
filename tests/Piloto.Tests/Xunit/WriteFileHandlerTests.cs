// write_file: the JSON step, the path rules and the atomic write.
using Piloto.Actions.Handlers;
using Xunit;
namespace Piloto.Tests;
/// <summary>The parsing and saving of WriteFileHandler.</summary>
public sealed class WriteFileHandlerTests
{
    static string TempDir()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "piloto-write-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>A full path and its content come back; a relative path or missing fields are refused.</summary>
    [Fact]
    public void ParsesOnlyACompleteJsonWithAFullPath()
    {
        var path = System.IO.Path.Combine(TempDir(), "a.txt");
        var (parsed, content) = WriteFileHandler.Parse("{\"path\":\"{0}\",\"content\":\"olá\"}".Replace("{0}", path.Replace("\\", "\\\\")));
        Assert.Equal(path, parsed);
        Assert.Equal("olá", content);
        Assert.Throws<InvalidDataException>(() => WriteFileHandler.Parse("{\"path\":\"relativo.txt\",\"content\":\"x\"}"));
        Assert.Throws<InvalidDataException>(() => WriteFileHandler.Parse("{\"path\":\"C:\\\\a.txt\"}"));
        Assert.Throws<InvalidDataException>(() => WriteFileHandler.Parse("not json"));
    }

    /// <summary>The file is created and then replaced; a missing folder is created.</summary>
    [Fact]
    public async Task WritesAtomicallyAndCreatesTheFolder()
    {
        var dir = TempDir();
        var path = System.IO.Path.Combine(dir, "a.txt");
        await WriteFileHandler.Save(path, "um", TestContext.Current.CancellationToken);
        await WriteFileHandler.Save(path, "dois", TestContext.Current.CancellationToken);
        Assert.Equal("dois", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
        var nested = System.IO.Path.Combine(dir, "missing", "b.txt");
        await WriteFileHandler.Save(nested, "x", TestContext.Current.CancellationToken);
        Assert.Equal("x", await File.ReadAllTextAsync(nested, TestContext.Current.CancellationToken));
    }
}