// User skills: markdown instructions kept in a folder and added to the prompt of every session.
namespace Piloto.Infrastructure;

/// <summary>
/// The user's skills: <c>.md</c> files in %LOCALAPPDATA%\SkydiveWindows\skills, read at every request and appended to the
/// prompt (each one capped, and the whole block too). A missing or unreadable folder is simply no skills.
/// </summary>
internal sealed class Skills(string? path = null)
{
    /// <summary>The app's skills folder, next to the preferences.</summary>
    internal static readonly Skills Shared = new();
    /// <summary>The most characters of each skill and of the whole block in the prompt.</summary>
    internal const int MaxEach = 2000, MaxTotal = 4000;
    /// <summary>The folder read by this instance.</summary>
    internal string Path { get; } = path ?? System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkydiveWindows", "skills");

    /// <summary>The skills as a prompt block (name and text, file name order), or empty when there are none.</summary>
    internal string Prompt()
    {
        try
        {
            if (!Directory.Exists(Path)) return "";
            var parts = Directory.EnumerateFiles(Path, "*.md").OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .Select(f => (Name: System.IO.Path.GetFileNameWithoutExtension(f), Text: File.ReadAllText(f).Trim()))
                .Where(s => s.Text.Length > 0)
                .Select(s => "### " + s.Name + "\n" + (s.Text.Length > MaxEach ? s.Text[..MaxEach] : s.Text))
                .ToArray();
            if (parts.Length == 0) return "";
            var text = string.Join("\n", parts);
            if (text.Length > MaxTotal) text = text[..MaxTotal];
            return "User skills (instructions the user keeps in the skills folder; follow them when relevant):\n" + text;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }
}