// --cursor-test: the agent's cursor overlay follows the pointer and hides again.
namespace Piloto.DesktopTests;
/// <summary>The --cursor-test part: the two pointers coexist.</summary>
partial class TestPilot
{
    sealed class CoverWindow : Form
    {
        protected override bool ShowWithoutActivation => true;
    }

    static void CheckBlackCursor()
    {
        foreach (float scale in new[] { 1f, 1.5f, 2f })
        {
            using var icon = CursorOverlay.AgentImage(scale);
            int dark = 0, light = 0;
            for (int x = 0; x < icon.Width; x++)
            for (int y = 0; y < icon.Height; y++)
            {
                var pixel = icon.GetPixel(x, y);
                if (pixel.A < 160) continue;
                if (pixel.R < 55 && pixel.G < 55 && pixel.B < 55) dark++;
                if (pixel.R > 200 && pixel.G > 200 && pixel.B > 200) light++;
            }
            int tip = CursorOverlay.Hotspot(scale);
            if (icon.Width != 28 * scale || icon.Height != icon.Width || icon.GetPixel(0, 0).A != 0 ||
                icon.GetPixel(tip, tip).A < 80 || dark < 30 * scale * scale || light < 8 * scale * scale)
                throw new TestFailureException($"Cursor at {scale}: black={dark}, white={light}, tip={icon.GetPixel(tip, tip)}");
        }
        Console.WriteLine("OK black cursor, white outline and hotspot at 100%, 150%, 200%");
    }

