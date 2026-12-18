// A real ChatGPT turn through the local Codex CLI: one click, the second image and the thread context.
using Piloto.Models;
namespace Piloto.Tests;
/// <summary>
/// The Scenarios part with the --subscription-test tool: a real ChatGPT turn through the local Codex CLI — one click, the second image and
/// the conversation context.
/// </summary>
internal static partial class Scenarios
{
    /// <summary>
    /// Runs the two turns in the serial context and returns 0 if the simulated click, the new color and the previous color were confirmed,
    /// 1 otherwise. Nothing is executed on screen.
    /// </summary>
    internal static Task<int> SubscriptionLive() => Task.FromResult(SerialContext.Run(SubscriptionTurns));
    static async Task<int> SubscriptionTurns()
    {
        int actions = 0, frames = 0;
        string Frame()
        {
            frames++;
            using var bmp = new Bitmap(800, 480);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            g.FillRectangle(actions == 0 ? Brushes.Blue : Brushes.Red, 500, 260, 200, 150);
            return Piloto.Desktop.Capture.JpegDataUrl(bmp);
        }
        var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cb = new ChatCallbacks
        {
            Preferences = "Answer in English.",
            Model = Environment.GetEnvironmentVariable("PILOTO_CHATGPT_MODEL") ?? "",
            Frame = () => Task.FromResult<string?>(Frame()),
            Act = (steps, _) =>
            {
                Console.WriteLine(string.Join(",", steps.Select(p => $"{p.action} {p.x} {p.y}")));
                if (steps.All(p => p.action is "wait" or "move") && actions == 1
                    && frames <= 4) return Task.FromResult("Pointer clear. Inspect the last image.");
                if (steps.Where(p => p.action != "wait").ToArray() is not [{ action: "click", x: > 600 and < 890, y: > 520 and < 880 }]
                    || ++actions != 1)
                    throw new InvalidDataException("Unexpected synthetic action.");
                return Task.FromResult("Clicked once successfully. Do not call desktop again. Report the new color in the attached image.");
            },
            Done = text => answer.TrySetResult(text),
            Error = message => answer.TrySetException(new InvalidOperationException(message)),
            Selected = model => Console.WriteLine("model=" + model),
        };
        var session = new Subscription(cb, () => new CodexServer());
        try
        {
            await session.Ask(
                "Use desktop to click once at the center of the blue rectangle. Then name the new color in English. Use exactly one " +
                "desktop call. No wait or mouse move. The image returned with the tool result is final.");
            var reply = await answer.Task.WaitAsync(TimeSpan.FromMinutes(2));
            Console.WriteLine(reply[..Math.Min(200, reply.Length)]);
            if (actions != 1 || frames < 2 || !System.Text.RegularExpressions.Regex.IsMatch(reply, @"\bred\b",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                throw new InvalidDataException("No visual confirmation from the second image.");
            var previousFrames = frames;
            answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await session.Ask(
                "What was the rectangle color before the click? Answer only its previous color in English. Do not use tools.");
            var next = await answer.Task.WaitAsync(TimeSpan.FromMinutes(2));
            if (actions != 1 || frames != previousFrames + 1
                || !next.Contains("blue", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Context missing.");
            Console.WriteLine("OK ChatGPT • two turns, simulated click, visual change and memory.");
            return 0;
        }
        catch (Exception e)
        {
            Console.WriteLine(e.GetType().Name + " " + e.Message[..Math.Min(180, e.Message.Length)]
                + $" frames={frames} actions={actions}");
            return 1;
        }
        finally { session.Close(); }
    }
}
