// The Piloto visual theme. One token table (dark and light) holds every colour,
// radius and spacing of the approved design; BarStyle reads only from it. The theme follows the "theme" preference
// (light, dark or system) and Windows' AppsUseLightTheme, and a change is announced through Changed so every open
// window repaints at once, without a restart. Only appearance lives here: no behaviour depends on these values.
namespace Piloto.Ui;

/// <summary>
/// Piloto's design tokens: every colour of both themes (radii and spacing are in the static constants).
/// <c>Dark</c> is the approved design; <c>Light</c> keeps the same lightness order with text contrast of 4.5:1 or more
/// on every surface (checked by the tests, <c>ThemeTokenTests</c>). <c>BarStyle</c> reads only from here.
/// </summary>
internal sealed record Tokens(Color Background, Color Window, Color Surface, Color SurfaceLow, Color Raised, Color Border,
    Color BorderStrong, Color Divider, Color Text, Color Secondary, Color Tertiary, Color Faint, Color Soft, Color Accent, Color AccentText,
    Color AccentInk, Color AccentHover, Color AccentSoft, Color ListenBorder, Color ListenGlow, Color Amber, Color AmberText,
    Color AmberInk, Color AmberBorder, Color AmberSoft, Color Danger, Color DangerFill, Color DangerBorder, Color Track, Color Pending,
    Color Chip, Color Shadow)
{
    /// <summary>Dark theme tokens: the approved design.</summary>
    internal static readonly Tokens Dark = new(
        Background: Hex("0B0E13"), Window: Hex("12161C"), Surface: Hex("151A21"), SurfaceLow: Hex("0F1318"), Raised: Hex("1B2129"),
        Border: Hex("252C36"), BorderStrong: Hex("2B333E"), Divider: Hex("1E242D"),
        Text: Hex("E8ECF1"), Secondary: Hex("9AA4B2"), Tertiary: Hex("8792A2"), Faint: Hex("6B7686"), Soft: Hex("C3CAD4"),
        Accent: Hex("5EEAD4"), AccentText: Hex("5EEAD4"), AccentInk: Hex("04201C"), AccentHover: Hex("99F6E4"),
            AccentSoft: Color.FromArgb(15, 94, 234, 212),
        ListenBorder: Hex("2E5E57"), ListenGlow: Color.FromArgb(20, 94, 234, 212),
        Amber: Hex("F5B454"), AmberText: Hex("F5B454"), AmberInk: Hex("2A1A02"), AmberBorder: Hex("4A3B1F"),
            AmberSoft: Color.FromArgb(36, 245, 180, 84),
        Danger: Hex("FCA5A5"), DangerFill: Hex("221819"), DangerBorder: Hex("3A2A2A"), Track: Hex("1E242D"), Pending: Hex("3A4350"),
            Chip: Hex("11151B"),
        Shadow: Color.FromArgb(115, 0, 0, 0));
    /// <summary>Light theme tokens: the same lightness order as the dark one, with text contrast of 4.5:1 or more.</summary>
    internal static readonly Tokens Light = new(
        Background: Hex("E9EDF2"), Window: Hex("F7F8FA"), Surface: Hex("FFFFFF"), SurfaceLow: Hex("F2F4F7"), Raised: Hex("E6EAF0"),
        Border: Hex("DCE1E8"), BorderStrong: Hex("C9D0DA"), Divider: Hex("E8EBF0"),
        Text: Hex("12161C"), Secondary: Hex("4A5462"), Tertiary: Hex("5A6472"), Faint: Hex("8792A2"), Soft: Hex("2B333E"),
        Accent: Hex("14B8A6"), AccentText: Hex("0F766E"), AccentInk: Hex("04201C"), AccentHover: Hex("2DD4BF"),
            AccentSoft: Color.FromArgb(20, 20, 184, 166),
        ListenBorder: Hex("7FD9CC"), ListenGlow: Color.FromArgb(36, 20, 184, 166),
        Amber: Hex("F5B454"), AmberText: Hex("93590A"), AmberInk: Hex("2A1A02"), AmberBorder: Hex("EBC88A"),
            AmberSoft: Color.FromArgb(40, 245, 180, 84),
        Danger: Hex("B42318"), DangerFill: Hex("FEF3F2"), DangerBorder: Hex("F7C9C5"), Track: Hex("E6EAF0"), Pending: Hex("B8C0CC"),
            Chip: Hex("FFFFFF"),
        Shadow: Color.FromArgb(46, 15, 23, 42));
    /// <summary>Converts "RRGGBB" (without #) into an opaque <c>Color</c>; used to build the token tables.</summary>
    internal static Color Hex(string rgb) =>
        Color.FromArgb(Convert.ToInt32(rgb[..2], 16), Convert.ToInt32(rgb[2..4], 16), Convert.ToInt32(rgb[4..], 16));
    /// <summary>The design's corner radii in 96-dpi units: bar (capsule), card, button and field.</summary>
    internal const int RadiusBar = 22, RadiusCard = 16, RadiusButton = 12, RadiusField = 10;
    /// <summary>The design's spacing scale, in 96-dpi units.</summary>
    internal static readonly int[] Spacing = [4, 8, 12, 16, 24];

    /// <summary>WCAG relative luminance of a colour (0 to 1); the same formula as the theme tests and the UI audit.</summary>
    internal static double Luminance(Color c)
    {
        static double Channel(int v) { double s = v / 255d; return s <= .03928 ? s / 12.92 : Math.Pow((s + .055) / 1.055, 2.4); }
        return .2126 * Channel(c.R) + .7152 * Channel(c.G) + .0722 * Channel(c.B);
    }
    /// <summary>WCAG contrast ratio between two colours (1 to 21); the tests check the tokens' 4.5:1 minimum with it.</summary>
    internal static double Contrast(Color a, Color b)
    {
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
    }
    /// <summary>
    /// Composites a translucent token over an opaque surface (selected card background, badges) and returns the opaque colour.
    /// </summary>
    internal static Color Over(Color top, Color under)
    {
        double a = top.A / 255d;
        return Color.FromArgb((int)Math.Round(top.R * a + under.R * (1 - a)), (int)Math.Round(top.G * a + under.G * (1 - a)),
            (int)Math.Round(top.B * a + under.B * (1 - a)));
    }
}