    async Task SameWindowFields(Piloto.Actions.IDesktop driver)
    {
        using var fixture = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            Path.Combine(AppContext.BaseDirectory, "Piloto.DesktopTests.exe"), "--fixture --two-fields") { UseShellExecute = false })!;
        try
        {
            for (int i = 0; i < 60 && fixture.MainWindowHandle == 0; i++) { await Task.Delay(80); fixture.Refresh(); }
            var h = fixture.MainWindowHandle;
            if (h == 0) throw new TestFailureException("two fields missing");
            ForceForeground(h);
            await Task.Delay(200);
            var user = DesktopDriver.Recipient.Current();
            if (user?.Window != h) throw new TestFailureException("user field unavailable");
            using var access = new Piloto.Actions.ControlAccess(new WindowsControls(), 2000);
            var snapshot = await access.Snapshot(true) ?? throw new TestFailureException("missing controls");
            var fields = Piloto.Actions.Map.Build(snapshot.Window, snapshot.Controls, driver.Bounds, true);
            var field = fields.Single(i => i.Target.Role == "textbox" && i.Name == "Campo");
            var other = fields.Single(i => i.Target.Role == "textbox" && i.Name == "Usuário").Target.Area;
            if (WindowFromPoint(new Point((int)(other.X + other.Width / 2), (int)(other.Y + other.Height / 2))) != user.Control)
                throw new TestFailureException("wrong initial recipient");
            var home = Cursor.Position;
            SendMessage(user.Control, 0xB1, 3, 3);
            var click = new Piloto.Actions.Step("click", x: field.X, y: field.Y);
            var typing = await ProposeModel(click, new Piloto.Actions.Step("press", "end"),
                new Piloto.Actions.Step("type", " ativo"));
            async Task Confirm(string action)
            {
                for (int i = 0; i < 160 && plan == null && !typing.IsCompleted; i++) await Task.Delay(40);
                if (plan?.action != action) throw new TestFailureException($"expected {action}, got {plan?.action} {status.Text}");
                var reviewed = plan;
                await Work(true);
                for (int i = 0; i < 160 && ReferenceEquals(reviewed, plan); i++) await Task.Delay(30);
            }
            await Confirm("clicar");
            for (int i = 0; i < 160 && driver.VirtualCaret == null && !typing.IsCompleted; i++) await Task.Delay(40);
            if (driver.VirtualCaret == null || DesktopDriver.Recipient.Current() != user)
                throw new TestFailureException($"private click failed, focus={DesktopDriver.Recipient.Current() == user}, caret={driver.VirtualCaret}, {status.Text}");
            SendMessage(user.Control, 0x102, '!', 1);
            await Confirm("acrescentar");
            await typing.WaitAsync(TimeSpan.FromSeconds(8));
            fixture.Refresh();
            if (fixture.MainWindowTitle != "test-agente ativo" || DesktopDriver.Recipient.Current() != user ||
                SendMessage(user.Control, 0xE, 0, 0) != 4 || Cursor.Position != home)
                throw new TestFailureException("same-window private edit failed " + fixture.MainWindowTitle + " " + status.Text);
            Console.WriteLine("OK two native fields, same window, foreground input preserved");
            typing = await ProposeModel(click, new Piloto.Actions.Step("type", "errado"));
            await Confirm("clicar");
            for (int i = 0; i < 160 && plan == null && !typing.IsCompleted; i++) await Task.Delay(40);
            if (plan?.action != "acrescentar" || driver.VirtualCaret is not { } caret)
                throw new TestFailureException("missing second private write");
            using (driver.PinPointer(caret.Point))
            {
                SendMessage(h, 0x204, 2, WindowPointer.Pack(new Point(14, 90)));
                SendMessage(h, 0x205, 0, WindowPointer.Pack(new Point(14, 90)));
                if (DesktopDriver.Recipient.Current()?.Control != caret.Handle) throw new TestFailureException("focus switch missing");
                try { driver.Click(caret.Point, "left", 1); throw new TestFailureException("private click became global"); }
                catch (Piloto.Actions.PausedException) { }
                Console.WriteLine("OK focus change during glide refused before click");
            }
            await Confirm("acrescentar");
            await typing.WaitAsync(TimeSpan.FromSeconds(8));
            fixture.Refresh();
            if (fixture.MainWindowTitle != "test-agente ativo") throw new TestFailureException("focused field overwritten");
            Console.WriteLine("OK user focus on agent field blocked outstanding write");

            // Separate model responses within the same request. The user's focus moves
            // after the first response, before the model asks for the next edit.
            await Task.Delay(250);
            typing = await ProposeModel(click);
            await Confirm("clicar");
            await typing.WaitAsync(TimeSpan.FromSeconds(8));
            if (SendMessage(caret.Handle, 0xB0, 0, 0) != (12 << 16 | 12))
                throw new TestFailureException("expected native selection at end after click " + status.Text);
            if (DesktopDriver.Recipient.Current()?.Control != caret.Handle || driver.VirtualCaret != null)
                throw new TestFailureException("initial click did not target focused field");
            SendMessage(h, 0x201, 1, WindowPointer.Pack(new Point(14, 90)));
            SendMessage(h, 0x202, 0, WindowPointer.Pack(new Point(14, 90)));
            if (DesktopDriver.Recipient.Current() != user) throw new TestFailureException("focus did not return to user");
            SendMessage(user.Control, 0xB1, 4, 4);
            SendMessage(user.Control, 0x102, '?', 1);
            await Task.Delay(250);
            using var frame = Piloto.Desktop.Capture.Screen(cursor: false);
            typing = RunModelSteps([new Piloto.Actions.Step("type", " hoje")], frame, CancellationToken.None);
            await Confirm("acrescentar");
            await typing.WaitAsync(TimeSpan.FromSeconds(8));
            fixture.Refresh();
            if (fixture.MainWindowTitle != "test-agente ativo hoje" || DesktopDriver.Recipient.Current() != user ||
                SendMessage(user.Control, 0xE, 0, 0) != 5 || Cursor.Position != home)
                throw new TestFailureException($"click lost between calls, got {fixture.MainWindowTitle} {status.Text}");
            Console.WriteLine("OK focused click became private across model calls without redirecting input");

            async Task FocusAndClick()
            {
                ForceForeground(h);
                SendMessage(h, 0x204, 2, WindowPointer.Pack(new Point(14, 90)));
                SendMessage(h, 0x205, 0, WindowPointer.Pack(new Point(14, 90)));
                await Task.Delay(250);
                typing = await ProposeModel(click);
                await Confirm("clicar");
                await typing.WaitAsync(TimeSpan.FromSeconds(8));
                if (DesktopDriver.Recipient.Current()?.Control != caret.Handle ||
                    SendMessage(caret.Handle, 0xB0, 0, 0) != (17 << 16 | 17))
                    throw new TestFailureException("missing focused click " + status.Text);
            }
            await FocusAndClick();
            using var second = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                Path.Combine(AppContext.BaseDirectory, "Piloto.DesktopTests.exe"), "--fixture --user-field") { UseShellExecute = false })!;
            try
            {
                for (int i = 0; i < 60 && second.MainWindowHandle == 0; i++) { await Task.Delay(80); second.Refresh(); }
                var outside = second.MainWindowHandle;
                if (outside == 0) throw new TestFailureException("second window missing");
                ForceForeground(outside);
                await Task.Delay(250);
                SendMessage(caret.Handle, 0xB1, 0, 3);
                try { driver.ResolveEdit(); throw new TestFailureException("changed selection accepted"); }
                catch (Piloto.Actions.PausedException) { }
                Console.WriteLine("OK stale native selection refused across windows");
                await FocusAndClick();
                ForceForeground(outside);
                await Task.Delay(250);
                var external = DesktopDriver.Recipient.Current();
                if (external?.Window != outside) throw new TestFailureException("missing external focus");
                SendMessage(external.Control, 0xB1, 9, 9);
                SendMessage(external.Control, 0x102, '!', 1);
                await Task.Delay(150);
                using var next = Piloto.Desktop.Capture.Screen(cursor: false);
                typing = RunModelSteps([new Piloto.Actions.Step("type", "!")], next, CancellationToken.None);
                await Confirm("acrescentar");
                await typing.WaitAsync(TimeSpan.FromSeconds(8));
                fixture.Refresh();
                second.Refresh();
                if (fixture.MainWindowTitle != "test-agente ativo hoje!" || second.MainWindowTitle != "test-meu texto!" ||
                    DesktopDriver.Recipient.Current() != external || Cursor.Position != home)
                    throw new TestFailureException("lost cross-window target " + fixture.MainWindowTitle + " " + status.Text);
                Freeze();
                if (driver.ResolveEdit() != null) throw new TestFailureException("caret survived a new request");
                Console.WriteLine("OK cross-process focus switch, original text destination and new request reset");
            }
            finally { second.CloseMainWindow(); }
        }
        finally { fixture.CloseMainWindow(); }
    }

    async Task PaintedLabel()
    {
        using var helper = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            Path.Combine(AppContext.BaseDirectory, "Piloto.DesktopTests.exe"), "--fixture --painted-label") { UseShellExecute = false })!;
        try
        {
            for (int i = 0; i < 60 && helper.MainWindowHandle == 0; i++) { await Task.Delay(80); helper.Refresh(); }
            var window = helper.MainWindowHandle;
            if (window == 0 || !GetWindowRect(window, out var rect)) throw new TestFailureException("missing painted fixture");
            ForceForeground(window);
            await Task.Delay(280);
            var mouse = Cursor.Position;
            input.Text = "Piloto, me mostra com uma seta onde está o arquivo Atlas ponto pdf?";
            await Work(false);
            await Task.Delay(440);
            var mark = Application.OpenForms.OfType<Piloto.Actions.Annotation>().SingleOrDefault();
            if (mark?.Dismiss?.Visible != true || mark.InkFrames < 2 || mark.RowTracked ||
                !Rectangle.FromLTRB(rect.x, rect.y, rect.right, rect.bottom).Contains(mark.Dismiss.Location))
                throw new TestFailureException("missing painted file arrow " + status.Text);
            var anchor = mark.Dismiss.Location;
            SetWindowPos(window, 0, rect.x + 25, rect.y + 10, 0, 0, 0x15);
            await Task.Delay(400);
            if (mark.IsDisposed || mark.Dismiss.Location != anchor + new Size(25, 10) || Cursor.Position != mouse)
                throw new TestFailureException($"OCR arrow lost caption on move, closed={mark.IsDisposed} start={anchor} end={mark.Dismiss.Location}");
            PostMessage(window, 0x201, 1, WindowPointer.Pack(new Point(80, 50)));
            PostMessage(window, 0x202, 0, WindowPointer.Pack(new Point(80, 50)));
            for (int i = 0; i < 30 && !mark.IsDisposed; i++) await Task.Delay(50);
            if (!mark.IsDisposed) throw new TestFailureException("stale OCR arrow");
            Console.WriteLine("OK OCR only file, spoken extension, moving window and changed caption");
        }
        finally { if (!helper.HasExited) helper.CloseMainWindow(); }
    }

    async Task RichField(Piloto.Actions.IDesktop driver)
    {
        System.Diagnostics.Process Open(string flags) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            Path.Combine(AppContext.BaseDirectory, "Piloto.DesktopTests.exe"), "--fixture " + flags) { UseShellExecute = false })!;
        using var fixture = Open("--rich-field");
        using var user = Open("--user-field");
        try
        {
            for (int i = 0; i < 70 && (fixture.MainWindowHandle == 0 || user.MainWindowHandle == 0); i++)
            { await Task.Delay(80); fixture.Refresh(); user.Refresh(); }
            ForceForeground(fixture.MainWindowHandle);
            await Task.Delay(300);
            using var access = new Piloto.Actions.ControlAccess(new WindowsControls(), 2500);
            var snapshot = await access.Snapshot(true) ?? throw new TestFailureException("missing RichEdit snapshot");
            var field = Piloto.Actions.Map.Build(snapshot.Window, snapshot.Controls, driver.Bounds, true)
                .Single(i => i.Target.Role == "textbox");
            ForceForeground(user.MainWindowHandle);
            await Task.Delay(300);
            var recipient = DesktopDriver.Recipient.Current();
            if (recipient?.Window != user.MainWindowHandle) throw new TestFailureException("user field missing");
            var home = Cursor.Position;
            SendMessage(recipient.Control, 0xB1, 9, 9);
            var typing = await ProposeModel(new Piloto.Actions.Step("click", x: field.X, y: field.Y),
                new Piloto.Actions.Step("press", "end"), new Piloto.Actions.Step("press", "shift+home"),
                new Piloto.Actions.Step("type", "ação"), new Piloto.Actions.Step("press", "enter"),
                new Piloto.Actions.Step("type", "fim"));
            for (int step = 0; step < 4; step++)
            {
                for (int i = 0; i < 160 && plan == null && !typing.IsCompleted; i++) await Task.Delay(40);
                if (plan?.action != (step == 0 ? "clicar" : "acrescentar"))
                    throw new TestFailureException($"RichEdit review {step}, got {plan?.action}, {driver.VirtualCaret}, {status.Text}");
                if (step == 1) SendMessage(recipient.Control, 0x102, '!', 1);
                var reviewed = plan;
                await Work(true);
                for (int i = 0; i < 160 && ReferenceEquals(reviewed, plan); i++) await Task.Delay(30);
            }
            await typing.WaitAsync(TimeSpan.FromSeconds(8));
            await Task.Delay(150);
            fixture.Refresh();
            user.Refresh();
            if (fixture.MainWindowTitle != "test-Alpha|ação|fim-red" || user.MainWindowTitle != "test-meu texto!" ||
                DesktopDriver.Recipient.Current() != recipient || Cursor.Position != home)
                throw new TestFailureException($"RichEdit failed {fixture.MainWindowTitle}, user={user.MainWindowTitle}, {status.Text}");
            Console.WriteLine("OK RichEdit private click, line selection, Unicode, Enter, retained red prefix, user input, focus and pointer");
            typing = await ProposeModel(new Piloto.Actions.Step("click", x: field.X, y: field.Y),
                new Piloto.Actions.Step("press", "primary+a"), new Piloto.Actions.Step("type", "stale"));
            if (plan?.action != "clicar") throw new TestFailureException("missing RichEdit click");
            await Work(true);
            for (int i = 0; i < 160 && plan?.action != "acrescentar" && !typing.IsCompleted; i++) await Task.Delay(40);
            if (plan?.action != "acrescentar") throw new TestFailureException("missing RichEdit write");
            SendMessage(fixture.MainWindowHandle, 0x204, 2, WindowPointer.Pack(new Point(14, 90)));
            SendMessage(fixture.MainWindowHandle, 0x205, 0, WindowPointer.Pack(new Point(14, 90)));
            await Task.Delay(160);
            await Work(true);
            await typing.WaitAsync(TimeSpan.FromSeconds(8));
            fixture.Refresh();
            if (!fixture.MainWindowTitle.StartsWith("test-Bravo|ação|fim", StringComparison.Ordinal) ||
                !status.Text.Contains("verify the append") || DesktopDriver.Recipient.Current() != recipient)
                throw new TestFailureException($"RichEdit stale write {fixture.MainWindowTitle} {status.Text}");
            Console.WriteLine("OK same-length external edit invalidated a pending RichEdit replacement");
            const string literal = @"{\rtf1 texto}";
            typing = await ProposeModel(new Piloto.Actions.Step("set_value", text: literal, x: field.X, y: field.Y));
            if (plan?.action != "valor") throw new TestFailureException("missing RichEdit replacement review");
            await Work(true);
            await typing.WaitAsync(TimeSpan.FromSeconds(8));
            await Task.Delay(150);
            fixture.Refresh();
            if (!fixture.MainWindowTitle.StartsWith("test-Bravo|ação|fim", StringComparison.Ordinal) ||
                DesktopDriver.Recipient.Current() != recipient || !status.Text.Contains("verify this field"))
                throw new TestFailureException($"RichEdit RTF rejection {fixture.MainWindowTitle} {status.Text}");
            Console.WriteLine("OK RichEdit refused an RTF header without changing the document");
            typing = await ProposeModel(new Piloto.Actions.Step("set_value", text: "linha 1\nlinha 2", x: field.X, y: field.Y));
            if (plan?.action != "valor") throw new TestFailureException("missing plain RichEdit replacement review");
            await Work(true);
            await typing.WaitAsync(TimeSpan.FromSeconds(8));
            await Task.Delay(150);
            fixture.Refresh();
            if (fixture.MainWindowTitle != "test-linha 1|linha 2" || DesktopDriver.Recipient.Current() != recipient)
                throw new TestFailureException($"RichEdit replacement {fixture.MainWindowTitle} {status.Text}");
            Console.WriteLine("OK full RichEdit replacement with plain multiline text");
        }
        finally { fixture.CloseMainWindow(); user.CloseMainWindow(); }
    }

    async Task IndependentClick(Piloto.Actions.IDesktop driver)
    {
        bool multiline = Environment.GetCommandLineArgs().Contains("--multiline");
        using var helper = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            Path.Combine(AppContext.BaseDirectory, "Piloto.DesktopTests.exe"), multiline ? "--fixture --file-list --multiline" : "--fixture --file-list") { UseShellExecute = false })!;
        try
        {
            for (int i = 0; i < 60 && helper.MainWindowHandle == 0; i++) { await Task.Delay(80); helper.Refresh(); }
            var h = helper.MainWindowHandle;
            if (h == 0 || !GetWindowRect(h, out var rect)) throw new TestFailureException("fixture missing");
            if (GetForegroundWindow() != h) ForceForeground(h);
            var point = new Point((rect.x + rect.right) / 2, rect.y + 82);
            for (int i = 0; i < 30 && WindowFromPoint(point) != h; i++) await Task.Delay(80);
            if (WindowFromPoint(point) != h) throw new TestFailureException("fixture obscured");
            var home = Cursor.Position;
            bool moving = Environment.GetCommandLineArgs().Contains("--moving-pointer");
            bool UnexpectedMouse() => moving ? Cursor.Position == driver.Cursor() : Cursor.Position != home;
            driver.Click(point, "left", 1);
            // PostMessage is asynchronous. Capture one consistent observation for the assertion.
            string title;
            for (int attempt = 0; ; attempt++)
            {
                await Task.Delay(40);
                helper.Refresh();
                title = helper.MainWindowTitle;
                if (title == "fixture-up" || attempt >= 24) break;
            }
            var afterClick = Cursor.Position;
            if (title != "fixture-up" || (moving ? afterClick == point || driver.Cursor() != point : home != afterClick))
                throw new TestFailureException($"independent click failed {title} mouse {home} -> {afterClick}");
            const string request = "Me mostra onde está o arquivo Relatorio.pdf?";
            bool found = false;
            for (int i = 0; i < 3 && !found; i++)
            {
                if (GetForegroundWindow() != h) ForceForeground(h);
                await Task.Delay(120);
                found = await Acts.Guard.Point(request, "pt", strict: false);
            }
            if (!found)
                throw new TestFailureException("file not found via accessibility");
            var mark = Application.OpenForms.OfType<Piloto.Actions.Annotation>().Single();
            if (mark.Dismiss == null || !mark.Dismiss.Visible) throw new TestFailureException("file arrow missing X");
            var corner = mark.Dismiss.Location;
            if (!mark.Revealing) throw new TestFailureException("file arrow not animated");
            for (int i = 0; i < 50 && mark.Revealing; i++) await Task.Delay(50);
            if (mark.Revealing || mark.IsDisposed || mark.InkFrames < 3 || mark.Dismiss.Location != corner)
                throw new TestFailureException("unstable arrow animation");
            Console.WriteLine($"OK file arrow in {mark.InkFrames} frames with stable X");
            Acts.Driver.ClearMarks();
            using var access = new Piloto.Actions.ControlAccess(new WindowsControls(), 2000);
            var fields = await access.Snapshot(true) ?? throw new TestFailureException("no fixture controls");
            var field = Piloto.Actions.Map.Build(fields.Window, fields.Controls, driver.Bounds, true)
                .Single(i => i.Target.Role == "textbox" && i.Name == "Campo");
            using var user = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                Path.Combine(AppContext.BaseDirectory, "Piloto.DesktopTests.exe"), "--fixture --user-field") { UseShellExecute = false })!;
            try
            {
                for (int i = 0; i < 60 && user.MainWindowHandle == 0; i++) { await Task.Delay(80); user.Refresh(); }
                var other = user.MainWindowHandle;
                if (other == 0) throw new TestFailureException("user fixture missing");
                ForceForeground(other);
                await Task.Delay(200);
                user.Refresh();
                if (GetForegroundWindow() != other || user.MainWindowTitle != "test-meu texto")
                    throw new TestFailureException("test focus " + user.MainWindowTitle);
                try { driver.CheckKeyboard(); throw new TestFailureException("wrong window would receive keystrokes"); }
                catch (Piloto.Actions.PausedException) { }
                input.Text = "Me mostra onde está o arquivo Relatorio.pdf?";
                await Work(false);
                if (!Application.OpenForms.OfType<Piloto.Actions.Annotation>().Any())
                    throw new TestFailureException("background file missing from bar " + status.Text);
                var backgroundMark = Application.OpenForms.OfType<Piloto.Actions.Annotation>().Single();
                if (backgroundMark.Dismiss?.Visible != true || GetForegroundWindow() != other ||
                    !rectContains(backgroundMark.Dismiss.Location))
                    throw new TestFailureException("background arrow displaced or user focus lost");
                bool rectContains(Point p) => Rectangle.Inflate(Rectangle.FromLTRB(rect.x, rect.y, rect.right, rect.bottom), 80, 80).Contains(p);
                var anchor = backgroundMark.Dismiss.Location;
                var file = fields.Controls.Single(c => c.Name == "Relatorio.pdf");
                var list = WindowFromPoint(new Point((int)(file.Area.Left + file.Area.Width / 2),
                    (int)(file.Area.Top + file.Area.Height / 2)));
                for (int i = 0; i < 40 && !backgroundMark.RowTracked && !backgroundMark.IsDisposed; i++) await Task.Delay(50);
                if (!backgroundMark.RowTracked) throw new TestFailureException("row tracking did not initialize");
                PostMessage(list, 0x197, 1, 0); // LB_SETTOPINDEX
                for (int i = 0; i < 32 && backgroundMark.Dismiss.Top == anchor.Y && !backgroundMark.IsDisposed; i++) await Task.Delay(50);
                if (backgroundMark.IsDisposed || backgroundMark.Dismiss.Top != anchor.Y - (int)file.Area.Height)
                    throw new TestFailureException($"row did not follow scroll disposed={backgroundMark.IsDisposed} class={Piloto.Desktop.Win32.ClassName(list)} {anchor.Y} {backgroundMark.Dismiss.Top} {file.Area.Height}");
                PostMessage(list, 0x197, 0, 0);
                for (int i = 0; i < 32 && backgroundMark.Dismiss.Location != anchor && !backgroundMark.IsDisposed; i++) await Task.Delay(50);
                if (backgroundMark.IsDisposed || backgroundMark.Dismiss.Location != anchor)
                    throw new TestFailureException("row did not return");
                Console.WriteLine("OK arrow tracks list scrolling");

                SetWindowPos(h, 0, rect.x + 42, rect.y + 18, 0, 0, 0x15);
                await Task.Delay(240);
                if (backgroundMark.IsDisposed || backgroundMark.Dismiss.Location != anchor + new Size(42, 18) ||
                    GetForegroundWindow() != other) throw new TestFailureException("arrow lost window");
                SetWindowPos(h, 0, rect.x, rect.y, 0, 0, 0x15);
                await Task.Delay(160);
                using (var mask = new CoverWindow { TopMost = true, FormBorderStyle = FormBorderStyle.None,
                    StartPosition = FormStartPosition.Manual, Bounds = Rectangle.FromLTRB(rect.x,rect.y,rect.right,rect.bottom) })
                {
                    mask.Show();
                    await Task.Delay(220);
                    if (!backgroundMark.IsDisposed) throw new TestFailureException("covered arrow still visible");
                }
                ForceForeground(other);
                await Task.Delay(150);
                Acts.Driver.ClearMarks();
                Console.WriteLine("OK visible file, window tracking and occlusion");
                input.Text = "Me mostra onde está o arquivo Relatorio.pdf?";
                await Work(false);
                var leaving = Application.OpenForms.OfType<Piloto.Actions.Annotation>().Single();
                for (int i = 0; i < 40 && !leaving.RowTracked && !leaving.IsDisposed; i++) await Task.Delay(50);
                if (!leaving.RowTracked) throw new TestFailureException("second arrow did not initialize");
                PostMessage(list, 0x197, 3, 0);
                for (int i = 0; i < 30 && !leaving.IsDisposed; i++) await Task.Delay(50);
                if (!leaving.IsDisposed || GetForegroundWindow() != other)
                    throw new TestFailureException("arrow pointed at a replacement row");
                Console.WriteLine("OK arrow dismissed on scroll out of view");
                var setting = await ProposeModel(new Piloto.Actions.Step("set_value", text: "olá-ação", x: field.X, y: field.Y));
                if (plan?.action != "valor") throw new TestFailureException("missing field review " + status.Text);
                user.Refresh();
                if (GetForegroundWindow() != other || user.MainWindowTitle != "test-meu texto")
                    throw new TestFailureException("review stole focus");
                await Work(true);
                await setting;
                await Task.Delay(200);
                helper.Refresh();
                user.Refresh();
                if (helper.MainWindowTitle != "test-olá-ação" || user.MainWindowTitle != "test-meu texto" ||
                    GetForegroundWindow() != other || UnexpectedMouse())
                    throw new TestFailureException($"background write {helper.MainWindowTitle}, user={user.MainWindowTitle}, focus={GetForegroundWindow() == other} {status.Text}");
                try { driver.CheckKeyboard(); throw new TestFailureException("typed into unrelated window after set_value"); }
                catch (Piloto.Actions.PausedException) { }
                var editPoint = new Point((int)(field.Target.Area.X + field.Target.Area.Width / 2),
                    (int)(field.Target.Area.Y + field.Target.Area.Height / 2));
                var editHandle = WindowFromPoint(editPoint);
                if (GetAncestor(editHandle, 2) != h) throw new TestFailureException("unexpected field handle");
                SendMessage(editHandle, 0xB1, 1, 4);
                var append = await ProposeModel(new Piloto.Actions.Step("append_text", text: " + café", x: field.X, y: field.Y));
                if (plan?.action != "acrescentar") throw new TestFailureException("missing append review " + status.Text);
                await Work(true);
                await append;
                await Task.Delay(150);
                helper.Refresh();
                user.Refresh();
                if (helper.MainWindowTitle != "test-olá-ação + café" || user.MainWindowTitle != "test-meu texto" ||
                    GetForegroundWindow() != other || UnexpectedMouse())
                    throw new TestFailureException("background append " + helper.MainWindowTitle + " " + status.Text);
                if ((int)SendMessage(editHandle, 0xB0, 0, 0) != (4 << 16 | 1))
                    throw new TestFailureException("background selection changed");
                Console.WriteLine("OK background append preserved selection, both text fields, foreground and pointer");
                var previousMouse = Cursor.Position;
                int changes = 0;
                using var sampling = new System.Windows.Forms.Timer { Interval = 30 };
                sampling.Tick += (_, _) =>
                {
                    var now = Cursor.Position;
                    if (now != previousMouse) changes++;
                    previousMouse = now;
                };
                if (moving) sampling.Start();
                var privateTyping = await ProposeModel(new Piloto.Actions.Step("click", x: field.X, y: field.Y),
                    new Piloto.Actions.Step("press", "home"), new Piloto.Actions.Step("type", "Meu "),
                    new Piloto.Actions.Step("press", "primary+a"), new Piloto.Actions.Step("paste", "Piloto final"));
                async Task ConfirmStep(string action)
                {
                    for (int i = 0; i < 200 && plan == null && !privateTyping.IsCompleted; i++) await Task.Delay(30);
                    if (plan?.action != action) throw new TestFailureException($"missing {action} review, got {plan?.action} {status.Text}");
                    var reviewed = plan;
                    await Work(true);
                    for (int i = 0; i < 150 && ReferenceEquals(reviewed, plan); i++) await Task.Delay(30);
                }
                await ConfirmStep("clicar");
                await ConfirmStep("acrescentar");
                for (int i = 0; i < 160 && plan == null && !privateTyping.IsCompleted; i++) await Task.Delay(30);
                helper.Refresh();
                if (helper.MainWindowTitle != "test-Meu olá-ação + café" || GetForegroundWindow() != other)
                    throw new TestFailureException("private caret failed " + helper.MainWindowTitle + " " + status.Text);
                var userControl = DesktopDriver.Recipient.Current();
                if (userControl?.Window != other) throw new TestFailureException("unexpected user recipient");
                SendMessage(userControl.Control, 0xB1, 9, 9);
                SendMessage(userControl.Control, 0x102, '!', 1);
                await ConfirmStep("acrescentar");
                await privateTyping.WaitAsync(TimeSpan.FromSeconds(7));
                helper.Refresh();
                user.Refresh();
                if (helper.MainWindowTitle != "test-Piloto final" || user.MainWindowTitle != "test-meu texto!" ||
                    GetForegroundWindow() != other || UnexpectedMouse())
                    throw new TestFailureException($"independent input failed {helper.MainWindowTitle}, {user.MainWindowTitle}, {status.Text}");
                Console.WriteLine("OK private click, Home, type, Ctrl+A, paste while foreground field received separate input");
                privateTyping = await ProposeModel(new Piloto.Actions.Step("click", x: field.X, y: field.Y),
                    new Piloto.Actions.Step("press", "end"), new Piloto.Actions.Step("type", "🚀"),
                    new Piloto.Actions.Step("press", "backspace"), new Piloto.Actions.Step("press", "left"),
                    new Piloto.Actions.Step("press", "shift+left"), new Piloto.Actions.Step("type", "o"),
                    new Piloto.Actions.Step("press", "delete"));
                await ConfirmStep("clicar");
                await ConfirmStep("acrescentar");
                await ConfirmStep("acrescentar");
                await ConfirmStep("acrescentar");
                await ConfirmStep("acrescentar");
                await privateTyping.WaitAsync(TimeSpan.FromSeconds(7));
                user.Refresh();
                helper.Refresh();
                if (helper.MainWindowTitle != "test-Piloto fino" || user.MainWindowTitle != "test-meu texto!" ||
                    GetForegroundWindow() != other || UnexpectedMouse())
                    throw new TestFailureException($"private navigation failed {helper.MainWindowTitle}, {user.MainWindowTitle}, {status.Text}");
                Console.WriteLine("OK private emoji Backspace, Left, Shift+Left, replace and Delete");
                if (multiline)
                {
                    privateTyping = await ProposeModel(new Piloto.Actions.Step("click", x: field.X, y: field.Y),
                        new Piloto.Actions.Step("press", "primary+a"), new Piloto.Actions.Step("type", "um\ndois\ntrês"),
                        new Piloto.Actions.Step("press", "up"), new Piloto.Actions.Step("press", "home"),
                        new Piloto.Actions.Step("press", "shift+end"), new Piloto.Actions.Step("type", "2"));
                    await ConfirmStep("clicar");
                    await ConfirmStep("acrescentar");
                    await ConfirmStep("acrescentar");
                    await privateTyping.WaitAsync(TimeSpan.FromSeconds(7));
                    helper.Refresh();
                    user.Refresh();
                    if (helper.MainWindowTitle != "test-um|2|três" || user.MainWindowTitle != "test-meu texto!" ||
                        GetForegroundWindow() != other || UnexpectedMouse())
                        throw new TestFailureException($"private multiline failed {helper.MainWindowTitle}, {status.Text}");
                    Console.WriteLine("OK multiline private Up, Home, Shift+End, replacement without stealing focus");
                    privateTyping = await ProposeModel(new Piloto.Actions.Step("click", x: field.X, y: field.Y),
                        new Piloto.Actions.Step("press", "ctrl+end"), new Piloto.Actions.Step("press", "enter"),
                        new Piloto.Actions.Step("type", "fim"), new Piloto.Actions.Step("press", "space"),
                        new Piloto.Actions.Step("press", "left"), new Piloto.Actions.Step("press", "ctrl+shift+end"),
                        new Piloto.Actions.Step("type", "!"));
                    await ConfirmStep("clicar");
                    for (int n = 0; n < 4; n++) await ConfirmStep("acrescentar");
                    await privateTyping.WaitAsync(TimeSpan.FromSeconds(7));
                    helper.Refresh();
                    user.Refresh();
                    if (helper.MainWindowTitle != "test-um|2|três|fim!" || user.MainWindowTitle != "test-meu texto!" ||
                        GetForegroundWindow() != other || UnexpectedMouse())
                        throw new TestFailureException($"private line break failed {helper.MainWindowTitle}, {status.Text}");
                    Console.WriteLine("OK private Enter, Space and Ctrl+Shift+End preserve user input and focus");
                }
                else
                {
                    privateTyping = await ProposeModel(new Piloto.Actions.Step("click", x: field.X, y: field.Y),
                        new Piloto.Actions.Step("press", "enter"));
                    await ConfirmStep("clicar");
                    await privateTyping.WaitAsync(TimeSpan.FromSeconds(7));
                    helper.Refresh();
                    user.Refresh();
                    if (!status.Text.Contains("Unsupported background key") || helper.MainWindowTitle != "test-Piloto fino" ||
                        user.MainWindowTitle != "test-meu texto!" || GetForegroundWindow() != other || UnexpectedMouse())
                        throw new TestFailureException("private single-line Enter was not refused " + status.Text);
                    Console.WriteLine("OK private Enter refused on a single-line field");
                }
                if (moving)
                {
                    sampling.Stop();
                    if (changes < 2) throw new TestFailureException("no concurrent physical mouse movement observed");
                    Console.WriteLine($"OK private keyboard edits across {changes} physical mouse position changes");
                }
                var changed = await ProposeModel(new Piloto.Actions.Step("append_text", text: "stale", x: field.X, y: field.Y));
                if (plan?.action != "acrescentar") throw new TestFailureException("second field review missing " + status.Text);
                var fieldArea = field.Target.Area;
                using var cover = new Form
                {
                    TopMost = true, FormBorderStyle = FormBorderStyle.None,
                    StartPosition = FormStartPosition.Manual,
                    Bounds = new Rectangle((int)fieldArea.X, (int)fieldArea.Y, (int)fieldArea.Width, (int)fieldArea.Height)
                };
                cover.Show();
                await Task.Delay(100);
                await Work(true);
                await changed;
                helper.Refresh();
                if (helper.MainWindowTitle != (multiline ? "test-um|2|três|fim!" : "test-Piloto fino")) throw new TestFailureException("hidden target overwritten");
                Console.WriteLine("OK covered field remained unchanged");
            }
            finally { user.CloseMainWindow(); }
            Console.WriteLine("OK reviewed background field, preserved user window and keyboard");
            ForceForeground(h);
            await Task.Delay(220);
            var foreground = await ProposeModel(new Piloto.Actions.Step("set_value", text: "ativo", x: field.X, y: field.Y));
            if (plan?.action != "valor") throw new TestFailureException("missing foreground review " + status.Text);
            await Work(true);
            await foreground;
            helper.Refresh();
            if (helper.MainWindowTitle != "test-ativo") throw new TestFailureException("foreground field " + status.Text);
            Console.WriteLine("OK foreground set_value");
            using (driver.BeginKeyboard())
            {
                driver.CheckKeyboard();
                var initial = DesktopDriver.Recipient.Current();
                if (initial == null || initial.Window != h) throw new TestFailureException("missing recipient");
                SendMessage(h, 0x204, 2, WindowPointer.Pack(new Point(14, 44)));
                SendMessage(h, 0x205, 0, WindowPointer.Pack(new Point(14, 44)));
                if (GetForegroundWindow() != h || DesktopDriver.Recipient.Current() is not { } switched ||
                    switched.Control == initial.Control) throw new TestFailureException("fixture failed to change focus");
                try { driver.CheckKeyboard(); throw new TestFailureException("typed into a different control"); }
                catch (Piloto.Actions.PausedException) { }
            }
            Console.WriteLine("OK same-window recipient change paused keyboard");
        }
        finally { helper.CloseMainWindow(); }
    }

    async Task CheckInkEditing(FloatingBoard board)
    {
        var button = board.Dismiss!;
        var handle = WindowPointer.Pack(new Point(12, 12));
        PostMessage(button.Handle, 0x204, 2, handle);
        PostMessage(button.Handle, 0x205, 0, handle);
        await Task.Delay(250);
        var editor = board.Editor ?? throw new TestFailureException("edit layer missing");
        if (WindowFromPoint(editor.PointToScreen(new Point(editor.Width - 10, editor.Height - 10))) == editor.Handle)
            throw new TestFailureException("edit layer blocked outside app");
        void Gesture(Point a, Point b)
        {
            PostMessage(editor.Handle, 0x201, 1, WindowPointer.Pack(a));
            PostMessage(editor.Handle, 0x200, 1, WindowPointer.Pack(b));
            PostMessage(editor.Handle, 0x202, 0, WindowPointer.Pack(b));
        }
        var point = new Point(board.Width / 10, board.Height / 10);
        Gesture(point, point + new Size(25, 30));
        await Task.Delay(300);
        if (editor.Document.Marks[0].x <= 100 || editor.Document.Selected.Count != 1)
            throw new TestFailureException("edit drag missed");
        editor.ContextMenuStrip!.Show(editor, point);
        await Task.Delay(120);
        if (!editor.ContextMenuStrip.Visible || editor.ContextMenuStrip.Items.Count < 8)
            throw new TestFailureException("edit menu missing");
        editor.ContextMenuStrip.Close();
        editor.SetTool(3);
        Gesture(point, point + new Size(70, 35));
        await Task.Delay(300);
        if (editor.Document.Marks.Count != 4 || editor.Document.Marks[^1].tool != "pen3")
            throw new TestFailureException("manual pen missing");
        editor.SetTool(0);
        Gesture(point, point);
        await Task.Delay(220);
        if (editor.Document.Marks.Count != 3) throw new TestFailureException("eraser failed");
        Acts.EscapePressed();
        if (!editor.IsDisposed || board.IsDisposed || board.Marks[0].x <= 100)
            throw new TestFailureException("edit did not commit");
    }

    static async Task WaitForInk(Piloto.Actions.Annotation board)
    {
        if (!board.Revealing || board.Dismiss?.Visible != true) throw new TestFailureException("instant turn");
        var corner = board.Dismiss.Location;
        for (int i = 0; i < 150 && board.Revealing; i++) await Task.Delay(40);
        if (board.IsDisposed || board.Revealing || board.InkFrames < 3 || board.Dismiss?.Location != corner)
            throw new TestFailureException("incomplete ink or moving close button");
    }

    static async Task WaitForTargets(InteractionBoard scene)
    {
        for (int i = 0; i < 500 && !scene.Input.Visible && !scene.IsDisposed; i++) await Task.Delay(40);
        if (!scene.Input.Visible || scene.InkFrames < 2) throw new TestFailureException("missing animated introduction");
    }

    async Task CheckInput()
    {
        const string text = """
            interact:[{"marks":[{"action":"text","text":"Qual é a sua resposta?","x":400,"y":220,"size":26}],
            "targets":[{"kind":"input","id":"resposta","x":380,"y":310,"w":360,"h":125}]}]
            """;
        Task<string> Run() => Acts.Execute([new Piloto.Actions.Step("board", text)], false, CancellationToken.None);
        var original = GetForegroundWindow();
        var pending = Run();
        await Task.Delay(180);
        var scene = Application.OpenForms.OfType<InteractionBoard>().Single();
        await WaitForTargets(scene);
        var field = scene.Field ?? throw new TestFailureException("missing field");
        if (GetForegroundWindow() != original || field.Send.Enabled || scene.Command("resposta") ||
            WindowFromPoint(field.Editor.PointToScreen(new Point(5, 5))) != field.Editor.Handle)
            throw new TestFailureException("field stole focus or was not ready");
        const string value = "Teste42 ação \"A\"";
        foreach (char c in value) SendMessage(field.Editor.Handle, 0x102, c, 1);
        var saved = System.Text.Json.JsonSerializer.Serialize(scene.SaveTurn());
        if (pending.IsCompleted || saved.Contains("Teste42") || field.Editor.Text != value || !field.Send.Enabled)
            throw new TestFailureException("draft leaked or not editable");
        using (var shot = new Bitmap(field.Width, field.Height))
        {
            field.DrawToBitmap(shot, field.ClientRectangle);
            shot.Save("obj/input-field.png");
        }
        var before = field.Location;
        scene.Location += new Size(16, 12);
        if (field.Location != before + new Size(16, 12)) throw new TestFailureException("field did not follow board");
        field.Send.PerformClick();
        var feedback = await pending.WaitAsync(TimeSpan.FromSeconds(3));
        if (!feedback.Contains(System.Text.Json.JsonSerializer.Serialize(value)) || !field.IsDisposed)
            throw new TestFailureException(feedback);
        pending = Run();
        await Task.Delay(180);
        scene = Application.OpenForms.OfType<InteractionBoard>().Single();
        await WaitForTargets(scene);
        field = scene.Field!;
        field.Editor.Text = "discard";
        var close = scene.Dismiss!;
        PostMessage(close.Handle, 0x201, 1, WindowPointer.Pack(new Point(12,12)));
        PostMessage(close.Handle, 0x202, 0, WindowPointer.Pack(new Point(12,12)));
        try { await pending.WaitAsync(TimeSpan.FromSeconds(2)); throw new TestFailureException("X submitted draft"); }
        catch (OperationCanceledException) { }
        if (!field.IsDisposed) throw new TestFailureException("orphan input field");
        Console.WriteLine("OK input field, no autofocus, private draft, explicit submission, board move and X");

        const string form = """
            interact:[{"marks":[{"action":"text","text":"Escolha dois nomes","x":350,"y":150,"size":26}],
            "targets":[{"kind":"input","id":"segundo","x":350,"y":530,"w":340,"h":125},
                       {"kind":"input","id":"primeiro","x":350,"y":250,"w":340,"h":125}]}]
            """;
        pending = Acts.Execute([new Piloto.Actions.Step("board", form)], false, CancellationToken.None);
        await Task.Delay(180);
        scene = Application.OpenForms.OfType<InteractionBoard>().Single();
        await WaitForTargets(scene);
        var first = scene.Fields[0];
        var last = scene.Fields[1];
        if (first.Id != "primeiro" || last.Id != "segundo" || first.Send.Visible || !last.Send.Visible ||
            scene.Command("segundo")) throw new TestFailureException("input order or submission");
        first.Editor.Text = "Rascunho";
        last.Editor.Text = " ";
        last.Send.PerformClick();
        if (last.Send.Enabled || pending.IsCompleted) throw new TestFailureException("accepted blank second field");
        last.Editor.Text = "Nina";
        first.Editor.Text = "José";
        var draft = System.Text.Json.JsonSerializer.Serialize(scene.SaveTurn());
        if (draft.Contains("Nina") || !last.Send.Enabled) throw new TestFailureException("draft or button");
        first.Activate();
        first.Editor.Focus();
        PostMessage(first.Editor.Handle, 0x100, 9, 1);
        await Task.Delay(180);
        if (!last.Editor.Focused) throw new TestFailureException("Tab did not advance to next answer");
        last.Send.PerformClick();
        feedback = await pending.WaitAsync(TimeSpan.FromSeconds(3));
        using var json = System.Text.Json.JsonDocument.Parse(feedback[feedback.IndexOf('{')..]);
        var items = json.RootElement.GetProperty("responses");
        if (items.GetArrayLength() != 2 || items[0].GetProperty("id").GetString() != "primeiro" ||
            items[0].GetProperty("value").GetString() != "José" || items[1].GetProperty("id").GetString() != "segundo" ||
            items[1].GetProperty("value").GetString() != "Nina" || !first.IsDisposed || !last.IsDisposed)
            throw new TestFailureException("mismatched written answers");
        Console.WriteLine("OK two fields, visual Tab order, no partial submission, edited response pairs and cleanup");
    }

    async Task CheckSketch()
    {
        const string text = """
            interact:[{"marks":[{"action":"text","text":"Enviar","x":720,"y":700}],
            "targets":[{"kind":"sketch","id":"área","x":500,"y":200,"w":380,"h":400},
            {"kind":"undo","id":"voltar","x":500,"y":690,"w":100,"h":80},
            {"kind":"clear","id":"limpar","x":600,"y":690,"w":100,"h":80},
            {"kind":"submit","id":"enviar","x":700,"y":690,"w":100,"h":80}]}]
            """;
        Task<string> Run() => Acts.Execute([new Piloto.Actions.Step("board", text)], false, CancellationToken.None);
        var pending = Run();
        await Task.Delay(180);
        var scene = Application.OpenForms.OfType<InteractionBoard>().Single();
        await WaitForTargets(scene);
        var pad = scene.Pad ?? throw new TestFailureException("missing sketch region");
        if (WindowFromPoint(pad.PointToScreen(new Point(25, 25))) != pad.Handle ||
            scene.Command("área") || !scene.Command("enviar") || pending.IsCompleted)
            throw new TestFailureException("empty sketch or input layer");
        async Task Stroke()
        {
            PostMessage(pad.Handle, 0x201, 1, WindowPointer.Pack(new Point(15, 20)));
            PostMessage(pad.Handle, 0x200, 1, WindowPointer.Pack(new Point(80, 130)));
            PostMessage(pad.Handle, 0x202, 0, WindowPointer.Pack(new Point(160, 20)));
            await Task.Delay(130);
        }
        await Stroke();
        await Stroke();
        if (pad.Ink.Strokes.Count != 2 || pad.Ink.Drawing || !scene.Command("voltar") || pad.Ink.Strokes.Count != 1 ||
            !scene.Command("limpar") || pad.Ink.Strokes.Count != 0 || pending.IsCompleted)
            throw new TestFailureException("stroke, undo or clear");
        await Stroke();
        if (pad.Ink.Strokes.Single().Count != 3 || pending.IsCompleted) throw new TestFailureException("sketch sent early");
        var send = new Point(scene.Width * 750 / 1000, scene.Height * 730 / 1000);
        PostMessage(scene.Input.Handle, 0x201, 1, WindowPointer.Pack(send));
        PostMessage(scene.Input.Handle, 0x202, 0, WindowPointer.Pack(send));
        string output = await pending.WaitAsync(TimeSpan.FromSeconds(2));
        if (!output.Contains("\"paths\":[[[") || !pad.IsDisposed) throw new TestFailureException(output);
        pending = Run();
        await Task.Delay(180);
        var cancel = Application.OpenForms.OfType<InteractionBoard>().Single();
        await WaitForTargets(cancel);
        var close = cancel.Dismiss!;
        PostMessage(close.Handle, 0x201, 1, WindowPointer.Pack(new Point(12,12)));
        PostMessage(close.Handle, 0x202, 0, WindowPointer.Pack(new Point(12,12)));
        try { await pending.WaitAsync(TimeSpan.FromSeconds(2)); throw new TestFailureException("X sent sketch"); }
        catch (OperationCanceledException) { }
        if (!cancel.Pad!.IsDisposed) throw new TestFailureException("orphan sketch");
        Console.WriteLine("OK freehand input, undo, clear, submit and cancel");
    }

    async Task CheckGravity()
    {
        var sceneData = "interact:" + File.ReadAllText("docs/gravidade.json");
        var pending = Acts.Execute([new Piloto.Actions.Step("board", sceneData)], false, CancellationToken.None);
        await Task.Delay(160);
        var scene = Application.OpenForms.OfType<InteractionBoard>().Single();
        await WaitForTargets(scene);
        var sprite = Application.OpenForms.OfType<MotionLayer.Sprite>().Single();
        var handle = sprite.Handle;
        await Task.Delay(350);
        var before = sprite.Location;
        int frames = scene.Frames;
        void Toggle()
        {
            var center = new Point(scene.Width * 385 / 1000, scene.Height * 856 / 1000);
            if (WindowFromPoint(scene.Input.PointToScreen(center)) != scene.Input.Handle)
                throw new TestFailureException("toggle blocked");
            SendMessage(scene.Input.Handle, 0x201, 1, WindowPointer.Pack(center));
            SendMessage(scene.Input.Handle, 0x202, 0, WindowPointer.Pack(center));
        }
        Toggle();
        if (scene.Input.Visible || sprite.IsDisposed || sprite.Location != before)
            throw new TestFailureException("position reset on gravity switch");
        await Task.Delay(240);
        if (scene.Input.Visible || scene.Frames <= frames || sprite.Top <= before.Y || sprite.Left == before.X)
            throw new TestFailureException("physics stopped while writing");
        await WaitForTargets(scene);
        Toggle();
        if (scene.Input.Visible) throw new TestFailureException("gravity off");
        await WaitForTargets(scene);
        if (sprite.IsDisposed || sprite.Handle != handle || !scene.Command("Concluir"))
            throw new TestFailureException("lost sprite during transition");
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(3));
        if (!sprite.IsDisposed || !result.Contains("bola", StringComparison.Ordinal))
            throw new TestFailureException("gravity cleanup");
        Console.WriteLine("OK continuous motion through two animated gravity changes");
    }

    async Task CheckZones()
    {
        const string text = """
            interact:[{"marks":[{"action":"box","x":700,"y":300,"w":150,"h":200},
            {"action":"text","text":"Pontos {score}","x":510,"y":100},
            {"action":"text","text":"Fim","x":700,"y":700}],
            "targets":[{"id":"Fim","x":700,"y":700,"w":100,"h":70}],
            "motion":{"x":500,"y":200,"w":460,"h":430,"bodies":[
            {"id":"bola","size":42,"x":580,"y":400,"marks":[{"action":"ellipse","x":20,"y":20,"w":960,"h":960,"fill":"#78C6FF"}]}],
            "zones":[{"id":"azul","body":"bola","x":700,"y":300,"w":150,"h":200,"points":3,"next":0},
            {"id":"verde","body":"bola","x":850,"y":300,"w":100,"h":200,"points":5}]}}]
            """;
        var pending = Acts.Execute([new Piloto.Actions.Step("board", text)], false, CancellationToken.None);
        await Task.Delay(180);
        var scene = Application.OpenForms.OfType<InteractionBoard>().Single();
        await WaitForTargets(scene);
        async Task Drop(int x)
        {
            var sprite = Application.OpenForms.OfType<MotionLayer.Sprite>().Single();
            var center = new Point(21, 21);
            PostMessage(sprite.Handle, 0x201, 1, WindowPointer.Pack(center));
            await Task.Delay(50);
            var end = sprite.PointToClient(scene.PointToScreen(new Point(scene.Width * x / 1000, scene.Height * 400 / 1000)));
            PostMessage(sprite.Handle, 0x200, 1, WindowPointer.Pack(end));
            await Task.Delay(180);
            if (sprite.IsDisposed || pending.IsCompleted) throw new TestFailureException("premature zone");
            PostMessage(sprite.Handle, 0x202, 0, WindowPointer.Pack(center));
            await Task.Delay(250);
            if (!sprite.IsDisposed) throw new TestFailureException("missed zone");
        }
        await Drop(760);
        if (scene.Score != 3 || pending.IsCompleted) throw new TestFailureException("local score");
        await WaitForTargets(scene);
        await Drop(900);
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(2));
        if (!result.Contains("Final score: 8.") || !result.Contains("verde") || !result.Contains("azul"))
            throw new TestFailureException(result);
        Console.WriteLine("OK local round, scoring and final motion event");
    }

    async Task CheckMotion()
    {
        const string text = """
            interact:[{"marks":[{"action":"box","x":520,"y":200,"w":420,"h":410},
            {"action":"text","x":700,"y":680,"text":"Concluir"}],
            "targets":[{"id":"Concluir","x":680,"y":660,"w":160,"h":80}],
            "motion":{"x":520,"y":200,"w":420,"h":410,"bodies":[
            {"id":"bola","size":64,"x":600,"y":320,"vx":170,"gravity":360,"bounce":0.8,
            "marks":[{"action":"ellipse","x":50,"y":50,"w":900,"h":900,"fill":"#52BEFA"}]}]}}]
            """;
        var pending = Acts.Execute([new Piloto.Actions.Step("board", text)], false, CancellationToken.None);
        await Task.Delay(150);
        if (pending.IsCompleted) throw new TestFailureException(await pending);
        var scene = Application.OpenForms.OfType<InteractionBoard>().Single();
        if (scene.Frames != 0 || scene.Command("Concluir") || Application.OpenForms.OfType<MotionLayer.Sprite>().Any())
            throw new TestFailureException("physics or input during intro");
        var corner = scene.Dismiss?.Location;
        await WaitForTargets(scene);
        if (corner == null || scene.Dismiss?.Location != corner) throw new TestFailureException("moving X at handoff");
        Console.WriteLine($"Motion intro: {scene.InkFrames} ink frames before interaction");
        var sprite = Application.OpenForms.OfType<MotionLayer.Sprite>().Single();
        var start = sprite.Location;
        int frames = scene.Frames;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await Task.Delay(1000);
        Console.WriteLine($"Motion: {scene.Frames - frames} UI ticks in {watch.ElapsedMilliseconds} ms; displacement {sprite.Left - start.X},{sprite.Top - start.Y}px");
        if (scene.Frames - frames < 5 || start == sprite.Location || pending.IsCompleted)
            throw new TestFailureException("physics did not advance");
        const string file = "obj/moving.pilotopartida";
        if (!scene.WithPausedTurn(savedTurn =>
        {
            var ticks = scene.Frames;
            var deadline = Environment.TickCount64 + 150;
            while (Environment.TickCount64 < deadline)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
            if (scene.Frames != ticks || scene.ReplyTurn != null || scene.Answer.IsCompleted)
                throw new TestFailureException("game advanced in modal save loop");
            savedTurn.Write(file);
        })) throw new TestFailureException("could not pause moving game");
        var frozen = scene.Frames;
        await Task.Delay(150);
        if (scene.Frames <= frozen) throw new TestFailureException("game remained paused after save");
        var center = new Point(sprite.Width / 2, sprite.Height / 2);
        if (WindowFromPoint(sprite.PointToScreen(center)) != sprite.Handle) throw new TestFailureException("sprite blocked");
        PostMessage(sprite.Handle, 0x201, 1, WindowPointer.Pack(center));
        await Task.Delay(80);
        var held = sprite.Location;
        await Task.Delay(100);
        if (held != sprite.Location) throw new TestFailureException("held body moved");
        PostMessage(sprite.Handle, 0x200, 1, WindowPointer.Pack(center - new Size(45, 15)));
        await Task.Delay(90);
        if (held == sprite.Location) throw new TestFailureException("body drag failed");
        PostMessage(sprite.Handle, 0x202, 0, WindowPointer.Pack(center));
        await Task.Delay(100);
        if (!Acts.Driver.AnswerChoice("Concluir")) throw new TestFailureException("motion answer missing");
        var feedback = await pending.WaitAsync(TimeSpan.FromSeconds(3));
        if (!sprite.IsDisposed || !scene.IsDisposed || !feedback.Contains("bola", StringComparison.Ordinal))
            throw new TestFailureException("motion cleanup or positions missing");

        var saved = Piloto.Actions.InteractionArchive.Read(file);
        using (var restored = new InteractionBoard(Piloto.Desktop.Monitors.All, saved.Scenes))
        {
            await restored.RestoreTurn(saved, CancellationToken.None);
            var initial = restored.SaveTurn().Physics!;
            if (!initial.Bodies.SequenceEqual(saved.Physics!.Bodies) || restored.Frames != 0)
                throw new TestFailureException("restored motion changed before first tick");
            var ball = Application.OpenForms.OfType<MotionLayer.Sprite>().Single();
            var before = ball.Location;
            await Task.Delay(250);
            if (restored.Frames < 2 || before == ball.Location || restored.Answer.IsCompleted)
                throw new TestFailureException("restored motion did not advance");
            Console.WriteLine($"OK restored moving ball, {restored.Frames} ticks after reopen");
        }

        using var stop = new CancellationTokenSource();
        var aborted = Acts.Execute([new Piloto.Actions.Step("board", text)], false, stop.Token);
        await Task.Delay(180);
        var intro = Application.OpenForms.OfType<InteractionBoard>().Single();
        stop.Cancel();
        try { await aborted.WaitAsync(TimeSpan.FromSeconds(3)); throw new TestFailureException("motion survived cancellation"); }
        catch (OperationCanceledException) { }
        if (!intro.IsDisposed || !intro.Input.IsDisposed || Application.OpenForms.OfType<MotionLayer.Sprite>().Any())
            throw new TestFailureException("cancelled motion leaked windows");
    }

    async Task CheckInteraction()
    {
        const string text = """
            interact:[
              {"marks":[{"action":"text","text":"Começar","x":700,"y":300}],
               "targets":[{"id":"Começar","x":700,"y":300,"w":150,"h":100,"next":1}]},
              {"marks":[{"action":"text","id":"letra","text":"Arraste","x":500,"y":400},{"action":"ellipse","x":760,"y":400,"w":100,"h":100}],
               "targets":[{"id":"origem","carry":["letra"],"x":500,"y":400,"w":150,"h":100,"drops":{"origem":0}},{"id":"fim","x":760,"y":400,"w":100,"h":100}]}]
            """;
        Task<string> Run() => Acts.Execute([new Piloto.Actions.Step("board", text)], false, CancellationToken.None);
        var pending = Run();
        await Task.Delay(200);
        var scene = Application.OpenForms.OfType<InteractionBoard>().Single();
        await WaitForTargets(scene);
        var layer = scene.Input;
        Point At(int x, int y) => new(layer.Width * x / 1000, layer.Height * y / 1000);
        void Gesture(Point start, Point end)
        {
            if (WindowFromPoint(layer.PointToScreen(start)) != layer.Handle) throw new TestFailureException("target missed");
            PostMessage(layer.Handle, 0x201, 1, WindowPointer.Pack(start));
            PostMessage(layer.Handle, 0x202, 0, WindowPointer.Pack(end));
        }
        if (WindowFromPoint(layer.PointToScreen(At(100, 600))) == layer.Handle || scene.Dismiss?.Visible != true)
            throw new TestFailureException("empty space blocked or missing X");
        Gesture(At(750, 350), At(750, 350));
        await Task.Delay(250);
        if (pending.IsCompleted) throw new TestFailureException("local transition returned early");
        if (layer.Visible || scene.Command("fim")) throw new TestFailureException("accepted gesture before ink");
        if (WindowFromPoint(scene.PointToScreen(At(750, 350))) != scene.Guard.Handle ||
            WindowFromPoint(scene.PointToScreen(At(550, 450))) != scene.Guard.Handle ||
            WindowFromPoint(scene.PointToScreen(At(100, 600))) == scene.Guard.Handle)
            throw new TestFailureException("missing protection across transition");
        Console.WriteLine("OK old and new targets protected during transition");
        await WaitForTargets(scene);
        Gesture(At(550, 450), At(600, 450));
        await Task.Delay(150);
        await WaitForTargets(scene);
        if (pending.IsCompleted || !Acts.Driver.AnswerChoice("começar")) throw new TestFailureException("local drop missed");
        await WaitForTargets(scene);
        var source = At(550, 450);
        var middle = At(670, 450);
        var finish = At(800, 450);
        var anchor = scene.Dismiss.Location;
        async Task BeginDrag()
        {
            PostMessage(layer.Handle, 0x201, 1, WindowPointer.Pack(source));
            await Task.Delay(50);
            PostMessage(layer.Handle, 0x200, 1, WindowPointer.Pack(middle));
            await Task.Delay(140);
            if (scene.MovingPiece?.Visible != true || pending.IsCompleted || !layer.Capture ||
                scene.Command("fim") || scene.Dismiss.Location != anchor)
                throw new TestFailureException("missing drag preview or competing input");
        }
        await BeginDrag();
        var cancelledPiece = scene.MovingPiece!;
        layer.Capture = false;
        await Task.Delay(100);
        if (!cancelledPiece.IsDisposed || scene.Artwork[0].x != 500 || pending.IsCompleted)
            throw new TestFailureException("capture loss changed artwork");
        await BeginDrag();
        var piece = scene.MovingPiece!;
        var before = piece.Location;
        PostMessage(layer.Handle, 0x200, 1, WindowPointer.Pack(finish));
        await Task.Delay(120);
        if (piece.Left - before.X != finish.X - middle.X || WindowFromPoint(layer.PointToScreen(finish)) != layer.Handle)
            throw new TestFailureException("drag offset or transparent piece");
        PostMessage(layer.Handle, 0x202, 0, WindowPointer.Pack(finish));
        string reply = await pending.WaitAsync(TimeSpan.FromSeconds(3));
        if (!piece.IsDisposed || scene.Artwork[0].x is not (> 748 and < 752) || scene.Artwork[1].x != 760)
            throw new TestFailureException("drag did not move just the source");
        Console.WriteLine("OK drag preview, capture loss, release and cleanup");
        if (!scene.IsDisposed || !layer.IsDisposed || !reply.Contains("\"drop\":\"fim\"", StringComparison.Ordinal) ||
            !reply.Contains("\"gesture\":\"drag\"", StringComparison.Ordinal)) throw new TestFailureException(reply);
        chatBusy = true;
        var again = Run();
        await Task.Delay(200);
        var retained = Application.OpenForms.OfType<InteractionBoard>().Single();
        await WaitForTargets(retained);
        if (!Acts.Driver.AnswerChoice("começar")) throw new TestFailureException("missed transition");
        await WaitForTargets(retained);
        if (!Acts.Driver.AnswerChoice("fim") ||
            !(await again.WaitAsync(TimeSpan.FromSeconds(3))).Contains("\"gesture\":\"label\"", StringComparison.Ordinal))
            throw new TestFailureException("labels not recognized");
        if (!retained.Visible || Acts.Driver.AnswerChoice("fim")) throw new TestFailureException("accepted duplicate or hid pending result");
        var window = retained.Handle;
        var nextTurn = Run();
        await Task.Delay(150);
        if (retained.IsDisposed || retained.Handle != window || retained.Input.Visible ||
            retained.Answer.IsCompleted || Acts.Driver.AnswerChoice("fim"))
            throw new TestFailureException("lost canvas or stale answer");
        await WaitForTargets(retained);
        if (!retained.Command("começar")) throw new TestFailureException("missing second turn");
        await Task.Delay(100);
        chatBusy = false;
        var close = retained.Dismiss!;
        PostMessage(close.Handle, 0x201, 1, WindowPointer.Pack(new Point(12,12)));
        PostMessage(close.Handle, 0x202, 0, WindowPointer.Pack(new Point(12,12)));
        try { await nextTurn.WaitAsync(TimeSpan.FromSeconds(3)); throw new TestFailureException("X did not cancel"); }
        catch (OperationCanceledException) { }
        if (!retained.IsDisposed || !retained.Input.IsDisposed) throw new TestFailureException("leaked turn");
        Console.WriteLine("OK local transitions, model turn on same window and X during drawing");
    }

    async Task CheckChoices()
    {
        await CheckTimedScene();
        await CheckSketch();
        await CheckMotion();
        await CheckGravity();
        await CheckZones();
        await CheckInteraction();
        static void ClickOption(ChoiceBoard board, int index)
        {
            var row = board.Row(index);
            var center = new Point(row.Left + row.Width / 2, row.Top + row.Height / 2);
            if (WindowFromPoint(board.PointToScreen(center)) != board.Handle) throw new TestFailureException("missing hit region");
            PostMessage(board.Handle, 0x201, 1, WindowPointer.Pack(center));
            PostMessage(board.Handle, 0x202, 0, WindowPointer.Pack(center));
        }
        input.Text = "Vamos jogar pedra, papel e tesoura?";
        await Work(false);
        var hand = Application.OpenForms.OfType<ChoiceBoard>().Single();
        await WaitForInk(hand);
        using (var frame = hand.RenderTurn()) frame.Save("obj/hand-options.png");
        ClickOption(hand, 2);
        await Task.Delay(100);
        if (hand.ShowingResult) throw new TestFailureException("early reveal");
        var picked = hand.TurnMarks()[0];
        await Task.Delay(1200);
        if (!hand.ShowingResult || !picked.Equals(hand.TurnMarks()[0]))
            throw new TestFailureException("missing reveal or changed player choice");
        await WaitForInk(hand);
        using (var frame = hand.RenderTurn()) frame.Save("obj/hand-result.png");
        ClickOption(hand, 0);
        await Task.Delay(100);
        if (hand.ShowingResult || !Acts.Driver.BoardCommand("Papel")) throw new TestFailureException("new round");
        hand.Dispose();
        const string quiz = """choose:{"question":"Qual é a capital do Brasil?","options":["Salvador","Brasília","Recife"]}""";
        var pending = Acts.Execute([new Piloto.Actions.Step("board", quiz)], false, CancellationToken.None);
        await Task.Delay(200);
        if (pending.IsCompleted) throw new TestFailureException("did not wait for answer");
        var question = Application.OpenForms.OfType<ChoiceBoard>().Single();
        await WaitForInk(question);
        if (pending.IsCompleted) throw new TestFailureException("answered without click");
        ClickOption(question, 1);
        var reply = await pending.WaitAsync(TimeSpan.FromSeconds(3));
        if (!question.IsDisposed || !reply.Contains("\"index\":2", StringComparison.Ordinal))
            throw new TestFailureException("wrong answer returned");
        using var stop = new CancellationTokenSource();
        var cancelled = Acts.Execute([new Piloto.Actions.Step("board", quiz)], false, stop.Token);
        await Task.Delay(150);
        stop.Cancel();
        try { await cancelled; throw new TestFailureException("choice survived cancellation"); }
        catch (OperationCanceledException) { }
        if (Acts.Driver.HasBoard) throw new TestFailureException("stale choices");
    }

    /// <summary>On Shown, shows the cursor at the pointer, follows a new point and hides it.</summary>
    public void TestCursor()
    {
        Shown += async (_, _) =>
        {
            try
            {
                await Task.Delay(120);
                if (Environment.GetCommandLineArgs().Contains("--pixel-only")) { await PaintedLabel(); return; }
                Console.WriteLine($"Cursor: {(CursorOverlay.HasCuaIcon ? "installed CUACursor.tiff" : "fallback")}");
                CheckBlackCursor();
                if (Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--recovery-id=", StringComparison.Ordinal)) is string recovery)
                {
                    await CheckTurnRecovery(recovery.Split('=')[1], Environment.GetCommandLineArgs().Contains("--resume-turn"));
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--input-only")) { await CheckInput(); return; }
                if (Environment.GetCommandLineArgs().Contains("--drive-only")) { await CheckDrive(); return; }
                if (Environment.GetCommandLineArgs().Contains("--timer-only")) { await CheckTimedScene(); return; }
                if (Environment.GetCommandLineArgs().Contains("--hover-only"))
                {
                    Acts.ApplyPointerMode("independent");
                    await IndependentHover(Acts.Driver);
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--web-field-only"))
                {
                    Acts.ApplyPointerMode("independent");
                    await WebField();
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--rich-field"))
                {
                    Acts.ApplyPointerMode("independent");
                    await RichField(Acts.Driver);
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--two-fields"))
                {
                    Acts.ApplyPointerMode("independent");
                    await SameWindowFields(Acts.Driver);
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--field-only"))
                {
                    Acts.ApplyPointerMode("independent");
                    await IndependentClick(Acts.Driver);
                    return;
                }
                var overlay = CursorOverlay.Shared;
                var start = new Point(400, 300);

                overlay.ShowAt(start);
                await Task.Delay(200);
                var at = overlay.WindowPosition;
                if (!overlay.Visible || Math.Abs(at.X - start.X) > 2 || Math.Abs(at.Y - start.Y) > 2)
                    throw new TestFailureException($"shown at {at}, expected {start}");
                var next = new Point(start.X + 240, start.Y + 120);

                overlay.Follow(next);
                await Task.Delay(500);
                at = overlay.WindowPosition;
                if (Math.Abs(at.X - next.X) > 2 || Math.Abs(at.Y - next.Y) > 2)
                {
                    GetWindowRect(overlay.Handle, out var actual);
                    throw new TestFailureException($"followed to {at}, expected {next}, native {actual.x},{actual.y}, {actual.right-actual.x}x{actual.bottom-actual.y}");
                }
                var priorPointer = Cursor.Position;
                overlay.PressAt(next);
                if (overlay.WindowPosition != next) throw new TestFailureException("hotspot changed on press");
                overlay.Follow(start);
                await overlay.Arrive(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(1));
                if (overlay.WindowPosition != start || Cursor.Position != priorPointer)
                    throw new TestFailureException($"flight missed hotspot {overlay.WindowPosition} or moved physical pointer");
                overlay.Track(next);
                if (overlay.WindowPosition != next) throw new TestFailureException("drag lag");
                await Task.Delay(330);
                Console.WriteLine("OK independent flight, click hotspot, drag and physical pointer");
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
                var area = overlay.Bounds;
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
                overlay.ShowAt(start);
                await Task.Delay(60);
                if (!overlay.Visible) throw new TestFailureException("second batch invisible");
                overlay.HideOverlay();
                if (Environment.GetCommandLineArgs().Contains("--flight-only"))
                {
                    Console.WriteLine("OK cursor status, capture exclusion and second batch");
                    return;
                }
                Acts.ApplyPointerMode("independent");
                Piloto.Actions.IDesktop driver = Acts.Driver;
                var batch = Acts.Execute([new Piloto.Actions.Step("line", null, 100, 120, 150, 140),
                    new Piloto.Actions.Step("box", "Atenção", 310, 280, 150, 100)], false, CancellationToken.None);
                await Task.Delay(180);
                var line = Application.OpenForms.OfType<Piloto.Actions.Annotation>().Single();
                if (!line.Revealing || batch.IsCompleted) throw new TestFailureException("simultaneous pens");
                await batch.WaitAsync(TimeSpan.FromSeconds(6));
                var pair = Application.OpenForms.OfType<Piloto.Actions.Annotation>().ToArray();
                if (pair.Length != 2 || pair.Any(a => a.Revealing || a.InkFrames < 3 || a.Dismiss?.Visible != true))
                    throw new TestFailureException("unfinished highlights");
                Acts.Driver.ClearMarks();
                using (var cancel = new CancellationTokenSource())
                {
                    var pending = driver.Annotate(new Piloto.Actions.Step("label", "Fechar", 300, 200), cancel.Token);
                    cancel.Cancel();
                    try { await pending; throw new TestFailureException("ignored cancel"); }
                    catch (OperationCanceledException) { }
                    if (Application.OpenForms.OfType<Piloto.Actions.Annotation>().Any())
                        throw new TestFailureException("leftover highlight");
                }
                Console.WriteLine("OK sequential highlights and pen cancellation");
                var physical = Cursor.Position;
                driver.Move(start);
                driver.Drag(next);
                if (driver.Cursor() != next || Cursor.Position != physical) throw new TestFailureException("shared pointer");
                input.Text = "Vamos jogar um jogo da velha?";
                await Work(false);
                await Task.Delay(150);
                var board = Application.OpenForms.OfType<FloatingBoard>().Single();
                await WaitForInk(board);
                var grid = board.Grid;
                var a1 = new Point(grid.Left + grid.Width/6, grid.Top + grid.Height/6);
                if (WindowFromPoint(board.PointToScreen(a1)) != board.Handle ||
                    WindowFromPoint(board.PointToScreen(new Point(5, 5))) == board.Handle)
                    throw new TestFailureException("board hit testing");
                using (var image = board.GameFrame())
                {
                    if (image.GetPixel(10,10).A != 0 || image.GetPixel(a1.X,a1.Y).A > 1)
                        throw new TestFailureException("opaque board");
                    image.Save("obj/board-test.png");
                }
                PostMessage(board.Handle, 0x201, 1, WindowPointer.Pack(a1));
                PostMessage(board.Handle, 0x202, 0, WindowPointer.Pack(a1));
                await Task.Delay(120);
                if (board.Cell(0) != 'X' || board.Cell(4) != 0) throw new TestFailureException("agent moved too soon");
                board.Command("b1");
                if (board.Cell(1) != 0) throw new TestFailureException("second X before O");
                await Task.Delay(1400);
                if (board.Cell(4) != 'O') throw new TestFailureException("game response");
                board.Command("b1");
                if (board.Cell(1) != 0) throw new TestFailureException("move during O stroke");
                await WaitForInk(board);
                input.Text = "Jogar de novo";
                await Work(false);
                if (board.Cell(0) != 0) throw new TestFailureException("game reset");
                input.Text = "B2";
                await Work(false);
                if (board.Cell(4) != 'X') throw new TestFailureException("coordinate");
                input.Text = "Quadro: Lista de hoje";
                await Work(false);
                var game = board;
                board = Application.OpenForms.OfType<FloatingBoard>().Single(b => !b.Interactive);
                if (board.Interactive || !board.Visible) throw new TestFailureException("board note");
                await WaitForInk(board);
                const string scene = """draw:[{"action":"arrow","x":100,"y":100,"x2":350,"y2":250},{"action":"text","text":"Aqui","x":100,"y":55},{"action":"ellipse","x":350,"y":240,"w":45,"h":50}]""";
                var playback = Acts.Execute([new Piloto.Actions.Step("board", scene)], false, CancellationToken.None);
                await Task.Delay(190);
                var active = Application.OpenForms.OfType<FloatingBoard>().Single(b => b.Scene);
                if (playback.IsCompleted || active.InkFrames < 2 || active.Dismiss?.Visible != true)
                    throw new TestFailureException("missing progressive ink or close button");
                var corner = active.Dismiss.Location;
                await playback.WaitAsync(TimeSpan.FromSeconds(8));
                if (active.Dismiss.Location != corner) throw new TestFailureException("moving X");
                const string more = """add:[{"action":"line","x":300,"y":450,"x2":950,"y2":850}]""";
                using var stopInk = new CancellationTokenSource();
                var extra = Acts.Execute([new Piloto.Actions.Step("board", more)], false, stopInk.Token);
                await Task.Delay(180);
                stopInk.Cancel();
                try { await extra; throw new TestFailureException("add survived cancellation"); }
                catch (OperationCanceledException) { }
                if (active.IsDisposed || active.Dismiss.Location != corner) throw new TestFailureException("lost existing ink");
                var second = Acts.Execute([new Piloto.Actions.Step("board", scene)], false, CancellationToken.None);
                await Task.Delay(150);
                var closing = Application.OpenForms.OfType<FloatingBoard>().Single(b => b.Scene && b != active);
                var button = closing.Dismiss!;
                var hit = new Point(button.Width / 2, button.Height / 2);
                PostMessage(button.Handle, 0x201, 1, WindowPointer.Pack(hit));
                PostMessage(button.Handle, 0x202, 0, WindowPointer.Pack(hit));
                try { await second.WaitAsync(TimeSpan.FromSeconds(2)); throw new TestFailureException("X did not stop ink"); }
                catch (OperationCanceledException) { }
                if (!closing.IsDisposed || !button.IsDisposed || active.IsDisposed) throw new TestFailureException("ink cleanup");
                var note = board;
                board = Application.OpenForms.OfType<FloatingBoard>().Single(b => b.Scene);
                if (WindowFromPoint(board.PointToScreen(new Point(board.Width / 10, board.Height / 10))) == board.Handle)
                    throw new TestFailureException("ink intercepts clicks");
                var beforeEdit = board.Target;
                await CheckInkEditing(board);
                if (beforeEdit == board.Target || !Acts.Driver.InkHints(true).Contains($"{board.Number} edited"))
                    throw new TestFailureException("missing edit feedback");
                var drag = board.Dismiss!;
                var origin = board.Location;
                var startDrag = new Point(12,12);
                PostMessage(drag.Handle, 0x201, 1, WindowPointer.Pack(startDrag));
                PostMessage(drag.Handle, 0x200, 1, WindowPointer.Pack(new Point(44, 54)));
                PostMessage(drag.Handle, 0x202, 0, WindowPointer.Pack(startDrag));
                await Task.Delay(90);
                if (board.IsDisposed || board.Location == origin) throw new TestFailureException("drag by X");
                string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".pilotoquadro");
                try
                {
                    board.Archive("Teste").Write(file);
                    Acts.Driver.OpenArchive(file);
                    var reopened = Application.OpenForms.OfType<FloatingBoard>().Single(b => b.Scene && b != board);
                    if (reopened.Location != board.Location || reopened.Marks.Count != board.Marks.Count ||
                        reopened.Marks[0].x != board.Marks[0].x || reopened.Dismiss?.Visible != true)
                        throw new TestFailureException("reopened geometry differs");
                    var hints = Acts.Driver.InkHints(true);
                    if (!hints.Contains($"{board.Number} moved") || !hints.Contains($"{closing.Number} closed") ||
                        !hints.Contains($"{board.Target} offset=") || hints.Contains("Aqui") || hints.Contains("Teste") ||
                        Acts.Driver.InkHints(false) != "") throw new TestFailureException("drawing hints");
                    string erase = "add@" + board.Target + """:[{"action":"erase","id":"#1"}]""";
                    var editStep = new Piloto.Actions.Step("board", erase);
                    await driver.Draw(editStep, Piloto.Actions.InkMark.Parse(erase)!, CancellationToken.None);
                    if (board.Marks.Count != 2 || reopened.Marks.Count != 3) throw new TestFailureException("wrong drawing changed");
                    try
                    {
                        await driver.Draw(editStep, Piloto.Actions.InkMark.Parse(erase)!, CancellationToken.None);
                        throw new TestFailureException("stale drawing address accepted");
                    }
                    catch (InvalidDataException) { }
                    reopened.Dispose();
                }
                finally { File.Delete(file); }
                foreach (var drawing in new[] { board, game })
                {
                    var close = drawing.Dismiss ?? throw new TestFailureException("missing X");
                    var center = new Point(close.Width / 2, close.Height / 2);
                    if (WindowFromPoint(close.PointToScreen(center)) != close.Handle)
                        throw new TestFailureException("unreachable X");
                    PostMessage(close.Handle, 0x201, 1, WindowPointer.Pack(center));
                    PostMessage(close.Handle, 0x202, 0, WindowPointer.Pack(center));
                    await Task.Delay(80);
                    if (!drawing.IsDisposed || !close.IsDisposed || !note.Visible)
                        throw new TestFailureException("close one drawing");
                }
                Acts.EscapePressed();
                if (Acts.Driver.HasBoard) throw new TestFailureException("board escape");
                await CheckChoices();
                await IndependentClick(driver);
                await PaintedLabel();
                Console.WriteLine("OK cursor and board");
            }
            catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
            finally { CursorOverlay.Shared.HideOverlay(); Close(); }
        };
    }
}