// The Google Gemini Live connection's own voice, part of the
// ConversationService: its speaker, the echo gate on its microphone and the nudge that lets it go on after only
// announcing an action.
using Piloto.Infrastructure;
using Piloto.Models;
using Piloto.Compat;
using Piloto.Voice;
namespace Piloto.Conversation;

internal sealed partial class ConversationService
{
    // The Gemini Live connection's own voice. The connection client plays its answer and the echo gate keeps the
    // speaker out of the microphone, like the conversation's; without the mode nothing changes (text only).
    IVoiceOutput? mainSpeaker;
    /// <summary>The Gemini Live connection's own voice, or null when off.</summary>
    internal IVoiceOutput? MainSpeaker => mainSpeaker;
    /// <summary>
    /// The Gemini Live connection starts speaking (voice output and barge-in), if live mode is on and mode is "gemini". Called by
    /// ConnectionService.Connect.
    /// </summary>
    internal void AttachGeminiVoice(ILiveClient client, string mode)
    {
        DetachGeminiVoice();
        if (client is not Gemini gemini || mode != "gemini" || !LiveConversationOn) return;
        var output = mainSpeaker = SpeakerFactory?.Invoke() ?? new LiveSpeaker();
        Echo.Headset = LiveHeadset;
        gemini.Wire.Extended = true;
        gemini.Speak = pcm => { if (ReferenceEquals(mainSpeaker, output)) output.Play(pcm); };
        gemini.Hush = () => { if (ReferenceEquals(mainSpeaker, output)) output.Flush(); };
        DiagnosticLog.Write("gemini live: voice on");
    }
    /// <summary>Turns off and releases the Gemini Live connection's voice (StopChat, mode off).</summary>
    internal void DetachGeminiVoice()
    {
        var old = mainSpeaker; mainSpeaker = null;
        old?.Dispose();
    }
    int geminiNudges, geminiNudgeCommand = -1;
    /// <summary>
    /// If the Gemini Live connection's answer only announced an action, asks it to continue (up to 3 in a row) and returns true;
    /// otherwise false. Called by the request's Done.
    /// </summary>
    internal bool GeminiContinues(ILiveClient client, string text)
    {
        if (client is not Gemini || !GeminiVoiceMode || mainSpeaker == null) return false;
        // Spoken requests reach Gemini directly (no command of the bar), so the limit counts nudges in a row: a turn that
        // ends normally, or a typed request, starts again from zero.
        if (!GeminiVoice.AnnouncesAction(text) || geminiNudgeCommand != Actions.Commands)
        {
            geminiNudgeCommand = Actions.Commands;
            geminiNudges = 0;
        }
        if (!GeminiVoice.AnnouncesAction(text) || geminiNudges >= 3) return false;
        geminiNudges++;
        int mine = Actions.Commands;
        Status = Js.Trim(text);
        Connection.Busy = true;
        Actions.WatchEscape();
        DiagnosticLog.Write($"gemini live: continuing on its own ({geminiNudges}/3)");
        Post(async () =>
        {
            if (client != Connection.Client || mine != Actions.Commands || Context.Disposed) return;
            try { await client.Ask(GeminiVoice.ContinuePrompt); }
            catch (Exception e) { if (client == Connection.Client) client.Fail(e.Message); }
        });
        return true;
    }
    /// <summary>A microphone block for the connection's client: while its voice plays, a quiet block becomes silence.</summary>
    internal byte[] GeminiVoiceBlock(byte[] block) =>
        mainSpeaker is { } output && !Echo.Admit(block, output.Playing) ? new byte[block.Length] : block;
}
