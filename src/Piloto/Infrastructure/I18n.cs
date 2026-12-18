// Only translate static UI strings.
// Resources/i18n.json has the Korean and Chinese catalogs; Portuguese comes from Resources/i18n.pt.json.
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Piloto.Infrastructure;

/// <summary>
/// Translation of the static UI strings: the Korean and Chinese catalog (Resources/i18n.json) plus Portuguese
/// (Resources/i18n.pt.json), both embedded in the assembly.
/// </summary>
internal static class I18n
{
    static readonly Dictionary<string, Dictionary<string, string>> Messages = Load();
    static Dictionary<string, string> Resource(string name)
    {
        using var stream = typeof(I18n).Assembly.GetManifestResourceStream(name)!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }
    static Dictionary<string, Dictionary<string, string>> Load()
    {
        using var stream = typeof(I18n).Assembly.GetManifestResourceStream("piloto.i18n")!;
        var all = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(stream)!;
        all["pt"] = Resource("piloto.i18n.pt");
        return all;
    }

    /// <summary>The catalog language for a locale: Korean, Chinese by script before region, otherwise English.</summary>
    internal static string Language(string? locale)
    {
        locale ??= "";
        if (Regex.IsMatch(locale, @"^ko(?:[-_]|\z)", RegexOptions.IgnoreCase)) return "ko";
        if (!Regex.IsMatch(locale, @"^zh(?:[-_]|\z)", RegexOptions.IgnoreCase)) return "en";
        return Regex.IsMatch(locale, @"^zh[-_](?:Hant|TW|HK|MO)(?:[-_]|\z)", RegexOptions.IgnoreCase) ? "zh-Hant" : "zh-Hans";
    }
    /// <summary>The UI language: Portuguese ("pt") or, for every other locale, the one from <see cref="Language"/>.</summary>
    internal static string UiLanguage(string? locale) =>
        Regex.IsMatch(locale ?? "", @"^pt(?:[-_]|\z)", RegexOptions.IgnoreCase) ? "pt" : Language(locale);
    /// <summary>The UI language according to the Windows display language (CurrentUICulture).</summary>
    internal static string Current => UiLanguage(System.Globalization.CultureInfo.CurrentUICulture.Name);

    /// <summary>Translates a key into the given language and fills each {name} from values; with no translation, returns the key itself.</summary>
    internal static string Translate(string locale, string key, IReadOnlyDictionary<string, string>? values = null)
    {
        var message = Messages.TryGetValue(locale, out var map) && map.TryGetValue(key, out var value) ? value : key;
        return Regex.Replace(message, @"\{([a-z]+)\}", m =>
            values != null && values.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);
    }
    /// <summary>Like Translate, but from any locale ("pt-BR", "ko-KR"…).</summary>
    internal static string Ui(string locale, string key, IReadOnlyDictionary<string, string>? values = null) =>
        Translate(UiLanguage(locale), key, values);
    /// <summary>Translates into the current Windows UI language.</summary>
    internal static string Tr(string key, IReadOnlyDictionary<string, string>? values = null) => Translate(Current, key, values);

    /// <summary>An &lt;option&gt;: the shown text is translated, the value never is.</summary>
    internal sealed record Option(string Value, string Text)
    {
        /// <summary>The text shown in the list (already translated).</summary>
        public override string ToString() => Text;
    }
    static readonly ConditionalWeakTable<Control, string> Languages = new();
    /// <summary>The language Apply applied to a window, or null if it has not been translated yet.</summary>
    internal static string? LanguageOf(Control root) => Languages.TryGetValue(root, out var l) ? l : null;

    /// <summary>
    /// translateDocument(): swaps once the static texts, tips, placeholders and accessible names of the window and its children. Typed text,
    /// list values and what the model wrote are never touched.
    /// </summary>
    /// <remarks>Touches the controls: call it on the UI thread.</remarks>
    internal static void Apply(Control root, string locale, ToolTip? tips = null)
    {
        Languages.AddOrUpdate(root, locale);
        if (!Messages.ContainsKey(locale)) return;
        string Key(string text) => Regex.Replace(text.Trim(), @"\s+", " ");
        string Swap(string? text) => text == null ? "" : Translate(locale, text);
        void Visit(Control control)
        {
            if (control is Label or ButtonBase or GroupBox or TabPage)
            {
                var key = Key(control.Text);
                var value = Translate(locale, key);
                if (value != key) control.Text = value;
            }
            if (control is TextBox box && box.PlaceholderText.Length > 0) box.PlaceholderText = Swap(box.PlaceholderText);
            if (control is ComboBox list)
                for (int i = 0; i < list.Items.Count; i++)
                    if (list.Items[i] is Option option && Translate(locale, Key(option.Text)) is var shown
                        && shown != Key(option.Text)) list.Items[i] = option with { Text = shown };
            if (control.AccessibleName is { Length: > 0 } name) control.AccessibleName = Swap(name);
            if (tips?.GetToolTip(control) is { Length: > 0 } tip) tips.SetToolTip(control, Swap(tip));
            if (control.ContextMenuStrip != null) Apply(control.ContextMenuStrip.Items, locale);
            foreach (Control child in control.Controls) Visit(child);
        }
        Visit(root);
    }
    /// <summary>Translates the texts and tips of menu items (and of the submenus), on the UI thread.</summary>
    internal static void Apply(ToolStripItemCollection items, string locale)
    {
        if (!Messages.ContainsKey(locale)) return;
        foreach (ToolStripItem item in items)
        {
            if (item.Text is { Length: > 0 } text) item.Text = Translate(locale, text);
            if (item.ToolTipText is { Length: > 0 } tip) item.ToolTipText = Translate(locale, tip);
            if (item is ToolStripDropDownItem drop) Apply(drop.DropDownItems, locale);
        }
    }
}
