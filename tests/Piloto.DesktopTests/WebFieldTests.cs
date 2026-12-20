using System.Diagnostics;
using Piloto.Actions;
using Piloto.Actions.Handlers;

namespace Piloto.DesktopTests;

partial class TestPilot
{
    static async Task WebField()
    {
        var browser = RenderHandler.Browser() ?? throw new TestFailureException("browser missing");
        var dir = Directory.CreateTempSubdirectory("piloto-web-field-");
        var html = Path.Combine(dir.FullName, "form.html");
        File.WriteAllText(html, """
            <!doctype html><meta charset="utf-8"><title>PilotoWebTest</title>
            <style>body{margin:0}input{position:absolute;left:10%;width:80%;height:35%;font:22px sans-serif}#entry{top:5%}#secret{bottom:5%}</style>
            <input id="entry" aria-label="Cidade" oninput="document.title='PilotoWebTest-'+this.value">
            <button id="go" style="position:absolute;top:46%" onclick="if(event.isTrusted)document.title='Clicked-'+document.querySelector('#entry').value">Go</button>
            <input id="secret" type="password" aria-label="Senha">
            """);
        var launch = new ProcessStartInfo(browser) { UseShellExecute = false };
        foreach (string argument in new[] { "--no-first-run", "--no-default-browser-check", "--disable-background-networking",
            "--disable-extensions", "--disable-sync", "--force-renderer-accessibility", "--window-position=300,100",
            "--window-size=690,530", "--user-data-dir=" + dir.FullName, "--app=" + new Uri(html).AbsoluteUri })
            launch.ArgumentList.Add(argument);
        using var page = Process.Start(launch)!;
        try
        {
            nint window = 0;
            for (int i = 0; i < 100 && window == 0; i++)
            {
                await Task.Delay(100);
                EnumWindows((h, _) =>
                {
                    if (ProcessOf(h) == page.Id && IsWindowVisible(h) && WindowText(h, 80).Contains("PilotoWebTest"))
                        window = h;
                    return window == 0;
                }, 0);
            }
            if (window == 0) throw new TestFailureException("no browser fixture");
            await Task.Delay(1100);
            SetWindowPos(window, -1, 300, 100, 690, 530, 0x10);
            if (!GetWindowRect(window, out var bounds)) throw new TestFailureException("browser bounds unavailable");
            using var user = Process.Start(new ProcessStartInfo(
                Path.Combine(AppContext.BaseDirectory, "Piloto.DesktopTests.exe"), "--fixture --user-field") { UseShellExecute = false })!;
            try
            {
                for (int i = 0; i < 60 && user.MainWindowHandle == 0; i++) { await Task.Delay(80); user.Refresh(); }
                var other = user.MainWindowHandle;
                if (other == 0) throw new TestFailureException("no user fixture");
                ForceForeground(other);
                await Task.Delay(250);
                var foreground = DesktopDriver.Recipient.Current();
                if (foreground?.Window != other) throw new TestFailureException("user not focused");
                var home = Cursor.Position;
                var at = new Point((bounds.x + bounds.right) / 2, bounds.y + (bounds.bottom - bounds.y) / 3);
                var secret = new Point(at.X, bounds.bottom - (bounds.bottom - bounds.y) / 5);
                if (GetAncestor(WindowFromPoint(at), 2) != window || GetAncestor(WindowFromPoint(secret), 2) != window)
                    throw new TestFailureException("browser fixture covered");
                using var access = new ControlAccess(new WindowsControls(), 2000);
                var probe = await access.FieldAt(at);
                if (probe == null || probe.Controls.Length != 0)
                    throw new TestFailureException("unsafe background browser write offered");
                var password = await access.FieldAt(secret);
                if (password?.Controls.Length > 0) throw new TestFailureException("password offered");

                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var ct = timeout.Token;
                try
                {
                    await HeadlessBrowser.Run(browser, new Uri(html).AbsoluteUri, null, ct);
                    var write = HeadlessBrowser.Run(browser, null, null, ct, new("#entry", "São José"));
                    SendMessage(foreground.Control, 0xB1, 9, 9);
                    SendMessage(foreground.Control, 0x102, '!', 1);
                    await write;
                    await HeadlessBrowser.Run(browser, null, null, ct, new("#go", null));
                    if (await HeadlessBrowser.Run(browser, null, "document.title", ct) != "Clicked-São José")
                        throw new TestFailureException("private browser click or text missing");
                    await HeadlessBrowser.Run(browser, null, "document.querySelector('#entry').onclick=()=>document.querySelector('#secret').focus();true", ct);
                    foreach (var selector in new[] { "#secret", "input", "#entry" })
                    {
                        try
                        {
                            await HeadlessBrowser.Run(browser, null, null, ct, new(selector, "blocked"));
                            throw new TestFailureException("unsafe input accepted " + selector);
                        }
                        catch (HeadlessBrowser.ScriptException) { }
                    }
                    if (await HeadlessBrowser.Run(browser, null, "document.querySelector('#secret').value.length", ct) != "0")
                        throw new TestFailureException("password changed");
                }
                finally { HeadlessBrowser.Close(); }
                user.Refresh();
                if (WindowText(window, 90).Contains("São José") || GetForegroundWindow() != other ||
                    user.MainWindowTitle != "test-meu texto!" || home != Cursor.Position)
                    throw new TestFailureException($"foreground={GetForegroundWindow() == other} user={user.MainWindowTitle}");
                Console.WriteLine("OK private browser click and typing, password and redirected focus refused, user focus and pointer preserved");
            }
            finally { user.CloseMainWindow(); }
        }
        finally
        {
            if (!page.HasExited)
            {
                page.CloseMainWindow();
                if (!page.WaitForExit(2500)) { page.Kill(true); page.WaitForExit(2000); }
            }
            for (int i = 0; i < 10; i++)
            {
                try { dir.Delete(true); break; }
                catch (IOException) when (i < 9) { await Task.Delay(200); }
            }
        }
    }
}
