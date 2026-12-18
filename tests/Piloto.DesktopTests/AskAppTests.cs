// --ask-test "<request>": the real app path with the real ChatGPT for a typed request. Logs statuses and every review.
// Every review is declined: a diagnostic never approves a real model action (only a person answers a review).
using Piloto.Models;
namespace Piloto.DesktopTests;
/// <summary>The --ask-test part: a typed request with the real ChatGPT.</summary>
partial class TestPilot
{
    /// <summary>
    /// Sends the request through the real path (AskLive) with the real ChatGPT/Codex, logs status, plan and reviews, declines every review
    /// and prints the final status; exit code 1 on error.
    /// </summary>
    public void TestAskApp(string request)
    {
        LiveFactory = cb => new Subscription(cb, () => new CodexServer());
        Context.Config["provider"] = "chatgpt";
        liveProvider = "chatgpt";
        Shown += async (_, _) =>
        {
            var started = DateTime.Now;
            void Log(string text) => Console.WriteLine($"{(DateTime.Now - started).TotalSeconds,6:0.00}s {text}");
            status.TextChanged += (_, _) => Log("status: " + status.Text);
            // The agent plan as the bar shows it (diagnostic output only).
            PlanShown += () => Log("plan: " +string.Join(" | ", shownPlan.Select(p => p.Status + " " + p.Title)));
            try
            {
                await Task.Delay(500);
                Track(); Freeze(); await Release(CancellationToken.None);
                await AskLive(request);
                for (int i = 0; i < 900 && (chatBusy || source != null || plan != null); i++)
                {
                    await Task.Delay(100);
                    if (approval is { } pending)
                    {
                        Log($"review: {plan}");
                        await Task.Delay(600);
                        pending.TrySetResult(false);
                        Log("declined (the diagnostic never approves)");
                    }
                }
                await Task.Delay(1000);
                Console.WriteLine("RESULT status=" + status.Text);
            }
            catch (Exception e) { Console.WriteLine("FAIL " + e); Environment.ExitCode = 1; }
            finally { LiveFactory = null; StopAll(); Close(); }
        };
    }
}
