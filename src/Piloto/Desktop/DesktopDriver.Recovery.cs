using Piloto.Actions;

namespace Piloto.Desktop;

internal sealed partial class DesktopDriver
{
    string? recoveryFile, recoveryPreference;
    bool rememberGames;
    InteractionBoard? recordedBoard;
    object? recordedTurn;
    Point recordedLocation;
    long refreshGame;

    void StartRecovery(string directory)
    {
        recoveryFile = Path.Combine(directory, "pending-turn.pilotopartida");
        recoveryPreference = Path.Combine(directory, "remember-games");
        rememberGames = File.Exists(recoveryPreference);
        if (File.Exists(recoveryFile))
            actions.Context.Status = "Há uma partida salva neste computador. Digite “retomar última partida” para continuar.";
    }

    static bool StorageError(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException;

    void WriteTurn(InteractionBoard board)
    {
        var saved = board.SaveTurn() with { Request = null };
        Directory.CreateDirectory(Path.GetDirectoryName(recoveryFile!)!);
        saved.Write(recoveryFile!);
        recordedBoard = board;
        recordedTurn = board.ReplyTurn;
        recordedLocation = board.Location;
        refreshGame = Environment.TickCount64 + 2500;
    }

    void ForgetTurn(InteractionBoard board)
    {
        if (recordedBoard != board) return;
        recordedBoard = null;
        recordedTurn = null;
        try { File.Delete(recoveryFile!); }
        catch (Exception e) when (StorageError(e))
        { actions.Context.Status = "Não foi possível remover a última partida. " + e.Message; }
    }

    // Called by the existing UI timer. Save only a complete user turn, never a preview or a held gesture.
    void CheckpointGame(bool closing = false)
    {
        if (recordedBoard is { } prior && (prior.IsDisposed || prior.Answer.IsCompletedSuccessfully || prior.ShowingResult))
            ForgetTurn(prior);
        if (!rememberGames || panels != null || interaction is not { CanSaveTurn: true } board) return;
        if (!closing && board.ReplyTurn == recordedTurn &&
            (Environment.TickCount64 < refreshGame || !board.DynamicTurn && board.Location == recordedLocation)) return;
        try { WriteTurn(board); }
        catch (Exception e) when (StorageError(e) || e is InvalidOperationException)
        {
            rememberGames = false;
            actions.Context.Status = "Salvamento automático de partidas interrompido. " + e.Message;
        }
    }

    // On application exit the request is cancelled before the driver is disposed.
    // Detach the checkpoint first so disposing the overlay cannot erase it.
    internal void EndRecovery()
    {
        CheckpointGame(closing: true);
        recordedBoard = null;
        recordedTurn = null;
        rememberGames = false;
    }

    internal bool RecoveryCommand(string command)
    {
        if (command is not ("lembrar partidas" or "esquecer partidas" or "pausar partida")) return false;
        if (recoveryFile == null || recoveryPreference == null)
        {
            actions.Context.Status = "Armazenamento de partidas indisponível.";
            return true;
        }
        try
        {
            if (command == "esquecer partidas")
            {
                File.Delete(recoveryPreference);
                rememberGames = false;
                recordedBoard = null;
                recordedTurn = null;
                File.Delete(recoveryFile);
                actions.Context.Status = "Salvamento automático desativado. A cópia local da última partida foi removida.";
            }
            else if (command == "lembrar partidas")
            {
                Directory.CreateDirectory(Path.GetDirectoryName(recoveryPreference)!);
                File.WriteAllText(recoveryPreference, "1");
                rememberGames = true;
                actions.Context.Status = "A última partida interativa será salva neste computador, incluindo desenhos e respostas.";
                CheckpointGame();
            }
            else if (panels == null && interaction is { CanSaveTurn: true } board)
            {
                WriteTurn(board);
                recordedBoard = null;
                recordedTurn = null;
                board.Dispose();
                actions.Context.Status = "Partida pausada. Digite “retomar última partida” para continuar.";
            }
            else actions.Context.Status = "Aguarde sua vez em um único quadro interativo para pausar.";
        }
        catch (Exception e) when (StorageError(e) || e is InvalidOperationException)
        { actions.Context.Status = "Não foi possível alterar a partida salva. " + e.Message; }
        return true;
    }

    internal bool HasRecovery => recoveryFile != null && File.Exists(recoveryFile);

    internal InteractionArchive? LastGame()
    {
        if (recoveryFile == null || !File.Exists(recoveryFile)) return null;
        return InteractionArchive.Read(recoveryFile);
    }
}
