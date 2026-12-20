// --cursor-test: the agent's cursor overlay follows the pointer and hides again.
namespace Piloto.DesktopTests;
/// <summary>The --cursor-test part: our cursor, the system one hidden while it shows.</summary>
partial class TestPilot
{
    /// <summary>On Shown, shows the cursor at the pointer, follows a new point and hides it.</summary>
    public void TestCursor()
    {
        Shown += async (_, _) =>
        {
            var home = Cursor.Position;
            try
            {
                await Task.Delay(120);
                var overlay = CursorOverlay.Shared;
                var start = new Point(400, 300);
                Cursor.Position = start;
                overlay.ShowAt(start);
                await Task.Delay(200);
                var at = overlay.WindowPosition;
                if (!overlay.Visible || Math.Abs(at.X - start.X) > 2 || Math.Abs(at.Y - start.Y) > 2)
                    throw new TestFailureException($"shown at {at}, expected {start}");
                var next = new Point(start.X + 240, start.Y + 120);
                Cursor.Position = next;
                overlay.Follow(next);
                await Task.Delay(500);
                at = overlay.WindowPosition;
                if (Math.Abs(at.X - next.X) > 2 || Math.Abs(at.Y - next.Y) > 2)
                    throw new TestFailureException($"followed to {at}, expected {next}");
                // The status label widens the cursor window and its removal restores it.
                var plain = overlay.WindowSize.Width;
                overlay.SetStatus("Click…");
                await Task.Delay(60);
                if (overlay.WindowSize.Width <= plain) throw new TestFailureException($"status not drawn ({overlay.WindowSize.Width})");
                overlay.SetStatus("");
                await Task.Delay(60);
                if (overlay.WindowSize.Width != plain) throw new TestFailureException($"status not cleared ({overlay.WindowSize.Width})");
                // The overlay is excluded from captures: the same area captured with it shown and hidden matches.
                overlay.SetStatus("Overlay de teste da captura");
                await Task.Delay(100);
                using var shown = Piloto.Desktop.Capture.Screen(cursor: false);
                var area = new Rectangle(overlay.WindowPosition, overlay.WindowSize);
                overlay.SetStatus("");
                overlay.HideOverlay();
                await Task.Delay(100);
                using var hidden = Piloto.Desktop.Capture.Screen(cursor: false);
                int different = 0;
                for (int y = Math.Max(0, area.Top); y < Math.Min(shown.Height, area.Bottom); y++)
                    for (int x = Math.Max(0, area.Left); x < Math.Min(shown.Width, area.Right); x++)
                        if (shown.GetPixel(x, y) != hidden.GetPixel(x, y)) different++;
                if (different > 40) throw new TestFailureException($"overlay captured ({different} pixels)");
                await Task.Delay(50);
                if (overlay.Visible) throw new TestFailureException("still visible");
                Console.WriteLine("OK cursor overlay");
            }
            catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
            finally { CursorOverlay.Shared.HideOverlay(); Cursor.Position = home; Close(); }
        };
    }
}