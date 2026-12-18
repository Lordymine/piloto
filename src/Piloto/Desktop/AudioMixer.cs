// The Windows volume mixer. The master volume and each app's volume on the default
// output device, read and changed through Core Audio (NAudio.CoreAudioApi), with the names a person uses for them.
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using NAudio.CoreAudioApi;
using Piloto.Actions;
using Piloto.Local;
namespace Piloto.Desktop;

/// <summary>
/// An audio session of the mixer. Id identifies it for a later change; Volume goes from 0 to 100; System marks the system sounds.
/// </summary>
internal sealed record AudioSession(string Id, int ProcessId, string Process, string Display, int Volume, bool Muted, bool Active,
    bool System = false);

/// <summary>The Windows volume mixer as the "volume" action sees it; the tests replace it with a fake (VolumeControl.Create).</summary>
internal interface IAudioMixer
{
    /// <summary>
    /// Master volume (0–100) and mute of the default output. Throws InvalidOperationException when Windows has no output device.
    /// </summary>
    (int Volume, bool Muted) Master();
    /// <summary>Changes the master volume and/or mute of the default output (null = leave as is). Real effect on the Windows mixer.</summary>
    void SetMaster(int? volume, bool? mute);
    /// <summary>The live audio sessions on the default output.</summary>
    IReadOnlyList<AudioSession> Sessions();
    /// <summary>Changes the volume and/or mute of a session by Id (null = leave as is); throws when the session is gone.</summary>
    void SetSession(string id, int? volume, bool? mute);
}

/// <summary>
/// The Windows default output (the one the person hears), read and changed through Core Audio (NAudio). Each call opens the device
/// again, so a headset plugged in midway is the one that changes.
/// </summary>
internal sealed class CoreAudioMixer : IAudioMixer
{
    static T WithDevice<T>(Func<MMDevice, T> use)
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            if (!devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) throw new InvalidOperationException(
                "Nenhuma saída de áudio ativa no Windows.");
            using var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return use(device);
        }
        catch (COMException) { throw new InvalidOperationException("Não consegui ler o mixer de volume do Windows."); }
    }
    static int Percent(float scalar) => Math.Clamp((int)Math.Round(scalar * 100, MidpointRounding.AwayFromZero), 0, 100);
    /// <inheritdoc/>
    public (int Volume, bool Muted) Master() =>
        WithDevice(d => (Percent(d.AudioEndpointVolume.MasterVolumeLevelScalar), d.AudioEndpointVolume.Mute));
    /// <inheritdoc/>
    public void SetMaster(int? volume, bool? mute) => WithDevice(d =>
    {
        if (volume is int v) d.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(v, 0, 100) / 100f;
        if (mute is bool m) d.AudioEndpointVolume.Mute = m;
        return 0;
    });
    // Each live session with its process; sessions of processes that already exited are left out.
    static IEnumerable<(AudioSessionControl Control, AudioSession Session)> Read(MMDevice device)
    {
        var manager = device.AudioSessionManager;
        manager.RefreshSessions();
        var all = manager.Sessions;
        for (int i = 0; i < all.Count; i++)
        {
            var control = all[i];
            AudioSession? session = null;
            try
            {
                if (control.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateExpired) continue;
                bool system = control.IsSystemSoundsSession;
                int pid = (int)control.GetProcessID;
                string process = "";
                if (!system)
                {
                    if (pid <= 0) continue;
                    try { using var p = Process.GetProcessById(pid); process = p.ProcessName; }
                    catch (ArgumentException) { continue; }
                    catch (InvalidOperationException) { continue; }
                }
                // A display name like "@%SystemRoot%\System32\AudioSrv.Dll,-202" is a resource reference, not a name.
                var display = control.DisplayName is string d && !d.StartsWith('@') ? d.Trim() : "";
                var volume = control.SimpleAudioVolume;
                session = new AudioSession(control.GetSessionInstanceIdentifier ?? i.ToString(CultureInfo.InvariantCulture), pid, process,
                    display,
                    Percent(volume.Volume), volume.Mute,
                        control.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive, system);
            }
            catch (COMException) { continue; }
            yield return (control, session!);
        }
    }
    /// <inheritdoc/>
    public IReadOnlyList<AudioSession> Sessions() => WithDevice(d => Read(d).Select(s => s.Session).ToList());
    /// <inheritdoc/>
    public void SetSession(string id, int? volume, bool? mute) => WithDevice(d =>
    {
        foreach (var (control, session) in Read(d))
        {
            if (session.Id != id) continue;
            if (volume is int v) control.SimpleAudioVolume.Volume = Math.Clamp(v, 0, 100) / 100f;
            if (mute is bool m) control.SimpleAudioVolume.Mute = m;
            return 0;
        }
        throw new InvalidOperationException("O aplicativo parou de tocar antes da mudança.");
    });
}

