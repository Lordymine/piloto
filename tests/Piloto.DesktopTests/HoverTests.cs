using System.Diagnostics;
using Piloto.Actions;

namespace Piloto.DesktopTests;

partial class TestPilot
{
    async Task IndependentHover(IDesktop driver)
    {
        static Process Launch(string args) => Process.Start(new ProcessStartInfo(
            Path.Combine(AppContext.BaseDirectory, "Piloto.DesktopTests.exe"), "--fixture --pointer-surface " + args)
            { UseShellExecute = false })!;
        static async Task<nint> Surface(Process p)
        {
            for (int i = 0; i < 80; i++)
            {
                p.Refresh();
                if (p.MainWindowHandle != 0 && p.MainWindowTitle == "surface") return p.MainWindowHandle;
                await Task.Delay(40);
            }
            throw new TestFailureException("surface did not start");
        }
        static async Task Expect(nint h, string title)
        {
            for (int i = 0; i < 40; i++)
            {
                if (WindowText(h, 50) == title) return;
                await Task.Delay(25);
            }
            throw new TestFailureException($"expected {title}, received {WindowText(h, 50)}");
        }
        static void Refused(Action action)
        {
            try { action(); }
            catch (PausedException) { return; }
            throw new TestFailureException("pointer retargeted after window change");
        }
        using var app = Launch("");
        Process? user = null;
        try
        {
            var h = await Surface(app);
            user = Launch("--pointer-user");
            var other = await Surface(user);
            SetWindowPos(h, -1, Screen.PrimaryScreen!.WorkingArea.Width / 2 - 120, 250, 240, 200, 0x10);
            SetWindowPos(other, -1, 30, 180, 240, 200, 0x10);
            ForceForeground(h);
            await Task.Delay(160);
            ForceForeground(other);
            await Task.Delay(200);
            if (!GetWindowRect(h, out var rect) || !GetWindowRect(other, out var original) || GetForegroundWindow() != other)
                throw new TestFailureException("focus or bounds unavailable");
            var destination = new Point(rect.x + 113, rect.y + 104);
            if (WindowFromPoint(destination) != h) throw new TestFailureException("hover surface hidden");
            var area = driver.Bounds;
            var move = new Step("move", x: (destination.X - area.X) * 1000d / area.Width,
                y: (destination.Y - area.Y) * 1000d / area.Height);
            var home = Cursor.Position;
            var work = ProposeModel(move);
            for (int i = 0; i < 12; i++)
            {
                PostMessage(other, 0x200, 0, WindowPointer.Pack(new Point(40 + i, 62)));
                await Task.Delay(16);
            }
            await (await work).WaitAsync(TimeSpan.FromSeconds(7));
            await Expect(h, "hover-113-104");
            await Expect(other, "hover-51-62");
            if (driver.Cursor() != destination || GetForegroundWindow() != other || Cursor.Position != home)
                throw new TestFailureException("hover disturbed user input");
            Console.WriteLine("OK model hover and concurrent user-window mouse messages delivered separately");

            using (driver.PinPointer(destination))
            {
                SetWindowPos(other, -1, rect.x, rect.y, 0, 0, 0x11);
                await Task.Delay(100);
                if (WindowFromPoint(destination) != other) throw new TestFailureException("cover failed");
                Refused(() => driver.Click(destination, "left", 1));
                Refused(() => driver.Scroll(120));
                Refused(() => driver.Button(true));
                await Task.Delay(100);
                await Expect(other, "hover-51-62");
                SetWindowPos(other, -1, original.x, original.y, 0, 0, 0x11);
                SetWindowPos(h, -1, rect.x + 15, rect.y, 0, 0, 0x11);
                await Task.Delay(100);
                if (WindowFromPoint(destination) != h) throw new TestFailureException("moved target missing");
                Refused(() => driver.Click(destination, "left", 1));
                await Expect(h, "hover-113-104");
            }
            using (driver.PinPointer(destination)) driver.Click(destination, "left", 1);
            await Expect(h, "up");
            using (driver.PinPointer(destination))
            {
                driver.Button(true);
                try
                {
                    await Expect(h, "down");
                    driver.Drag(new Point(original.x + 40, original.y + 80));
                }
                finally { driver.Button(false); }
            }
            await Expect(h, "up");
            await Expect(other, "hover-51-62");
            if (Cursor.Position != home) throw new TestFailureException("physical pointer changed");
            Console.WriteLine("OK covered click, wheel and drag blocked, moved client refused, fresh target accepted");
        }
        finally
        {
            user?.CloseMainWindow();
            user?.Dispose();
            app.CloseMainWindow();
        }
    }
}
