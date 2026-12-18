// The entry point of Piloto.exe: the bar, --stop and the two helpers it starts itself (--uia, --ocr).
global using System.IO;
global using System.Net.Http;
namespace Piloto.App;

/// <summary>
/// Entry point of Piloto.exe: opens the bar (<c>BarWindow</c>), handles <c>--stop</c> and the two helper modes the
/// app starts itself (<c>--uia</c>, <c>--ocr</c>). A second launch only signals the bar that is already running (<c>SingleInstance</c>).
/// </summary>
static class Program
{
    // The app only knows its own use: the bar, --stop and the two helper modes it starts itself (--uia, --ocr).
    // Every test and diagnostic mode lives in tests/Piloto.DesktopTests.
    [STAThread]
    static void Main(string[] args)
    {
        // Velopack first, before the single-instance mutex: the Setup, the updater and the uninstaller start Piloto.exe
        // with their own arguments, which Run() handles and then exits. Without them it returns at once (also from bin/).
        // No auto-apply on startup: the --uia/--ocr helpers start Piloto.exe while the bar runs, and an update downloaded
        // but not yet applied is applied only when the user chooses "Restart and install".
        Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        // --stop wins over every other flag, worker modes included.
        if (args.Contains("--stop")) args = ["--stop"];
        if (args.Contains("--uia"))
        {
            // Like PowerShell -Mta: UI Automation clients must not run on a message-less STA thread.
            int code = 1;
            var worker = new Thread(() => code = Piloto.Desktop.UiaWorker.Run(args.Contains("--dry-run")));
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start(); worker.Join();
            Environment.ExitCode = code; return;
        }
        ApplicationConfiguration.Initialize(); if (args.Contains("--ocr")) { Piloto.Actions.LabelWorker.Run(); return; }
        // requestSingleInstanceLock(): a second launch shows the running bar, or stops it with --stop.
        bool stopRequest = args.Contains("--stop");
        var single = new Mutex(true, @"Local\SkydiveWindows.Pilot", out bool first);
        if (!first || stopRequest)
        {
            SingleInstance.Signal(stopRequest ? "stop" : "show");
            if (first) single.ReleaseMutex();
            single.Dispose();
            return;
        }
        using var ui = new BarWindow();
        // The first launch opens the welcome settings; later ones may start listening or warm ChatGPT.
        // On first show, a normal launch activates the bar and focuses its field, so the first
        // typed request goes to it (the passive presentation stays for parking during actions).
        ui.Shown += (_, _) => { if (!ui.Onboarded) ui.BeginInvoke(() => ui.OpenSettings()); else ui.BeginInvoke(ui.Reveal); };
        ui.SetupTray(); ui.ListenForInstances(); Application.Run(ui);
        GC.KeepAlive(single);
    }
}

