// open_path: a full path of an existing file or folder, never a program or script.
using Piloto.Actions.Handlers;
using Xunit;
namespace Piloto.Tests;
/// <summary>The path rule of OpenPathHandler.</summary>
public sealed class OpenPathHandlerTests
{
    /// <summary>Only full paths are accepted; programs and scripts are refused whatever their case.</summary>
    [Theory]
    [InlineData("C:\\Windows\\win.ini", true)]
    [InlineData("C:\\Users", true)]
    [InlineData("C:\\a.PDF", true)]
    [InlineData("win.ini", false)]
    [InlineData(".\\a.txt", false)]
    [InlineData("C:\\a.exe", false)]
    [InlineData("C:\\a.PS1", false)]
    [InlineData("C:\\a.bat", false)]
    [InlineData("C:\\a.lnk", false)]
    [InlineData("", false)]
    public void OnlyFullPathsOfNonProgramsAreAccepted(string text, bool ok)
    {
        if (ok) Assert.Equal(System.IO.Path.GetFullPath(text), OpenPathHandler.Parse(text));
        else Assert.Throws<InvalidDataException>(() => OpenPathHandler.Parse(text));
    }
}