// The app picker and the launch of installed apps: the bar's own pick and the model's "open" steps.
using System.Diagnostics;
using Piloto.Actions;
using Piloto.App;
using static Piloto.Desktop.Win32;
namespace Piloto.Desktop;

/// <summary>
/// Opens installed Windows apps for the bar's requests and the models' "open" steps: one catalog resolution per request, the picker
/// only for real ambiguity (<see cref="ChooseApp"/>), and every choice is revalidated by id before starting.
/// </summary>
/// <remarks>Belongs to the ActionService; opens modal dialogs, so it runs on the UI thread.</remarks>
internal sealed class AppLauncher(ActionService actions)
{
    PilotContext Context => actions.Context;
    static string Tr(string key) => PilotContext.Tr(key);
    bool selecting;
    int pickerCloses;

    /// <summary>The app picker is open (Esc belongs to it; spoken requests wait).</summary>
    internal bool Selecting => selecting;

    /// <summary>How many times the picker closed (this is how the executor notices a new choice).</summary>
    internal int Picks => pickerCloses;
    // resolved: the options the resolution found (an alias such as vscode matches none of their titles literally); typing
    // in the search widens it to the whole catalog.
    /// <summary>
    /// The picker (modal dialog): the options the resolution found, widened to the whole catalog when the person types. Returns null
    /// if cancelled or if a picker was already open.
    /// </summary>
    /// <remarks>
    /// The "Add .exe…" button saves the chosen path in %LOCALAPPDATA%\SkydiveWindows\apps.txt (WindowsApps.Remember).
    /// </remarks>
    internal async Task<WindowsApp?> ChooseApp(string term, WindowsApp[]? resolved, WindowsApps.Budget budget, CancellationToken ct)
    {
        if (selecting) return null;
        selecting = true;
        // While the picker is open, Esc belongs to it (cancel), never to the global "Esc twice hides the bar".
        actions.WatchEscape();
        try
        {
            var apps = (await WindowsApps.Within(budget, ct)).Apps;
            using var picker = new AppPicker(Context.Window.Font, term, resolved, apps, budget, ct);
            using var registration = ct.Register(picker.Close);
            var picked = picker.Show(Context.Window);
            // A person answered: the automatic waits after this get a deliberate new budget, seen by the caller too.
            budget.Renew();
            return picked;
        }
        finally { selecting = false; pickerCloses++; actions.WatchEscape(); }
    }
    // The pick belongs to the request: it is returned, never published to shared state (a cancelled request returns nothing).
    // The catalog this request already resolved (no second wait); otherwise one bounded wait.
    /// <summary>
    /// An "open" request resolved against the catalog: the step to run and the app, or (null, null) when it is not an open request or
    /// nothing installed matches. Throws InvalidOperationException when the catalog is incomplete.
    /// </summary>
    internal async Task<(Plan? plan, WindowsApp? app)> FindLaunch(string raw, WindowsApps.Snapshot? catalog, WindowsApps.Budget budget,
        CancellationToken ct)
    {
        if (WindowsApps.Requested(raw) == null && WindowsApps.Literal(raw) == null) return (null, null);
        Context.Status = Tr("Finding app…");
        var snapshot = catalog ?? await WindowsApps.Within(budget, ct);
        ct.ThrowIfCancellationRequested();
        var found = WindowsApps.Resolve(snapshot.Apps, raw, out bool exact);
        // A match only by alternative in an incomplete catalog is a warning, never a launch.
        if (found.Length > 0 && !exact && !snapshot.Complete) throw new InvalidOperationException(
            Tr("Couldn't read every installed app. Try again."));
        // An absence in an incomplete catalog is not conclusive, connected or not: said so, never sent on as "no app".
        if (found.Length == 0 && !snapshot.Complete) throw new InvalidOperationException(
            Tr("Couldn't read every installed app. Try again."));
        // No installed app: the canonical step of the desktop tool (opened by the executor) or the model decides; the picker
        // is only for real ambiguity.
        if (found.Length == 0) return (null, null);
        var chosen = found.Length == 1 ? found[0] : await ChooseApp(found[0].Name, found, budget, ct);
        ct.ThrowIfCancellationRequested();
        if (chosen == null) return (new("explicar", "Abertura cancelada.", 0, 0), null);
        return (new("abrir", chosen.Name, 0, 0), chosen);
    }
    /// <summary>Starts an app and waits up to 2.4 s (24 × 100 ms) for its window in the foreground; updates the status line.</summary>
    internal async Task Launch(WindowsApp app, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        WindowsApps.Start(app);
        Context.Status = Tr("Launch requested • ") + app.Name;
        if (app.Target is not string exe || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return;
        for (int i = 0; i < 24; i++)
        {
            await Task.Delay(100, ct);
            var id = ProcessOf(GetForegroundWindow());
            if (id == 0) continue;
            try
            {
                using var proc = Process.GetProcessById((int)id);
                if (string.Equals(proc.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase))
                {
                    Context.Status = Tr("In the foreground • ") + app.Name; actions.Track(); return;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }
    // A voluntary cancel in the picker ends this request like an interrupt (the client's turn is cancelled first, so it
    // stays quiet), never as a failure that would close the connection and the microphone; later steps never run.
    // A picker closed because its own turn was already cancelled (Stop, a newer request or a new utterance) stays quiet:
    // it never interrupts the turn that replaced it. A voluntary cancel interrupts and finishes the request, so
    // nothing stays busy and the voice session goes on.
    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    void CancelModelPick(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        actions.InterruptClient();
        actions.Finish("Abertura cancelada.");
        throw new OperationCanceledException();
    }
    /// <summary>
    /// A model's "open" step: the entries the batch accepted, otherwise the catalog, otherwise a legacy target (notepad, calc, chrome.exe…).
    /// </summary>
    internal async Task OpenByName(string name, OpenContext? open, CancellationToken ct, int index = -1)
    {
        var budget = open?.Budget ?? new WindowsApps.Budget();
        // A name the batch accepted through the catalog stays bound to those entries: if they are gone it fails, it is
        // never reinterpreted as a legacy destination.
        if (open != null && index >= 0 && index < open.Validated.Count && open.Validated[index] is { } bound)
        {
            ct.ThrowIfCancellationRequested();
            if (bound.Length == 0) throw new InvalidOperationException("Unsupported app: " + name);
            var pick = bound.Length == 1 ? bound[0] : await ChooseApp(name, bound, budget, ct);
            if (pick == null) CancelModelPick(ct);
            await Launch(await WindowsApps.Current(pick, budget, ct), ct);
            return;
        }
        var snapshot = await WindowsApps.Within(budget, ct);
        var options = WindowsApps.Find(snapshot.Apps, name);
        ct.ThrowIfCancellationRequested();
        if (options.Length == 0)
        {
            if (!snapshot.Complete) throw new InvalidOperationException(Tr("Couldn't read every installed app. Try again."));
            // A legacy destination of the bar only when no catalog entry carries that name.
            if (name is "notepad" or "calc" or "explorer" or "mspaint" || Piloto.Local.LocalLaunches.Launches.ContainsValue(name)
                && name != "Google Chrome") { Piloto.Local.LocalLaunches.OpenAllowed(name); return; }
            // No installed match: the canonical destination of the desktop tool (chrome.exe too); the picker is for ambiguity.
            if (name is "chrome" or "Google Chrome")
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("chrome.exe") { UseShellExecute = true });
                return;
            }
            throw new InvalidOperationException("Unsupported app: " + name);
        }
        var app = options.Length == 1 ? options[0] : await ChooseApp(name, options, budget, ct);
        if (app == null) CancelModelPick(ct);
        // The model's pick is revalidated by id like the bar's, and the current entry is launched.
        await Launch(await WindowsApps.Current(app, budget, ct), ct);
    }
}


