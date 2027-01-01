// read_file: reads a local text file (or a range of lines) and gives it back to the model.
using System.Text;
using System.Text.Json.Nodes;
namespace Piloto.Actions.Handlers;

/// <summary>
/// <c>read_file</c>: the text of a local file (full path in text), up to a size limit, or the entries of a folder.
/// A JSON object in text reads one range: {"path":"...","offset":10,"limit":50} (offset is the first line, 1-based).
/// Reviewed and not mutating: nothing on the desktop changes, but the file may be private. Binary files are refused instead of being sent as text.
/// </summary>
internal sealed class ReadFileHandler : StepHandler
{
    /// <summary>The most bytes read from the file and the most characters returned to the model.</summary>
    internal const int MaxBytes = 256 * 1024, MaxChars = 20000;
    /// <summary>The most lines one range may ask for.</summary>
    internal const int MaxLines = 2000;

    /// <inheritdoc/>
    internal override string Action => "read_file";
    /// <summary>The content goes to the model, and from there it could reach a web address: it waits for approval.</summary>
    internal override bool NeedsReview(Step step) => true;
    /// <summary>It does not depend on the screen.</summary>
    internal override bool ChecksFrame => false;
    /// <inheritdoc/>
    protected override bool RequiresText => true;
    /// <summary>No pointer or keyboard input: nothing to take over.</summary>
    internal override bool ChecksControlFirst => false;

    /// <inheritdoc/>
    protected override void ValidateBefore(StepInput input) => Parse(input.Text);

    /// <summary>The file, the first line (1-based) and how many lines (0 = to the end) a step asks for.</summary>
    internal readonly record struct Request(string Path, int Offset, int Limit);

    /// <summary>
    /// The request of the step: a plain full path, or a JSON object with path and optional offset/limit.
    /// Throws with the message to show when the path or the range is not usable.
    /// </summary>
    internal static Request Parse(string? text)
    {
        var raw = (text ?? "").Trim();
        if (!raw.StartsWith('{'))
        {
            if (!System.IO.Path.IsPathFullyQualified(raw))
                throw new InvalidDataException("read_file needs the full path of a file");
            return new(System.IO.Path.GetFullPath(raw), 1, 0);
        }
        JsonObject? json = null;
        try { json = JsonNode.Parse(raw) as JsonObject; } catch (System.Text.Json.JsonException) { }
        string? Field(string name) => json?[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        int? Number(string name) => json?[name] is JsonValue v && v.TryGetValue<double>(out var n)
            && double.IsFinite(n) && Math.Truncate(n) == n && n <= int.MaxValue ? (int)n : null;
        var path = Field("path");
        if (path == null || !System.IO.Path.IsPathFullyQualified(path))
            throw new InvalidDataException("read_file needs the full path of a file");
        var offset = Number("offset") ?? 1;
        var limit = Number("limit") ?? 0;
        if (offset < 1 || limit is < 0 or > MaxLines)
            throw new InvalidDataException("read_file reads lines from 1, at most " + MaxLines + " at a time");
        return new(System.IO.Path.GetFullPath(path), offset, limit);
    }

    /// <inheritdoc/>
    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        var request = Parse(step.text);
        if (Directory.Exists(request.Path)) { context.Append(List(request.Path)); return true; }
        if (!File.Exists(request.Path)) throw new InvalidDataException("File not found: " + request.Path);
        if (DocumentText.Handles(request.Path))
        {
            // The extracted text is then read like a text file, so a range works on a document too.
            await using var document = new MemoryStream(Encoding.UTF8.GetBytes(DocumentText.Read(request.Path)));
            context.Append(await Text(document, context.Token, request.Offset, request.Limit));
            return true;
        }
        await using var stream = File.OpenRead(request.Path);
        context.Append(await Text(stream, context.Token, request.Offset, request.Limit));
        return true;
    }

