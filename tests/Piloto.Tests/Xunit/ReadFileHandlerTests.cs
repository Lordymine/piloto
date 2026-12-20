// read_file: the text of a local file, bounded, with binary content refused.
using System.Text;
using Piloto.Actions.Handlers;
using Xunit;
namespace Piloto.Tests;
/// <summary>The decoding and limits of ReadFileHandler.</summary>
public sealed class ReadFileHandlerTests
{
    /// <summary>UTF-8 is decoded and a BOM is not part of the text.</summary>
    [Fact]
    public async Task ReadsUtf8AndDropsTheBom()
    {
        var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("olá")).ToArray();
        Assert.Equal("olá", await ReadFileHandler.Text(new MemoryStream(bytes), CancellationToken.None));
    }

    /// <summary>UTF-16 text (a BOM and NUL bytes) is read as text, whole or by lines.</summary>
    [Fact]
    public async Task ReadsUtf16WithItsBom()
    {
        var bytes = new byte[] { 0xFF, 0xFE }.Concat(Encoding.Unicode.GetBytes("olá\nmundo")).ToArray();
        Assert.Equal("olá\nmundo", await ReadFileHandler.Text(new MemoryStream(bytes), TestContext.Current.CancellationToken));
        Assert.Equal("mundo", await ReadFileHandler.Text(new MemoryStream(bytes), TestContext.Current.CancellationToken, 2, 1));
        var bigEndian = new byte[] { 0xFE, 0xFF }.Concat(Encoding.BigEndianUnicode.GetBytes("olá")).ToArray();
        Assert.Equal("olá", await ReadFileHandler.Text(new MemoryStream(bigEndian), TestContext.Current.CancellationToken));
    }

    /// <summary>A folder lists its entries sorted, with folders marked.</summary>
    [Fact]
    public void ListsAFolderSortedWithFoldersMarked()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "piloto-list-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(System.IO.Path.Combine(dir, "sub"));
        File.WriteAllText(System.IO.Path.Combine(dir, "b.txt"), "x");
        File.WriteAllText(System.IO.Path.Combine(dir, "a.txt"), "x");
        Assert.Equal(new[] { "a.txt", "b.txt", "[folder] sub" }, ReadFileHandler.List(dir).Split('\n'));
    }

    /// <summary>A range returns only its lines and says which ones were shown.</summary>
    [Fact]
    public async Task ReadsOnlyTheAskedRange()
    {
        var body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("um\ndois\ntrês\nquatro"));
        Assert.Equal("dois\ntrês\n… (lines 2–3)", await ReadFileHandler.Text(body, TestContext.Current.CancellationToken, 2, 2));
        Assert.Equal("(the file has 4 lines)",
            await ReadFileHandler.Text(new MemoryStream(System.Text.Encoding.UTF8.GetBytes("a\nb\nc\nd")),
                TestContext.Current.CancellationToken, 9));
    }

    /// <summary>A range reads past the full-read byte limit, line by line.</summary>
    [Fact]
    public async Task ARangeReadsPastTheByteLimit()
    {
        // More than MaxBytes of lines, so a full read would cut them.
        var line = new string('x', 99) + "\n";
        var count = ReadFileHandler.MaxBytes / line.Length + 100;
        var big = new MemoryStream(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(line, count))));
        var read = await ReadFileHandler.Text(big, TestContext.Current.CancellationToken, count - 1, 2);
        Assert.Equal(new string('x', 99) + "\n" + new string('x', 99), read);
    }

    /// <summary>Plain paths still work, and a JSON range needs a full path and sane numbers.</summary>
    [Fact]
    public void ParsesPlainPathsAndRanges()
    {
        var plain = ReadFileHandler.Parse("C:\\temp\\a.txt");
        Assert.Equal(("C:\\temp\\a.txt", 1, 0), (plain.Path, plain.Offset, plain.Limit));
        var range = ReadFileHandler.Parse("{\"path\":\"C:\\\\temp\\\\a.txt\",\"offset\":5,\"limit\":10}");
        Assert.Equal(("C:\\temp\\a.txt", 5, 10), (range.Path, range.Offset, range.Limit));
        Assert.Throws<InvalidDataException>(() => ReadFileHandler.Parse("{\"path\":\"rel.txt\"}"));
        Assert.Throws<InvalidDataException>(() => ReadFileHandler.Parse("{\"path\":\"C:\\\\a.txt\",\"offset\":0}"));
        Assert.Throws<InvalidDataException>(() => ReadFileHandler.Parse("{\"path\":\"C:\\\\a.txt\",\"limit\":99999}"));
    }

    /// <summary>A NUL byte means binary, never a text answer.</summary>
    [Fact]
    public async Task RefusesBinary()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            ReadFileHandler.Text(new MemoryStream(new byte[] { 65, 0, 66 }), CancellationToken.None));
    }

    /// <summary>Long files are cut at the limit and marked with an ellipsis.</summary>
    [Fact]
    public async Task CutsLongText()
    {
        var text = new string('a', ReadFileHandler.MaxChars + 10);
        var read = await ReadFileHandler.Text(new MemoryStream(Encoding.UTF8.GetBytes(text)), CancellationToken.None);
        Assert.Equal(ReadFileHandler.MaxChars + 1, read.Length);
        Assert.EndsWith("…", read);
    }
}