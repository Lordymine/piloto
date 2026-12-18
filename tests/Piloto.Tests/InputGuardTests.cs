// Input guard: control drift, gamepad, pointer modes and physical realignment, one block per case.
using static Piloto.Actions.InputGuard;
using Piloto.Actions;
namespace Piloto.Tests;
/// <summary>
/// Input guard: control drift, gamepad, pointer mode defaults and physical realignment, one block per
/// case, plus the block of the review's exact pixel and of the old pointer file.
/// </summary>
internal static partial class Scenarios
{
    static void GamepadTyping()
    {
        var held = Enumerable.Range(0xc3, 24).ToHashSet();
        short State(int key) => held.Contains(key) ? short.MinValue : (short)0;
        Check(!Typing(State), "gamepad keys are not typing");
        foreach (var key in new[] { 8, 13, 16, 27, 65, 0xc0, 0xdb, 0xde })
        {
            held.Add(key);
            Check(Typing(State), "held " + key);
            held.Remove(key);
        }
        Check(!Typing(_ => 1), "toggled state is not held");
    }
    static void PointerModeDefaults()
    {
        foreach (object? value in new object?[] { null, "", "off", "constructor", new[] { "controller" }, 999 })
            Check(Mode(value) == "standard" && Mode(value, "darwin") == "sensitive" && Mode(value, "linux") == "sensitive",
                "fallback " + value);
        Check(Mode("controller") == "controller", "controller");
    }
    static void DriftRelative()
    {
        foreach (var (mode, n) in new[] { ("sensitive", 5), ("standard", 10), ("controller", 16) })
        {
            var target = new Point(-20, 80);
            for (int i = 0; i <= n; i++) Check(!Moved(mode, target, new(i - 20, 80)), mode);
            Check(Moved(mode, target, new(n - 20, 81)) && Moved(mode, target, new(-20, 79 - n)), "diagonal " + mode);
        }
    }
    static void StickDrift()
    {
        foreach (var (mode, limit) in new[] { ("standard", 10), ("sensitive", 6) })
        {
            var moved = Watch(mode);
            for (int i = 0; i <= limit; i++) Check(!moved(new(i, 0), 45 * i), "gradual " + mode);
            Check(moved(new(limit + 1, 0), 45 * (limit + 1)), "outer " + mode);
            Check(!Watch(mode)(new(300, 0), 0), "first sample " + mode);
        }
    }
    static void ControllerSlowDrift()
    {
        var moved = Watch("controller");
        for (int i = 0; i <= 64; i++) Check(!moved(new(i, 0), 45 * i), "slow drift");
        Check(moved(new(65, 0), 45 * 65), "outer limit");
    }
    static void ControllerJumps()
    {
        var jump = Watch("controller"); jump(Point.Empty, 0); Check(jump(new(17, 0), 10000), "jump");
        var sustained = Watch("controller"); sustained(Point.Empty, 0);
        Check(!sustained(new(8, 0), 45) && !sustained(new(16, 0), 90) && sustained(new(24, 0), 135), "sustained");
        var stalled = Watch("controller"); stalled(Point.Empty, 0);
        Check(!stalled(new(16, 0), 10000) && stalled(new(20, 0), 10045), "stall");
    }
    static void RealignPhysical()
    {
        Point target = new(-500, 300);
        Point cursor = target;
        var moves = new List<Point>();
        Point Physical(Point p) => new(p.X * 2, p.Y * 2);
        Align(target, target, Physical, () => cursor, moves.Add);
        Check(moves.Count == 0, "already on target");
        Align(target, new(-494, 300), Physical, () => cursor, moves.Add);
        Check(moves.SequenceEqual([new Point(-1000, 600)]), "physical move");
        cursor = new(-493, 300);
        try { Align(target, new(-494, 300), Physical, () => cursor, moves.Add); Check(false, "miss accepted"); }
        catch (InvalidOperationException e) { Check(e.Message.Contains("off target"), "fails closed"); }
    }
    static void TransientDrift()
    {
        Point target = new(-500, 300);
        foreach (var (mode, offset, finalOffset, attempts, ok) in new (string, int, int, int, bool)[]
        {
            ("controller", 1, 0, 2, true), ("controller", 16, 0, 2, true), ("controller", 16, 1, 2, false), ("controller", 17, 0, 1, false),
            ("standard", 10, 0, 2, true), ("standard", 11, 0, 1, false), ("sensitive", 6, 0, 1, false),
        })
        {
            var moves = new List<Point>();
            bool aligned = true;
            try
            {
                Align(target, new(-499, 300), p => new(2 * p.X, 2 * p.Y),
                    () => new(target.X + (moves.Count == 1 ? offset : finalOffset), target.Y), moves.Add, mode);
            }
            catch (InvalidOperationException e) { aligned = false; Check(e.Message.Contains("off target"), "message " + mode); }
            Check(aligned == ok && moves.Count == attempts
                && moves.All(p => p == new Point(-1000, 600)), $"retry {mode} {offset} {finalOffset}");
        }
    }
    // Exact review pixel and the legacy pointer file.
    static void Input()
    {
        var edge = new Plan("clicar", "", 999, 999);
        using (var wide = new Bitmap(3840, 2160))
        {
            var reviewed = Piloto.Actions.Review.Capture(wide, edge, new Point(3839, 2159));
            Check(reviewed.Marker(edge) == new Point(239, 107), "exact edge pixel");
        }
        string path = Path.GetFullPath("obj/test-pointer.txt");
        PointerTolerance.Store(path, "controller");
        try { PointerTolerance.Store(path, "off"); Check(false, "invalid mode"); } catch (ArgumentException) { }
        Check(File.ReadAllText(path) == "controller", "persist valid mode only");
    }
}