/// <summary>The volume action: which sessions a name means, the change and the text the model (or the bar) gets back.</summary>
/// <remarks>Called by the VolumeHandler (model steps) and by the local shortcuts. Drives the real Windows mixer.</remarks>
internal static class VolumeControl
{
    /// <summary>
    /// A model only takes the master volume past this value (80%) from a level already at or above it (one more request).
    /// </summary>
    internal const int ModelCap = 80;
    /// <summary>The mixer factory; the tests replace it with a fake.</summary>
    internal static Func<IAudioMixer> Create = () => new CoreAudioMixer();
    /// <summary>The process name of the default browser (null when unknown); replaceable in the tests.</summary>
    internal static Func<string?> DefaultBrowser = ReadDefaultBrowser;

    /// <summary>The name the master volume has in the texts ("geral").</summary>
    internal const string MasterName = "geral";
    const string SystemName = "sons do sistema";
    static readonly HashSet<string> MasterNames =
        ["master", "geral", "volume geral", "som geral", "sistema", "tudo", "todos", "system", "all", "windows", "computador", "pc"];
    static readonly HashSet<string> BrowserNames = ["navegador", "browser", "o navegador", "internet"];
    static readonly HashSet<string> MusicNames = ["musica", "music", "a musica", "som da musica", "player", "player de musica"];
    static readonly string[] Browsers = ["chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc", "iexplore"];
    static readonly string[] MusicApps =
        ["spotify", "applemusic", "itunes", "music.ui", "deezer", "tidal", "amazon music", "youtube music", "ytmdesktop", "foobar2000",
        "aimp", "winamp", "musicbee", "vlc"];
    // Names people say for a process whose name differs.
    static readonly Dictionary<string, string> Spoken = new()
    {
        ["google chrome"] = "chrome", ["edge"] = "msedge", ["microsoft edge"] = "msedge", ["mozilla firefox"] = "firefox",
        ["teams"] = "ms-teams", ["microsoft teams"] = "ms-teams", ["zap"] = "whatsapp", ["whats"] = "whatsapp",
        ["sons do sistema"] = "", ["som do sistema"] = "", ["system sounds"] = "",
    };
    // How a process is shown back (the name a person knows).
    static readonly Dictionary<string, string> Shown = new() { ["msedge"] = "edge", ["ms-teams"] = "teams", ["music.ui"] = "groove" };

