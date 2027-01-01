using System.Globalization;

namespace Piloto.Actions;

/// <summary>One round across local transitions and scenes generated after each gesture.</summary>
internal sealed class InteractionProgress
{
    readonly Queue<string> history = new();
    internal string[] History => history.ToArray();
    internal long Turn { get; private set; } = 1;
    internal long Score { get; private set; }
    internal bool Scored { get; private set; }

    internal static InteractionProgress Restore(InteractionArchive saved)
    {
        var progress = new InteractionProgress { Turn = saved.Turn, Score = saved.Score, Scored = saved.Scored };
        foreach (var item in saved.History) progress.history.Enqueue(item);
        return progress;
    }

    internal void Observe(Interaction[] states) =>
        Scored |= states.Any(s => s.after is { points: not 0 } || s.targets.Any(t => t.points != 0) ||
            s.motion?.bodies.Any(b => b.tap is { points: not 0 }) == true ||
            s.motion?.zones?.Any(z => z.points != 0) == true ||
            s.marks.Any(m => m.text?.Contains("{score}", StringComparison.Ordinal) == true));

    internal void Record(string gesture, int points)
    {
        Scored |= points != 0;
        Score += points;
        Turn++;
        if (history.Count == 32) history.Dequeue();
        history.Enqueue(gesture);
    }

    internal string Format(string template, bool justPlayed = false) => template
        .Replace("{score}", Score.ToString(CultureInfo.InvariantCulture))
        .Replace("{turn}", (justPlayed ? Turn - 1 : Turn).ToString(CultureInfo.InvariantCulture));

    internal InkMark[] Format(InkMark[] marks, int? seconds = null) => marks.Select(m =>
        m.text == null ? m : m with { text = seconds is int n ? Format(m.text).Replace("{seconds}", n.ToString(CultureInfo.InvariantCulture)) : Format(m.text) }).ToArray();
}
