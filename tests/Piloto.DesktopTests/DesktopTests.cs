using System.Diagnostics;
using Piloto.Actions;
namespace Piloto.DesktopTests;
/// <summary>
/// The part with the --overlay-test, --review-test, --tray-test and --desktop modes, the --fixture window and the ForceForeground and
/// ProposeModel helpers.
/// </summary>
partial class TestPilot
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool GetWindowDisplayAffinity(nint window, out uint affinity);

    /// <summary>
    /// Shows the annotation layer (caption and box) and throws if it doesn't appear or if the foreground window changes (--overlay-test).
    /// </summary>
    public static void TestOverlay()
    {
        var before = GetForegroundWindow();
        using (var layer = new Piloto.Actions.Annotation(new Rectangle(60, 60, 400, 240)))
        {
            layer.Add(new Plan("legenda", "Teste", 400, 300));
            layer.Add(new Plan("caixa", "", 600, 550, 180, 200));
            Application.DoEvents();
            if (!layer.Visible || GetForegroundWindow() != before) throw new InvalidOperationException("Focus changed.");
        }
        Console.WriteLine("Annotations shown without changing the focus.");
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool AttachThreadInput(uint attach, uint to, bool on);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool BringWindowToTop(nint window);
    // Test harness only: a background test process may not take the foreground. Share the input
    // queue of the current foreground thread for this one call, without injecting any keys.
    static bool ForceForeground(nint window)
    {
        uint other = GetWindowThreadProcessId(GetForegroundWindow(), out _), me = GetCurrentThreadId();
        bool attached = other != 0 && other != me && AttachThreadInput(me, other, true);
        try
        {
            // With another app in front, SetForegroundWindow alone is refused (foreground lock) even with the
            // input queues attached; BringWindowToTop inside the attachment makes it succeed (measured: 4/4 with it, 0/3
            // without it, with ChatGPT, Godot and the terminal in front).
            BringWindowToTop(window);
            if (SetForegroundWindow(window) && GetForegroundWindow() == window) return true;
            // Last resort while the desktop (Progman) holds the foreground: an Alt tap grants the right to switch.
            if (GetForegroundWindow() is var current && current != 0 && GetWindowThreadProcessId(current, out var pid) != 0 &&
                System.Diagnostics.Process.GetProcessById((int)pid).ProcessName == "explorer")
                Piloto.Desktop.Native.Send([new(18, 0, 0), new(18, 0, 2)]);
            return SetForegroundWindow(window);
        }
        finally { if (attached) AttachThreadInput(me, other, false); }
    }
    /// <summary>
    /// Proposes a step as the model would, reviewed by the guard unlike local commands, and waits for the review card; returns the
    /// step's task, which ends on accept, decline or expiry. Captures the real screen. Used by --bar-test, --review-test, --desktop,
    /// --theme-test and --ui-audit.
    /// </summary>
    internal async Task<Task> ProposeModel(Piloto.Actions.Step step, params Piloto.Actions.Step[] more)
    {
        Freeze();
        // As in Work: release() leaves the bar before a model acts, or the takeover check sees the focused bar.
        await Release(CancellationToken.None);
        var request = new CancellationTokenSource();
        source = request;
        int mine = epoch;
        async Task Run()
        {
            try { using var frame = Piloto.Desktop.Capture.Screen(); await RunModelSteps([step, .. more], frame, request.Token); }
            catch (Exception e) { bool current = mine == epoch; ResetPlan(); if (current) status.Text = e.Message; }
            finally { if (source == request) source = null; }
        }
        var task = Run();
        for (int i = 0; i < 100 && plan == null && !task.IsCompleted; i++) await Task.Delay(30);
        await Task.Delay(100);
        return task;
    }
    /// <summary>
    /// On Shown, checks the review: focus, cancel by voice, expired accept, stale confirmation and timeout; no step is
    /// executed.
    /// </summary>
    public void TestReview()
    {
        Shown += async (_, _) =>
        {
            try
            {
                await Task.Delay(120);
                var before = GetForegroundWindow();
                Task<Task> Propose() => ProposeModel(new Piloto.Actions.Step("type", "teste"));
                var first = await Propose();
                if (reviewPanel is not { Visible: true } || GetForegroundWindow() == reviewPanel.Handle
                    || GetForegroundWindow() == Handle) throw new TestFailureException($"review focus status={status.Text} " +
                    $"plan={plan} panel={reviewPanel?.Visible} fg={GetForegroundWindow() == before}");
                var old = reviewPanel;
                OnSpeech("Piloto, cancelar");
                await first;
                if (!old.IsDisposed || plan != null || reviewPanel != null) throw new TestFailureException("voice cancel");
                var second = await Propose();
                deadline = Environment.TickCount64 - 1;
                await Work(true);
                await second;
                if (plan != null || reviewPanel != null
                    || !status.Text.Contains("cancel", StringComparison.OrdinalIgnoreCase)) throw new TestFailureException(
                    "expired acceptance " + status.Text);
                // A confirmation captured in an earlier review never approves the current one.
                var stale = await Propose();
                int staleReview = ReviewToken;
                OnSpeech("Piloto, cancelar");
                await stale;
                var current = await Propose();
                OnSpeech("Piloto, confirmar", staleReview);
                await Task.Delay(120);
                if (plan == null || reviewPanel == null
                    || ReviewToken == staleReview) throw new TestFailureException("stale confirmation approved " + status.Text);
                OnSpeech("Piloto, cancelar");
                await current;
                var third = await Propose();
                deadline = Environment.TickCount64 - 1;
                await Task.Delay(180);
                await third;
                if (plan != null || reviewPanel != null) throw new TestFailureException("review timeout " + status.Text);
                Console.WriteLine("OK review focus / voice cancellation / expired confirmation / stale voice confirmation / timeout");
            }
            catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
            finally { Close(); }
        };
    }
    /// <summary>
    /// On Shown, creates the tray icon and checks the pointer options, the menu's fixed items, "Ocultar e parar" (Hide and stop) and
    /// restoring.
    /// </summary>
    public void TestTray()
    {
        Shown += (_, _) => BeginInvoke(async () =>
        {
            try
            {
                SetupTray();
                var entries = tray!.ContextMenuStrip!.Items.OfType<ToolStripMenuItem>().ToArray();
                var group = entries.Single(i => i.Text == Tr("Pointer mode"));
                if (group.DropDownItems.Count != 4 || group.DropDownItems.OfType<ToolStripMenuItem>()
                    .Count(i => i.Checked) != 1) throw new TestFailureException("pointer options");
                var display = entries.Single(i => i.Text == Tr("Drawing display…"));
                var monitor = Screen.PrimaryScreen!;
                void Pick(string name)
                {
                    bool clicked = false;
                    using var attempt = new System.Windows.Forms.Timer { Interval = 100 };
                    attempt.Tick += (_, _) =>
                    {
                        if (Application.OpenForms.OfType<Piloto.App.DisplayPicker>().SingleOrDefault() is not { } form) return;
                        attempt.Stop();
                        if (GetWindowDisplayAffinity(form.Handle, out uint affinity) && affinity == 0x11 &&
                            form.Controls.Find(name, true).SingleOrDefault() is Button choice &&
                            (name == "auto" || choice.Image is { Width: > 0 and <= 128, Height: > 0 and <= 64 }))
                        {
                            clicked = true;
                            choice.PerformClick();
                        }
                        else form.Close();
                    };
                    attempt.Start();
                    display.PerformClick();
                    if (!clicked) throw new TestFailureException("missing display preview or choice");
                }
                Pick(monitor.DeviceName);
                if (Acts.Driver.Displays.Preferred != monitor.DeviceName || Acts.Driver.BoardArea != monitor.WorkingArea)
                    throw new TestFailureException("display preference not applied");
                const string scene = """interact:[{"marks":[{"action":"text","text":"Pronto","x":450,"y":450}],"targets":[{"id":"Pronto","x":400,"y":400,"w":200,"h":200}]}]""";
                var play = Acts.Execute([new Piloto.Actions.Step("board", scene)], false, CancellationToken.None);
                await Task.Delay(150);
                var board = Application.OpenForms.OfType<InteractionBoard>().Single();
                await WaitForTargets(board);
                if (board.Canvas != monitor.WorkingArea || board.Input.Bounds != monitor.WorkingArea)
                    throw new TestFailureException($"incorrect canvas {board.Canvas}, input {board.Input.Bounds}");
                var center = new Point(board.Width / 2, board.Height / 2);
                SendMessage(board.Input.Handle, 0x201, 1, WindowPointer.Pack(center));
                SendMessage(board.Input.Handle, 0x202, 0, WindowPointer.Pack(center));
                if (!(await play.WaitAsync(TimeSpan.FromSeconds(4))).Contains("Pronto", StringComparison.Ordinal))
                    throw new TestFailureException("selected display missed click");
                Console.WriteLine("OK interaction canvas, hit bounds and click on selected display");
                Pick("auto");
                if (Acts.Driver.Displays.Preferred != null) throw new TestFailureException("automatic display not restored");
                Console.WriteLine("OK tray display preview, capture exclusion flag, choose monitor and return to automatic");
                // Run from bin/ there are no updates: the item says so and is disabled.
                if (!entries.Any(i => i.Text == Tr("Check for Updates…") || i.Text == Piloto.Infrastructure.UpdateService.Unavailable && !i.Enabled)
                    || !entries.Any(i => i.Text == Tr("Stop"))
                    || !entries.Any(i => i.Text == Tr("Quit Piloto"))) throw new TestFailureException("tray items");
                using var active = new CancellationTokenSource();
                source = active; waiting = Environment.TickCount64 + 10000;
                entries.Single(i => i.Text == "Ocultar e parar").PerformClick();
                if (Visible || !active.IsCancellationRequested || Waiting || Listening
                    || screen.Checked) throw new TestFailureException("stop and hide");
                source = null; Reveal();
                if (!Visible) throw new TestFailureException("restore");
                Console.WriteLine("OK tray • pointer options, release menu, stop, hide, restore");
            }
            catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
            finally { source = null; Close(); }
        });
    }
    /// <summary>
    /// On Shown, checks the bar on the real desktop and, in the --fixture window opened as a child process, typing, the UI Automation map,
    /// the click, safe keys and the closed target (--desktop).
    /// </summary>
    public void TestDesktop()
    {
        Shown += async (_, _) =>
        {
            int hidden = 0;
            VisibleChanged += (_, _) => { if (!Visible) hidden++; };
            void Assert(bool ok, string item)
            {
                Console.WriteLine($"{item}: {ok}");
                if (!ok) throw new InvalidOperationException(item);
            }
            try
            {
                await Task.Delay(300);
                Assert(!Piloto.Desktop.SecureDesktop.Active(), "secure desktop detection");
                var zooming = await ProposeModel(new Piloto.Actions.Step("zoom", x: 100, y: 100, w: 500, h: 500));
                await zooming;
                Assert(Acts.Zoom == new RectangleF(100, 100, 500, 500), "zoom region " + Acts.Zoom);
                var unzooming = await ProposeModel(new Piloto.Actions.Step("zoom"));
                await unzooming;
                Assert(Acts.Zoom == null, "zoom reset " + Acts.Zoom);
                // The capsule is 500 units wide, around the same centre.
                Assert(compact && ClientSize.Width == Capsule.Px(CapsuleWidth) && prompt.Visible && ribbon.Visible,
                    "compact " + ClientSize);
                using (var bmp = new Bitmap(ribbon.Width, ribbon.Height))
                {
                    ribbon.DrawToBitmap(bmp, ribbon.ClientRectangle);
                    bmp.Save("obj/bar.png");
                }
                // The test owns the recording directory, even if the recording fails.
                var recordings = Services.Recording.TestDirectory = Directory.CreateTempSubdirectory("piloto-record-").FullName;
                try { await Services.Recording.Record(1, CancellationToken.None, true); }
                finally { Directory.Delete(recordings, true); Services.Recording.TestDirectory = null; }
                Assert(Local("record 16")?.action == "explicar", "record guard");
                switchMode(false);
                Assert(!compact && devices.Visible && screen.Visible && status.Bottom <= ClientSize.Height, "expanded " + ClientSize);
                toggle.PerformClick();
                Assert(Local("próxima aba")?.value == "Ctrl+Tab" && Local("scroll up 400")?.y == 400
                    && Local("open calculator")?.value == "calc" && Local("digite Olá!")?.value == "Olá!"
                    && Local("abra a calculadora e feche") == null, "commands");
                foreach (var key in localKeys.Values) _ = Piloto.Desktop.Native.Chord(key);
                // Local typing runs without review. A model's typing is reviewed.
                var proposal = await ProposeModel(new Piloto.Actions.Step("type", "teste"));
                Assert(reviewPanel is { Visible: true }, "review visible");
                using (var bmp = new Bitmap(reviewPanel!.Width, reviewPanel.Height))
                {
                    reviewPanel.DrawToBitmap(bmp, reviewPanel.ClientRectangle);
                    bmp.Save("obj/review-panel.png");
                }
                Assert(plan?.value == "teste" && run.Enabled && Visible && hidden == 0, "preview without hide");
                ResetPlan(); await proposal;
                Assert(reviewPanel == null, "review disposed");
                // A covered target hides the bar until the action ends, without focus.
                bool parkedBar = BarVisibility.Park(new Point(Left + 20, Top + 20));
                if (parkedBar) Assert(!Visible && hidden == 1, "park hides the bar");
                BarVisibility.Restore();
                Assert(Visible && !BarVisibility.Parked, "restore");
                hidden = 0;
                using var helper = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "Piloto.DesktopTests.exe"),
                    "--fixture") { UseShellExecute = false })!;
                try
                {
                    for (int i = 0; i < 60 && helper.MainWindowHandle == 0; i++) { await Task.Delay(80); helper.Refresh(); }
                    var h = helper.MainWindowHandle;
                    Assert(h != 0, "fixture");
                    bool requested = ForceForeground(h); for (int i = 0; i < 25 && GetForegroundWindow() != h; i++) await Task.Delay(50);
                    Track();
                    Console.WriteLine($"activation={requested} foreground={GetForegroundWindow()} target={h} " +
                        $"valid={new Destination(h, (uint)helper.Id).Valid}");
                    Assert(last.Window == h, "tracked");
                    Activate(); await Task.Delay(100);
                    async Task<Task> Propose(string text)
                    {
                        input.Text = text;
                        var request = Work(false);
                        for (int i = 0; i < 100 && plan == null && !request.IsCompleted; i++) await Task.Delay(50);
                        return request;
                    }
                    var typing = await Propose("digite piloto123");
                    await typing; await Task.Delay(150); helper.Refresh();
                    Assert(target == h, "frozen");
                    Assert(helper.MainWindowTitle == "test-piloto123" && hidden == 0 && Visible, "typing without hide " + status.Text);
                    // A verified clipboard paste lands in the same field.
                    var pasting = await ProposeModel(new Piloto.Actions.Step("paste", text: " colado"));
                    Assert(plan?.action == "colar", "paste reviewed " + status.Text);
                    await Work(true); await pasting; await Task.Delay(400); helper.Refresh();
                    Assert(helper.MainWindowTitle == "test-piloto123 colado", "pasted " + status.Text);
                    Assert(await Guard.Point("point to Exemplo button", "auto", strict: false), "UIA map");
                    var snapshot = await new Piloto.Actions.ControlAccess(new Piloto.Desktop.WindowsControls(), 2000).Snapshot();
                    var exemplo = Piloto.Actions.Map.Build(snapshot?.Window ?? "", snapshot?.Controls ?? [], Screen.PrimaryScreen!.Bounds)
                        .Single(i => i.Name == "Exemplo");
                    var pressing = await ProposeModel(new Piloto.Actions.Step("click", x: exemplo.X, y: exemplo.Y));
                    Assert(plan?.action == "clicar", "button located " + status.Text);
                    await Work(true); await pressing; await Task.Delay(200); helper.Refresh();
                    Assert(helper.MainWindowTitle == "clicked" && hidden == 0, "accessibility invoke " + status.Text);
                    // A value write through the ValuePattern: the fixture's text box drives the title.
                    var extended = await new Piloto.Actions.ControlAccess(new Piloto.Desktop.WindowsControls(), 2000).Snapshot(extended: true);
                    var field = Piloto.Actions.Map.Build(extended?.Window ?? "", extended?.Controls ?? [], Screen.PrimaryScreen!.Bounds, extended: true)
                        .Single(i => i.Target.Role == "textbox" && i.Name == "Campo");
                    var read = await new Piloto.Actions.ControlAccess(new Piloto.Desktop.WindowsControls(), 2000).Element(field);
                    Assert(read != null && read.Name == "Campo" && read.Value.Contains("piloto123", StringComparison.Ordinal),
                        "element read " + read?.Value);
                    var setting = await ProposeModel(new Piloto.Actions.Step("set_value", text: "via-uia", x: field.X, y: field.Y));
                    Assert(plan?.action == "valor", "field located " + status.Text);

                    await Work(true); await setting; await Task.Delay(200); helper.Refresh();

                    Assert(helper.MainWindowTitle == "test-via-uia", "value written " + status.Text);
                    // A checkbox switched through the TogglePattern: the fixture puts its state in the title.
                    var checkbox = Piloto.Actions.Map.Build(extended?.Window ?? "", extended?.Controls ?? [], Screen.PrimaryScreen!.Bounds)
                        .Single(i => i.Target.Role == "checkbox");
                    var toggling = await ProposeModel(new Piloto.Actions.Step("toggle", x: checkbox.X, y: checkbox.Y));
                    Assert(plan?.action == "ativar", "checkbox located " + status.Text);
                    await Work(true); await toggling; await Task.Delay(200); helper.Refresh();
                    Assert(helper.MainWindowTitle == "check-True", "toggled " + status.Text);
                    // A radio button chosen through the SelectionItemPattern.
                    var choice = Piloto.Actions.Map.Build(extended?.Window ?? "", extended?.Controls ?? [], Screen.PrimaryScreen!.Bounds, extended: true)
                        .Single(i => i.Target.Role == "radio" && i.Name == "Dois");
                    var choosing = await ProposeModel(new Piloto.Actions.Step("toggle", x: choice.X, y: choice.Y));
                    Assert(plan?.action == "ativar", "radio located " + status.Text);
                    await Work(true); await choosing; await Task.Delay(200); helper.Refresh();
                    Assert(helper.MainWindowTitle == "radio-dois", "radio chosen " + status.Text);
                    // A slider set through the RangeValuePattern.
                    var slider = Piloto.Actions.Map.Build(extended?.Window ?? "", extended?.Controls ?? [], Screen.PrimaryScreen!.Bounds, extended: true)
                        .Single(i => i.Target.Role == "slider");
                    var ranging = await ProposeModel(new Piloto.Actions.Step("set_value", text: "50", x: slider.X, y: slider.Y));
                    Assert(plan?.action == "valor", "slider located " + status.Text);
                    await Work(true); await ranging; await Task.Delay(200); helper.Refresh();
                    Assert(helper.MainWindowTitle == "range-50", "slider set " + status.Text);
                    var safe = await Propose("press tab");
                    await safe;
                    Assert(plan == null && hidden == 0, "safe key without review");
                    ForceForeground(h); for (int i = 0; i < 25 && GetForegroundWindow() != h; i++) await Task.Delay(50);
                    var closing = await ProposeModel(new Piloto.Actions.Step("type", "AB"));
                    Assert(plan?.action == "digitar", "review before typing");
                    helper.CloseMainWindow(); await Task.Delay(300);
                    await Work(true); await closing;
                    Assert((status.Text.Contains("Paused") || status.Text.Contains("Pausado")) && hidden == 0,
                        "closed target blocked " + status.Text);
                }
                finally { if (!helper.HasExited) helper.CloseMainWindow(); }
            }
            catch (Exception e) { Console.WriteLine(e.Message); Environment.ExitCode = 1; }
            finally { Close(); }
        };
    }
    /// <summary>
    /// The --desktop target window (Piloto.DesktopTests.exe --fixture): the typed text goes to the title ("test-…") and the "Exemplo" button
    /// changes the title to "clicked".
    /// </summary>
    public static void Fixture()
    {
        using var form = new Form { Text = "test-", StartPosition = FormStartPosition.CenterScreen };
        if (Environment.GetCommandLineArgs().Contains("--pointer-surface"))
        {
            form.FormBorderStyle = FormBorderStyle.None;
            form.StartPosition = FormStartPosition.Manual;
            form.Bounds = Environment.GetCommandLineArgs().Contains("--pointer-user")
                ? new Rectangle(30, 180, 240, 200) : new Rectangle(320, 180, 240, 200);
            form.TopMost = true;
            form.Text = "surface";
            form.MouseMove += (_, e) =>
            {
                if (e.Location != form.PointToClient(Cursor.Position)) form.Text = $"hover-{e.X}-{e.Y}";
            };
            form.MouseDown += (_, _) => form.Text = "down";
            form.MouseUp += (_, _) => form.Text = "up";
            form.MouseWheel += (_, _) => form.Text = "wheel";
            Application.Run(form);
            return;
        }
        if (Environment.GetCommandLineArgs().Contains("--painted-label"))
        {
            form.TopMost = true;
            form.ClientSize = new Size(620, 280);
            form.BackColor = Color.White;
            var caption = "Atlas.pdf";
            form.Paint += (_, e) =>
            {
                using var font = new Font("Arial", 32);
                e.Graphics.DrawString(caption, font, Brushes.Black, 198, 110);
            };
            form.MouseDown += (_, _) => { caption = "Outra linha"; form.Invalidate(); };
            Application.Run(form);
            return;
        }
        TextBoxBase field = Environment.GetCommandLineArgs().Contains("--rich-field")
            ? new RichTextBox { Text = "Alpha\nBeta", DetectUrls = false } : new TextBox();
        field.Dock = DockStyle.Top;
        field.AccessibleName = "Campo";
        // WM_SETTEXT on multiline Edit may not raise TextChanged. Observe the actual value.
        using var observe = new System.Windows.Forms.Timer { Interval = 30 };
        if (field is RichTextBox || Environment.GetCommandLineArgs().Contains("--multiline"))
        {
            field.Multiline = true;
            field.Height = 44;
            if (field is RichTextBox formatted)
            {
                formatted.Select(0, 5);
                formatted.SelectionColor = Color.Red;
                formatted.Select(6, 4);
                form.MouseDown += (_, args) =>
                {
                    if (args.Button == MouseButtons.Right) formatted.Text = "Bravo\nação\nfim";
                };
            }
            string previous = "";
            observe.Tick += (_, _) =>
            {
                if (field.Text == previous) return;
                previous = field.Text;
                form.Text = "test-" + previous.ReplaceLineEndings("|");
                if (field is RichTextBox rich && rich.Text.EndsWith("fim", StringComparison.Ordinal))
                {
                    var start = rich.SelectionStart;
                    var count = rich.SelectionLength;
                    rich.Select(0, 5);
                    if (rich.SelectionColor.ToArgb() == Color.Red.ToArgb()) form.Text += "-red";
                    rich.Select(start, count);
                }
            };
            observe.Start();
        }
        else field.TextChanged += (_, _) => form.Text = "test-" + field.Text;
        if (Environment.GetCommandLineArgs().Contains("--two-fields"))
        {
            var mine = new TextBox { Dock = DockStyle.Top, AccessibleName = "Usuário", Text = "meu" };
            field.Text = "agente";
            form.Controls.Add(field);
            form.Controls.Add(mine);
            form.TopMost = true;
            form.Shown += (_, _) => { form.Activate(); mine.Focus(); };
            form.MouseDown += (_, e) =>
            {
                if (e.Button == MouseButtons.Right) field.Focus();
                else if (e.Button == MouseButtons.Left) mine.Focus();
            };
            Application.Run(form);
            return;
        }
        form.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) form.Text = "fixture-down"; };
        form.MouseUp += (_, e) => { if (form.Text == "fixture-down") form.Text = "fixture-up"; };
        var button = new Button { Text = "Exemplo", Dock = DockStyle.Bottom };
        button.Click += (_, _) => form.Text = "clicked";
        var check = new CheckBox { Text = "Marcar", Dock = DockStyle.Bottom };
        check.CheckedChanged += (_, _) => form.Text = "check-" + check.Checked;
        var range = new TrackBar { Dock = DockStyle.Bottom, Maximum = 100, AccessibleName = "Nível", Height = 40 };
        range.ValueChanged += (_, _) => form.Text = "range-" + range.Value;
        var first = new RadioButton { Text = "Um", Dock = DockStyle.Bottom };
        var second = new RadioButton { Text = "Dois", Dock = DockStyle.Bottom };
        first.CheckedChanged += (_, _) => { if (first.Checked) form.Text = "radio-um"; };
        second.CheckedChanged += (_, _) => { if (second.Checked) form.Text = "radio-dois"; };
        if (Environment.GetCommandLineArgs().Contains("--user-field"))
        {
            var screen = Screen.PrimaryScreen!.WorkingArea;
            form.StartPosition = FormStartPosition.Manual;
            form.Bounds = new Rectangle(screen.Left + 8, screen.Bottom - 260, 220, 240);
            form.TopMost = true;
            field.Text = "meu texto";
            field.LostFocus += (_, _) => form.Text = "lost focus";
        }
        if (Environment.GetCommandLineArgs().Contains("--file-list"))
        {
            form.TopMost = true;
            form.MouseDown += (_, e) => { if (e.Button == MouseButtons.Right) button.Focus(); };
            var files = new ListBox { Left = 8, Top = 68, Height = 55, Width = 220 };
            files.Items.AddRange(["Agenda.docx", "Relatorio.pdf", "Projetos", "Anotações", "Listas", "Mapas", "Recibos", "Outros"]);
            form.Controls.Add(files);
        }
        form.Controls.Add(button);
        form.Controls.Add(check);
        form.Controls.Add(first);
        form.Controls.Add(second);
        form.Controls.Add(range);
        form.Controls.Add(field); form.Shown += (_, _) => { form.Activate(); field.Focus(); };
        Application.Run(form);
    }
}











