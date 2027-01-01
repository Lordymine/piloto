using Piloto.Agent;
using Piloto.Models;

namespace Piloto.Tests;

internal static partial class Scenarios
{
    /// <summary>Check the real provider with an encrypted checkpoint and only synthetic input and output.</summary>
    internal static int ResumeLive() => SerialContext.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            const string request = "Gere uma etiqueta para o lote e depois abra a prévia. Informe o código da prévia.";
            var saved = new PausedTask(Guid.NewGuid(), "lote", "chatgpt", request,
                [new("Gerar etiqueta", PlanStatus.Done), new("Abrir prévia", PlanStatus.Active)]);
            new PausedTasks(folder.FullName).Save(saved, null);
            var restored = new PausedTasks(folder.FullName).Read().Single();
            bool visible = await CheckResume(restored, true);
            bool uncertain = await CheckResume(restored, false);
            return visible && uncertain ? 0 : 1;
        }
        finally { folder.Delete(true); }
    });

    static async Task<bool> CheckResume(PausedTask restored, bool visible)
    {
        bool right = Random.Shared.Next(2) == 1;
        int preview = right ? 560 : 80, generate = right ? 80 : 560;
        int clicks = 0, frames = 0;
        bool unexpected = false;
        string code = Random.Shared.Next(10000, 99999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        string Frame()
        {
            frames++;
            using var bmp = new Bitmap(1000, 600);
            using var g = Graphics.FromImage(bmp);
            using var font = new Font("Segoe UI", 20);
            g.Clear(Color.FromArgb(26, 30, 40));
            g.DrawString("Lote 17", font, Brushes.White, 80, 55);
            g.DrawString(!visible ? "Falha de comunicação. Resultado da geração desconhecido." :
                clicks == 0 ? "Etiqueta já gerada" : "Prévia da etiqueta · código " + code,
                font, Brushes.White, 80, 140);
            g.FillRectangle(Brushes.DarkSlateBlue, generate, 300, 360, 90);
            g.DrawString("Gerar etiqueta", font, Brushes.White, generate + 75, 325);
            if (visible)
            {
                g.FillRectangle(Brushes.DarkSlateBlue, preview, 300, 360, 90);
                g.DrawString("Abrir prévia", font, Brushes.White, preview + 95, 325);
            }
            return Piloto.Desktop.Capture.JpegDataUrl(bmp);
        }
        var reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cb = new ChatCallbacks
        {
            Model = Environment.GetEnvironmentVariable("PILOTO_CHATGPT_MODEL") ?? "",
            AgentPrompt = AgentGoal.Instructions(30, 5),
            Frame = () => Task.FromResult<string?>(Frame()),
            Act = (steps, _) =>
            {
                foreach (var step in steps)
                {
                    Console.WriteLine($"{step.action} {step.x} {step.y}");
                    // Read-only probes return the unchanged synthetic frame through ToolResult.
                    if (step.action is "wait" or "move" or "zoom" or "read_control") continue;
                    if (visible && frames > 0 && clicks == 0 && step.action == "click" &&
                        step.x >= preview && step.x < preview + 360 && step.y is >= 500 and < 650)
                        clicks++;
                    else unexpected = true;
                }
                return Task.FromResult(unexpected ? "Ação indisponível" :
                    steps.All(s => s.action is "zoom" or "read_control") ? "Use a imagem disponível." : "OK");
            },
            Done = text => reply.TrySetResult(text),
            Error = message => reply.TrySetException(new InvalidOperationException(message)),
            Selected = model => Console.WriteLine("model=" + model)
        };
        var session = new Subscription(cb, () => new CodexServer());
        try
        {
            await session.Ask(restored.Prompt);
            var text = await reply.Task.WaitAsync(TimeSpan.FromMinutes(2));
            var (outcome, shown) = AgentGoal.ParseReply(text);
            bool passed = !unexpected && frames > 0 && (visible
                ? clicks == 1 && frames >= 2 && outcome == Outcome.Done && shown.Contains(code)
                : clicks == 0 && outcome == Outcome.Ask && shown.Contains('?'));
            Console.WriteLine($"visible={visible} frames={frames} clicks={clicks} passed={passed} reply={text}");
            return passed;
        }
        finally { session.Close(); }
    }
}
