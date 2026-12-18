// Where the app runs from. Installed by the Velopack Setup (%LOCALAPPDATA%\Piloto\current) or
// run from the repository (bin/<Configuration>/net10.0-windows), where the models live three folders up.
using Velopack;
using Velopack.Sources;
namespace Piloto.Infrastructure;

/// <summary>
/// Where the app runs from: installed by the Velopack Setup (<c>%LOCALAPPDATA%\Piloto\current</c>, updated from the
/// Piloto GitHub releases) or straight from the repository (<c>bin/…</c>), as always. Decides where the local models live and
/// creates the Velopack <see cref="UpdateManager"/> used by <see cref="UpdateService"/>.
/// </summary>
internal static class Installation
{
    /// <summary>The public Piloto repository, whose releases (pre-releases included) the installed app checks.</summary>
    internal const string Repository = "https://github.com/Lordymine/piloto";
    /// <summary>The Piloto releases page (opened when an update fails).</summary>
    internal const string Releases = Repository + "/releases";

    static readonly Lazy<UpdateManager?> manager = new(Create);

    /// <summary>
    /// The Velopack manager when the app was installed by the Setup (or runs from Portable.zip); null when it runs from
    /// <c>bin/</c> or any other folder. Created once, on the first query.
    /// </summary>
    internal static UpdateManager? Manager => manager.Value;

    /// <summary>The app was installed by Velopack (there is an <c>Update.exe</c> and a package that describe it).</summary>
    internal static bool IsInstalled => Manager != null;

    /// <summary>
    /// The folder of the local models. From the repository: <c>models\</c> three folders above the executable (as before). Installed:
    /// <c>%LOCALAPPDATA%\SkydiveWindows\models</c>, with the user's other data, because the app folder is replaced on every
    /// update. The Whisper model (<c>base.bin</c>) never ships in the package.
    /// </summary>
    internal static string Models => IsInstalled
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkydiveWindows", "models")
        : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\..\models"));

    /// <summary>
    /// The folder of the OCR model (Tesseract): the <c>tessdata</c> next to the executable when the package ships it, otherwise
    /// <c>tessdata</c> inside <see cref="Models"/>.
    /// </summary>
    internal static string Tessdata
    {
        get
        {
            var packaged = Path.Combine(AppContext.BaseDirectory, "tessdata");
            return Directory.Exists(packaged) ? packaged : Path.Combine(Models, "tessdata");
        }
    }

    static UpdateManager? Create()
    {
        try
        {
            var update = new UpdateManager(new GithubSource(Repository, null, true));
            return update.IsInstalled ? update : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or NotSupportedException)
        {
            // An unreadable install layout counts as "not installed": the app keeps its development behavior.
            return null;
        }
    }
}
