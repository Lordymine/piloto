using Piloto.Agent;
using System.Text.RegularExpressions;

namespace Piloto.Actions;

internal sealed partial class ActionService
{
    string? TaskEndpoint => Connection.Provider == "custom" ? Context.Config["customBaseUrl"]?.ToString() : null;

    bool CanResume(PausedTask saved) => Connection.Configured() && Connection.Provider == saved.Provider &&
        TaskEndpoint == saved.Endpoint && Agent.AgentOn(saved.Provider);

    async Task<bool> TaskCommand(string command)
    {
        var match = Regex.Match(command, @"\A(pausar|retomar|esquecer) tarefa(?: (.+))?\z");
        if (!match.Success && command is not ("listar tarefas" or "tarefas pausadas")) return false;
        Bar.Request = "";
        var verb = match.Groups[1].Value;
        var name = match.Groups[2].Success ? match.Groups[2].Value : Agent.Resumed?.Name ?? "principal";
        try
        {
            var store = Agent.Tasks;
            if (verb == "pausar")
            {
                var goal = Agent.Goal;
                var previous = Agent.Resumed;
                var provider = Connection.Provider;
                StopAll();
                if (goal?.Request == null) Status = "Nenhuma tarefa de texto ativa para salvar.";
                else
                {
                    store.Save(new PausedTask(Guid.NewGuid(), name, provider, goal.Request, goal.Plan, TaskEndpoint), previous?.Id);
                    Status = $"Tarefa pausada. Para continuar, digite “retomar tarefa {name}”.";
                }
                return true;
            }
            var tasks = store.Read();
            if (verb == "")
            {
                Status = tasks.Length == 0 ? "Nenhuma tarefa pausada." :
                    string.Join("\n", tasks.Select(t => $"{t.Name} · {t.Plan.Count(p => p.Status == PlanStatus.Done)}/{t.Plan.Length} etapas"));
                return true;
            }
            var saved = tasks.FirstOrDefault(t => t.Name == name);
            if (saved == null) Status = "Tarefa não encontrada. Use “listar tarefas”.";
            else if (WorkPending || Agent.Goal != null || Voice.Listening)
                Status = "Termine a atividade atual antes de alterar as tarefas pausadas.";
            else if (verb == "esquecer")
            {
                store.Remove(saved.Id);
                Status = "Tarefa removida.";
            }
            else if (!CanResume(saved))
                Status = $"Use a conexão original ({saved.Provider}) com o modo agente ativo.";
            else
            {
                commands++;
                recoveries = 0;
                if (Connection.CodexSelected && Connection.CurrentThread() != null) Connection.NewThread();
                else Connection.StopChat();
                await TakeOver(saved.Request, null, null, new Piloto.Desktop.WindowsApps.Budget(), resume: saved);
            }
        }
        catch (InvalidOperationException e) when (verb == "pausar") { Status = "Interrompida sem salvar. " + e.Message; }
        catch (Exception e) when (PausedTasks.StorageError(e))
        {
            Status = verb == "pausar" ? "Interrompida sem salvar. Verifique o armazenamento local."
                : "Não foi possível acessar as tarefas pausadas.";
        }
        return true;
    }
}