    /// <summary>Normalizes a name: lowercase, no accents, no ".exe", single spaces, no leading article.</summary>
    internal static string Name(string text)
    {
        var plain = new string(text.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        var name = Regex.Replace(plain.ToLowerInvariant(), @"\s+", " ").Trim();
        name = Regex.Replace(name, @"\.exe\z", "");
        return Regex.Replace(name, @"\A(?:o|a|os|as|do|da|no|na|the) ", "");
    }
    /// <summary>True when the target is the master volume (null, or a name such as "geral", "tudo", "master").</summary>
    internal static bool IsMaster(string? target) => target == null || MasterNames.Contains(Name(target));

    /// <summary>
    /// The sessions of an app (Chrome has several processes and sessions: they change together). Key is the normalized name ("" = system
    /// sounds).
    /// </summary>
    internal sealed record App(string Key, string Shown, string Display, AudioSession[] Sessions)
    {
        /// <summary>The highest volume among the app's sessions (0–100).</summary>
        internal int Volume => Sessions.Max(s => s.Volume);
        /// <summary>True only when all sessions are muted.</summary>
        internal bool Muted => Sessions.All(s => s.Muted);
        /// <summary>Some session is playing now.</summary>
        internal bool Active => Sessions.Any(s => s.Active);
    }
    static readonly string Self = Process.GetCurrentProcess().ProcessName;
    /// <summary>Groups the sessions by app; those playing now first, the system sounds last.</summary>
    internal static List<App> Apps(IEnumerable<AudioSession> sessions)
    {
        return sessions
            .GroupBy(s => s.System ? "" : Name(s.Process.Length > 0 ? s.Process : s.Display))
            .Select(g =>
            {
                var first = g.First();
                string shown = g.Key == "" ? SystemName : string.Equals(first.Process, Self, StringComparison.OrdinalIgnoreCase) ? "piloto"
                    : Shown.GetValueOrDefault(g.Key, g.Key);
                return new App(g.Key, shown, g.Select(s => s.Display).FirstOrDefault(d => d.Length > 0) ?? "", g.ToArray());
            })
            // Apps playing now first, the system sounds last.
            .OrderBy(a => a.Key == "" ? 2 : a.Active ? 0 : 1)
            .ToList();
    }

    /// <summary>
    /// The app a name means (browser, music, aliases, part of the name): null without a match; ambiguous lists the candidates
    /// when several fit.
    /// </summary>
    internal static App? Find(IReadOnlyList<App> apps, string target, out App[] ambiguous)
    {
        ambiguous = [];
        var n = Name(target);
        if (n.Length == 0) return null;
        if (BrowserNames.Contains(n))
        {
            var browsers = apps.Where(a => Browsers.Contains(a.Key)).ToList();
            var preferred = DefaultBrowser();
            return browsers.FirstOrDefault(a => a.Key == preferred) ?? browsers.FirstOrDefault(a => a.Active) ?? browsers.FirstOrDefault();
        }
        if (MusicNames.Contains(n))
        {
            var music = apps.Where(a => MusicApps.Contains(a.Key)).ToList();
            return music.FirstOrDefault(a => a.Active) ?? music.FirstOrDefault();
        }
        if (Spoken.TryGetValue(n, out var key)) n = key;
        bool Same(App a) => a.Key == n || Name(a.Shown) == n || a.Display.Length > 0 && Name(a.Display) == n;
        if (apps.FirstOrDefault(Same) is App exact) return exact;
        if (n.Length < 3) return null;
        // A part of the name: "whats" for WhatsApp, "google chrome" for chrome.
        var partial = apps.Where(a => a.Key.Length > 0
            && (a.Key.StartsWith(n, StringComparison.Ordinal) || a.Key.Length >= 3 && Regex.IsMatch(n, @"\b" + Regex.Escape(a.Key) + @"\b"))
            || a.Display.Length > 0 && Name(a.Display).Contains(n, StringComparison.Ordinal)).ToArray();
        if (partial.Length == 1) return partial[0];
        if (partial.Length > 1) ambiguous = partial;
        return null;
    }

    static string Level(int volume, bool muted) => volume + "%" + (muted ? " (mudo)" : "");
    /// <summary>Summary of the mixer, e.g. "chrome 80% · spotify 45% (mudo) · geral 60%": at most 10 apps, then the master.</summary>
    internal static string State(IAudioMixer mixer) => State(Apps(mixer.Sessions()), mixer.Master());
    static string State(List<App> apps, (int Volume, bool Muted) master)
    {
        var parts = apps.Take(10).Select(a => a.Shown + " " + Level(a.Volume, a.Muted)).ToList();
        parts.Add(MasterName + " " + Level(master.Volume, master.Muted));
        return (apps.Count == 0 ? "Nenhum aplicativo com som agora. " : "") + string.Join(" · ", parts);
    }

    /// <summary>
    /// Runs an already validated volume step. fromModel: a model's batch (the 80% master cap applies); the person's own words
    /// (local shortcuts) have no cap. Returns what changed and the mixer state.
    /// </summary>
    /// <remarks>Changes the real Windows volume.</remarks>
    internal static string Apply(IAudioMixer mixer, Step step, bool fromModel)
    {
        bool changes = step.level != null || step.change != null || step.mute != null;
        if (!changes) return State(mixer);
        // A new level unmutes, as moving the slider does; an explicit mute wins.
        static (int? Volume, bool? Mute, string Note) Plan(Step s, int current, bool muted)
        {
            int? next = s.level ?? (s.change is int c ? Math.Clamp(current + c, 0, 100) : null);
            bool? mute = s.mute ?? (next > 0 && muted ? false : null);
            return (next, mute, "");
        }
        if (IsMaster(step.target))
        {
            var (current, muted) = mixer.Master();
            var (next, mute, note) = Plan(step, current, muted);
            if (fromModel && next > ModelCap && current < ModelCap)
            {
                next = ModelCap;
                note = "Subi até 80%; peça de novo para passar disso. ";
            }
            mixer.SetMaster(next, mute);
            var after = mixer.Master();
            return note + "Volume " + MasterName + ": " + Level(after.Volume, after.Muted) + ". Agora: "
                + State(Apps(mixer.Sessions()), after);
        }
        var apps = Apps(mixer.Sessions());
        var app = Find(apps, step.target!, out var ambiguous);
        if (app == null)
        {
            var state = State(apps, mixer.Master());
            return ambiguous.Length > 0
                ? $"\"{step.target}\" pode ser {string.Join(" ou ", ambiguous.Select(a => a.Shown))}. Diga qual. Agora: {state}"
                : $"Não achei \"{step.target}\" no mixer de volume (só aparecem apps tocando ou abertos com som). Agora: {state}";
        }
        var plan = Plan(step, app.Volume, app.Muted);
        foreach (var session in app.Sessions) mixer.SetSession(session.Id, plan.Volume, plan.Mute);
        var now = Apps(mixer.Sessions());
        var changed = now.FirstOrDefault(a => a.Key == app.Key);
        return "Volume do " + app.Shown + ": " + (changed == null ? "?" : Level(changed.Volume, changed.Muted)) + ". Agora: "
            + State(now, mixer.Master());
    }

    // The person's own words in Portuguese, without the model ("volume 30", "abaixa o volume", "volume do chrome
    // em 20", "muta o spotify", "desmuta", "tira o mudo do discord", "volume no máximo", "silencia tudo"). The phrase is
    // compared without accents or case; an app name is at most three words (anything longer goes to the model).
    const string Number = @"(?<n>[0-9]{1,3})(?: ?%| por cento)?";
    const string Target = @"(?<t>[a-z0-9][a-z0-9.+-]*(?: [a-z0-9.+-]+){0,2}?)";
    const string Of = @"(?:do|da|de|dos|das|no|na)";
    static readonly Regex[] Levels =
    [
        new(@"\A(?:(?:coloca|coloque|poe|ponha|deixa|deixe|muda|mude|ajusta|ajuste|bota|bote) )?(?:o )?volume(?: geral| total)?(?: " + Of
            + " " + Target + @")?(?: (?:em|para|pra|pro|a|no|na))? " + Number + @"\z", RegexOptions.CultureInvariant),
        new(@"\A(?:(?:coloca|coloque|poe|ponha|deixa|deixe|bota|bote) )?(?:o )?volume(?: geral| total)?(?: " + Of + " " + Target
            + @")? (?:no|ao|em) (?<m>maximo|minimo)\z", RegexOptions.CultureInvariant),
    ];
    static readonly Regex Raise =
        new(
        @"\A(?<v>aumenta|aumente|aumentar|sobe|suba|subir|levanta|abaixa|abaixe|abaixar|baixa|baixe|diminui|diminua|diminuir|reduz|" +
        @"reduza) (?:o )?(?:volume|som)(?: geral| total)?(?: " + Of + " " + Target + @")?(?: em " + Number
            + @"| (?:para|pra|ate) (?<l>[0-9]{1,3})(?: ?%| por cento)?)?\z", RegexOptions.CultureInvariant);
    static readonly Regex Mute = new(@"\A(?:muta|mute|mutar|silencia|silencie|silenciar)(?: (?:o |a )?" + Target + @")?\z",
        RegexOptions.CultureInvariant);
    static readonly Regex Unmute = new(@"\A(?:(?:desmuta|desmute|desmutar|dessilencia|dessilencie)(?: (?:o |a )?" + Target
        + @")?|tira (?:o )?(?:mudo|silencio)(?: " + Of + " " + Target + @")?|(?:liga|ativa|ative) o som(?: " + Of + " " + Target + @")?)\z",
        RegexOptions.CultureInvariant);
    static readonly Regex Report = new(@"\A(?:qual (?:e )?o )?volume(?: geral| total)?(?: " + Of + " " + Target + @")?\z",
        RegexOptions.CultureInvariant);
    /// <summary>
    /// Recognizes a volume request in Portuguese without the model ("volume 30", "muta o spotify"…) and returns the step; null leaves the
    /// request to the model.
    /// </summary>
    internal static Step? Phrase(string raw)
    {
        var s = Regex.Replace(Shortcuts.Spoken(raw), @"\A(?:(?:piloto|por favor),? )+|,? por favor\z", "");
        s = Regex.Replace(s, @"[.!?]+\z", "").Trim();
        string? T(Match m) => m.Groups["t"].Success && !IsMaster(m.Groups["t"].Value) && !MasterWords.Contains(Name(m.Groups["t"].Value))
            ? m.Groups["t"].Value : null;
        foreach (var pattern in Levels)
            if (pattern.Match(s) is { Success: true } m)
            {
                int level = m.Groups["m"].Success ? m.Groups["m"].Value == "maximo" ? 100 : 0
                    : int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture);
                if (level > 100) return new Step("answer", "Use um volume de 0 a 100.");
                return new Step("volume", target: T(m), level: level);
            }
        if (Raise.Match(s) is { Success: true } r)
        {
            // "aumenta o volume para 50" sets the level; "aumenta o volume em 20" changes it by 20.
            if (r.Groups["l"].Success)
            {
                int to = int.Parse(r.Groups["l"].Value, CultureInfo.InvariantCulture);
                return to > 100 ? new Step("answer", "Use um volume de 0 a 100.") : new Step("volume", target: T(r), level: to);
            }
            int amount = r.Groups["n"].Success ? int.Parse(r.Groups["n"].Value, CultureInfo.InvariantCulture) : 10;
            if (amount is < 1 or > 100) return new Step("answer", "Use uma mudança de 1 a 100.");
            bool up = Regex.IsMatch(r.Groups["v"].Value, @"\A(?:aumenta|aumente|aumentar|sobe|suba|subir|levanta)\z");
            return new Step("volume", target: T(r), change: up ? amount : -amount);
        }
        if (Mute.Match(s) is { Success: true } mute) return new Step("volume", target: T(mute), mute: true);
        if (Unmute.Match(s) is { Success: true } unmute) return new Step("volume", target: T(unmute), mute: false);
        if (Report.Match(s) is { Success: true } report) return new Step("volume", target: T(report));
        return null;
    }
    // Words that mean the whole computer in these phrases ("muta o som", "silencia tudo").
    static readonly HashSet<string> MasterWords = ["som", "volume", "computador", "audio"];

    // The default browser's process from its https handler (UserChoice ProgId).
    static string? ReadDefaultBrowser()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice");
            var id = key?.GetValue("ProgId") as string ?? "";
            return id.StartsWith("ChromeHTML", StringComparison.OrdinalIgnoreCase) ? "chrome"
                : id.StartsWith("MSEdge", StringComparison.OrdinalIgnoreCase) ? "msedge"
                : id.StartsWith("FirefoxURL", StringComparison.OrdinalIgnoreCase) ? "firefox"
                : id.StartsWith("BraveHTML", StringComparison.OrdinalIgnoreCase) ? "brave"
                : id.StartsWith("Opera", StringComparison.OrdinalIgnoreCase) ? "opera"
                : id.StartsWith("Vivaldi", StringComparison.OrdinalIgnoreCase) ? "vivaldi"
                : null;
        }
        catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException) { return null; }
    }
}
