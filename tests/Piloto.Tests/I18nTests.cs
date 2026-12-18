// I18n: Korean, Chinese, prompts, notices, static texts and Portuguese.
using Piloto.Infrastructure;
namespace Piloto.Tests;
/// <summary>Translations (Korean, Chinese, prompts, notices, static texts) and the Portuguese block.</summary>
internal static partial class Scenarios
{
    static Dictionary<string, string> V(params (string, string)[] pairs) => pairs.ToDictionary(p => p.Item1, p => p.Item2);
    const string notice = "Opening Piloto will stream your mic and primary screen to {provider} until you stop. API charges may apply.";

    static void KoreanFallback()
    {
        foreach (var tag in new[] { "ko", "ko-KR", "ko_KR", "KO-kp" }) Check(I18n.Language(tag) == "ko", "ko " + tag);
        foreach (var tag in new[] { "en", "ja-JP", "kok", null }) Check(I18n.Language(tag) == "en", "fallback " + tag);
        Check(I18n.Translate("en", "Start listening") == "Start listening", "en identity");
        Check(I18n.Translate("ko", "Start listening") == "듣기 시작", "ko label");
        Check(I18n.Translate("ko", "External diagnostic") == "External diagnostic", "unknown key");
    }

    static void I18nTests()
    {
        foreach (var tag in new[] { "zh", "zh-CN", "zh_SG", "zh-MY", "ZH-hans-TW", "zh-Hans-HK" }) Check(I18n.Language(tag) == "zh-Hans",
            "Hans " + tag);
        foreach (var tag in new[] { "zh-TW", "zh_hk", "ZH-MO", "zh_Hant_CN", "zh-Hant-TW" }) Check(I18n.Language(tag) == "zh-Hant",
            "Hant " + tag);
        foreach (var locale in new[] { "zh-Hans", "zh-Hant" }) Check(I18n.Language(I18n.Language(locale)) == locale, "second lookup");
        foreach (var tag in new[] { "zhx", "en-ZH", "en-HK", "ja-TW", null }) Check(I18n.Language(tag) == "en", "fallback " + tag);
    }

    static void ChinesePrompts()
    {
        foreach (var (locale, privacy, allow) in new[]
        {
            ("zh-Hans", "麦克风音频和主屏幕画面.*OpenRouter 和 Google.*直到你停止监听.*API 费用", "仅允许一次"),
            ("zh-Hant", "麥克風音訊和主螢幕畫面.*OpenRouter 和 Google.*直到你停止聆聽.*API 費用", "僅允許一次"),
        })
        {
            var provider = I18n.Translate(locale, "OpenRouter and Google");
            Check(System.Text.RegularExpressions.Regex.IsMatch(I18n.Translate(locale, notice, V(("provider", provider))), privacy),
                "privacy " + locale);
            Check(I18n.Translate(locale, "Allow once") == allow, "allow " + locale);
            var failed = I18n.Translate(locale, "{permission} access failed. {error}",
                V(("permission", I18n.Translate(locale, "Screen")), ("error", "NotAllowedError {provider}")));
            Check(failed.EndsWith("NotAllowedError {provider}", StringComparison.Ordinal) && !failed.Contains("{permission}"),
                "diagnostic " + locale);
            Check(I18n.Translate(locale, "External diagnostic") == "External diagnostic", "unknown " + locale);
        }
    }

    static void ProviderNotices()
    {
        Check(I18n.Translate("en", notice, V(("provider", "Google"))) ==
            "Opening Piloto will stream your mic and primary screen to Google until you stop. API charges may apply.", "en notice");
        var ko = I18n.Translate("ko", notice, V(("provider", "OpenRouter와 Google")));
        Check(ko.Contains("중지할 때까지 마이크 음성과 주 화면") && ko.Contains("OpenRouter와 Google") && ko.Contains("API 요금"), "ko notice");
    }

    // translateDocument: text, accessible name, tooltip and placeholder change; typed text and list values stay.
    static void StaticLocalization()
    {
        foreach (var (locale, settings, voice) in new[] { ("ko", "설정", "음성 시작"), ("zh-Hans", "设置", "启动语音"), ("zh-Hant", "設定", "啟動語音") })
        {
            using var form = new Form();
            using var tips = new ToolTip();
            var label = new Label { Text = "  Settings\n" };
            var typed = new TextBox { Text = "Stop", PlaceholderText = "Settings" };
            var go = new Button { AccessibleName = "Start voice" };
            var list = new ComboBox();
            list.Items.Add("Settings");
            list.Items.Add(new I18n.Option("chatgpt", "Settings"));
            tips.SetToolTip(go, "Settings");
            form.Controls.AddRange([label, typed, go, list]);
            I18n.Apply(form, locale, tips);
            Check(I18n.LanguageOf(form) == locale, "lang " + locale);
            Check(label.Text == settings, "text " + locale);
            Check(typed.Text == "Stop", "typed text untouched " + locale);
            Check(go.AccessibleName == voice, "accessible name " + locale);
            Check(tips.GetToolTip(go) == settings, "tooltip " + locale);
            Check(typed.PlaceholderText == settings, "placeholder " + locale);
            Check((string)list.Items[0]! == "Settings", "option value untouched " + locale);
            Check(list.Items[1] is I18n.Option { Value: "chatgpt" } shown && shown.Text == settings, "option text translated " + locale);
        }
    }

    static void PortugueseCatalog()
    {
        Check(I18n.UiLanguage("pt-BR") == "pt" && I18n.UiLanguage("pt_PT") == "pt" && I18n.UiLanguage("pta") == "en", "pt locale");
        Check(I18n.Ui("pt-BR", "Allow once") == "Permitir uma vez" && I18n.Ui("pt-BR", "Cancel") == "Cancelar", "pt review");
        Check(I18n.Ui("zh-TW", "Allow once") == "僅允許一次" && I18n.Ui("en-US", "Allow once") == "Allow once", "other locales unchanged");
        Check(I18n.Ui("pt-BR", "Downloading update · {percent}%", V(("percent", "40"))) == "Baixando atualização · 40%", "pt placeholder");
    }
}