    /// <summary>The entries of a folder, one per line ([folder] before a folder), sorted, at most 300.</summary>
    internal static string List(string path)
    {
        var lines = new DirectoryInfo(path).EnumerateFileSystemInfos()
            .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).Take(300)
            .Select(e => (e is DirectoryInfo ? "[folder] " : "") + e.Name).ToArray();
        return lines.Length == 0 ? "(empty folder)" : string.Join("\n", lines);
    }

    /// <summary>
    /// At most <see cref="MaxBytes"/> of the stream as text (UTF-8, or UTF-16 when its BOM says so; the BOM is dropped
    /// and at most <see cref="MaxChars"/> characters come back, with an ellipsis when cut); a NUL byte in UTF-8 means it
    /// is not a text file. With a range, only those lines (offset is 1-based, limit 0 means to the end) and a note saying
    /// which lines were shown.
    /// </summary>
    internal static async Task<string> Text(Stream stream, CancellationToken ct, int offset = 1, int limit = 0)
    {
        // A range is read line by line, so it also works past the full-read limit of a big file.
        if (offset > 1 || limit > 0) return await Lines(stream, offset, limit, ct);
        var buffer = new byte[MaxBytes];
        int read = 0, n;
        while (read < buffer.Length && (n = await stream.ReadAsync(buffer.AsMemory(read), ct)) > 0) read += n;
        ReadOnlySpan<byte> bytes = buffer.AsSpan(0, read);
        var encoding = EncodingOf(ref bytes);
        // A NUL byte only means binary in UTF-8: UTF-16 text is full of them.
        if (encoding is UTF8Encoding && bytes.IndexOf((byte)0) >= 0) throw new InvalidDataException("Not a text file");
        return Cut(encoding.GetString(bytes));
    }

    // The encoding the BOM declares (UTF-8, UTF-16 LE or BE), with the BOM removed from the bytes; UTF-8 without one.
    internal static Encoding EncodingOf(ref ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) { bytes = bytes[2..]; return Encoding.Unicode; }
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) { bytes = bytes[2..]; return Encoding.BigEndianUnicode; }
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) bytes = bytes[3..];
        return new UTF8Encoding(false);
    }

    // The requested lines, streamed (the first block still decides whether it is text).
    static async Task<string> Lines(Stream stream, int offset, int limit, CancellationToken ct)
    {
        var head = new byte[8192];
        int headRead = 0, n;
        while (headRead < head.Length && (n = await stream.ReadAsync(head.AsMemory(headRead), ct)) > 0) headRead += n;
        // A UTF-16 BOM means the NUL bytes are part of the text (the StreamReader below reads it).
        bool utf16 = headRead >= 2 && (head[0] == 0xFF && head[1] == 0xFE || head[0] == 0xFE && head[1] == 0xFF);
        if (!utf16 && head.AsSpan(0, headRead).IndexOf((byte)0) >= 0) throw new InvalidDataException("Not a text file");
        // Files and memory streams can be rewound; anything else has no range support.
        if (!stream.CanSeek) throw new InvalidDataException("This text cannot be read by lines");
        stream.Position = 0;
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true, 4096,
            leaveOpen: true);
        var result = new System.Text.StringBuilder();
        int line = 0, taken = 0;
        bool more = false;
        while (await reader.ReadLineAsync(ct) is string text)
        {
            line++;
            if (line < offset) continue;
            if (limit > 0 && taken == limit) { more = true; break; }
            if (result.Length + text.Length + 2 > MaxChars) { more = true; break; }
            taken++;
            if (taken > 1) result.Append('\n');
            result.Append(text);
        }
        if (taken == 0) return "(the file has " + line + " lines)";
        return result.Append(more ? "\n… (lines " + offset + "–" + (offset + taken - 1) + ")" : "").ToString();
    }

    static string Cut(string text) => text.Length > MaxChars ? text[..MaxChars] + "…" : text;
}