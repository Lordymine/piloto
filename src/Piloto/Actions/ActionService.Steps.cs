// After the request owns the bar: the installed-app catalog wait, the app to open, a local command, the local pointer,
// or the selected model.
namespace Piloto.Actions;

internal sealed partial class ActionService
{
    // The catalog wait of a request without a connection that names an app: whether the request goes on, whether the
    // app is known, and the catalog read for it.
    async Task<(bool Resolved, bool KnownApp, Piloto.Desktop.WindowsApps.Snapshot? Catalog)> ResolveApp(string text,
        Piloto.Desktop.WindowsApps.Budget budget)
    {
        // The wait is its own cancellable work, whatever else runs: Stop, global Esc, the busy bar, a newer request
        // and Settings all end it.
        catalogWait?.Cancel();
        var waiting = catalogWait = new CancellationTokenSource();
        WatchEscape();
        int waitingFor = commands, waitingEpoch = epoch;
        string? unavailable = null;
        // Cancelled, found/absent, timed out or unavailable: any failure ends the resolution before Resolve().
        Piloto.Desktop.WindowsApps.Snapshot? catalog = null;
        try { catalog = await Piloto.Desktop.WindowsApps.Within(budget, waiting.Token); }
        catch (Exception e) when (!waiting.IsCancellationRequested)
        {
            unavailable = e is TimeoutException ? e.Message : Tr("Couldn't read the Windows app list.");
        }
        catch (Exception) { }
        finally { if (catalogWait == waiting) catalogWait = null; waiting.Dispose(); WatchEscape(); }
        if (waiting.IsCancellationRequested || waitingFor != commands || waitingEpoch != epoch || Window.SettingsOpen) return (false,
            false, null);
        if (unavailable != null) { Status = unavailable; return (false, false, null); }
        if (catalog == null) return (false, false, null);
        bool knownApp = Piloto.Desktop.WindowsApps.Resolve(catalog.Apps, text, out bool exactApp).Length > 0;
        if (knownApp && !exactApp && !catalog.Complete)
        {
            Status = Tr("Couldn't read every installed app. Try again.");
            return (false, false, null);
        }
        // An absence in a catalog some of whose sources failed is not conclusive: say so instead of Settings.
        if (!knownApp && !catalog.Complete) { Status = Tr("Couldn't read every installed app. Try again."); return (false, false, null); }
        return (true, knownApp, catalog);
    }
    // The request once it owns the bar: an app to open, a local command, the local pointer, or the selected model.
    async Task Request(string text, Piloto.Actions.Step? matched, Piloto.Desktop.WindowsApps.Snapshot? catalog,
        Piloto.Desktop.WindowsApps.Budget budget, int mine, CancellationToken token)
    {
        Freeze();
        await Release(token);
        var local = matched;
        Piloto.Desktop.WindowsApp? picked = null;
        if (local == null || local.action == "open")
        {
            (Plan? launch, Piloto.Desktop.WindowsApp? app) = (null, null);
            // A canonical step of the desktop tool does not depend on the catalog: unavailable or slow, it runs as is.
            try { (launch, app) = await Launcher.FindLaunch(Piloto.Compat.Js.Trim(text), catalog, budget, token); }
            catch (Exception e) when (e is TimeoutException or InvalidOperationException && local is { action: "open" }
                && Piloto.Actions.StepRules.AppNames.Contains(Piloto.Actions.StepRules.AppName(local.text ?? ""))
                && !token.IsCancellationRequested) { }
            if (launch?.action == "explicar") { Finish(launch.value); RememberRequest(); return; }
            if (launch != null) { local = new Piloto.Actions.Step("open", launch.value); picked = app; }
        }
        token.ThrowIfCancellationRequested();
        if (picked != null)
        {
            // Every bar pick is revalidated by its id in the current catalog, and the current entry is used.
            picked = await Piloto.Desktop.WindowsApps.Current(picked, budget, token);
        }
        if (picked is { Review: false })
        {
            await Launcher.Launch(picked, token);
            if (mine == epoch) { Finish(Status); RememberRequest(); }
            return;
        }
        if (local?.action == "answer") { Finish(local.text ?? ""); RememberRequest(); return; }
        if (local == null && await PointLocally(text, token)) return;
        token.ThrowIfCancellationRequested();
        if (local != null) { await RunLocal(local, picked, budget, mine, token); return; }
        // Every model connection is a live client.
        if (Piloto.Actions.Map.PointTarget(text, Context.Language, strict: false) != null)
            text += "\nMarque o alvo visível com uma seta usando board ou label. Se não puder identificá-lo, peça esclarecimento. Não clique nem abra arquivos.";
        await Connection.AskLive(text);
    }
    // A request with no local command: the local pointer marks a control of the active window; without a connection,
    // nothing matched opens Settings. Returns whether the request ended here.
    async Task<bool> PointLocally(string text, CancellationToken token)
    {
        // arm() and "Looking…" while the local pointer reads the active window.
        // This monitor lives until the client re-arms, the request finishes or Stop.
        var looking = Piloto.Actions.Map.PointTarget(text, Context.Language, strict: false) != null ? WatchRequest(token) : null;
        if (looking != null) { liveWatch?.Dispose(); liveWatch = looking; }
        if (looking != null) Status = Tr("Looking…");
        if (await Guard.Point(text, Context.Language, strict: false))
        {
            token.ThrowIfCancellationRequested();
            Finish(Tr("Marked"));
            RememberRequest();
            return true;
        }
        token.ThrowIfCancellationRequested();
        if (!Connection.Configured()) { Finish(Tr("Couldn’t match a control in the active window.")); OpenSetup(text); return true; }
        return false;
    }
    // A local command (or this request's own open step) runs without a model.
    async Task RunLocal(Piloto.Actions.Step local, Piloto.Desktop.WindowsApp? picked, Piloto.Desktop.WindowsApps.Budget budget, int mine,
        CancellationToken token)
    {
        if (local.action is not ("label" or "open" or "record")) await Task.Delay(35, token);
        if (mine != epoch) return;
        // The pick reaches only this request's own open step (a reviewed portable app or shortcut), as an argument.
        var result = await Execute([local], true, token, local.action == "open" ? picked : null, budget);
        if (mine == epoch)
        {
            Shortcuts.Completed(local);
            Finish(result.Length > 0 ? result : Tr("Done"));
            RememberRequest();
        }
    }
}
