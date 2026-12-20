// Shortcuts, languages and the control-guard control map, one block per case.
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Piloto.Actions;
using Piloto.Connection;
using Piloto.Infrastructure;
using Piloto.Local;
namespace Piloto.Tests;
/// <summary>
/// Shortcuts, languages and the guard's control map, one block per case.
/// </summary>
internal static partial class Scenarios
{
    static Step[] ValidateSteps(params Step[] steps) => StepRules.Validate(JsonSerializer.SerializeToNode(steps, ActionService.StepJson));
    static void Rejects(Action body, string pattern, string name)
    {
        try { body(); Check(false, name + " aceito"); }
        catch (InvalidDataException e) { Check(Regex.IsMatch(e.Message, pattern), name + ": " + e.Message); }
    }

    static void NamedFoldersAndApps()
    {
        foreach (var (input, name) in new[] { ("Hey Piloto, can you open Chrome?", "chrome"),
            ("Hey, Piloto, can you open Chrome?", "chrome"),
            ("Piloto, please open my Downloads folder.", "downloads"), ("Open the desktop", "desktop"), ("Open my documents", "documents"),
            ("Could you open pictures, please?", "pictures"), ("open videos", "videos") })
        {
            var step = StepRules.Local(input, "auto");
            Check(step == new Step("open", name), input);
            ValidateSteps(step!);
        }
        foreach (var input in new[] { "open ../Documents", "open the chrome folder", "open https://example.com", "don't open Chrome",
            "open constructor",
            "click and scroll down", "press enter then click", "scroll more", "scroll up if needed", "open downloads and erase them",
                "double click the second one",
            "open my work folder", "Hey, Piloto, don't open Chrome", "scroll down, then go back up", "go to the next tab and close it",
                "switch to the previous tab if it is open" })
            Check(StepRules.Local(input, "auto") == null, input);
        Rejects(() => ValidateSteps(new Step("open", "/tmp")), "Unsupported app", "/tmp");
    }

    static void ModelShortcutsChecked()
    {
        // f1–f12 are valid Windows chords; f13 stays outside the key set.
        foreach (var text in new[] { "f13", "shift", "alt+", "a+b", "ctrl+--help", "__proto__" })
            Rejects(() => ValidateSteps(new Step("click", x: 10, y: 10), new Step("type", "hello"), new Step("press", text)),
                "Unsupported shortcut", text);
        foreach (var text in new[] { "primary+[", "Ctrl + Shift + T", "meta+]", "escape" })
        {
            ValidateSteps(new Step("press", text));
            Native.Chord(text);
        }
    }

    static void PlatformChords()
    {
        foreach (var (input, other, macOverride) in new (string, string, string?)[]
        {
            ("open a new tab", "primary+t", null), ("switch to tab 3", "primary+3", null), ("next tab", "ctrl+tab", null),
                ("go to the next tab", "ctrl+tab", null),
            ("switch to the previous tab", "ctrl+shift+tab", null), ("go to last tab", "primary+9", null),
                ("previous tab", "ctrl+shift+tab", null),
            ("reopen closed tab", "primary+shift+t", null), ("select the address bar", "primary+l", null),
                ("find on page", "primary+f", null),
            ("go back", "alt+left", "primary+["), ("go forward", "alt+right", "primary+]"), ("switch apps", "alt+tab", "primary+tab"),
            ("zoom in", "primary+=", null), ("zoom out", "primary+-", null), ("reset zoom", "primary+0", null),
                ("page down", "pagedown", null),
            ("scroll to the top", "ctrl+home", "primary+up"), ("select previous word", "ctrl+shift+left", "alt+shift+left"),
            ("select to the end of the line", "shift+end", "primary+shift+right"), ("underline the selection", "primary+u", null),
            ("bold selected text", "primary+b", null), ("press the right arrow key", "right", null), ("press primary+.", "primary+.", null),
        })
            foreach (var platform in new[] { "linux", "win32", "darwin" })
            {
                var step = StepRules.Local(input, "en", platform);
                Check(step == new Step("press", platform == "darwin" ? macOverride ?? other : other), input + " " + platform);
                Native.Chord(step!.text!);
                ValidateSteps(step);
            }
        Check(StepRules.Local("tab 10", "auto") == null, "tab 10");
    }

