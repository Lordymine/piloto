using System.Text.Json;
using System.Text.Json.Serialization;

namespace Piloto.Actions;

/// <summary>A user-saved waiting turn. No screenshots, model thread, device inputs or executable actions.</summary>
internal sealed record InteractionArchive(int Version, Interaction[] Scenes, int Index, long Turn, long Score,
    bool Scored, string[] History, string? Request, float OffsetX, float OffsetY, Point[][]? Sketch, Size PadSize, MotionWorld.Snapshot? Physics = null, int? RemainingMs = null, Decks.Draw[]? Draws = null)
{
    internal const string Filter = "Partida do Piloto (*.pilotopartida)|*.pilotopartida";
    const int Limit = 1024 * 1024;
    static readonly JsonSerializerOptions Format = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    void Validate()
    {
        if (Version != 1 || Scenes is not { Length: >= 1 and <= 24 } || Index < 0 || Index >= Scenes.Length ||
            Turn is < 1 or > 1000000000 || Score < -(Turn - 1) * 1000 || Score > (Turn - 1) * 1000 ||
            !Scored && Score != 0 || History == null || History.Length != Math.Min(Turn - 1, 32) ||
            History.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 132 || s.Any(char.IsControl)) ||
            Request?.Length > 16000 || !(Math.Abs(OffsetX) <= 1 && Math.Abs(OffsetY) <= 1))
            throw new InvalidDataException("Partida inválida ou versão incompatível.");
        if (Scenes.Any(s => s == null) || Interaction.Panels(Scenes).Length != 1)
            throw new InvalidDataException("Cada partida salva contém um único painel.");
        Interaction.Parse("interact:" + JsonSerializer.Serialize(Scenes, Format));
        Decks.CheckSaved(Scenes, Draws);
        Physics?.Validate(Scenes[Index].motion);
        if (RemainingMs != null && (Scenes[Index].after is not { } deadline || RemainingMs < 0 || RemainingMs > deadline.ms))
            throw new InvalidDataException("Tempo restante inválido.");
        if (Sketch != null && (Sketch.Length > global::Piloto.Actions.Sketch.Limit ||
            !Scenes[Index].targets.Any(t => t.kind == "sketch") ||
            PadSize.Width is < 1 or > 100000 || PadSize.Height is < 1 or > 100000 ||
            Sketch.Any(path => path is not { Length: >= 1 and <= 512 } ||
                path.Any(p => !new Rectangle(Point.Empty, PadSize).Contains(p)))))
            throw new InvalidDataException("Traços inválidos na partida.");
    }

    internal static InteractionArchive Read(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length > Limit) throw new InvalidDataException("A partida ultrapassa 1 MB.");
        try
        {
            var saved = JsonSerializer.Deserialize<InteractionArchive>(file, Format)
                ?? throw new InvalidDataException("Partida vazia.");
            saved.Validate();
            return saved;
        }
        catch (JsonException e) { throw new InvalidDataException("Formato de partida inválido.", e); }
    }

    internal void Write(string path)
    {
        Validate();
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(this, Format);
        if (bytes.Length > Limit) throw new InvalidDataException("A partida ultrapassa 1 MB.");
        string temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetRandomFileName());
        using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            try { file.Write(bytes); file.Flush(true); }
            catch { file.Dispose(); File.Delete(temp); throw; }
        }
        try { File.Move(temp, path, true); }
        finally { File.Delete(temp); }
    }

    internal string Context() => JsonSerializer.Serialize(new { Request, Turn, Score, History, Index,
        scene = Scenes[Index], Physics, RemainingMs }, Format);
}
