namespace Piloto.DesktopTests;
/// <summary>The --bar-test part: the bar's capsule.</summary>
partial class TestPilot
{
    /// <summary>
    /// On Shown, checks the capsule: icons, the other Piloto instance excluded, a local command typed once into a recorder, cancellation
    /// without input, scrollable answer, Markdown, link, close and Settings; captures in obj/.
    /// </summary>
    internal void TestBar()
    {
        Shown += async (_, _) =>
        {
            try
            {
                void Assert(bool ok, string name)
                {
                    if (!ok) throw new InvalidOperationException(name);
                    Console.WriteLine("OK " + name);
                }
                void Save(string name)
                {
                    using var bmp = new Bitmap(ClientSize.Width, ClientSize.Height);
                    DrawToBitmap(bmp, ClientRectangle);
                    bmp.Save("obj/" + name + ".png");
                }
                await Task.Delay(350);
                var go = (BarStyle.IconButton)ribbon.Controls["go"]!;
                var gear = (Button)ribbon.Controls["gear"]!;
                var stop = (Button)ribbon.Controls["stop"]!;
                var close = (Button)ribbon.Controls["dismiss"]!;
                // The answer is a MarkdownView (formatted replies).
                var answer = (MarkdownView)ribbon.Controls["answer"]!;
                Assert(go.Icon == BarStyle.Glyph.Mic && !stop.Visible && go.Visible && compact, "idle");
                Assert(PilotWindow(Handle),"recognize pilot window");
                foreach(var proc in System.Diagnostics.Process.GetProcessesByName("Piloto"))
                {
                    using(proc)
                    {
                        var hwnd=proc.MainWindowHandle;
                        if(hwnd!=0&&proc.MainWindowTitle==Piloto.Desktop.Destination.BarTitle)
                            Assert(!new Destination(hwnd,(uint)proc.Id).Valid,"exclude other pilot instance");
                    }
                }
                var idle = ClientSize;
                Save("compact");
                prompt.Text = "digite teste";
                Assert(go.Icon == BarStyle.Glyph.Send && prompt.Right <= gear.Left, "text");
                Save("command");
                // The typed text goes to a recorder, never to whatever app has focus.
                var sent = new List<byte[]>();
                Piloto.Desktop.Native.Recorder = input => { sent.Add(input.ToArray()); return 1; };
                try
                {
                    go.PerformClick();
                    for (int i = 0; i < 60 && (source != null || sent.Count == 0); i++) await Task.Delay(50);
                }
                finally { Piloto.Desktop.Native.Recorder = null; }
                // KEYBDINPUT unicode events: wScan at offset 10, KEYEVENTF_UNICODE (4) without KEYUP (2) in dwFlags at 12.
                var typed = new string(sent.Where(b => BitConverter.ToUInt32(b, 0) == 1 && (BitConverter.ToUInt32(b, 12) & 6) == 4)
                    .Select(b => (char)BitConverter.ToUInt16(b, 10)).ToArray());
                Assert(prompt.Text == "" && plan == null && typed == "teste", "local command types exactly once, without review: " + typed);
                // Cancelling the proposal sends nothing at all.
                var afterCancel = new List<byte[]>();
                Piloto.Desktop.Native.Recorder = input => { afterCancel.Add(input.ToArray()); return 1; };
                var proposal = await ProposeModel(new Piloto.Actions.Step("type", "teste"));
                Save("proposal");
                Assert(plan?.value == "teste" && reviewPanel is { Visible: true } && stop.Visible && prompt.Text == ""
                    && answer.Visible, $"command submitted once status={status.Text} plan={plan} panel={reviewPanel?.Visible} " +
                    $"stop={stop.Visible} prompt={prompt.Text} answer={answer.Visible}");
                stop.PerformClick(); await proposal; await Task.Delay(250);
                Piloto.Desktop.Native.Recorder = null;
                Assert(afterCancel.Count == 0, "cancel sends no input: " + afterCancel.Count);
                Assert(plan == null && !Listening && !stop.Visible
                    && ClientSize == idle, $"cancel plan={plan} stop={stop.Visible} size={ClientSize} idle={idle} status={status.Text}");
                status.Text = string.Join(Environment.NewLine, Enumerable.Range(0, 32).Select(i => "Resposta de teste " + i));
                await Task.Delay(260);
                Save("response");
                // MarkdownView scrolls itself (Scrolling).
                Assert(answer.Visible && answer.Scrolling && answer.Bottom <= Height, "scrolling response");
                // A reply with Markdown is shown formatted, never with the raw marks.
                status.Text =
                    "**Pronto.** Abri o *Gmail*.\n\n- primeiro item\n- segundo com `código`\n\n1. passo um\n2. passo dois\n\n```\nlinha " +
                    "de código\n```\nVeja [a ajuda](https://support.google.com/mail).";
                await Task.Delay(260);
                Save("markdown");
                Assert(answer.Visible && !answer.Scrolling && answer.Blocks.Length == 7 && !answer.PlainText.Contains("**")
                    && answer.PlainText.Contains("Pronto. Abri o Gmail.")
                    && answer.Links.Any(l => l.Url == "https://support.google.com/mail" && l.Text == "a ajuda"),
                    "formatted reply: " + answer.PlainText.Replace("\n", " | "));
                // A click on the link opens only its http(s) address (through a recorder here, never a browser).
                string? opened = null;
                var opener = MarkdownView.Opener;
                MarkdownView.Opener = url => opened = url;
                try { answer.Activate(answer.LinkPoint("https://support.google.com/mail")!.Value); answer.Activate(new Point(1, 1)); }
                finally { MarkdownView.Opener = opener; }
                Assert(opened == "https://support.google.com/mail", "link click opens its address: " + opened);
                close.PerformClick();
                Assert(!answer.Visible && ClientSize == idle, "dismiss");
                // The gear opens the settings; the bar stays compact.
                gear.PerformClick();
                await Task.Delay(150);
                Assert(settingsWindow is { Visible: true } && compact && ClientSize == idle, "settings");
                settingsWindow!.Close();
                await Task.Delay(50);
                Assert(settingsWindow == null && compact && ClientSize == idle, "round trip");
                Assert(BarStyle.Action(" ", true) == BarStyle.Glyph.Waves && BarStyle.Action("olá", true) == BarStyle.Glyph.Send,
                    "voice icon priority");
            }
            catch (Exception ex) { Console.WriteLine(ex); Environment.ExitCode = 1; }
            finally { Close(); }
        };
    }
}