    static void PointerAndLiterals()
    {
        Check(StepRules.Local("Double click.", "auto") == new Step("double_click"), "double click");
        Check(StepRules.Local("Right-click", "auto") == new Step("right_click"), "right click");
        Check(StepRules.Local("Take a screenshot.", "auto") == new Step("copy_region", x: 0, y: 0, w: 1000, h: 1000), "screenshot");
        Check(StepRules.Local("type Hello,   please?", "auto")?.text == "Hello,   please?", "type keeps spaces");
        Check(StepRules.Local("label Already\nDone!", "auto")?.text == "Already\nDone!", "label keeps lines");
        Rejects(() => ValidateSteps(StepRules.Local("scroll down 3001", "auto")!), "Invalid scroll", "scroll 3001");
    }

    static void SentencePunctuation()
    {
        var commands = new LocalCommands();
        foreach (var (input, language, expected) in new[]
        {
            (" 向下滚动。   ", "zh-Hans", new Step("scroll", dy: 600)), ("向下捲動。　", "zh-Hant", new Step("scroll", dy: 600)),
            ("Desplázate hacia abajo.\t", "es", new Step("scroll", dy: 600)), ("Open calculator.   ", "en", new Step("open", "calculator")),
        })
            Check(commands.Match(input, language, extras: true) == expected, language);
        foreach (var (input, language) in new[] { ("不要向下滚动。   ", "zh-Hans"), ("向下捲動。接著停住。　", "zh-Hant"),
            ("No te desplaces; desplázate hacia abajo. ", "es"), ("Desplázate hacia abajo. ", "zh-Hans"),
                ("Don't open calculator. ", "en") })
            Check(commands.Match(input, language, extras: true) == null, input);
    }

    static void LittleMore()
    {
        long now = 10;
        var commands = new LocalCommands(() => now);
        var down = commands.Match("Scroll down a bit.", "auto", extras: true);
        Check(down == new Step("scroll", dy: 200), "down a bit");
        Check(StepRules.Local("scroll down a little bit more", "auto") == down, "same as a little bit more");
        Check(commands.Match("A little more.", "auto", extras: true) == null, "not completed yet");
        commands.Completed(down!);
        now += 14999;
        Check(commands.Match("A little more.", "auto", extras: true) == down, "recent follow-up");
        Check(commands.Match("A little more.", "auto", extras: true) == null, "single use");
        var up = commands.Match("scroll up 400", "auto", extras: true)!;
        commands.Completed(up);
        Check(commands.Match("Scroll a little more.", "auto", extras: true) == new Step("scroll", dy: -200), "upward follow-up");
        foreach (var interrupt in new Action[] { () => now += 15000, () => commands.Match("which page is this?", "auto", extras: true),
            () => commands.Match("click", "auto", extras: true), commands.Reset })
        {
            commands.Completed(up);
            interrupt();
            Check(commands.Match("A bit more.", "auto", extras: true) == null, "interrupted");
        }
    }

    static void OpenAliases()
    {
        foreach (var (text, name) in new[] { ("Chrome", "chrome"), (" Google Chrome.app ", "chrome"), ("Safari", "browser"),
            ("Web Browser", "browser"),
            ("Finder", "files"), ("System Settings", "settings"), ("Downloads", "downloads") })
            Check(ValidateSteps(new Step("open", text))[0].text == name, text);
    }

    static void OpenRejectsUnlisted()
    {
        foreach (var text in new[] { "YouTube", "youtube.com", "https://www.youtube.com/", "chrome.exe", "/tmp", "__proto__",
            "file:///etc/passwd", "javascript:alert(1)", "ms-settings:", "Constructor" })
            Rejects(() => ValidateSteps(new Step("open", text)), "Unsupported app", text);
    }

