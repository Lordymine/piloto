using Piloto.Ui;
namespace Piloto.Tests;
/// <summary>
/// The design tokens of both themes keep text readable (WCAG 4.5:1), the old blue is gone and the bundled fonts
/// load (and fall back without an error when the folder is missing). Also the recent requests.
/// </summary>
internal static partial class Scenarios
{
    static void ThemeTokens()
    {
        foreach (var (name, t) in new[] { ("dark", Tokens.Dark), ("light", Tokens.Light) })
        {
            void Readable(Color ink, Color back, string what) =>
                Check(Tokens.Contrast(ink, back) >= 4.5, $"contrast {what} ({name}): {Tokens.Contrast(ink, back):0.00}");
            foreach (var (surfaceName, surface) in new[] { ("surface", t.Surface), ("low surface", t.SurfaceLow),
                ("window", t.Window), ("background", t.Background), ("raised", t.Raised) })
            {
                Readable(t.Text, surface, "text/" + surfaceName);
                Readable(t.Secondary, surface, "secondary/" + surfaceName);
                Readable(t.Tertiary, surface, "tertiary/" + surfaceName);
            }
            Readable(t.AccentInk, t.Accent, "text on accent");
            Readable(t.AccentInk, t.AccentHover, "text on accent (hover)");
            Readable(t.AmberInk, t.Amber, "text on amber");
            foreach (var surface in new[] { t.Surface, t.Window, t.SurfaceLow })
            {
                Readable(t.AccentText, surface, "accent as text");
                Readable(t.AmberText, surface, "amber as text");
                Readable(t.Danger, surface, "danger as text");
            }
            Readable(t.Danger, t.DangerFill, "Stop");
            Readable(t.Soft, t.Chip, "suggestion");
            Readable(t.Text, Tokens.Over(t.AccentSoft, t.Surface), "selected card");
            Readable(t.Secondary, Tokens.Over(t.AccentSoft, t.Surface), "selected card description");
            Readable(t.AccentText, Tokens.Over(t.AccentSoft, t.Surface), "green badge");
            Readable(t.AmberText, Tokens.Over(t.AmberSoft, t.Surface), "amber badge");
            Readable(t.Text, t.Raised, "current menu item");
            Check(Tokens.Luminance(t.Background) < Tokens.Luminance(t.Window) && Tokens.Luminance(t.Window) < Tokens.Luminance(t.Surface),
                "luminance order " + name);
        }
        // The blue of the old theme (BarStyle.Primary and friends) is gone from the app.
        Check(typeof(BarStyle).GetProperty("Primary",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Public) == null
            && typeof(BarStyle).GetProperty("Blue",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Public) == null, "no Primary/Blue");
        if (Directory.Exists(Path.Combine("src", "Piloto")))
        {
            string[] blues = ["52, 118, 240", "33, 94, 228", "76, 138, 250", "45, 112, 245", "32, 82, 229", "45, 117, 252", "48, 140, 255",
                "70, 159, 255", "137, 182, 255", "21, 94, 233", "96, 165, 250", "36, 94, 213", "38, 123, 255", "35, 121, 255",
                "23, 101, 232"];
            var files = Directory.GetFiles(Path.Combine("src", "Piloto"), "*.cs", SearchOption.AllDirectories)
                .Concat(Directory.GetFiles(".", "*.cs"));
            var found = files.SelectMany(f => blues.Where(b => File.ReadAllText(f).Contains("FromArgb(" + b + ")"))
                .Select(b => Path.GetFileName(f) + ": " + b)).ToArray();
            Check(found.Length == 0, "old blue still used: " + string.Join(", ", found));
        }
        // The fonts: the three families come from assets/fonts and GDI (TextRenderer) draws the same face as GDI+.
        Check(Fonts.Embedded, "bundled fonts: missing " + string.Join(", ", Fonts.Missing));
        using (var body = Fonts.Body(16)) using (var medium = Fonts.Body(16, 500)) using (var semi = Fonts.Body(16, 600))
        using (var title = Fonts.Title(26)) using (var mono = Fonts.Mono(13))
        {
            Check(body.FontFamily.Name == "Inter" && medium.FontFamily.Name == "Inter Medium" && semi.FontFamily.Name == "Inter SemiBold"
                && title.FontFamily.Name == "Space Grotesk SemiBold" && mono.FontFamily.Name == "JetBrains Mono Medium",
                    "font families");
            using var bmp = new Bitmap(10, 10);
            using var g = Graphics.FromImage(bmp);
            foreach (var font in new[] { body, semi, title, mono })
            {
                const string sample = "O que vamos fazer? Conexão 0123";
                float plus = g.MeasureString(sample, font, int.MaxValue, StringFormat.GenericTypographic).Width;
                int gdi = TextRenderer.MeasureText(g, sample, font, Size.Empty, TextFormatFlags.NoPadding).Width;
                Check(Math.Abs(gdi - plus) / plus < .06, $"GDI uses the bundled font {font.Name}: {gdi} × {plus:0}");
            }
        }
        // Without the folder: Segoe UI, no error, every face reported missing.
        var folder = Fonts.Folder;
        try
        {
            Fonts.Folder = Path.Combine(folder, "..", "no-fonts-" + Guid.NewGuid().ToString("N"));
            Fonts.Reset();
            using var fallback = Fonts.Body(14, 600);
            using var heading = Fonts.Title(20);
            Check(!Fonts.Embedded && Fonts.Missing.Count == Fonts.Faces.Length
                && fallback.FontFamily.Name.StartsWith("Segoe UI", StringComparison.Ordinal)
                && heading.FontFamily.Name.StartsWith("Segoe UI", StringComparison.Ordinal),
                "fallback without the fonts folder: " + fallback.FontFamily.Name);
        }
        finally { Fonts.Folder = folder; Fonts.Reset(); }
        Check(Fonts.Embedded, "fonts reloaded");
        // The theme preference: three values, anything else is "system".
        Check(BarStyle.NormalizePreference("dark") == "dark" && BarStyle.NormalizePreference("light") == "light"
            && BarStyle.NormalizePreference("blue") == "system" && BarStyle.NormalizePreference(null) == "system", "theme preference");
    }
    static void RecentRequests()
    {
        var list = Recent.Add(null, "  Abrir o Paint e desenhar  ");
        Check(list.SequenceEqual(["Abrir o Paint e desenhar"]), "first request");
        list = Recent.Add(Recent.ToJson(list), "Ler meu último e-mail");
        list = Recent.Add(Recent.ToJson(list), "Organizar as janelas");
        list = Recent.Add(Recent.ToJson(list), "abrir o paint   e desenhar");
        Check(list.SequenceEqual(["abrir o paint e desenhar", "Organizar as janelas", "Ler meu último e-mail"]),
            "no duplicates, newest first: " + string.Join(" | ", list));
        list = Recent.Add(Recent.ToJson(list), "Quarto pedido");
        Check(list.Length == 3 && list[0] == "Quarto pedido", "at most three");
        Check(Recent.Add(Recent.ToJson(list), "   ").SequenceEqual(list), "an empty request is not added");
        Check(Recent.Read(System.Text.Json.Nodes.JsonNode.Parse("""[1, null, "", "a", "A", "b", "c", "d"]"""))
            .SequenceEqual(["a", "b", "c"]), "saved list cleaned");
        Check(Recent.Add(null, new string('x', 400))[0].Length <= Recent.MaxLength + 1, "long text shortened");
    }
}
