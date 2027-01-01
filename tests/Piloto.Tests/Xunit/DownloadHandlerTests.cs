// download: the JSON step and the saved file.
using System.Net;
using Piloto.Actions.Handlers;
using Xunit;
namespace Piloto.Tests;
/// <summary>The parsing and saving of DownloadHandler.</summary>
public sealed class DownloadHandlerTests
{
    static string TempDir()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "piloto-download-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>A full path and an http(s) URL come back; a relative path, another scheme or missing fields are refused.</summary>
    [Fact]
    public void ParsesOnlyACompleteJsonWithAFullPath()
    {
        var path = System.IO.Path.Combine(TempDir(), "a.bin");
        var (url, parsed) = DownloadHandler.Parse("{\"url\":\"https://example.com/a\",\"path\":\"{0}\"}".Replace("{0}", path.Replace("\\", "\\\\")));
        Assert.Equal("https://example.com/a", url.AbsoluteUri);
        Assert.Equal(path, parsed);
        Assert.Throws<InvalidDataException>(() => DownloadHandler.Parse("{\"url\":\"https://example.com\",\"path\":\"relativo.bin\"}"));
        Assert.Throws<InvalidDataException>(() => DownloadHandler.Parse("{\"url\":\"file:///C:/a\",\"path\":\"C:\\\\a.bin\"}"));
        Assert.Throws<InvalidDataException>(() => DownloadHandler.Parse("{\"path\":\"C:\\\\a.bin\"}"));
        Assert.Throws<InvalidDataException>(() => DownloadHandler.Parse("not json"));
    }

    /// <summary>The whole body is saved (the folder created, no .part left) and its size and media type come back.</summary>
    [Fact]
    public async Task SavesTheBodyAndCreatesTheFolder()
    {
        var old = FetchHandler.Send;
        try
        {
            byte[] body = [1, 2, 3, 4, 5];
            var content = new ByteArrayContent(body);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
            FetchHandler.Send = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
            var path = System.IO.Path.Combine(TempDir(), "missing", "a.bin");
            var (size, media) = await DownloadHandler.Save(new Uri("https://8.8.8.8/a.bin"), path,
                TestContext.Current.CancellationToken);
            Assert.Equal(5, size);
            Assert.Equal("image/png", media);
            Assert.Equal(body, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
            Assert.False(File.Exists(path + ".part"));
        }
        finally { FetchHandler.Send = old; }
    }

    /// <summary>A refused address writes nothing, neither the file nor a partial one.</summary>
    [Fact]
    public async Task AFailedDownloadLeavesNoFile()
    {
        var old = FetchHandler.Send;
        try
        {
            FetchHandler.Send = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
                { Content = new ByteArrayContent([1]) });
            var path = System.IO.Path.Combine(TempDir(), "a.bin");
            await Assert.ThrowsAsync<InvalidDataException>(() => DownloadHandler.Save(new Uri("https://8.8.8.8/a.bin"), path,
                TestContext.Current.CancellationToken));
            Assert.False(File.Exists(path));
            Assert.False(File.Exists(path + ".part"));
        }
        finally { FetchHandler.Send = old; }
    }
}