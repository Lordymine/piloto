using Piloto.Actions;
using Piloto.App;

namespace Piloto.Desktop;

internal sealed partial class DesktopDriver
{
    string? sessionFile;
    bool remember;
    long? pendingSave;

    // The presence of the archive (even an empty array) represents explicit opt-in.
    internal void StartSession(string? testDirectory = null)
    {
        if (PilotContext.Isolated && testDirectory == null) return;
        var directory = testDirectory ?? Path.GetDirectoryName(actions.Context.PreferencesFile.Path)!;
        StartRecovery(directory);
        sessionFile = Path.Combine(directory, "open-boards.json");
        if (!File.Exists(sessionFile) || boards.Count != 0) return;
        try
        {
            foreach (var archive in InkArchive.ReadSession(sessionFile)) OpenArchive(archive);
            remember = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            foreach (var board in boards.ToArray()) board.Dispose();
            actions.Context.Status = "Não foi possível restaurar os desenhos. " + e.Message;
        }
    }

    internal void RememberDrawings(bool enable)
    {
        if (sessionFile == null) return;
        try
        {
            if (enable)
            {
                if (!remember && File.Exists(sessionFile))
                {
                    actions.Context.Status = "Sessão não restaurada. Use esquecer desenhos para descartar o arquivo anterior.";
                    return;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(sessionFile)!);
                SaveSession();
            }
            else File.Delete(sessionFile);
            pendingSave = null;
            remember = enable;
            actions.Context.Status = enable
                ? "Os desenhos e textos abertos serão salvos neste computador e restaurados ao abrir o Piloto."
                : "Sessão local removida. Os desenhos continuam na tela até você fechá-los.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            actions.Context.Status = "Não foi possível alterar a sessão de desenhos. " + e.Message;
        }
    }

    void ScheduleSession()
    {
        if (remember) pendingSave = Environment.TickCount64 + 450;
    }

    void SaveSession() => InkArchive.WriteSession(sessionFile!, boards
        .Where(b => b.Scene && !b.Streaming && b.Marks.Count > 0)
        .Select(b => b.Snapshot()).Where(a => a.Marks.Length > 0).ToArray());

    internal void FlushSession()
    {
        CheckpointGame();
        if (pendingSave == null || Environment.TickCount64 < pendingSave) return;
        pendingSave = null;
        try { SaveSession(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            actions.Context.Status = "Não foi possível atualizar a sessão de desenhos. " + e.Message;
        }
    }

    internal void EndSession()
    {
        EndRecovery();
        if (!remember) return;
        pendingSave = 0;
        FlushSession();
        remember = false;
    }
}
