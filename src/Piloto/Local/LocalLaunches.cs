using System.Text.RegularExpressions;
using Piloto.Actions;
namespace Piloto.Local;

/// <summary>The local commands that need no model: keyboard shortcuts, fixed app and folder targets, typing.</summary>
internal static class LocalLaunches
{
    /// <summary>Spoken shortcut phrases (pt and en, alternatives separated by |) and their keys.</summary>
    internal static readonly Dictionary<string, string> localKeys = new()
    {
        ["new tab|open a new tab|open new tab|nova aba|abra uma nova aba"] = "Ctrl+T",
        ["next tab|proxima aba"] = "Ctrl+Tab",
        ["previous tab|aba anterior"] = "Ctrl+Shift+Tab",
        ["last tab|ultima aba"] = "Ctrl+9",
        ["reopen closed tab|reopen the last tab|reabrir aba"] = "Ctrl+Shift+T",
        ["address bar|select the address bar|focus the address bar|barra de endereco"] = "Ctrl+L",
        ["find on page|find on this page|buscar na pagina"] = "Ctrl+F",
        ["zoom in|aumentar zoom"] = "Ctrl+=",
        ["zoom out|diminuir zoom"] = "Ctrl+-",
        ["reset zoom|actual size|restaurar zoom"] = "Ctrl+0",
        ["page down|pagina abaixo"] = "PageDown",
        ["page up|pagina acima"] = "PageUp",
        ["select all|selecionar tudo"] = "Ctrl+A",
        ["copy selection|copy the selection|copy selected text|copiar selecao"] = "Ctrl+C",
        ["bold the selection|bold selected text|negrito"] = "Ctrl+B",
        ["italicize the selection|italicize selected text|italico"] = "Ctrl+I",
        ["underline the selection|underline selected text|sublinhar"] = "Ctrl+U",
        ["go back|voltar"] = "Alt+Left",
        ["go forward|avancar"] = "Alt+Right",
        ["switch apps|alternar aplicativos"] = "Alt+Tab",
        ["scroll to the top|ir para o topo"] = "Ctrl+Home",
        ["scroll to the bottom|ir para o fim"] = "Ctrl+End",
        ["start of line|inicio da linha"] = "Home",
        ["end of line|fim da linha"] = "End",
        ["select to the start of the line"] = "Shift+Home",
        ["select to the end of the line"] = "Shift+End",
        ["select previous word"] = "Ctrl+Shift+Left",
        ["select next word"] = "Ctrl+Shift+Right"
    };
    /// <summary>Each phrase of <see cref="localKeys"/> with its keys.</summary>
    internal static readonly Dictionary<string,
        string> ShortcutKeys = localKeys.SelectMany(pair => pair.Key.Split('|').Select(key => (key, pair.Value)))
        .ToDictionary(pair => pair.key, pair => pair.Value);
    /// <summary>The fixed targets of the canonical app and folder names (program, URI or <c>folder:</c> known folder).</summary>
    internal static readonly Dictionary<string, string> Launches = new()
    {
        ["calculator"] = "calc",
        ["textedit"] = "notepad",
        ["chrome"] = "Google Chrome",
        ["google chrome"] = "Google Chrome",
        ["calculadora"] = "calc",
        ["files"] = "explorer",
        ["file explorer"] = "explorer",
        ["explorador de arquivos"] = "explorer",
        ["bloco de notas"] = "notepad",
        ["notepad"] = "notepad",
        ["notes"] = "notepad",
        ["paint"] = "mspaint",
        ["settings"] = "ms-settings:",
        ["configuracoes"] = "ms-settings:",
        ["browser"] = "https://www.google.com",
        ["navegador"] = "https://www.google.com",
        ["camera"] = "microsoft.windows.camera:",
        ["spotify"] = "spotify:",
        ["music"] = "spotify:",
        ["mail"] = "mailto:",
        ["calendar"] = "outlookcal:",
        ["slack"] = "slack:",
        // Known folders resolve when they open (app.getPath at that moment), never at startup.
        ["desktop"] = "folder:desktop",
        ["documents"] = "folder:documents",
        ["downloads"] = "folder:downloads",
        ["pictures"] = "folder:pictures",
        ["videos"] = "folder:videos"
    };
    /// <summary>A local target mapped back to the program or folder name in <see cref="Launches"/> (the target itself if there is none).</summary>
    internal static string LaunchName(string destination) => Launches.FirstOrDefault(pair => pair.Value == destination).Key ?? destination;
    /// <summary>
    /// A local command for a request, or null: type, shortcut, scroll, key, record, label, open or click. The
    /// returned <c>Plan</c> uses the preview's Portuguese actions (<c>tecla</c>, <c>abrir</c>…).
    /// </summary>
    internal static Plan? Local(string raw)
    {
        raw = Piloto.Compat.Js.Trim(raw);
        var literal = Regex.Match(raw, Piloto.Compat.Js.Re(@"^(?:type |(?:digite|escreva)\s+)([\s\S]+)\z"),
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (literal.Success) return new("digitar", literal.Groups[1].Value, 0, 0);
        string s = Piloto.Local.Shortcuts.Spoken(raw);
        var shortcut = Piloto.Local.Shortcuts.Match(s);
        if (shortcut != null) return shortcut;
        s = Regex.Replace(s, @"^open (my|the) ", "open ");
        if (s.Length > 12 && s.StartsWith("open ", StringComparison.Ordinal) && s.EndsWith(" folder", StringComparison.Ordinal)
            && s[5..^7] is "documents" or "downloads" or "pictures" or "videos" or "desktop") s = s[..^7];
        foreach (var candidate in new[] { raw, s })
        {
            if (candidate.StartsWith("press ", StringComparison.OrdinalIgnoreCase) && Piloto.Desktop.Native.IsChord(candidate[6..]))
                return new("tecla", candidate[6..], 0, 0);
        }
        var record = Regex.Match(s, @"^(?:record|gravar|grave)(?: a tela)?(?: por)? ([0-9]+)(?: segundos?| seconds?)?\z");
        if (record.Success)
        {
            // Digits only (the pattern); a number too large for int is 0, which the range below refuses.
            if (!int.TryParse(record.Groups[1].Value, out int n)) n = 0;
            return n is >= 1 and <= 15 ? new("gravar", $"Monitor principal sem áudio por {n} s na pasta Vídeos", 0, n)
                : new("explicar", Piloto.Infrastructure.I18n.Tr("Use between 1 and 15 seconds."), 0, 0);
        }
        if (raw.StartsWith("label ", StringComparison.OrdinalIgnoreCase)
            || raw.StartsWith("legenda ", StringComparison.OrdinalIgnoreCase)) return new("legenda", raw[(raw.IndexOf(' ') + 1)..],
            500, 400);
        // "abre" too: the imperative most Brazilians say (as in the phrase "Abre o navegador").
        var app = Regex.Replace(s, Piloto.Compat.Js.Re(@"^(open|abra|abre|abrir)\s+(?:o |a )?"), "");
        if (app != s && Launches.TryGetValue(app, out var destination) && destination.Length > 0) return new("abrir", destination, 0, 0);
        if (s is "click" or "clique") return new("ponteiro", "Clique no ponto inicial", 0, 0);
        return null;
    }
    // app.getPath(name): the Windows known folder (FOLDERID_*), which follows a folder the user moved; a failure ends
    // that destination instead of guessing a path.
    static readonly Dictionary<string, Guid> KnownFolders = new()
    {
        ["desktop"] = new("B4BFCC3A-DB2C-424C-B029-7FE99A87C641"),
        ["documents"] = new("FDD39AD0-238F-46AF-ADB4-6C85480369C7"),
        ["downloads"] = new("374DE290-123F-4565-9164-39C4925E467B"),
        ["pictures"] = new("33E28130-4E1E-4676-835A-98395C3BC3BB"),
        ["videos"] = new("18989B1D-99B5-455B-841C-AB7C74E4DDFC"),
    };
    static string KnownFolder(string name)
    {
        if (SHGetKnownFolderPath(KnownFolders[name], 0, 0, out var raw) == 0)
            try { if (System.Runtime.InteropServices.Marshal.PtrToStringUni(raw) is { Length: > 0 } path) return path; }
            finally { System.Runtime.InteropServices.Marshal.FreeCoTaskMem(raw); }
        throw new InvalidOperationException(Piloto.Infrastructure.I18n.Tr("Couldn’t find the {folder} folder.", new Dictionary<string,
            string> { ["folder"] = name }));
    }
    [System.Runtime.InteropServices.DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStruct)] Guid id, uint flags, nint token,
        out nint path);
    /// <summary>
    /// Opens a legacy target (known folder, system app or URI); a target outside the list is ignored. Called by
    /// Desktop/DesktopDriver and Desktop/AppLauncher.
    /// </summary>
    internal static void OpenAllowed(string name)
    {
        // app.getPath("downloads") at the moment of opening; no guessed fallback folder.
        if (name.StartsWith("folder:", StringComparison.Ordinal))
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(KnownFolder(name[7..])) { UseShellExecute = true });
            return;
        }
        if (name is "notepad" or "mspaint" or "calc" or "explorer")
            System.Diagnostics.Process.Start(Path.Combine(name == "explorer" ? Environment.GetFolderPath(Environment.SpecialFolder.Windows)
                : Environment.SystemDirectory, name + ".exe"));
        else if (Launches.ContainsValue(name)
            && name != "Google Chrome") System.Diagnostics.Process.Start(
            new System.Diagnostics.ProcessStartInfo(name) { UseShellExecute = true });
    }
}



