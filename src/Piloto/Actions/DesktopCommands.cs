// Convert only after validating the complete batch.
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Piloto.Desktop;
using Piloto.Models;
namespace Piloto.Actions;

/// <summary>The desktop tool the models call, the Windows prompt and the conversion of the steps.</summary>
internal static class DesktopCommands
{
    /// <summary>The "desktop" tool of every model client, with the Windows open text and the volume action.</summary>
    internal static readonly JsonObject DesktopTool = WindowsTool();
    static JsonObject WindowsTool()
    {
        var tool = JsonNode.Parse(typeof(DesktopCommands).Assembly.GetManifestResourceStream("piloto.desktop")!)!.AsObject();
        tool["parameters"]!["properties"]!["steps"]!["items"]!["properties"]!["text"]!["description"] =
            "Literal typing, label, shortcut or any installed Windows app name without arguments.";
        // The volume action and its fields, for every client (GPT, Gemini Live, Realtime, local vision).
        var item = tool["parameters"]!["properties"]!["steps"]!["items"]!["properties"]!.AsObject();
        item["action"]!["enum"]!.AsArray().Add("volume");
        foreach (var (name, schema) in VolumeFields()) item[name] = schema;
        return tool;
    }
    /// <summary>The fields of the volume action (name and JSON schema).</summary>
    internal static IEnumerable<(string, JsonObject)> VolumeFields() =>
    [
        ("target", new JsonObject { ["type"] = "string", ["description"] = VolumeTarget }),
        ("level", new JsonObject { ["type"] = "integer", ["minimum"] = 0, ["maximum"] = 100,
            ["description"] = "volume: new level in percent." }),
        ("change", new JsonObject { ["type"] = "integer", ["minimum"] = -100, ["maximum"] = 100,
            ["description"] = "volume: relative change in percent, like 10 or -10." }),
        ("mute", new JsonObject { ["type"] = "boolean", ["description"] = "volume: true mutes, false unmutes." }),
    ];
    /// <summary>What the volume action's target means.</summary>
    internal const string VolumeTarget = "volume: master or an app name (chrome, spotify, discord); omit for master.";
    /// <summary>What the prompt says about the volume action.</summary>
    internal const string VolumePrompt =
        " For the volume of the computer or of one app (the Windows volume mixer), use the volume action: target master or an app name, " +
        "level 0 to 100 or change like 10 or -10, mute true or false; without level, change or mute it lists the apps with sound and the " +
            "volume of each.";
    /// <summary>The base prompt with the Windows rules (open, alt+f4, media keys, volume).</summary>
    internal static string WindowsPrompt(Stream resource) =>
        System.Text.Json.JsonSerializer.Deserialize<string>(resource)!.Replace("Use open with a listed app name, otherwise use OS search.",
        "Use open with any installed Windows app name. No visible icon is required.")
        // On Windows, primary+q/w do not close apps as on macOS; alt+f4 closes the active window or app.
        .Replace("arrows like down, meta, shift, alt.",
            "arrows like down, meta, shift, alt. On Windows, to close a window or app press alt+f4 (it acts on the active window; open " +
            "or click the app first if another one is active) instead of clicking its X button, and close a tab with primary+w; f1 to " +
                "f12 are available. To play, pause or skip music or video (YouTube, YouTube Music, Spotify), press playpause, nexttrack " +
                    "or prevtrack instead of clicking the player buttons; volumeup, volumedown and volumemute change the volume.")
        .Replace("volumemute change the volume.", "volumemute change the volume." + VolumePrompt);
    /// <summary>
    /// A step's app name resolved to the name in the catalog or to the legacy target; a name with a path or arguments
    /// throws InvalidDataException.
    /// </summary>
    internal static string ResolveProgram(string value, WindowsApp[]? catalog = null, bool lenient = false)
    {
        var name = Regex.Replace(Regex.Replace(value.Trim().ToLowerInvariant(), @"\s+", " "), @"\.app$", "");
        name = name switch
        {
            "safari" or "web browser" or "default browser" => "browser",
            "google chrome" => "chrome",
            "finder" or "file explorer" => "files",
            "system settings" or "system preferences" => "settings",
            "photo booth" => "camera",
            "apple music" => "music",
            _ => name
        };
        if (catalog != null && WindowsApps.Find(catalog, name) is [var app]) return app.Name;
        if (Piloto.Local.LocalLaunches.Launches.TryGetValue(name, out var result) && !string.IsNullOrWhiteSpace(result)) return result;
        if ((catalog != null || lenient) && name.Length is > 0 and <= 160 && !Regex.IsMatch(name, @"[/\\:;|<>]|\s-")
            && !value.Any(char.IsControl)) return name;
        throw new InvalidDataException("Give the app name without paths or arguments.");
    }
    /// <summary>
    /// validate() with the Windows open extension: any app the catalog finds, never a web address or a path.
    /// </summary>
    internal static Step[] ParseSteps(JsonNode? steps, WindowsApp[]? catalog = null) =>
        StepRules.Validate(steps, catalog == null ? null : name => WindowsApps.Find(catalog, name).Length > 0);
    /// <summary>The steps of a desktop call as legacy plans (1 to 8); throws InvalidDataException with a developer message.</summary>
    internal static Plan[] ParseDesktop(JsonNode? steps, WindowsApp[]? catalog = null)
    {
        if (steps is not JsonArray { Count: >= 1 and <= 8 } list) throw new InvalidDataException("Expected 1 to 8 steps.");
        return list.Select(step =>
        {
            var item = step as JsonObject ?? throw new InvalidDataException("Invalid step.");
            string action = LocalServices.Text(item["action"]) ?? "";
            string text = LocalServices.Text(item["text"]) ?? "";
            double Number(string key)
            {
                if (item[key] is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number
                    && double.TryParse(v.ToJsonString(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var n) && double.IsFinite(n)) return n;
                throw new InvalidDataException("Invalid number in " + key);
            }
            int Whole(string key, int low, int high)
            {
                var number = Number(key);
                if (number < low || number > high || Math.Truncate(number) != number) throw new InvalidDataException(
                    "Value out of range in " + key);
                return (int)number;
            }
            int x = -1, y = 0, w = 0, h = 0;
            if (action is "move" or "label" or "box" or "line" or "copy_region" || item["x"] != null || item["y"] != null)
            {
                var left = Number("x"); var top = Number("y");
                if (left < 0 || top < 0 || left > 1000 || top > 1000) throw new InvalidDataException("Invalid position.");
                x = Math.Min(999, (int)Math.Floor(left + .5)); y = Math.Min(999, (int)Math.Floor(top + .5));
                if (action is "box" or "line" or "copy_region")
                {
                    var width = Number("w"); var height = Number("h");
                    if (width <= 0 || height <= 0 || left + width > 1000
                        || top + height > 1000) throw new InvalidDataException("Invalid region.");
                    w = Math.Clamp((int)Math.Round(width), 1, 1000 - x); h = Math.Clamp((int)Math.Round(height), 1, 1000 - y);
                }
            }
            if (action is "type" or "label" or "open" or "press"
                && text.Length is 0 or > 5000) throw new InvalidDataException("Invalid text.");
            return action switch
            {
                "open" => new Plan("abrir", ResolveProgram(text, catalog), 0, 0),
                "press" when Native.IsChord(text) => new("tecla", text, 0, 0),
                "type" => new("digitar", text, 0, 0),
                "label" => new("legenda", text, x, y),
                "box" => new("caixa", text, x, y, w, h),
                "line" => new("linha", text, x, y, w, h),
                "move" => new("mover", text, x, y),
                "copy_region" => new("recorte", "Copiar região selecionada", x, y, w, h),
                "scroll" => new("rolar", text, 0, -Whole("dy", -3000, 3000)),
                "click" => new(x < 0 ? "ponteiro" : "clicar", "Clique", x, y),
                "double_click" => new("duplo", "Clique duplo", x, y),
                "right_click" => new("direito", "Clique direito", x, y),
                "record" => new("gravar", "Gravar monitor principal", 0, Whole("seconds", 1, 15)),
                "wait" => new("esperar", "", 0, 400),
                _ => throw new InvalidDataException("Action or shortcut not allowed.")
            };
        }).ToArray();
    }
}
