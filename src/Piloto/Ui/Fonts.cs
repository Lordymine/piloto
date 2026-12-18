// The three typefaces of the Piloto design, shipped with the app (SIL OFL 1.1, licences
// next to the files in assets/fonts). Inter for text, Space Grotesk for titles, JetBrains Mono for shortcuts and
// numbers. Each file is registered twice: in a PrivateFontCollection (GDI+ needs a FontFamily object) and with
// AddFontResourceEx(FR_PRIVATE), so GDI (TextRenderer and the native TextBox/ComboBox) finds the same face by name.
// A missing or unreadable file falls back to Segoe UI Variable, then Segoe UI, and is written to the diagnostic log.
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Piloto.Infrastructure;
namespace Piloto.Ui;

/// <summary>
/// The design's three typefaces (Inter for text, Space Grotesk for titles, JetBrains Mono for shortcuts and numbers), shipped in
/// assets/fonts and registered with GDI+ and GDI. Loads once, on demand and under a lock; a missing file falls back to Segoe UI Variable/Segoe
/// UI and goes to the diagnostic log.
/// </summary>
/// <remarks>
/// Sizes in device pixels: the caller scales the design's CSS px by the control's DPI (<c>Px</c>). <c>Body</c>, <c>Title</c>
/// and <c>Mono</c> create a new <c>Font</c> on every call.
/// </remarks>
internal static class Fonts
{
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern int AddFontResourceEx(string file, uint flags, nint reserved);
    const uint Private = 0x10;
    /// <summary>The static cuts the design uses: family name (as GDI and GDI+ see it) → file in <c>Folder</c>.</summary>
    internal static readonly (string Family, string File)[] Faces =
    [
        ("Inter", "Inter-Regular.ttf"), ("Inter Medium", "Inter-Medium.ttf"), ("Inter SemiBold", "Inter-SemiBold.ttf"),
        ("Space Grotesk Medium", "SpaceGrotesk-Medium.ttf"), ("Space Grotesk SemiBold", "SpaceGrotesk-SemiBold.ttf"),
        ("JetBrains Mono Medium", "JetBrainsMono-Medium.ttf"),
    ];
    /// <summary>The fonts folder (assets/fonts next to the executable); the tests point to another one to check the fallback.</summary>
    internal static string Folder = Path.Combine(AppContext.BaseDirectory, "assets", "fonts");
    static PrivateFontCollection? collection;
    static readonly Dictionary<string, FontFamily> families = new(StringComparer.Ordinal);
    static readonly List<string> missing = [];
    static readonly object gate = new();
    /// <summary>Families that did not load (missing or unreadable file); the first read loads the fonts.</summary>
    internal static IReadOnlyList<string> Missing { get { Load(); return missing; } }
    /// <summary>True when every shipped family loaded (none fell back to the system one).</summary>
    internal static bool Embedded { get { Load(); return missing.Count == 0; } }

    static void Load()
    {
        lock (gate)
        {
            if (collection != null) return;
            collection = new PrivateFontCollection();
            foreach (var (family, file) in Faces)
            {
                var path = Path.Combine(Folder, file);
                try
                {
                    if (!File.Exists(path)) throw new FileNotFoundException(file);
                    collection.AddFontFile(path);
                    // GDI (TextRenderer) needs the face too; 0 fonts added means it falls back for this face.
                    if (AddFontResourceEx(path, Private, 0) == 0) DiagnosticLog.Write("font: " + file + " not registered with GDI");
                }
                catch (Exception e)
                {
                    missing.Add(family);
                    DiagnosticLog.Write("font: " + file + " unavailable (" + e.GetType().Name + ")");
                }
            }
            foreach (var f in collection.Families) families[f.Name] = f;
            foreach (var (family, _) in Faces)
                if (!families.ContainsKey(family) && !missing.Contains(family))
                {
                    missing.Add(family);
                    DiagnosticLog.Write("font: " + family + " did not load");
                }
        }
    }
    /// <summary>
    /// Tests only: forgets what was loaded so it reloads from <c>Folder</c>; the old collection stays alive for the fonts already handed out.
    /// </summary>
    internal static void Reset() { lock (gate) { collection = null; families.Clear(); missing.Clear(); } }

    static readonly string SystemText = Installed("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
    static readonly string? SystemSemibold = new[] { "Segoe UI Variable Text Semibold", "Segoe UI Semibold" }.FirstOrDefault(Installed);
    static readonly string SystemDisplay = Installed("Segoe UI Variable Display Semibold") ? "Segoe UI Variable Display Semibold"
        : SystemSemibold ?? SystemText;
    static readonly string SystemMono = new[] { "Cascadia Mono", "Consolas" }.FirstOrDefault(Installed) ?? FontFamily.GenericMonospace.Name;
    /// <summary>True when the <c>name</c> family is installed (GDI+ did not swap it for another); picks the fallbacks.</summary>
    internal static bool Installed(string name)
    {
        try { using var family = new FontFamily(name); return family.Name == name; }
        catch (ArgumentException) { return false; }
    }

    static Font Make(string wanted, string fallback, float pixels, FontStyle style = FontStyle.Regular)
    {
        Load();
        if (families.TryGetValue(wanted, out var family)) return new Font(family, pixels, style, GraphicsUnit.Pixel);
        return new Font(fallback, pixels, style, GraphicsUnit.Pixel);
    }
    /// <summary>The Inter family for a CSS weight: 400, 500 and 600 are shipped; the others round to the nearest one.</summary>
    internal static string BodyFamily(int weight) => weight >= 550 ? "Inter SemiBold" : weight >= 450 ? "Inter Medium" : "Inter";

    /// <summary>
    /// Text font (Inter at the given CSS weight; Segoe UI fallback) with <c>pixels</c> in device pixels: the caller scales the CSS px
    /// by the DPI.
    /// </summary>
    internal static Font Body(float pixels, int weight = 400) =>
        Make(BodyFamily(weight), weight >= 550 && SystemSemibold != null ? SystemSemibold : SystemText, pixels);
    /// <summary>Title font (Space Grotesk Medium or SemiBold; Segoe UI Variable Display fallback) in device pixels.</summary>
    internal static Font Title(float pixels, int weight = 600) =>
        Make(weight >= 550 ? "Space Grotesk SemiBold" : "Space Grotesk Medium", SystemDisplay, pixels);
    /// <summary>
    /// Monospaced font (JetBrains Mono Medium; Cascadia Mono or Consolas fallback) for shortcuts and numbers, in device pixels.
    /// </summary>
    internal static Font Mono(float pixels) => Make("JetBrains Mono Medium", SystemMono, pixels);
    /// <summary>
    /// The text family name ("Inter" or the system fallback) for forms and dialogs that set the font by name.
    /// </summary>
    internal static string BodyName { get { Load(); return families.ContainsKey("Inter") ? "Inter" : SystemText; } }
}
