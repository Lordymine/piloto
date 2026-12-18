// The installed app updates from the Piloto releases through Velopack, with its update dialogs.
using Piloto.Infrastructure;
using Xunit;
namespace Piloto.Tests;
/// <summary>
/// The update cycle of the installed app (<see cref="PilotoUpdates"/>) with a fake feed in place of Velopack,
/// and the paths of the app running from the repository (<see cref="Installation"/>).
/// </summary>
public sealed class PilotoUpdatesTests
{
    sealed class FakeFeed(string? newer) : IReleaseFeed
    {
        internal readonly List<string> Events = [];
        internal bool Fail;
        public string Current => "0.0.1-alpha";
        public Task<string?> Find()
        {
            Events.Add("find");
            return Fail ? throw new HttpRequestException("offline") : Task.FromResult(newer);
        }
        public Task Download(Action<int> progress)
        {
            Events.Add("download");
            progress(42); progress(140);
            return Task.CompletedTask;
        }
        public void ApplyAndRestart() => Events.Add("apply");
    }

    static (PilotoUpdates Updates, FakeFeed Feed, List<string> Shown) Fixture(string? newer, Queue<int> answers, bool busy = false,
        List<string>? progress = null, List<string>? opened = null)
    {
        var feed = new FakeFeed(newer);
        var shown = new List<string>();
        var updates = new PilotoUpdates
        {
            Feed = feed,
            ShowMessageBox = options =>
            {
                shown.Add(options.Message + " | " + options.Detail);
                return Task.FromResult(answers.Count > 0 ? answers.Dequeue() : 1);
            },
            Busy = () => busy,
            BeforeRestart = () => feed.Events.Add("stop"),
            Progress = text => progress?.Add(text),
            OpenExternal = url => { opened?.Add(url); return Task.CompletedTask; },
        };
        return (updates, feed, shown);
    }

    /// <summary>Without a new version, the manual check says it is up to date, with the installed version.</summary>
    [Fact]
    public async Task UpToDate()
    {
        var (updates, feed, shown) = Fixture(null, new());
        await updates.Check();
        Assert.Equal(["find"], feed.Events);
        Assert.Equal(["Piloto is up to date | You’re running 0.0.1-alpha. No newer compatible download is available."], shown);
        Assert.True(updates.IsPackaged);
    }

    /// <summary>New version: asks, downloads with progress clamped to 0–100, stops the session and restarts when the user asks.</summary>
    [Fact]
    public async Task DownloadsAndRestartsOnRequest()
    {
        var progress = new List<string>();
        var (updates, feed, shown) = Fixture("0.0.2-alpha", new([0, 0]), progress: progress);
        await updates.Check();
        Assert.Equal(["find", "download", "stop", "apply"], feed.Events);
        Assert.StartsWith("Piloto 0.0.2-alpha is available | Current version 0.0.1-alpha.", shown[0], StringComparison.Ordinal);
        Assert.StartsWith("Piloto 0.0.2-alpha is ready", shown[1], StringComparison.Ordinal);
        Assert.Contains("Downloading update · 42%", progress);
        Assert.Contains("Downloading update · 100%", progress);
        Assert.Equal("", progress[^1]);
    }

    /// <summary>"Later" downloads nothing; with an active session the downloaded version waits, and the next check doesn't download again.</summary>
    [Fact]
    public async Task LaterAndBusyNeverApply()
    {
        var (later, laterFeed, _) = Fixture("0.0.2-alpha", new([1]));
        await later.Check();
        Assert.Equal(["find"], laterFeed.Events);

        var (busy, busyFeed, shown) = Fixture("0.0.2-alpha", new([0]), busy: true);
        await busy.Check();
        await busy.Check();
        Assert.Equal(["find", "download"], busyFeed.Events);
        Assert.StartsWith("Update downloaded", shown[^1], StringComparison.Ordinal);
    }

    /// <summary>A failure in the manual check offers Piloto's releases page.</summary>
    [Fact]
    public async Task FailureOpensPilotoReleases()
    {
        var opened = new List<string>();
        var (updates, feed, shown) = Fixture("0.0.2-alpha", new([0]), opened: opened);
        feed.Fail = true;
        await updates.Check();
        Assert.StartsWith("Couldn’t complete the update", shown[0], StringComparison.Ordinal);
        Assert.Equal(["https://github.com/Lordymine/piloto/releases"], opened);
    }

    /// <summary>The automatic check only notifies, once per version, when it is on and there is a tray.</summary>
    [Fact]
    public async Task AutomaticCheckNotifiesOnce()
    {
        var notes = new List<string>();
        var feed = new FakeFeed("0.0.2-alpha");
        using var updates = new PilotoUpdates
        {
            Feed = feed, NotificationSupported = () => true, Notify = (title, _, _) => notes.Add(title),
            ShowMessageBox = _ => throw new InvalidOperationException("no dialog in the automatic check"),
        };
        await updates.Check(false);
        Assert.Empty(notes);
        updates.Schedule(true);
        try
        {
            await updates.Check(false);
            await updates.Check(false);
        }
        finally { updates.Schedule(false); }
        Assert.Equal(["Piloto 0.0.2-alpha is available"], notes);
        Assert.DoesNotContain("download", feed.Events);
    }

    /// <summary>Running from the repository, nothing changes: it isn't installed and the models stay in models/ at the root.</summary>
    [Fact]
    public void RepositoryRunKeepsTheOldPaths()
    {
        Assert.False(Installation.IsInstalled);
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\..\"));
        Assert.Equal(Path.Combine(root, "models"), Installation.Models);
        Assert.Equal(Path.Combine(root, "models", "tessdata"), Installation.Tessdata);
        Assert.Equal(Path.Combine(root, "models", "base.bin"), Piloto.Settings.SetupGuide.WhisperPath);
    }
}
