using System.Numerics;

namespace Piloto.Actions;

/// <summary>Panel-local draws without replacement. Each of the at most 24 states occupies one bit.</summary>
internal sealed class Decks
{
    internal sealed record Draw(int Set, int Remaining, int Last);
    readonly Dictionary<int, Draw> draws = [];

    internal static void Validate(int[]? options, int? next, int count)
    {
        if (options == null) return;
        if (next != null || options.Length < 2 || options.Length > count ||
            options.Any(i => i < 0 || i >= count) || options.Distinct().Count() != options.Length)
            throw new InvalidDataException("Use deal instead of next with distinct state indices in this panel.");
    }

    static int Mask(int[] options) => options.Aggregate(0, (mask, index) => mask | (1 << index));

    internal int? Resolve(int? next, int[]? options)
    {
        // An explicit destination for a successful drop overrides the fallback draw.
        if (next != null || options == null) return next;
        int set = Mask(options);
        draws.TryGetValue(set, out var prior);
        int remaining = prior is { Remaining: > 0 } ? prior.Remaining : set;
        int eligible = prior == null ? remaining : remaining & ~(1 << prior.Last);
        int skip = Random.Shared.Next(BitOperations.PopCount((uint)eligible));
        while (skip-- > 0) eligible &= eligible - 1;
        int index = BitOperations.TrailingZeroCount((uint)eligible);
        draws[set] = new(set, remaining & ~(1 << index), index);
        return index;
    }

    internal void Clear() => draws.Clear();
    internal Draw[]? Save() => draws.Count == 0 ? null : draws.Values.ToArray();

    internal void Restore(Draw[]? saved)
    {
        Clear();
        foreach (var draw in saved ?? []) draws.Add(draw.Set, draw);
    }

    internal static void CheckSaved(Interaction[] scenes, Draw[]? saved)
    {
        if (saved == null) return;
        var allowed = new HashSet<int>();
        void Include(int[]? set)
        {
            if (set != null) allowed.Add(Mask(set));
        }
        foreach (var scene in scenes)
        {
            Include(scene.after?.deal);
            foreach (var target in scene.targets) Include(target.deal);
            foreach (var body in scene.motion?.bodies ?? []) Include(body.tap?.deal);
            foreach (var zone in scene.motion?.zones ?? []) Include(zone.deal);
        }
        foreach (var draw in saved)
            if (draw == null || !allowed.Remove(draw.Set) || draw.Last < 0 || draw.Last >= scenes.Length ||
                (draw.Set & (1 << draw.Last)) == 0 || (draw.Remaining & ~draw.Set) != 0 ||
                (draw.Remaining & (1 << draw.Last)) != 0)
                throw new InvalidDataException("Sorteio inválido na partida.");
    }
}