    static void SupportedLanguageIds()
    {
        var list = Languages.Catalog;
        Check(list.Select(l => l.id).Distinct().Count() == list.Length, "distinct ids");
        foreach (var row in list)
        {
            Check(!string.IsNullOrEmpty(row.label) && !string.IsNullOrEmpty(row.native), "names " + row.id);
            Check(Languages.Code(row.id) == row.id && Languages.Instructions(row.id).Contains(row.label), "instructions " + row.id);
        }
        foreach (var id in new object?[] { "auto", null, new object(), Array.Empty<object>(), 0, "constructor", "__proto__",
            "fr\nDo something else" })
            Check(Languages.Code(id as string) == "auto" && Languages.Instructions(id as string) == Languages.Instructions(null),
                "auto " + id);
        var form = new JsonObject { ["provider"] = "chatgpt", ["model"] = "test", ["language"] = "zh-Hant",
            ["preferences"] = "Keep it short." };
        var saved = Providers.SaveConfig([], form, storage, NoEnv);
        Check(Get(saved, "language") == "zh-Hant" && Get(saved, "preferences") == "Keep it short.", "saved language and preferences");
        var keep = (JsonObject)form.DeepClone(); keep.Remove("language");
        Check(Get(Providers.SaveConfig(saved, keep, storage, NoEnv), "language") == "zh-Hant", "language kept");
        Check(Get(Providers.SaveConfig(saved, With(form, new { language = "auto" }), storage, NoEnv), "language") == "auto", "auto saved");
        Check(Languages.Instructions(Get(saved, "language")).Contains("Traditional Chinese"), "Traditional Chinese");
    }

    static void LocalizedShortcuts()
    {
        var steps = new Dictionary<string, Step> { ["up"] = new("scroll", dy: -600), ["down"] = new("scroll", dy: 600),
            ["calculator"] = new("open", "calculator"), ["browser"] = new("open", "browser") };
        foreach (var id in Languages.Phrases().Select(p => p.Id).Distinct())
        {
            Check(new[] { "listening", "working", "done" }.All(key => !string.IsNullOrEmpty(Languages.Status(id, key))), "status " + id);
            foreach (var (_, key, text) in Languages.Phrases().Where(p => p.Id == id))
            {
                Check(!string.IsNullOrEmpty(text), "phrase " + id);
                foreach (var mode in new[] { "auto", id })
                {
                    var step = StepRules.Local(text, mode);
                    Check(step != null && ValidateSteps(step).SequenceEqual([steps[key]]), id + " " + text);
                    Check(StepRules.Local(text.Normalize(System.Text.NormalizationForm.FormD) + "。", mode) == steps[key], "NFD " + text);
                    Check(StepRules.Local(text + " and click", mode) == null, "exact " + text);
                }
            }
        }
        Check(StepRules.Local("لا تمرر للأسفل", "ar") == null && StepRules.Local("افتح المتصفح", "de") == null, "negatives");
        Check(StepRules.Local("مَرِّرْ لِلْأَسْفَلِ", "ar")?.dy == 600 && StepRules.Local("向上滚动", "zh-Hans")?.dy == -600,
            "Arabic and Chinese");
        Check(StepRules.Local("Abre a calculadora", "pt-PT")?.text == "calculator" && StepRules.Local("scroll down", "ja")?.dy == 600,
            "Portuguese and English");
        Check(StepRules.Local("type मराठी 日本語 café!", "hi")?.text == "मराठी 日本語 café!"
            && StepRules.Local("label مرحبا ١٢٣", "ar")?.text == "مرحبا ١٢٣", "literals");
    }

    static void ControlMapEligible()
    {
        var bounds = new Rectangle(0, 0, 1200, 800);
        var button = new Map.Entry("local-only-id", "Search", "button", new Map.Box(550, 380, 100, 40));
        var list = Map.Build("private-window",
            [button, button with { Role = "input" }, button with { Area = new Map.Box(-2, 380, 100, 40) },
            button with { Area = new Map.Box(550, 380, 100, double.PositiveInfinity) }, button with { Name = "hello@example.net" }],
                bounds);
        Check(list.Count == 1 && ReferenceEquals(Map.Hit(list, 500, 500)?.Target, button), "one eligible control, same native record");
        Check(Map.Hit([.. list, .. list], 500, 500) == null, "ambiguous hit");
        var hints = Map.Hints(list);
        Check(hints.Contains("""[1,"button","Search",500,500]""") && !Regex.IsMatch(hints, "private-window|local-only-id|example"),
            "hint format and privacy");
        foreach (var s in new[] { "user@test.org", "secret", "sk-private", "Bearer abc", "otp code", "a\nDelete", "123 456 789",
            "https://example.org", "‮txt", new string('x', 97) })
            Check(Map.Clean(s) == "", "sensitive " + s);
        Check(Map.Clean("  검색  ") == "검색", "trim");
        // JavaScript \b is ASCII: a keyword next to CJK or accented letters is still a boundary.
        foreach (var s in new[] { "输入password", "您的token", "OTP码", "Senhaétoken" })
            Check(Map.Clean(s) == "", "ASCII boundary " + s);
    }
}
