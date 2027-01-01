// The pointer tolerance (pointerMode) kept in preferences.json.
using Piloto.App;
using Piloto.Infrastructure;
using Piloto.Models;
namespace Piloto.Actions;

/// <summary>The saved pointer tolerance ("sensitive", "standard" or "controller").</summary>
internal static class PointerTolerance
{
    static string PointerFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkydiveWindows",
        "pointer.txt");

    /// <summary>pointerMode lives in preferences.json. Older versions used pointer.txt; it is migrated once.</summary>
    internal static string Load()
    {
        // Tests and tools never read, migrate or delete the user's files: the platform default.
        if (PilotContext.Isolated) return InputGuard.Mode(null);
        var file = new Preferences();
        var saved = file.Load();
        if (LocalServices.Text(saved["pointerMode"]) is string mode)
            return mode == "standard" && saved["independentPointer"] == null ? "independent" : InputGuard.Mode(mode);
        try
        {
            if (File.Exists(PointerFile))
            {
                mode = InputGuard.Mode(File.ReadAllText(PointerFile).Trim());
                saved["pointerMode"] = mode;
                file.Save(saved);
                File.Delete(PointerFile);
                return mode;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return InputGuard.Mode(Environment.GetEnvironmentVariable("PILOTO_POINTER_MODE") ?? "independent");
    }

    /// <summary>Writes a tolerance to a file (the old pointer.txt format, for the migration tests).</summary>
    internal static void Store(string path, string mode)
    {
        if (mode != InputGuard.Mode(mode)) throw new ArgumentException("Unknown tolerance.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, mode);
    }
}
