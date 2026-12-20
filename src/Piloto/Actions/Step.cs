// The desktop tool's step and its validation, with the tool's names and units.
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Piloto.Desktop;
using Piloto.Infrastructure;
using Piloto.Models;
using Piloto.Compat;
namespace Piloto.Actions;

// Positions and dimensions are 0–1000 on each axis of the primary display.
// x2, y2 and path of a drag (0–1000 too) and the target of a window action.
/// <summary>
/// A step of the desktop tool, with the tool's names and units: <c>action</c> plus the fields
/// the action uses. Positions and sizes (x, y, w, h, x2, y2, <c>path</c> points) go from 0 to 1000 on each axis of the primary
/// monitor; <c>dy</c> is the scroll amount, <c>seconds</c> the recording duration, <c>target</c> the window or the volume target and
/// <c>level</c>/<c>change</c>/<c>mute</c> the volume. A null field = not sent. Created only by <c>StepRules.Validate</c>
/// (model steps) or by the local commands; the executor never receives raw JSON.
/// </summary>
internal sealed record Step(string action, string? text = null, double? x = null, double? y = null,
    double? w = null, double? h = null, int? dy = null, int? seconds = null, double? x2 = null, double? y2 = null,
    double[][]? path = null, string? target = null, int? level = null, int? change = null, bool? mute = null,
    int? element = null)
{
    // Assigned by the local pointer only. Never accepted from a model or serialized.
    internal WindowPointer.Caret? Caret { get; init; }
    internal bool DeleteSelection { get; init; }
}
// volume carries target (master or an app name), level 0–100, change ±1–100 and mute.

