// An agent's open with the app picker. Moving the pointer to choose never counts as a takeover, also
// when the chosen app (a shortcut) opens at once; a movement after the choice, while a slow app comes up, still stops.
using Piloto.Actions;
using Piloto.Local;
namespace Piloto.Tests;
/// <summary>
/// Moving the pointer in the agent's app picker doesn't count as a takeover; a movement after
/// the choice still stops.
/// </summary>
internal static partial class Scenarios
{
    sealed class PickerDesktop(bool slow) : IDesktop
    {
        internal Point Pointer = new(100, 100);
        internal bool Choosing;
        internal int Closed;
        public Rectangle Bounds => new(0, 0, 1000, 1000);
        public string PointerMode => "standard";
        public bool Slow => false;
        public Point Cursor() => Pointer;
        public void Move(Point physical) => Pointer = physical;
        public void Click(Point physical, string button, int count) { }
        public void Scroll(int dy) { }
        public void Press(string chord) { }
        public void Type(string text) { }
        public bool Typing() => false;
        public bool BarFocused() => false;
        public bool Selecting => Choosing;
        public int Picks => Closed;
        public bool Park(Point physical) => false;
        public void Align(Point target, Point observed) { }
        public void Mark(Step step) { }
        public void Status(string text) { }
        public Task<byte[]> CropPng(Step step, CancellationToken ct) => Task.FromResult(Array.Empty<byte>());
        public void CopyPng(byte[] png) { }
        public Task<string> Record(int seconds, CancellationToken ct) => Task.FromResult("");
        public async Task OpenProgram(string name, OpenContext? open, int index, CancellationToken ct)
        {
            Choosing = true;
            await Task.Delay(250, ct);
            Pointer = new Point(520, 480); // the person moves to the entry and clicks it
            Choosing = false; Closed++;
            if (!slow) return;               // a shortcut opens at once
            await Task.Delay(300, ct);       // a slow app: the monitor rebases on a tick
            Pointer = new Point(820, 220);   // then a real takeover while it comes up
            await Task.Delay(400, ct);
        }
    }
    static async Task<string?> RunPickerOpen(bool slow)
    {
        var desktop = new PickerDesktop(slow);
        var frame = new object();
        var guard = new Piloto.Actions.StepGuard(new Piloto.Actions.ControlAccess(null), () => new Rectangle(0, 0, 1000, 1000),
            () => Task.FromResult<object?>(frame), _ => Task.FromResult(true), (_, _, _) => true, _ => { });
        var executor = new Executor(desktop, guard, new LocalCommands());
        try
        {
            await executor.Act([new Step("open", "Editor")], false, CancellationToken.None,
                new OpenContext(null, [null], new WindowsApps.Budget(), Agent: true));
            return null;
        }
        catch (Piloto.Actions.PausedException e) { return e.Message; }
    }
    static async Task PickerWatchChecks()
    {
        Check(await RunPickerOpen(slow: false) is not string fast || !fast.Contains("took control"),
            "choosing in the picker is no takeover when the shortcut opens at once");
        Check(await RunPickerOpen(slow: true) is string late && late.Contains("took control"),
            "a movement after the choice still stops the goal");
    }
}
