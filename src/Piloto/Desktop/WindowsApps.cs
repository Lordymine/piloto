using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Piloto.Infrastructure;
using Piloto.Compat;
namespace Piloto.Desktop;


/// <summary>
/// An installed app from the catalog: name, id (AppUserModelID or path), source ("Iniciar", "Windows / Store", "Registro", "Atalho", "Em
/// execução", "Portátil") and target.
/// </summary>
/// <remarks>Link: for a shortcut, the target and arguments read when listing (what it really runs).</remarks>
internal sealed record WindowsApp(string Name, string Id, string Source, string? Target = null, string? Link = null)
{
    /// <summary>Asks for review before opening: shortcuts, portable entries or names such as uninstall, reset, shut down.</summary>
    internal bool Review => Source is "Atalho" or "Portátil"
        || Regex.IsMatch(Name,
        @"\b(uninstall|install|remove|delete|reset|shutdown|desinstalar|instalar|remover|desligar|reiniciar|limpar|repair|setup)\b",
        RegexOptions.IgnoreCase);
    /// <summary>The picker text: "name  ·  source".</summary>
    public override string ToString() => Name + "  ·  " + Source;
}
/// <summary>The catalog of installed Windows apps, the resolution of "abra …" and the opening of the apps.</summary>
/// <remarks>
/// Sources: shell:AppsFolder, the registry's App Paths, Start menu and Desktop shortcuts, running processes and the portable list
/// %LOCALAPPDATA%\SkydiveWindows\apps.txt. The reading runs on an STA thread of its own and is published as immutable snapshots valid
/// for 60 s.
/// </remarks>
internal static partial class WindowsApps
{
    /// <summary>Normalizes a name for comparison: no accents, lowercase, single spaces.</summary>
    internal static string Key(string s)
    {
        string plain = new(Js.Normalize(s, NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        return Regex.Replace(Js.Trim(plain).ToLowerInvariant(), Js.Re(@"\s+"), " ");
    }
    static readonly string Prefix = Js.Re(
        @"^(?:(?:hey,?\s+)?(?:piloto|computador)[, ]+\s*)?(?:(?:por favor|por gentileza|please)[, ]+\s*)?(?:(?:voce |vc " +
        @")?(?:pode|poderia|consegue|quero que voce|preciso que voce|quero|can you|could " +
            @"you)\s+)?(?:abrir|abre|abra|iniciar|inicie|inicia|executar|execute|rodar|rode|lance|acessar|acesse|open|launch|" +
                @"start)\s+(?:(?:pra mim|para mim) )?");
    static readonly Regex OpenPattern =
        new(Prefix + @"(?:(?:o|a|meu|minha|the|my|um|uma) )?(?:(?:aplicativo|programa|app|navegador|browser) )?(.+?)\z",
        RegexOptions.CultureInvariant);
    // Check the literal display name before removing articles or interpreting punctuation.
    static readonly Regex LiteralOpen = new(Prefix + @"(.+?)\z", RegexOptions.CultureInvariant);
    /// <summary>The literal name after "abra …" (before removing articles), or null when it is not an open request.</summary>
    internal static string? Literal(string raw)
    {
        if (raw.Any(char.IsControl)) return null;
        var m = LiteralOpen.Match(Key(raw));
        return m.Success ? m.Groups[1].Value : null;
    }
    /// <summary>The entries whose title is exactly the literal (also without final punctuation or article); empty when none.</summary>
    internal static WindowsApp[] ByTitle(IEnumerable<WindowsApp> apps, string? literal)
    {
        if (string.IsNullOrEmpty(literal)) return [];
        foreach (var name in new[] { literal, literal.TrimEnd('.', '?', '!') }.Distinct())
        {
            foreach (var q in new[] { name, Regex.Replace(name, @"^(o|a|the|meu|minha|my) ", "") }.Distinct())
            {
                var exact = apps.Where(a => Key(a.Name) == q).ToArray();
                if (exact.Length > 0) return exact;
            }
        }
        return [];
    }
    /// <summary>
    /// The term asked for in "abra o X" (without the courtesies), or null when it is not an open request or seems to have several steps.
    /// </summary>
    internal static string? Requested(string raw)
    {
        var m = OpenPattern.Match(Key(raw).TrimEnd('.', '?', '!'));
        if (!m.Success) return null;
        string term = Regex.Replace(m.Groups[1].Value, Js.Re(@",?\s+(?:por favor|pra mim|para mim|please|agora|no windows)$"), "")
            .Trim(' ', '"', '“', '”');
        if (term.Length is 0 or > 160 || Regex.IsMatch(term, Js.Re(@"[/\\:;|<>|]|\s-|\b(depois|then|and|em seguida)\b"))) return null;
        return term;
    }
    static readonly Dictionary<string, string> Aliases = new()
    {
        ["chrome"] = "google chrome",
        ["google crome"] = "google chrome",
        ["crome"] = "google chrome",
        ["google crom"] = "google chrome",
        ["googlechrome"] = "google chrome",
        ["vs code"] = "visual studio code",
        ["vscode"] = "visual studio code",
        ["edge"] = "microsoft edge",
        ["ms edge"] = "microsoft edge",
        ["chrome browser"] = "google chrome",
        ["notepad"] = "bloco de notas",
        ["calc"] = "calculadora",
        ["gerenciador de tarefas"] = "taskmgr",
        ["windows explorer"] = "explorador de arquivos",
        ["firefox"] = "mozilla firefox",
        ["code"] = "visual studio code"
    };
    // The portable list lives under an absolute LocalApplicationData; without one the source is unavailable (never a
    // path relative to the working directory).
    static string? Store => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) is { } root
        && Path.IsPathFullyQualified(root)
        ? Path.Combine(root, "SkydiveWindows", "apps.txt") : null;
    /// <summary>
    /// Adds an .exe the person chose to the portable list (%LOCALAPPDATA%\SkydiveWindows\apps.txt) and invalidates the catalog.
    /// </summary>
    internal static void Remember(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || !File.Exists(path)) throw new InvalidDataException(I18n.Tr("Select an existing executable."));
        var store = Store ?? throw new InvalidOperationException(I18n.Tr("Couldn't save the app list."));
        Directory.CreateDirectory(Path.GetDirectoryName(store)!);
        File.AppendAllLines(store, [path]); Invalidate();
    }
    static readonly object Gate = new();
    // The catalog is published as immutable snapshots: entries, completeness, generation and validity travel together.
    // `last` is the newest finished load (what synchronous validation reads, consistently, until a newer one finishes);
    // `loading` is the renewal in progress.
    static Snapshot? last;
    static Task<Snapshot>? loading;
    // A load in progress has its own deadline: one stuck past it is replaced, and its late result is never published
    // over a newer generation.
    static long loadingGeneration, loadingDeadline;
    static long generation, invalidated;
    /// <summary>Invalidates the published catalog: the next query reloads.</summary>
    internal static void Invalidate() { lock (Gate) { invalidated = ++generation; loading = null; } }
    /// <summary>The single resolution of a bar request ("abra …"): the literal's exact title first, then the requested term.</summary>
    internal static WindowsApp[] Resolve(WindowsApp[] apps, string raw) => Resolve(apps, raw, out _);
    /// <summary>
    /// exact: the literal title or the requested title itself; otherwise an alternative (alias, name without ".exe", id), which only a
    /// complete catalog confirms.
    /// </summary>
    internal static WindowsApp[] Resolve(WindowsApp[] apps, string raw, out bool exact)
    {
        exact = false;
        string? term = Requested(raw), literal = Literal(raw);
        if (term == null && literal == null) return [];
        var found = ByTitle(apps, literal);
        if (found.Length > 0) { exact = true; return found; }
        if (term == null) return found;
        return Find(apps, term, out exact);
    }
    // A synchronous check for validate(): one consistent view (the newest finished load), so two checks of one batch
    // agree; a missing, failed, stale or invalidated catalog starts a renewal without changing that view.
    // The newest finished load, for one validation (renewal started when it is missing or stale).
    // One view pinned for a whole response (all its calls validate against the same catalog).
    sealed class Pinned(Snapshot? view) { internal readonly Snapshot? View = view; }
    static readonly AsyncLocal<Pinned?> pinned = new();
    /// <summary>
    /// Pins one view of the catalog for a whole response (all its calls validate against the same catalog); disposing the return value
    /// undoes it.
    /// </summary>
    internal static IDisposable Pin()
    {
        var previous = pinned.Value;
        pinned.Value = new Pinned(previous?.View ?? View());
        return new Unpin(previous);
    }
    sealed class Unpin(Pinned? previous) : IDisposable { public void Dispose() => pinned.Value = previous; }
    /// <summary>
    /// The newest finished load (or the one pinned by Pin), for a synchronous validation; starts a renewal when it is missing or stale.
    /// May be null.
    /// </summary>
    internal static Snapshot? View()
    {
        if (pinned.Value is { } fixedView) return fixedView.View;
        Snapshot? view;
        lock (Gate) view = last;
        if (view is null || !view.Fresh) _ = Load();
        return view;
    }
    /// <summary>There is an app with that name in the current catalog (without waiting; starts a renewal if needed).</summary>
    internal static bool Installed(string name)
    {
        Snapshot? view;
        lock (Gate) view = last;
        if (view is null || !view.Fresh) _ = Load();
        return view != null && Find(view.Apps, name).Length > 0;
    }
    /// <summary>The list came from a complete enumeration (no unreadable source).</summary>
    internal static bool Complete(WindowsApp[] apps) => !incompleteResults.TryGetValue(apps, out _);
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<WindowsApp[], object> incompleteResults = new();
    /// <summary>One snapshot per finished enumeration: entries, completeness, generation and validity (Environment.TickCount64, in ms).</summary>
    internal sealed record Snapshot(WindowsApp[] Apps, bool Complete, long Generation, long Expires)
    {
        /// <summary>Still valid, not invalidated and still the published one.</summary>
        internal bool Fresh
        {
            get { lock (Gate) return Environment.TickCount64 < Expires && Generation > invalidated && ReferenceEquals(last, this); }
        }
    }
    /// <summary>
    /// The fresh snapshot, or the load in progress, or a new load (one that failed is replaced). The enumeration runs on a background
    /// STA thread.
    /// </summary>
    internal static Task<Snapshot> Load()
    {
        lock (Gate)
        {
            if (last is { } done && Environment.TickCount64 < done.Expires && done.Generation > invalidated
                && (loading == null || loading.IsCompleted)) return Task.FromResult(done);
            if (loading is { IsCompleted: false } && loadingGeneration > invalidated
                && Environment.TickCount64 < loadingDeadline) return loading;
            long mine = ++generation;
            loadingGeneration = mine; loadingDeadline = Environment.TickCount64 + (long)Timeout.TotalMilliseconds;
            var result = new TaskCompletionSource<Snapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
            loading = result.Task;
            var thread = new Thread(() =>
            {
                try
                {
                    var apps = Enumerate(out bool complete);
                    var snapshot = new Snapshot(apps, complete, mine, Environment.TickCount64 + 60000);
                    // Published only if no newer load started and it was not invalidated meanwhile.
                    lock (Gate) if ((last == null || last.Generation < mine) && mine > invalidated && mine == loadingGeneration) last =
                        snapshot;
                    result.SetResult(snapshot);
                }
                catch (Exception e) { result.SetException(e); }
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA); thread.Start();
            return loading;
        }
    }
    /// <summary>The whole catalog, waiting at most Timeout.</summary>
    public static async Task<WindowsApp[]> List() => (await Within(new Budget(), CancellationToken.None)).Apps;
    /// <summary>
    /// The single bounded wait (30 s), shared by a request or a model batch through its budget object.
    /// </summary>
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    /// <summary>The wait budget of a request or batch (30 s from creation).</summary>
    internal sealed class Budget
    {
        long until = Environment.TickCount64 + (long)Timeout.TotalMilliseconds;
        /// <summary>A person answered the picker: the automatic waits after that get a deliberate new budget.</summary>
        internal void Renew() => Interlocked.Exchange(ref until, Environment.TickCount64 + (long)Timeout.TotalMilliseconds);
        /// <summary>The time left in the budget (zero when it ran out).</summary>
        internal TimeSpan Left => TimeSpan.FromMilliseconds(Math.Max(0, Interlocked.Read(ref until) - Environment.TickCount64));
    }
    /// <summary>
    /// A snapshot still fresh after the wait: one that expired or was replaced in the meantime is waited for again, within the same budget.
    /// Throws TimeoutException when the budget runs out.
    /// </summary>
    internal static async Task<Snapshot> Within(Budget budget, CancellationToken ct)
    {
        while (true)
        {
            // A cancelled request never starts a load.
            ct.ThrowIfCancellationRequested();
            Snapshot snapshot;
            try { snapshot = await Load().WaitAsync(budget.Left, ct); }
            catch (TimeoutException) { throw new TimeoutException(I18n.Tr("The Windows app list took too long. Try again.")); }
            ct.ThrowIfCancellationRequested();
            // A replaced (unpublished) or expired generation is waited for again within the budget.
            if (snapshot.Fresh) return snapshot;
            if (budget.Left <= TimeSpan.Zero) throw new TimeoutException(I18n.Tr("The Windows app list took too long. Try again."));
        }
    }
    /// <summary>
    /// The current entry of an id in a fresh snapshot (choices of the bar and of the model); an absence in an incomplete catalog is not
    /// conclusive. Throws when the app changed or is gone.
    /// </summary>
    internal static async Task<WindowsApp> Current(WindowsApp app, Budget budget, CancellationToken ct)
    {
        var snapshot = await Within(budget, ct);
        var current = snapshot.Apps.FirstOrDefault(a => string.Equals(a.Id, app.Id, StringComparison.OrdinalIgnoreCase));
        if (current != null && current.Link != app.Link) throw new InvalidOperationException(I18n.Tr("The app changed. Ask again."));
        return current
            ?? throw new InvalidOperationException(snapshot.Complete ? "Unsupported app: " + app.Name
                : I18n.Tr("Couldn't read every installed app. Try again."));
    }
    // The target of a .lnk through the Shell (STA enumeration thread); null when it cannot be read.
    // The executable an entry really launches: a shortcut's resolved target, otherwise its target.
    static string? Executable(WindowsApp app) => app.Link is string link ? link.Split('\0')[0] : app.Target;
    /// <summary>
    /// The target of a .lnk through the Shell (WScript.Shell, on the enumeration's STA thread) and its arguments; null when it cannot be
    /// read.
    /// </summary>
    internal static (string target, string args)? LinkTarget(string shortcut)
    {
        object? shell = null, link = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!);
            link = ((dynamic)shell!).CreateShortcut(shortcut);
            string target = ((dynamic)link).TargetPath, args = ((dynamic)link).Arguments ?? "";
            return string.IsNullOrWhiteSpace(target) || !Path.IsPathFullyQualified(target) ? null : (Path.GetFullPath(target), args);
        }
        catch (Exception e) when (e is COMException or ArgumentException or InvalidCastException
            or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or NotSupportedException or PathTooLongException) { return null; }
        finally { Release(link); Release(shell); }
    }
    static void Release(object? o) { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); }
    static WindowsApp[] Enumerate(out bool complete)
    {
        bool incomplete = false;
        var apps = Collect(ref incomplete);
        if (incomplete) incompleteResults.Add(apps, new object());
        complete = !incomplete;
        return apps;
    }
    /// <summary>The entries a name means (the overload below says whether it was by the literal title).</summary>
    public static WindowsApp[] Find(IEnumerable<WindowsApp> apps, string name) => Find(apps, name, out _);
    /// <summary>
    /// literal: matched the requested title itself; otherwise an alias, the name without ".exe", an id or an executable name — a fallback
    /// that depends on the absence of a higher-priority title, which only a complete catalog confirms.
    /// </summary>
    public static WindowsApp[] Find(IEnumerable<WindowsApp> apps, string name, out bool literal)
    {
        literal = false;
        var term = Key(name);
        // A literal title ending in ".exe" is an identity of its own, matched before the executable name.
        if (term.EndsWith(".exe", StringComparison.Ordinal)
            && apps.Where(a => Key(a.Name) == term).ToArray() is { Length: > 0 } exeTitle) { literal = true; return exeTitle; }
        if (term.EndsWith(".exe", StringComparison.Ordinal)) term = term[..^4];
        if (term == "") return [];
        string alias = Aliases.GetValueOrDefault(term, term);
        foreach (var q in new[] { term, alias }.Distinct())
        {
            var exact = apps.Where(a => Key(a.Name) == q).ToArray();
            if (exact.Length != 0) { literal = q == Key(name); return exact; }
        }
        return apps.Where(a => Key(a.Id) == term || a.Target != null && Key(Path.GetFileNameWithoutExtension(a.Target)) == term).ToArray();
    }
    /// <summary>
    /// Starts the app (Start menu and Store ones through explorer.exe shell:AppsFolder; the others through the file). A shortcut only opens
    /// while it still runs what was listed.
    /// </summary>
    public static void Start(WindowsApp app)
    {
        if (app.Source is "Iniciar" or "Windows / Store")
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) {
                UseShellExecute = false };
            info.ArgumentList.Add(@"shell:AppsFolder\" + app.Id);
            Process.Start(info)?.Dispose();
        }
        else
        {
            if (!File.Exists(app.Id)) throw new FileNotFoundException("O aplicativo mudou. Atualize a lista.");
            // A shortcut opens only while it still launches what was listed (target and arguments).
            if (app.Source == "Atalho" && (app.Link == null || LinkTarget(app.Id) is not { } now
                || now.target + "\0" + now.args != app.Link))
                throw new InvalidOperationException(I18n.Tr("The app changed. Ask again."));
            Process.Start(new ProcessStartInfo(app.Id) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(app.Id)
                })?.Dispose();
        }
    }
}
