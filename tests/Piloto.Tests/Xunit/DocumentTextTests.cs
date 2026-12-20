// Office documents read as text: Word paragraphs, PowerPoint slides in order and Excel rows with columns.
using System.IO.Compression;
using System.Text;
using Piloto.Actions.Handlers;
using Xunit;
namespace Piloto.Tests;
/// <summary>The text extraction of DocumentText.</summary>
public sealed class DocumentTextTests
{
    // A document (a zip) with the given parts, in a fresh temporary folder.
    static string Temp(string name, params (string Entry, string Xml)[] parts)
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "piloto-doc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = System.IO.Path.Combine(dir, name);
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            foreach (var (entry, xml) in parts)
            {
                using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
                writer.Write(xml);
            }
        }
        return path;
    }

    /// <summary>Only the three document extensions are handled.</summary>
    [Fact]
    public void HandlesOnlyTheDocumentExtensions()
    {
        Assert.True(DocumentText.Handles("C:\\a\\b.docx"));
        Assert.True(DocumentText.Handles("C:\\a\\b.PPTX"));
        Assert.True(DocumentText.Handles("C:\\a\\b.xlsx"));
        Assert.False(DocumentText.Handles("C:\\a\\b.pdf"));
        Assert.False(DocumentText.Handles("C:\\a\\b.txt"));
    }

    /// <summary>Word paragraphs become lines, a tab stays a tab and entities are decoded.</summary>
    [Fact]
    public void ReadsWordParagraphs()
    {
        var path = Temp("a.docx", ("word/document.xml",
            "<w:document><w:body><w:p><w:r><w:t>Olá</w:t></w:r><w:r><w:tab/><w:t>mundo</w:t></w:r></w:p>" +
            "<w:p><w:r><w:t>Segunda &amp; linha</w:t></w:r></w:p></w:body></w:document>"));
        var text = DocumentText.Read(path);
        Assert.Contains("Olá\tmundo", text);
        Assert.Contains("Segunda & linha", text);
        Assert.Equal(2, text.Split('\n').Length);
    }

    /// <summary>Slides are read in their number order, whatever the zip order, each one marked.</summary>
    [Fact]
    public void ReadsPresentationSlidesInOrder()
    {
        var path = Temp("a.pptx",
            ("ppt/slides/slide2.xml", "<p:sld><a:p><a:r><a:t>Segundo</a:t></a:r></a:p></p:sld>"),
            ("ppt/slides/slide1.xml", "<p:sld><a:p><a:r><a:t>Primeiro</a:t></a:r></a:p></p:sld>"));
        var text = DocumentText.Read(path);
        Assert.True(text.IndexOf("Primeiro", StringComparison.Ordinal) < text.IndexOf("Segundo", StringComparison.Ordinal), text);
        Assert.Contains("Slide 1", text);
        Assert.Contains("Slide 2", text);
    }

    /// <summary>Excel cells resolve the shared strings and keep the column gaps.</summary>
    [Fact]
    public void ReadsSpreadsheetRows()
    {
        var path = Temp("a.xlsx",
            ("xl/sharedStrings.xml", "<sst><si><t>Nome</t></si><si><t>Ana</t></si></sst>"),
            ("xl/worksheets/sheet1.xml", "<worksheet><sheetData>" +
                "<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"C1\"><v>42</v></c></row>" +
                "<row r=\"2\"><c r=\"A2\" t=\"s\"><v>1</v></c></row>" +
                "</sheetData></worksheet>"));
        var text = DocumentText.Read(path);
        Assert.Contains("Nome\t\t42", text);
        Assert.Contains("Ana", text);
    }

    /// <summary>The extracted text can be read by a line range, like any text file (read_file does that).</summary>
    [Fact]
    public async Task ARangeWorksOnExtractedText()
    {
        var path = Temp("a.docx", ("word/document.xml",
            "<w:document><w:body><w:p><w:r><w:t>Primeira</w:t></w:r></w:p>" +
            "<w:p><w:r><w:t>Segunda</w:t></w:r></w:p><w:p><w:r><w:t>Terceira</w:t></w:r></w:p></w:body></w:document>"));
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(DocumentText.Read(path)));
        // The same note a text file gets when the range stops before the end.
        Assert.Equal("Segunda\n… (lines 2–2)",
            await ReadFileHandler.Text(stream, TestContext.Current.CancellationToken, offset: 2, limit: 1));
    }

    /// <summary>A file that is not a document is refused with a clear message.</summary>
    [Fact]
    public void RefusesWhatIsNotADocument()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "piloto-doc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = System.IO.Path.Combine(dir, "a.docx");
        File.WriteAllText(path, "isto não é um zip");
        Assert.Throws<InvalidDataException>(() => DocumentText.Read(path));
    }
}