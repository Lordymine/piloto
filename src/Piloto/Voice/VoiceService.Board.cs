using Piloto.Infrastructure;
using Piloto.Models;
using Piloto.Settings;

namespace Piloto.Voice;

internal sealed partial class VoiceService
{
    SpeechSegmenter? boardAudio;
    object? boardTurn;
    CancellationTokenSource? decoding;

    void ResetBoardAudio()
    {
        boardAudio?.Reset();
        boardAudio = null;
        boardTurn = null;
        decoding?.Cancel();
        decoding = null;
    }

    // The normal speech segmenter interrupts the current model call at speech onset.
    // A selection instead completes that same call, without streaming audio into a second request.
    bool FeedBoard(byte[] block, int rate, int generation)
    {
        var driver = Actions.Driver;
        var turn = driver.ReplyTurn;
        if (turn == null && !driver.WaitingForReply)
        {
            if (boardAudio != null) ResetBoardAudio();
            return false;
        }
        if (boardTurn != turn) ResetBoardAudio();
        if (turn == null || decoding != null) return true;
        if (boardAudio == null)
        {
            var language = Languages.Token(Context.Language);
            if (language == null || !File.Exists(SetupGuide.WhisperPath)) return false;
            boardTurn = turn;
            boardAudio = new SpeechSegmenter(() => { }, (audio, pending) =>
                _ = DecodeBoard(audio, rate, generation, language, turn), rate: rate);
        }
        boardAudio.Push(block);
        return true;
    }

    async Task DecodeBoard(string audio, int rate, int generation, string language, object turn)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        decoding = stop;
        var owner = clientMic;
        var source = Connection.Client;
        bool Current() => owner == clientMic && source == Connection.Client && decoding == stop && Actions.ReviewToken == generation && Actions.Approval == null &&
            Actions.Driver.ReplyTurn == turn && clientMic != null;
        try
        {
            var prompt = language == "pt" ? Actions.Driver.BoardVocabulary() : null;
            var text = await Task.Run(() =>
            {
                var pcm = Audio.Floats(Convert.FromBase64String(audio.Split(',')[1])[44..]);
                if (rate != 16000)
                {
                    var samples = new float[pcm.Length * 16000L / rate];
                    for (int i = 0; i < samples.Length; i++)
                    {
                        double at = i * (double)rate / 16000;
                        int index = (int)at;
                        samples[i] = float.Lerp(pcm[index], pcm[Math.Min(index + 1, pcm.Length - 1)], (float)(at - index));
                    }
                    pcm = samples;
                }
                return VoiceInput.Decode(pcm, stop.Token, language, prompt);
            }, stop.Token);
            if (!Current() || stop.IsCancellationRequested) return;
            Bar.Heard = text;
            var command = Local.Shortcuts.Spoken(text);
            if (command is "cancelar" or "pare" or "parar")
            {
                Actions.StopAll("Cancelado.");
                return;
            }
            if (Actions.Driver.WaitingForReply)
            {
                if (command is "fechar quadro" or "feche o quadro" or "fechar jogo" or "feche o jogo")
                    Actions.Driver.BoardCommand(command);
                else if (!Actions.Driver.AnswerChoice(text))
                    Status = "Diga o nome da opção ou clique no desenho.";
                return;
            }
            if (Actions.Driver.BoardCommand(text)) return;
            // An unrelated request while a standalone game is open still belongs to the live client.
            if (Connection.Client is { } client && client.Rate == rate)
            {
                var bytes = Convert.FromBase64String(audio.Split(',')[1]);
                int block = rate / 25;
                for (int i = 44; i + block <= bytes.Length && client == Connection.Client &&
                    generation == Actions.ReviewToken && clientMic != null; i += block)
                    client.Audio(Conversation.GeminiVoiceBlock(bytes[i..(i + block)]));
            }
        }
        catch (Exception)
        {
            if (Current()) Status = "Não entendi a escolha. Tente de novo ou clique na tela.";
        }
        finally { if (decoding == stop) decoding = null; }
    }
}
