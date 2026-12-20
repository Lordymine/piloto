using System.Text.Json;
using System.Text.Json.Serialization;

namespace Piloto.Actions;

/// <summary>Only inert, validated geometry is persisted. Desktop pixels and interaction commands are never stored.</summary>
internal sealed record InkArchive(int Version, string Title, float OffsetX, float OffsetY, InkMark[] Marks,
    int? CanvasWidth = null, int? CanvasHeight = null)
{
    internal const string Filter = "Quadro do Piloto (*.pilotoquadro)|*.pilotoquadro";
    const int MaxBytes = 4 * 1024 * 1024;
    static readonly JsonSerializerOptions Format = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    void Validate()
    {
        var ids = new HashSet<string>();
        if (Version != 1 || string.IsNullOrWhiteSpace(Title) || Title.Length > 255 || Title.Any(char.IsControl) ||
            !float.IsFinite(OffsetX) || !float.IsFinite(OffsetY) || Math.Abs(OffsetX) > 1 || Math.Abs(OffsetY) > 1 ||
            CanvasWidth.HasValue != CanvasHeight.HasValue ||
            CanvasWidth is < 1 or > 65536 || CanvasHeight is < 1 or > 65536 ||
            Marks is not { Length: >= 1 and <= 128 } ||
            Marks.Any(m => m == null || !m.Valid() || m.action == "erase" || m.id != null && !ids.Add(m.id) ||
                m.action != "polyline" && m.points != null || m.action is not ("label" or "text") && m.text != null) ||
            Marks.Sum(m => m.text?.Length ?? 0) > 16000)
            throw new InvalidDataException("Quadro inválido ou versão incompatível.");
    }

    internal List<InkMark> ForCanvas(Size canvas)
    {
        if (CanvasWidth is not int width || CanvasHeight is not int height || canvas == new Size(width, height))
            return [.. Marks];
        float scale = Math.Min((float)canvas.Width / width, (float)canvas.Height / height);
        var next = Marks.Select(m => m with
        {
            size = Math.Clamp(m.size * scale, 10, 120),
            width = Math.Clamp(m.width * scale, 1, 25),
            radius = Math.Clamp(m.radius * scale, 0, 200)
        }).ToList();
        ButtonLabels.Reflow(new Size(width, height), Marks, canvas, next, i => i);
        return next;
    }

    internal static InkArchive Read(string file)
    {
        var archive = ReadData<InkArchive>(file);
        archive.Validate();
        return archive;
    }

    static T ReadData<T>(string file) where T : class
    {
        using var stream = File.OpenRead(file);
        if (stream.Length > MaxBytes) throw new InvalidDataException("O quadro ultrapassa 4 MB.");
        try
        {
            return JsonSerializer.Deserialize<T>(stream, Format)
                ?? throw new InvalidDataException("Quadro vazio.");
        }
        catch (JsonException e) { throw new InvalidDataException("Formato de quadro inválido.", e); }
    }

    internal void Write(string file)
    {
        Validate();
        WriteData(file, this);
    }

    static void ValidateSession(InkArchive[] entries)
    {
        if (entries.Length > 8 || entries.Any(a => a == null))
            throw new InvalidDataException("Sessão de desenhos inválida.");
        foreach (var archive in entries) archive.Validate();
    }

    internal static InkArchive[] ReadSession(string file)
    {
        var entries = ReadData<InkArchive[]>(file);
        ValidateSession(entries);
        return entries;
    }

    internal static void WriteSession(string file, InkArchive[] entries)
    {
        ValidateSession(entries);
        WriteData(file, entries);
    }

    static void WriteData<T>(string file, T data)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data, Format);
        if (bytes.Length > MaxBytes) throw new InvalidDataException("O quadro ultrapassa 4 MB.");
        string temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, Path.GetRandomFileName());
        using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            try { stream.Write(bytes); stream.Flush(true); }
            catch { stream.Dispose(); File.Delete(temp); throw; }
        }
        try { File.Move(temp, file, true); }
        finally { File.Delete(temp); }
    }
}
