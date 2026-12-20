// edit_file: one exact replacement in a text file.
using Piloto.Actions.Handlers;
using Xunit;
namespace Piloto.Tests;
/// <summary>The parsing and replacement of EditFileHandler.</summary>
public sealed class EditFileHandlerTests
{
    /// <summary>Exactly one occurrence is replaced; none or several are refused.</summary>
    [Fact]
    public void ReplacesOnlyASingleOccurrence()
    {
        Assert.Equal("x b y", EditFileHandler.Replace("x a y", "a", "b"));
        Assert.Throws<InvalidDataException>(() => EditFileHandler.Replace("a a", "a", "b"));
        Assert.Throws<InvalidDataException>(() => EditFileHandler.Replace("x", "a", "b"));
    }

    /// <summary>UTF-8 (with or without BOM) is decoded; UTF-16 is refused, never edited as if it were UTF-8.</summary>
    [Fact]
    public void DecodesUtf8Only()
    {
        Assert.Equal(("olá", false), EditFileHandler.Decode(System.Text.Encoding.UTF8.GetBytes("olá")));
        Assert.Equal(("olá", true), EditFileHandler.Decode([0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes("olá")]));
        Assert.Throws<InvalidDataException>(() => EditFileHandler.Decode([0xFF, 0xFE, 0x61, 0x00]));
    }

    /// <summary>The JSON needs a full path and a non-empty old text.</summary>
    [Fact]
    public void ParsesOnlyCompleteJsonWithAFullPath()
    {
        var (path, oldText, newText) = EditFileHandler.Parse("{\"path\":\"C:\\\\a.txt\",\"old\":\"a\",\"new\":\"b\"}");
        Assert.Equal("C:\\a.txt", path);
        Assert.Equal("a", oldText);
        Assert.Equal("b", newText);
        Assert.Throws<InvalidDataException>(() => EditFileHandler.Parse("{\"path\":\"rel.txt\",\"old\":\"a\",\"new\":\"b\"}"));
        Assert.Throws<InvalidDataException>(() => EditFileHandler.Parse("{\"path\":\"C:\\\\a.txt\",\"old\":\"\",\"new\":\"b\"}"));
        Assert.Throws<InvalidDataException>(() => EditFileHandler.Parse("not json"));
    }
}