// The reviews that protect the person's files and the window a paste was approved for.
using System.Text.Json;
using Piloto.Actions;
using Piloto.Local;
using Xunit;
namespace Piloto.Tests;

/// <summary>Local files are read only after an approval, and an approved paste never follows the focus to another window.</summary>
public sealed class ReviewedInputTests
{
    sealed class Desktop : IDesktop
    {
        internal readonly List<string> Events = [];
        internal bool Moved;
        sealed class Scope(Action end) : IDisposable { public void Dispose() => end(); }
        public IDisposable? BeginKeyboard(bool paste)
        {
            Events.Add("pin " + paste);
            return new Scope(() => Events.Add("unpin"));
        }
        public void CheckKeyboard() { if (Moved) throw new PausedException("Paused · Keyboard in use or active window changed."); }
        public Rectangle Bounds => new(0, 0, 1000, 1000);
        public string PointerMode => "standard";
        public bool Slow => false;
        public Point Cursor() => new(10, 10);
        public void Move(Point physical) { }
        public void Drag(Point physical) { }
        public void Button(bool down) { }
        public Task Window(string command, string? target, CancellationToken ct) => Task.CompletedTask;
        public void Click(Point physical, string button, int count) { }
        public void Scroll(int dy) { }
        public void Press(string chord) => Events.Add("press " + chord);
        public void Type(string text) { }
        public bool Typing() => false;
        public bool BarFocused() => false;
        public bool Park(Point physical) => false;
        public void Align(Point target, Point observed) { }
        public void Mark(Step step) { }
        public void Status(string text) { }
        public Task<byte[]> CropPng(Step step, CancellationToken ct) => Task.FromResult(Array.Empty<byte>());
        public void CopyPng(byte[] png) { }
        public Task<string> Record(int seconds, CancellationToken ct) => Task.FromResult("");
        public Task OpenProgram(string name, OpenContext? open, int index, CancellationToken ct) => Task.CompletedTask;
    }

    static Executor Setup(Desktop desktop, Func<Step, bool> approve) => new(desktop,
        new StepGuard(new ControlAccess(null), () => new Rectangle(0, 0, 1000, 1000), () => Task.FromResult<object?>("frame"),
            proposal => { desktop.Events.Add("ask " + proposal.Step.action); return Task.FromResult(approve(proposal.Step)); },
            (_, _, _) => true, _ => { }, (_, _) => Task.CompletedTask), new LocalCommands());

    /// <summary>The window is pinned before the review; if it changed when the person approves, nothing is pasted.</summary>
    [Fact]
    public async Task APasteApprovedForAnotherWindowIsNotSent()
    {
        var desktop = new Desktop();
        var executor = Setup(desktop, _ => desktop.Moved = true);
        await Assert.ThrowsAsync<PausedException>(() => executor.Act([new Step("paste", "segredo")], false, CancellationToken.None));
        Assert.Equal(["pin True", "ask paste", "unpin"], desktop.Events);
    }

    /// <summary>Reading, searching and listing local files wait for the person; a refusal returns no content.</summary>
    [Fact]
    public async Task LocalFilesAreReadOnlyAfterAnApproval()
    {
        var folder = Directory.CreateTempSubdirectory("piloto-review-");
        try
        {
            var file = Path.Combine(folder.FullName, "nota.txt");
            await File.WriteAllTextAsync(file, "conteudo privado", TestContext.Current.CancellationToken);
            Step[] steps = [new("read_file", file),
                new("search_text", JsonSerializer.Serialize(new { path = folder.FullName, query = "privado" })),
                new("find_files", JsonSerializer.Serialize(new { path = folder.FullName, pattern = "*.txt" }))];
            foreach (var step in steps)
            {
                var refused = new Desktop();
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    Setup(refused, _ => false).Act([step], false, CancellationToken.None));
                Assert.Equal("Action cancelled", error.Message);
                var allowed = new Desktop();
                var result = await Setup(allowed, _ => true).Act([step], false, CancellationToken.None);
                Assert.Equal(["ask " + step.action], allowed.Events);
                Assert.Contains(step.action == "find_files" ? "nota.txt" : "conteudo privado", result, StringComparison.Ordinal);
            }
        }
        finally { folder.Delete(true); }
    }
}
