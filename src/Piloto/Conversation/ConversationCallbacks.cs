// What the live conversation asks of the app (its callbacks) and the
// open delegar_ao_agente call, whose progress and result come back as later responses to the same call.
using System.Text.Json.Nodes;
using Piloto.Actions;
namespace Piloto.Conversation;

/// <summary>
/// What LiveConversation asks of the app: ConversationService.StartConversation fills in each callback. They are called when
/// messages arrive from Gemini Live.
/// </summary>
internal sealed class ConversationCallbacks
{
    /// <summary>A JPEG data URL of the screen (null or "" when there is none right now, for example during a review).</summary>
    internal Func<bool, Task<string?>> Frame = _ => Task.FromResult<string?>(null);
    /// <summary>24 kHz 16-bit mono PCM to play, in order.</summary>
    internal Action<byte[]> Speak = _ => { };
    /// <summary>Barge-in: drops the voice not yet played.</summary>
    internal Action Hush = () => { };
    /// <summary>The text of what Piloto is saying in this turn, as it grows.</summary>
    internal Action<string> Said = _ => { };
    /// <summary>The text of what the user said, as it grows.</summary>
    internal Action<string> Heard = _ => { };
    /// <summary>Gemini finished the turn (turnComplete).</summary>
    internal Action TurnDone = () => { };
    internal Func<string, bool> BoardInput = _ => false;
    internal Action<string> PointRequested = _ => { };
    /// <summary>A session failure, with the message to show; the conversation ends.</summary>
    internal Action<string> Error = _ => { };
    /// <summary>A command recognized locally in the user's words: "stop" (cancels the agent) or "end" (closes the conversation).</summary>
    internal Action<string> Command = _ => { };
    /// <summary>
    /// Gemini's own simple actions (the desktop tool), validated before they get here; returns the result text.
    /// </summary>
    internal Func<Step[], Task<string>> Act = _ => Task.FromResult("");
    /// <summary>Whether the agent is working (blocks Gemini's desktop and a new delegation).</summary>
    internal Func<bool> AgentBusy = () => false;
    /// <summary>The agent's current goal, for the "busy" answer.</summary>
    internal Func<string> AgentGoal = () => "";
    /// <summary>The estado_do_agente text: goal, plan step, batches and time.</summary>
    internal Func<string> AgentState = () => "";
    /// <summary>
    /// Starts the agent on a goal; false when it could not start (busy). The call receives the progress and the result.
    /// </summary>
    internal Func<string, string?, ConversationCall, bool> Delegate = (_, _, _) => false;
    /// <summary>parar_agente: cancels the agent's goal.</summary>
    internal Action StopAgent = () => { };
    /// <summary>Diagnostics without content (session, tool names, sizes).</summary>
    internal Action<string> Log = _ => { };
    /// <summary>The tests shorten the pause (ms) that confirms a local command.</summary>
    internal Func<int, Task> Delay = ms => Task.Delay(ms);
    /// <summary>The app language (pt-BR by default), which picks the language of the spoken instructions.</summary>
    internal string Language = "pt-BR";
}

/// <summary>
/// The open delegar_ao_agente call: "iniciado" right away (SILENT), progress notes (SILENT) and a final result (WHEN_IDLE on
/// success, INTERRUPT when the agent stopped, failed or needs the user). A result for the call of an older connection (after
/// reconnecting) goes as text.
/// </summary>
internal sealed class ConversationCall
{
    readonly LiveConversation owner;
    /// <summary>The id of Gemini's function call.</summary>
    internal readonly string Id;
    /// <summary>The number of the connection the call arrived on (LiveConversation.Connections).</summary>
    internal readonly int Connection;
    /// <summary>The final result was already sent; nothing more goes out through this call.</summary>
    internal bool Finished { get; private set; }
    /// <summary>Opens call id of connection connection of owner.</summary>
    internal ConversationCall(LiveConversation owner, string id, int connection) { this.owner = owner; Id = id; Connection = connection; }
    /// <summary>Sends a progress note (SILENT, willContinue); ignored after the end.</summary>
    internal void Progress(string note)
    {
        if (Finished) return;
        owner.Answer(this, new JsonObject { ["andamento"] = note }, "SILENT", true);
    }
    /// <summary>Sends the final result once: WHEN_IDLE, or INTERRUPT when urgent (stopped, failed or needs the user).</summary>
    internal void Finish(string result, bool urgent)
    {
        if (Finished) return;
        Finished = true;
        owner.Answer(this, new JsonObject { ["resultado"] = result, ["concluido"] = !urgent }, urgent ? "INTERRUPT" : "WHEN_IDLE", false);
    }
}
