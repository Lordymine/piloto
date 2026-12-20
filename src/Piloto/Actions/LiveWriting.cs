namespace Piloto.Actions;

/// <summary>One text-only overlay per request. Only the latest pending snapshot is needed if the pen falls behind.</summary>
internal sealed class LiveWriting(Func<string, Task> paint, Action discard) : LiveInk(discard)
{
    protected override Task Paint(string text) => paint(text);

    internal override void Update(string text, bool final = false)
    {
        if (stopped) return;
        if (final && string.IsNullOrWhiteSpace(text)) { Cancel(); return; }
        if (text.Length > 1200)
        {
            int end = char.IsHighSurrogate(text[1199]) ? 1199 : 1200;
            text = text[..end] + "…";
        }
        else if (!final)
        {
            // Keep a partial final word until the next boundary to avoid needless line reflow.
            int end = text.LastIndexOfAny([' ', '\n', '\r', '\t']);
            if (end < 0) return;
            text = text[..end];
        }
        Publish(text.Trim());
    }
}

/// <summary>One outstanding render and at most one waiting snapshot on the UI thread.</summary>
internal abstract class LiveInk(Action discard)
{
    string shown = "", requested = "";
    Task? worker;
    protected bool stopped;
    internal bool Stopped => stopped;
    internal event Action? Finished;

    protected abstract Task Paint(string snapshot);
    internal abstract void Update(string text, bool final = false);

    protected void Publish(string text)
    {
        requested = text;
        if (requested.Length > 0 && worker is not { IsCompleted: false } && worker?.IsFaulted != true)
            worker = Drain();
    }

    async Task Drain()
    {
        try
        {
            while (!stopped && requested.Length != 0 && requested != shown)
            {
                shown = requested;
                await Paint(shown);
            }
        }
        catch (OperationCanceledException) { Cancel(); }
        catch { Cancel(); throw; }
    }

    internal async Task Finish(string text)
    {
        try { Update(text, final: true); }
        catch { Cancel(); throw; }
        if (worker != null) await worker;
        if (!stopped) Finished?.Invoke();
    }

    internal void Cancel()
    {
        if (stopped) return;
        stopped = true;
        discard();
    }
}
