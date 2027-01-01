// The tool calls of the live conversation (part of LiveConversation):
// the voice's own desktop actions, delegar_ao_agente, estado_do_agente and parar_agente, and their answers.
using System.Text.Json.Nodes;
using Piloto.Actions;
using Piloto.Compat;
namespace Piloto.Conversation;

internal sealed partial class LiveConversation
{
    async Task Handle(JsonObject call)
    {
        var id = Str(call["id"]);
        var name = Str(call["name"]) ?? "";
        var args = call["args"] as JsonObject ?? [];
        if (id == null || !seen.Add(id)) return;
        usedTool = true;
        int mine = Connections;
        cb.Log("live conversation: tool " + name);
        switch (name)
        {
            case "desktop":
                await RunDesktop(id, name, args, mine);
                return;
            case DelegateTool:
                StartDelegation(id, name, args, mine);
                return;
            case StateTool:
                Reply(id, name, new JsonObject { ["estado"] = cb.AgentState() });
                return;
            case StopTool:
                cb.StopAgent();
                Reply(id, name, new JsonObject { ["status"] = "parado" });
                return;
            default:
                Reply(id, name, new JsonObject { ["erro"] = "Ferramenta desconhecida." });
                return;
        }
    }
    void Reply(string id, string name, JsonObject response, string? scheduling = null, bool? more = null, string? image = null)
    {
        var answer = new JsonObject { ["id"] = id, ["name"] = name, ["response"] = response };
        if (scheduling != null) answer["scheduling"] = scheduling;
        if (more != null) answer["willContinue"] = more.Value;
        if (image != null) answer["parts"] =
            new JsonArray(new JsonObject { ["inlineData"] = new JsonObject { ["mimeType"] = "image/jpeg", ["data"] = image } });
        Send(new JsonObject { ["toolResponse"] = new JsonObject { ["functionResponses"] = new JsonArray(answer) } });
    }
    /// <summary>
    /// Answers a delegation call; if it belongs to an older connection (or was cancelled), tells the result or the progress as a
    /// line of the conversation.
    /// </summary>
    internal void Answer(ConversationCall call, JsonObject response, string scheduling, bool more)
    {
        if (Closed || !Ready) return;
        if (call.Connection == Connections && !cancelled.Contains(call.Id))
        {
            Reply(call.Id, DelegateTool, response, scheduling, more);
            return;
        }
        // The call belongs to an older connection: tell it as a line of the conversation.
        var text = response["resultado"] is JsonNode r ? "Resultado do agente: " + Str(r) : response["andamento"] is JsonNode a
            ? "Andamento do agente: " + Str(a) : null;
        if (text != null && (!more || scheduling != "SILENT")) Say(text);
    }
    // The voice's own desktop tool: refused while the agent works or when a step needs to aim at the screen; otherwise run
    // through the app, answered with the result and a fresh screen image.
    async Task RunDesktop(string id, string name, JsonObject args, int mine)
    {
        if (cb.AgentBusy())
        {
            Reply(id, name,
                new JsonObject
                {
                    ["output"] = "O agente está trabalhando. Não use desktop agora; use " + StateTool + " ou " + StopTool + "."
                });
            return;
        }
        Step[] steps;
        try { steps = StepRules.Validate(args["steps"], StepRules.AnyInstalled); }
        catch (Exception ex) { Reply(id, name, new JsonObject { ["output"] = "Nada foi executado: " + ex.Message }); return; }
        // Aiming at the screen is the agent's job: a click, typing or drawing from the voice is refused, not run.
        if (steps.FirstOrDefault(s => !VoiceActions.Contains(s.action)) is { } aimed)
        {
            Reply(id, name, new JsonObject { ["output"] = "Nada foi executado: \"" + aimed.action
                + "\" precisa olhar a tela e decidir; chame " + DelegateTool
                + " com o objetivo completo (por exemplo, a jogada ou o desenho pedido) e conte o resultado quando ele " +
                "responder." });
            return;
        }
        string output;
        pendingActions++;
        try { output = await cb.Act(steps); }
        catch (Exception ex) { output = "Não executado: " + ex.Message; }
        finally { pendingActions--; }
        if (Closed || mine != Connections || cancelled.Contains(id)) { RenewIfIdle(); return; }
        string? image = null;
        try { if (Screen != null) image = await Screen.Update(true); } catch (Exception) { }
        if (Closed || mine != Connections) return;
        Reply(id, name, new JsonObject { ["output"] = string.IsNullOrEmpty(output) ? "Executado" : output }, image: image);
        RenewIfIdle();
    }
    // delegar_ao_agente: the call stays open; "iniciado" now, the progress and the result come later through it.
    void StartDelegation(string id, string name, JsonObject args, int mine)
    {
        var goal = Js.Trim(Str(args["objetivo"]) ?? "");
        var context = Str(args["contexto"]) is string c && Js.Trim(c).Length > 0 ? Js.Trim(c) : null;
        if (boardSpeech.Length > 0 && cb.BoardInput(boardSpeech))
        {
            boardSpeech = "";
            Reply(id, name, new JsonObject { ["status"] = "Escolha recebida. Aguarde a atualização da tela." }, "SILENT");
            return;
        }
        if (goal.Length == 0) { Reply(id, name, new JsonObject { ["erro"] = "Informe o objetivo." }, "WHEN_IDLE"); return; }
        if (cb.AgentBusy())
        {
            Reply(id, name, new JsonObject { ["status"] = "ocupado", ["objetivo_atual"] = cb.AgentGoal() }, "WHEN_IDLE");
            return;
        }
        var open = new ConversationCall(this, id, mine);
        Reply(id, name, new JsonObject { ["status"] = "iniciado" }, "SILENT", true);
        if (!cb.Delegate(goal, context, open)) open.Finish("O agente não pôde começar: "
            + (cb.AgentBusy() ? "ele já está ocupado." : "tente de novo."), true);
    }
}
