// Shared by the scenarios of the ChatGPT subscription and by the real turns of --subscription-test and --voice-test.
namespace Piloto.Tests;
/// <summary>
/// The Scenarios part with a single-thread context, used by the ChatGPT subscription cases and by the real turns of --subscription-test
/// and --voice-test.
/// </summary>
internal static partial class Scenarios
{
    // One thread, like Node's event loop and the app's UI thread: Codex lines and continuations run in order.
    sealed class SerialContext : SynchronizationContext
    {
        readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback, object?)> queue = [];
        public override void Post(SendOrPostCallback d, object? state) => queue.Add((d, state));
        internal static T Run<T>(Func<Task<T>> body)
        {
            var context = new SerialContext();
            var previous = Current;
            SetSynchronizationContext(context);
            try
            {
                var task = body();
                task.ContinueWith(_ => context.queue.CompleteAdding(), TaskScheduler.Default);
                foreach (var (d, state) in context.queue.GetConsumingEnumerable()) d(state);
                return task.GetAwaiter().GetResult();
            }
            finally { SetSynchronizationContext(previous); }
        }
    }
}