/// <summary>
/// Rules of the desktop tool: validation of a batch of model steps, catalog of programs,
/// folders and shortcuts, English local commands (<c>Local</c> and spoken shortcuts) and the legacy conversions between
/// <c>Step</c> and <c>Plan</c>. No state beyond the fixed tables; may be called from any thread.
/// </summary>
internal static class StepRules
{
    // A step list as JSON nodes built in memory: no UTF-8 round trip, so a lone surrogate in a text survives.
    /// <summary>
    /// Converts steps into a JSON list built in memory (no UTF-8 round trip, so a lone surrogate in a text
    /// survives). Used by the model clients and by the review to resend or log the batch.
    /// </summary>
    internal static System.Text.Json.Nodes.JsonArray Nodes(IEnumerable<Step> steps)
    {
        var list = new System.Text.Json.Nodes.JsonArray();
        foreach (var s in steps)
        {
            var o = new System.Text.Json.Nodes.JsonObject { ["action"] = s.action };
            if (s.text != null) o["text"] = s.text;
            // Typed doubles in memory: a non-finite value in a field the action ignores survives, as in the reference.
            foreach (var (k, v) in new (string, double?)[] { ("x", s.x), ("y", s.y), ("w", s.w), ("h", s.h) }) if (v != null) o[k] =
                System.Text.Json.Nodes.JsonValue.Create(v.Value);
            // Numbers as JSON numbers parsed from text, like a model's reply (an in-memory int is not readable as double).
            if (s.dy != null) o["dy"] = System.Text.Json.Nodes.JsonNode.Parse(
                s.dy.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (s.seconds != null) o["seconds"] =
                System.Text.Json.Nodes.JsonNode.Parse(s.seconds.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            // The drag end, its optional path and the window target.
            foreach (var (k, v) in new (string, double?)[] { ("x2", s.x2), ("y2", s.y2) }) if (v != null) o[k] =
                System.Text.Json.Nodes.JsonValue.Create(v.Value);
            if (s.path != null) o["path"] = new System.Text.Json.Nodes.JsonArray(
                s.path.Select(p => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonArray(
                p.Select(n => (System.Text.Json.Nodes.JsonNode)System.Text.Json.Nodes.JsonValue.Create(n)).ToArray())).ToArray());
            if (s.target != null) o["target"] = s.target;
            if (s.level != null) o["level"] = System.Text.Json.Nodes.JsonNode.Parse(
                s.level.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (s.change != null) o["change"] =
                System.Text.Json.Nodes.JsonNode.Parse(s.change.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (s.mute != null) o["mute"] = s.mute.Value;
            if (s.element != null) o["element"] = System.Text.Json.Nodes.JsonNode.Parse(
                s.element.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            list.Add(o);
        }
        return list;
    }
    /// <summary>Maximum number of steps in a model batch (validation: "Expected 1–8 actions").</summary>
    internal const int MaxSteps = 8;
    // The tool's actions: one StepHandler each, registered in ActionDispatcher (which keeps this order).
    /// <summary>Names of the accepted actions, in the <c>ActionDispatcher</c> registration order (one <c>StepHandler</c> each).</summary>
    internal static string[] Actions => ActionDispatcher.Actions;
    // The actions that cannot change what is on screen.
    static readonly string[] QuietActions = ["fetch", "read_file", "write_file", "remember", "web_search", "clipboard"];
    /// <summary>Whether every step of a batch leaves the screen as it was: the next round may reuse the capture.</summary>
    internal static bool Quiet(IEnumerable<Step> steps) => steps.All(s => QuietActions.Contains(s.action));
    // drag and window are accepted by every client, but only the agent tool and prompt describe them (the base tool and
    // prompt stay unchanged).
    /// <summary>Maximum number of intermediate points in a <c>drag</c>'s <c>path</c>.</summary>
    internal const int MaxPath = 64;
    // volume is described by the tool and the prompt of every client (it acts on the mixer, not the screen).
    /// <summary>Maximum length, in characters, of a <c>volume</c> step's <c>target</c>.</summary>
    internal const int MaxVolumeTarget = 80;
    /// <summary>Commands accepted by the <c>window</c> action, in the <c>text</c> field.</summary>
    internal static readonly string[] WindowCommands = ["focus", "maximize", "minimize", "restore", "close"];
    /// <summary>User folders that <c>open</c> accepts by name (opened in File Explorer).</summary>
    internal static readonly string[] Folders = ["desktop", "downloads", "documents", "pictures", "videos"];
    /// <summary>
    /// Programs that <c>open</c> knows by name: name → (macOS app, Windows target: executable, URI or URL).
    /// </summary>
    internal static readonly Dictionary<string, (string Mac, string Windows)> Programs = new()
    {
        ["calendar"] = ("Calendar", "outlookcal:"), ["mail"] = ("Mail", "mailto:"), ["calculator"] = ("Calculator", "calc.exe"),
        ["notes"] = ("Notes", "notepad.exe"), ["files"] = ("Finder", "explorer.exe"), ["browser"] = ("Safari", "https://www.google.com"),
        ["settings"] = ("System Settings", "ms-settings:"), ["music"] = ("Music", "spotify:"),
            ["camera"] = ("Photo Booth", "microsoft.windows.camera:"),
        ["spotify"] = ("Spotify", "spotify:"), ["chrome"] = ("Google Chrome", "chrome.exe"), ["slack"] = ("Slack", "slack:"),
        ["textedit"] = ("TextEdit", "notepad.exe"), ["notepad"] = ("TextEdit", "notepad.exe"),
    };
    static readonly Dictionary<string, string> Aliases = new()
    {
        ["safari"] = "browser", ["web browser"] = "browser", ["default browser"] = "browser", ["google chrome"] = "chrome",
        ["finder"] = "files", ["file explorer"] = "files", ["system settings"] = "settings", ["system preferences"] = "settings",
        ["photo booth"] = "camera", ["apple music"] = "music",
    };
    /// <summary>All the fixed names that <c>open</c> accepts: programs plus folders.</summary>
    internal static IEnumerable<string> AppNames => Programs.Keys.Concat(Folders);
    /// <summary>
    /// Normalizes the name given to <c>open</c> (lowercase, single spaces, no <c>.app</c>) and resolves aliases
    /// ("safari" → "browser", "finder" → "files"…).
    /// </summary>
    internal static string AppName(string text)
    {
        var name = Regex.Replace(Regex.Replace(Js.Trim(text).ToLowerInvariant(), Js.Re(@"\s+"), " "), @"\.app\z", "");
        return Aliases.TryGetValue(name, out var alias) ? alias : name;
    }
    // Every desktop driver accepts these chords.
    // On Windows, the function keys f1–f12 too, so a window closes with alt+f4 like primary+q/w on macOS.
    // On Windows, the media keys, so music and video play, pause and skip without aiming at a player button.
    /// <summary>
    /// Expression (without anchors) of a shortcut accepted by <c>press</c>: up to 4 modifiers and one key, including f1–f12
    /// and the media keys. Also used by the "press …" local command and by the <c>PressHandler</c>.
    /// </summary>
    internal static readonly string ChordPattern =
        Js.Re(
        @"(?:(?:primary|ctrl|alt|shift|meta)\s*\+\s*){0,4}(?:f(?:1[0-2]|[1-9])|playpause|nexttrack|prevtrack|volumeup|volumedown|" +
        @"volumemute|[a-z0-9,./=[\]-]|space|enter|tab|escape|backspace|delete|home|end|left|right|up|down|pageup|pagedown)");
    static readonly Regex ChordOnly = new("^" + ChordPattern + @"\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // The pattern is ASCII: under JS /i (no u flag) a non-ASCII character such as K (Kelvin) never folds into it, as .NET would.
    // Only the key names must be ASCII; the ECMAScript spaces around "+" stay valid (ctrl\u00A0+\u00A0t).
    static bool AsciiKeys(string chord) => Regex.Replace(chord, Js.Re(@"\s"), "").All(char.IsAscii);
    /// <summary>The whole (trimmed) text is a valid <c>press</c> shortcut, with ASCII-only key names.</summary>
    internal static bool IsChord(string text) => ChordOnly.Match(Js.Trim(text)) is { Success: true } m && AsciiKeys(m.Value);

    // Windows extension approved by the user: any installed app name, never a web address, path or argument.
    static readonly Regex WebOrPath = new(
        Js.Re(@"://|^www\.|\.(?:com|net|org|io|br|dev|app|co|gov|edu|info|me|tv)(?:/|\z)|[/\\:;|<>&""]|\s-"),
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    /// <summary>
    /// Approved Windows extension: the name may be an installed app's (1–160 characters, no control characters) and never a web
    /// address, a path or a command-line argument.
    /// </summary>
    internal static bool InstalledAppName(string name) => name.Length is > 0 and <= 160 && !WebOrPath.IsMatch(name)
        && !name.Any(char.IsControl);

    // validate() of the model clients: an installed app must be in the loaded catalog; the executor checks again before opening.
    /// <summary>
    /// Default installed-app check that the model clients pass to <c>Validate</c> (the real catalog); the tests
    /// replace it with their own predicate.
    /// </summary>
    internal static Func<string, bool> AnyInstalled = WindowsApps.Installed;
    // The catalog entries a dynamic open step was accepted with (by reference: a validated step carries its identity to
    // the executor, never re-derived from its name).
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Step, WindowsApp[]> candidates = new();
    /// <summary>
    /// The catalog entries a dynamic <c>open</c> step was accepted with (bound by reference to the validated step),
    /// or null if the step did not go through that validation. Read by the executor to open exactly the accepted app.
    /// </summary>
    internal static WindowsApp[]? Candidates(Step step) => candidates.TryGetValue(step, out var found) ? found : null;
    // The executor's admission: the same states against the batch's own fresh snapshot.
    /// <summary>
    /// The executor's admission: validates the batch again against the batch's own catalog snapshot (always conclusive).
    /// Throws <c>InvalidDataException</c> with the message the model sees.
    /// </summary>
    internal static Step[] Validate(JsonNode? node, WindowsApps.Snapshot snapshot) => Validate(node, null, snapshot);
    /// <summary>
    /// Validates a batch from the model (1–8 steps, each by its action's handler, in a fixed order of checks) and
    /// returns the ready steps. <c>installed</c> null = only the fixed names; the real catalog is read once per batch.
    /// Throws <c>InvalidDataException</c> ("Unsupported action", "Invalid position"…) with the message the model sees.
    /// </summary>
    internal static Step[] Validate(JsonNode? node, Func<string, bool>? installed = null) => Validate(node, installed, null);
    static Step[] Validate(JsonNode? node, Func<string, bool>? installed, WindowsApps.Snapshot? given)
    {
        if (node is not JsonArray { Count: > 0 and <= MaxSteps } list) throw new InvalidDataException($"Expected 1–{MaxSteps} actions");
        var result = new Step[list.Count];
        // The live catalog is read once per validation (one consistent view for the whole batch); an absence there is
        // "Unsupported app" only when that view is fresh and complete, otherwise the catalog is unavailable (not a model
        // mistake to correct).
        bool live = given != null || installed != null && installed.Equals((Func<string, bool>)WindowsApps.Installed);
        var view = given ?? (live ? WindowsApps.View() : null);
        bool trusted = given != null || view is { } v0 && v0.Fresh;
        var catalog = new OpenCatalog(live, view, trusted, installed);
        for (int i = 0; i < list.Count; i++)
        {
            // Each action validates its own fields (Actions/Handlers); the order of the checks is fixed.
            if (list[i] is not JsonObject s || ActionDispatcher.Find(LocalServices.Text(s["action"])) is not StepHandler handler)
                throw new InvalidDataException("Unsupported action");
            var input = new StepInput(handler.Action, s, catalog);
            handler.Validate(input);
            if (list.Count > 1 && handler.Action == "board" &&
                (input.Text!.StartsWith("choose:", StringComparison.Ordinal) || input.Text.StartsWith("interact:", StringComparison.Ordinal)))
                throw new InvalidDataException("Ask for a choice in a separate tool call and wait for the answer.");
            result[i] = input.Build();
            if (input.Accepted is { } entries) candidates.AddOrUpdate(result[i], entries);
        }
        return result;
    }

    // Legacy Portuguese plans from the local commands, until each producer emits Step directly.
    // "explicar" is a text answer and has no step.
    /// <summary>
    /// Converts a legacy Portuguese <c>Plan</c> (local commands: "abrir", "clicar", "rolar"…) into a step, or null
    /// for "explicar" (text answer) and unknown actions. Used by Local/Shortcuts and by the annotations.
    /// </summary>
    internal static Step? FromPlan(Plan p)
    {
        double? X(int v) => v < 0 ? null : v;
        static string Chord(string value) => value switch
        {
            "Esc" => "escape",
            _ => Regex.Replace(Js.Trim(value).ToLowerInvariant(), Js.Re(@"\s*\+\s*"), "+"),
        };
        return p.action switch
        {
            "abrir" => new Step("open", AppNames.Contains(AppName(p.value)) ? AppName(p.value) : Js.Trim(p.value)),
            "digitar" => new Step("type", p.value),
            "tecla" => new Step("press", Chord(p.value)),
            "clicar" or "ponteiro" => new Step("click", x: p.action == "ponteiro" ? null : X(p.x), y: p.action == "ponteiro" || p.x < 0
                ? null : p.y),
            "duplo" => new Step("double_click", x: X(p.x), y: p.x < 0 ? null : p.y),
            "direito" => new Step("right_click", x: X(p.x), y: p.x < 0 ? null : p.y),
            "mover" => new Step("move", x: p.x, y: p.y),
            "rolar" => new Step("scroll", dy: -p.y),
            "esperar" => new Step("wait"),
            "gravar" => new Step("record", seconds: p.y),
            "recorte" => new Step("copy_region", x: p.x, y: p.y, w: p.w, h: p.h),
            "copiar tela" => new Step("copy_region", x: 0, y: 0, w: 1000, h: 1000),
            "legenda" or "apontar" => new Step("label", p.value, p.x, p.y),
            "caixa" => new Step("box", p.value, p.x, p.y, p.w, p.h),
            "linha" => new Step("line", p.value, p.x, p.y, p.w, p.h),
            _ => null,
        };
    }

    // Spoken shortcuts: each phrase maps to one action.
    static readonly Dictionary<string, string> Keys = new()
    {
        ["new tab"] = "primary+t", ["open a new tab"] = "primary+t", ["open new tab"] = "primary+t", ["next tab"] = "ctrl+tab",
        ["previous tab"] = "ctrl+shift+tab", ["last tab"] = "primary+9", ["reopen closed tab"] = "primary+shift+t",
            ["reopen the last tab"] = "primary+shift+t",
        ["address bar"] = "primary+l", ["select the address bar"] = "primary+l", ["focus the address bar"] = "primary+l",
            ["find on page"] = "primary+f",
        ["find on this page"] = "primary+f", ["zoom in"] = "primary+=", ["zoom out"] = "primary+-", ["reset zoom"] = "primary+0",
            ["actual size"] = "primary+0",
        ["page down"] = "pagedown", ["page up"] = "pageup", ["select all"] = "primary+a", ["copy selection"] = "primary+c",
            ["copy the selection"] = "primary+c",
        ["copy selected text"] = "primary+c", ["bold the selection"] = "primary+b", ["bold selected text"] = "primary+b",
            ["italicize the selection"] = "primary+i",
        ["italicize selected text"] = "primary+i", ["underline the selection"] = "primary+u", ["underline selected text"] = "primary+u",
    };
    static readonly Dictionary<string, (string Mac, string Other)> Navigation = new()
    {
        ["go back"] = ("primary+[", "alt+left"), ["go forward"] = ("primary+]", "alt+right"), ["switch apps"] = ("primary+tab", "alt+tab"),
        ["scroll to the top"] = ("primary+up", "ctrl+home"), ["scroll to the bottom"] = ("primary+down", "ctrl+end"),
            ["start of line"] = ("primary+left", "home"),
        ["end of line"] = ("primary+right", "end"), ["select to the start of the line"] = ("primary+shift+left", "shift+home"),
        ["select to the end of the line"] = ("primary+shift+right", "shift+end"),
            ["select previous word"] = ("alt+shift+left", "ctrl+shift+left"),
        ["select next word"] = ("alt+shift+right", "ctrl+shift+right"),
    };
    /// <summary>
    /// Spoken shortcuts ("new tab", "go back", "scroll down", "tab 3"…) to a step, or null.
    /// <c>platform</c> picks the macOS key ("darwin") or the other platforms' key.
    /// </summary>
    internal static Step? Shortcut(string text, string platform = "win32")
    {
        static Step Press(string chord) => new("press", chord);
        if (Navigation.TryGetValue(text, out var nav)) return Press(platform == "darwin" ? nav.Mac : nav.Other);
        if (Keys.TryGetValue(text, out var key)) return Press(key);
        var relative = Regex.Match(text, @"^(?:go|switch) to (?:the )?((?:next|previous|last) tab)\z");
        if (relative.Success) return Press(Keys[relative.Groups[1].Value]);
        var tab = Regex.Match(text, @"^(?:go to |switch to )?tab ([1-9])\z");
        if (tab.Success) return Press("primary+" + tab.Groups[1].Value);
        var arrow = Regex.Match(text, @"^press (?:the )?(left|right|up|down) arrow(?: key)?\z");
        if (arrow.Success) return Press(arrow.Groups[1].Value);
        var scroll = Regex.Match(text, @"^scroll (up|down)(?: (a (?:little(?: bit)?|bit)(?: more)?|more|again|[0-9]+))?\z");
        if (scroll.Success)
        {
            var amount = scroll.Groups[2].Value;
            // Huge amounts survive here and fail validation.
            int dy = amount.StartsWith("a ", StringComparison.Ordinal) ? 200 : amount is "" or "more" or "again" ? 600
                : (int)Math.Min(int.MaxValue, double.Parse(amount, System.Globalization.CultureInfo.InvariantCulture));
            return new Step("scroll", dy: scroll.Groups[1].Value == "up" ? -dy : dy);
        }
        if (Regex.IsMatch(text, @"^(?:right|double)[ -]click\z")) return new Step(text.StartsWith("right", StringComparison.Ordinal)
            ? "right_click" : "double_click");
        if (Regex.IsMatch(text, @"^(?:take a |copy a )?screenshot\z")) return new Step("copy_region", x: 0, y: 0, w: 1000, h: 1000);
        return null;
    }
    /// <summary>
    /// Normalizes a spoken phrase: lowercase, no final punctuation, single spaces and without "hey piloto",
    /// "can you"/"could you" and "please".
    /// </summary>
    internal static string Spoken(string input)
    {
        var text = Regex.Replace(Js.Trim(Regex.Replace(Js.Trim(input).ToLowerInvariant(), @"[.!?]+\z", "")), Js.Re(@"\s+"), " ");
        text = Regex.Replace(text, @"^(?:hey,? )?piloto,? ", "");
        text = Regex.Replace(text, @"^(?:can you |could you )", "");
        text = Regex.Replace(text, @"^please,? ", "");
        return Regex.Replace(text, @",? please\z", "");
    }
        /// <summary>
    /// Resolves without a model an English command ("type …", "label …", "open notes", "press ctrl+c",
    /// "record 5"…) or the quick form of the bar's language; null when it needs the model. Used by the bar (Local/Shortcuts).
    /// </summary>
    internal static Step? Local(string input, string language, string platform = "win32")
    {
        var literal = Regex.Match(Js.Trim(input), @"^(type|label) ([\s\S]+)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (literal.Success)
        {
            bool label = literal.Groups[1].Value.Equals("label", StringComparison.OrdinalIgnoreCase);
            return new Step(literal.Groups[1].Value.ToLowerInvariant(), literal.Groups[2].Value, label ? 500 : null, label ? 400 : null);
        }
        var text = Spoken(input);
        var open = Regex.Match(text, @"^open (?:(?:my|the) )?([a-z]+)( folder)?\z");
        if (open.Success && (Folders.Contains(open.Groups[1].Value)
            || (!open.Groups[2].Success && Programs.ContainsKey(open.Groups[1].Value))))
            return new Step("open", open.Groups[1].Value);
        if (Shortcut(text, platform) is Step step) return step;
        // Keep punctuation keys (press primary+.) intact.
        var key = new Regex("^press (" + ChordPattern + @")\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var chord = key.Match(Js.Trim(input)); if (!chord.Success || !AsciiKeys(chord.Groups[1].Value)) chord = key.Match(text);
        if (chord.Success && !AsciiKeys(chord.Groups[1].Value)) chord = Match.Empty;
        if (chord.Success) return new Step("press", chord.Groups[1].Value);
        if (text == "click") return new Step("click");
        var record = Regex.Match(text, @"^record ([0-9]+)(?: seconds?)?\z");
        // +"99999999999" is still a number here; validation rejects it with "Record 1–15 seconds".
        if (record.Success) return new Step("record",
            seconds: (int)Math.Min(int.MaxValue, double.Parse(record.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)));
        return Languages.Quick(input, language) switch
        {
            { action: "rolar" } q => new Step("scroll", dy: -q.y),
            { action: "abrir", value: "calc" } => new Step("open", "calculator"),
            { action: "abrir", value: "https://www.google.com" } => new Step("open", "browser"),
            _ => null,
        };
    }

    // A short description of a volume step ("chrome 20%", "geral +10", "spotify mudo"); also what the log keeps.
    /// <summary>
    /// Short description of a volume step ("chrome 20%", "geral +10", "spotify mudo", "(consulta)") for the review,
    /// the bar and the log.
    /// </summary>
    internal static string Volume(Step s) =>
        (s.target ?? VolumeControl.MasterName) + (s.level is int l ? " " + l + "%" : s.change is int c ? " " + (c > 0 ? "+" : "") + c : "")
            + (s.mute is bool m ? m ? " mudo" : " sem mudo" : "")
            + (s.level == null && s.change == null && s.mute == null ? " (consulta)" : "");

    // Review panel and legacy execution still speak Plan.
    /// <summary>
    /// Converts a step into the legacy Portuguese <c>Plan</c> that the review panel and the old execution still use.
    /// Coordinates rounded to integers 0–999.
    /// </summary>
    internal static Plan ToPlan(Step s)
    {
        int X() => s.x is double v ? (int)Math.Min(999, Math.Floor(v + .5)) : -1;
        int Y() => s.y is double v ? (int)Math.Min(999, Math.Floor(v + .5)) : 0;
        int W() => (int)Math.Round(s.w ?? 0);
        int H() => (int)Math.Round(s.h ?? 0);
        return s.action switch
        {
            "click" => s.x == null ? new Plan("ponteiro", "Clique", 0, 0) : new Plan("clicar", "Clique", X(), Y()),
            "double_click" => new Plan("duplo", "Clique duplo", X(), Y()),
            "right_click" => new Plan("direito", "Clique direito", X(), Y()),
            "append_text" => new Plan("acrescentar", s.text ?? "", X(), Y()),
            "set_value" => new Plan("valor", s.text ?? "", X(), Y()),
            "toggle" => new Plan("ativar", "", X(), Y()),
            "read_control" => new Plan("ler", "", X(), Y()),
            "zoom" => new Plan("aproximar", "", X(), Y(), W(), H()),
            "move" => new Plan("mover", s.text ?? "", X(), Y()),
            "scroll" => new Plan("rolar", s.text ?? "", 0, -(s.dy ?? 0)),
            "press" => new Plan("tecla", s.text!, 0, 0),
            "type" => new Plan("digitar", s.text!, 0, 0),
            "paste" => new Plan("colar", s.text!, 0, 0),
            "open" => new Plan("abrir", DesktopCommands.ResolveProgram(s.text!, null, lenient: true), 0, 0),
            "label" => new Plan("legenda", s.text ?? "", X(), Y()),
            "box" => new Plan("caixa", s.text ?? "", X(), Y(), W(), H()),
            "line" => new Plan("linha", s.text ?? "", X(), Y(), W(), H()),
            "copy_region" => new Plan("recorte", "Copiar região selecionada", X(), Y(), W(), H()),
            "record" => new Plan("gravar", "Gravar monitor principal", 0, s.seconds ?? 0),
            "wait" => new Plan("esperar", "", 0, 400),
            "drag" => new Plan("arrastar", "Arrastar", X(), Y()),
            "window" => new Plan("janela", s.text + (s.target != null ? " · " + s.target : ""), 0, 0),
            "volume" => new Plan("volume", Volume(s), 0, 0),
            _ => new Plan("explicar", s.text ?? "", 0, 0),
        };
    }
}
