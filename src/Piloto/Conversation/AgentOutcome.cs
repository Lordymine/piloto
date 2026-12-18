// What a delegated goal came to: Success only when the agent finished it; Kind says why otherwise.
namespace Piloto.Conversation;
/// <summary>
/// What a delegated goal came to: Success only when the agent finished it; otherwise Kind says why ("pergunta", "bloqueado",
/// "sem efeito", "pausado", "interrompido", "falhou", "ocupado"); Text is the answer or the reason.
/// </summary>
internal sealed record AgentOutcome(bool Success, string Kind, string Text);
