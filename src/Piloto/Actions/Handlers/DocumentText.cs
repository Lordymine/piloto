// The text inside Word, PowerPoint and Excel documents (Office Open XML: a zip of XML parts).
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
namespace Piloto.Actions.Handlers;

/// <summary>
/// Reads the text of .docx, .pptx and .xlsx files for <c>read_file</c>: paragraphs as lines, table cells separated by
/// tabs and slides/sheets marked, so the model gets something it can quote. Only the text is kept (no styles, images
/// or formulas), and the result is cut at the same limit as a text file.
/// </summary>
internal static class DocumentText
{
    /// <summary>The most bytes read from one XML part (a long document is still cut at the text limit).</summary>
    internal const int MaxPart = 16 * 1024 * 1024;

    /// <summary>Whether the file is a document this reads (by extension).</summary>
    internal static bool Handles(string path) => Kind(path) != null;

    static string? Kind(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".docx" => "word",
        ".pptx" => "slides",
        ".xlsx" => "sheets",
        _ => null,
    };

    /// <summary>The document's text, cut at <see cref="ReadFileHandler.MaxChars"/>; a file that is not a valid document is refused.</summary>
    internal static string Read(string path)
    {
        ZipArchive zip;
        try { zip = ZipFile.OpenRead(path); }
        catch (InvalidDataException) { throw new InvalidDataException("Not a readable document: " + path); }
        using (zip)
        {
            var text = Kind(path) switch { "word" => Word(zip), "slides" => Slides(zip), _ => Sheets(zip) };
            return text.Length > ReadFileHandler.MaxChars ? text[..ReadFileHandler.MaxChars] + "…" : text;
        }
    }

    // One XML part as text (a document entry is small; a missing or huge one is refused).
    static string Part(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name) ?? throw new InvalidDataException("Not a readable document: missing " + name);
        if (entry.Length > MaxPart) throw new InvalidDataException("The document is too large");
        using var stream = entry.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    // Tags removed and entities decoded; the caller turns the kept markers into line breaks first.
    static string Plain(string xml) => WebUtility.HtmlDecode(Regex.Replace(xml, "<[^>]+>", ""));

    // Empty lines collapsed, trailing spaces removed.
    static string Tidy(string text) => Regex.Replace(
        string.Join("\n", text.Replace("\r", "").Split('\n').Select(l => l.TrimEnd())), "\n{3,}", "\n\n").Trim();

    static string Word(ZipArchive zip)
    {
        var xml = Part(zip, "word/document.xml");
        xml = Regex.Replace(xml, @"<w:(tab|ptab)\b[^>]*/>", "\t");
        xml = Regex.Replace(xml, @"<w:(br|cr)\b[^>]*/>", "\n");
        xml = xml.Replace("</w:p>", "\n", StringComparison.Ordinal).Replace("</w:tc>", "\t", StringComparison.Ordinal)
            .Replace("</w:tr>", "\n", StringComparison.Ordinal);
        return Tidy(Plain(xml));
    }

    static string Slides(ZipArchive zip)
    {
        var slides = zip.Entries.Select(e => e.FullName)
            .Where(n => Regex.IsMatch(n, @"^ppt/slides/slide\d+\.xml$"))
            .OrderBy(n => int.Parse(Regex.Match(n, @"\d+").Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var text = new StringBuilder();
        for (int i = 0; i < slides.Length; i++)
        {
            var xml = Part(zip, slides[i]);
            xml = Regex.Replace(xml, @"<a:br\b[^>]*/>", "\n").Replace("</a:p>", "\n", StringComparison.Ordinal);
            text.Append("Slide ").Append(i + 1).Append('\n').Append(Tidy(Plain(xml))).Append("\n\n");
        }
        return text.Length == 0 ? "(the presentation has no slides)" : Tidy(text.ToString());
    }

    static string Sheets(ZipArchive zip)
    {
        var shared = zip.GetEntry("xl/sharedStrings.xml") is { } strings
            ? Regex.Matches(Part(zip, "xl/sharedStrings.xml"), @"<si>(.*?)</si>", RegexOptions.Singleline)
                .Select(m => Plain(Regex.Replace(m.Groups[1].Value, @"<rPh\b.*?</rPh>", "", RegexOptions.Singleline))).ToArray()
            : [];
        var sheets = zip.Entries.Select(e => e.FullName).Where(n => Regex.IsMatch(n, @"^xl/worksheets/sheet\d+\.xml$"))
            .OrderBy(n => int.Parse(Regex.Match(n, @"\d+").Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var text = new StringBuilder();
        for (int i = 0; i < sheets.Length; i++)
        {
            text.Append("Sheet ").Append(i + 1).Append('\n');
            foreach (Match row in Regex.Matches(Part(zip, sheets[i]), @"<row\b[^>]*>(.*?)</row>", RegexOptions.Singleline))
            {
                var cells = new List<string>();
                foreach (Match cell in Regex.Matches(row.Groups[1].Value, @"<c\b([^>]*)>(.*?)</c>", RegexOptions.Singleline))
                {
                    var attributes = cell.Groups[1].Value;
                    var column = Regex.Match(attributes, @"r=""([A-Z]+)\d+""") is { Success: true } at ? Column(at.Groups[1].Value) : cells.Count;
                    while (cells.Count < column) cells.Add("");
                    var body = cell.Groups[2].Value;
                    var value = Regex.Match(body, @"<v>(.*?)</v>", RegexOptions.Singleline) is { Success: true } v
                        ? WebUtility.HtmlDecode(v.Groups[1].Value)
                        : Regex.Match(body, @"<t[^>]*>(.*?)</t>", RegexOptions.Singleline) is { Success: true } t
                            ? WebUtility.HtmlDecode(t.Groups[1].Value) : "";
                    if (attributes.Contains("t=\"s\"", StringComparison.Ordinal)
                        && int.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var index)
                        && index >= 0 && index < shared.Length) value = shared[index];
                    cells.Add(value.Replace('\n', ' ').Replace('\r', ' '));
                }
                var line = string.Join("\t", cells).TrimEnd();
                if (line.Length > 0) text.Append(line).Append('\n');
            }
            text.Append('\n');
        }
        return text.Length == 0 ? "(the workbook has no sheets)" : Tidy(text.ToString());
    }

    // A column reference (A, B, … AA) as a 0-based index.
    static int Column(string name)
    {
        int value = 0;
        foreach (var c in name) value = value * 26 + (c - 'A' + 1);
        return value - 1;
    }
}