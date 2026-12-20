namespace Piloto.Actions.Handlers;

/// <summary>A persistent board can display text or geometry. Its content never runs desktop commands.</summary>
internal sealed class BoardHandler : StepHandler
{
    internal override string Action => "board";
    protected override bool RequiresText => true;
    protected override int TextLimit(string? text) =>
        text?.StartsWith("interact:", StringComparison.Ordinal) == true ? 32000 : base.TextLimit(text);
    internal override bool ChecksControlFirst => false;

    protected override void ValidateAfter(StepInput input)
    {
        InkMark.Parse(input.Text!);
        ChoicePrompt.Parse(input.Text!);
        Interaction.Parse(input.Text!);
    }

    internal override async Task<bool> ExecuteAsync(Step step, Before before, ActionContext context)
    {
        if (Interaction.Parse(step.text!) is { } states)
        {
            context.Desktop.Status(states[0].targets.Any(t => t.kind == "input")
                ? states[0].targets.Length > 1 ? "Preencha os campos e envie as respostas juntas…" : "Digite sua resposta no campo do Piloto…" :
                states[0].targets.Any(t => t.kind == "sketch") ? "Desenhe e envie quando terminar…" : "Clique ou arraste no desenho…");
            string feedback = await context.Desktop.Interact(states, context.Token);
            context.Token.ThrowIfCancellationRequested();
            context.Append(feedback);
            return true;
        }
        if (ChoicePrompt.Parse(step.text!) is { } prompt)
        {
            context.Desktop.Status("Aguardando sua escolha…");
            int index = await context.Desktop.Choose(prompt, context.Token);
            context.Token.ThrowIfCancellationRequested();
            context.Append(prompt.Feedback(index));
            return true;
        }
        if (InkMark.Parse(step.text!) is { } marks)
        {
            await context.Desktop.Draw(step, marks, context.Token);
            context.Token.ThrowIfCancellationRequested();
        }
        else context.Desktop.Mark(step);
        context.Append(step.text switch
        {
            "tic_tac_toe" => "Sua vez! Clique em uma casa para jogar com X. Game is open; wait for the user and end the turn.",
            "rock_paper_scissors" => "Já escolhi! Clique ou diga pedra, papel ou tesoura. Game is open; wait for the user and end the turn.",
            _ => "Quadro atualizado."
        });
        return true;
    }
}
