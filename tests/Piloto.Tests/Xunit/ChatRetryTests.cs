// Chat Completions retries a rate limit or a server error, never a key error.
using System.Net;
using System.Text;
using Piloto.Models;
using Xunit;
namespace Piloto.Tests;
/// <summary>The bounded retry of transient HTTP failures.</summary>
public sealed class ChatRetryTests
{
    const string Answer = """{"choices":[{"message":{"role":"assistant","content":"feito"}}]}""";

    // A client of OpenRouter whose HTTP answers come from respond (by request number), plus what it reported.
    static (OpenRouterClient Client, List<string> Done, List<string> Errors, Func<int> Requests) Client(
        Func<int, HttpResponseMessage> respond)
    {
        int requests = 0;
        var done = new List<string>();
        var errors = new List<string>();
        var cb = new ChatCallbacks
        {
            Model = "google/gemini-4-neon",
            Frame = () => Task.FromResult<string?>("data:image/jpeg;base64,AAAA"),
            Done = done.Add,
            Error = errors.Add,
        };
        var client = new OpenRouterClient("dummy", cb, (_, _, _, _, _, _) => Task.FromResult(respond(++requests)));
        return (client, done, errors, () => requests);
    }
    static HttpResponseMessage Ok() =>
        new() { Content = new StringContent(Answer, Encoding.UTF8, "application/json") };

    /// <summary>A 500 is retried once and the turn then succeeds.</summary>
    [Fact]
    public async Task AServerErrorIsRetried()
    {
        var old = ChatClient.Pause;
        try
        {
            ChatClient.Pause = (_, _) => Task.CompletedTask;
            var (client, done, errors, requests) = Client(n => n == 1
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError) : Ok());
            await client.Ask("oi");
            Assert.Equal(2, requests());
            Assert.Equal(new[] { "feito" }, done);
            Assert.Empty(errors);
        }
        finally { ChatClient.Pause = old; }
    }

    /// <summary>A 429 waits the Retry-After the provider sent (at most 2 s).</summary>
    [Fact]
    public async Task ARateLimitHonorsRetryAfter()
    {
        var old = ChatClient.Pause;
        var waits = new List<TimeSpan>();
        try
        {
            ChatClient.Pause = (wait, _) => { waits.Add(wait); return Task.CompletedTask; };
            var (client, done, _, requests) = Client(n =>
            {
                if (n > 1) return Ok();
                var limited = new HttpResponseMessage((HttpStatusCode)429);
                limited.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
                return limited;
            });
            await client.Ask("oi");
            Assert.Equal(2, requests());
            Assert.Equal(new[] { TimeSpan.FromSeconds(1) }, waits);
            Assert.Equal(new[] { "feito" }, done);
        }
        finally { ChatClient.Pause = old; }
    }

    /// <summary>A refused key is reported at once, without retrying.</summary>
    [Fact]
    public async Task AKeyErrorIsNotRetried()
    {
        var (client, done, errors, requests) = Client(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        await client.Ask("oi");
        Assert.Equal(1, requests());
        Assert.Empty(done);
        Assert.Contains("API key", Assert.Single(errors));
    }

    /// <summary>A lost connection is retried once and the turn then succeeds.</summary>
    [Fact]
    public async Task AConnectionResetIsRetried()
    {
        var old = ChatClient.Pause;
        try
        {
            ChatClient.Pause = (_, _) => Task.CompletedTask;
            var (client, done, errors, requests) = Client(n => n == 1
                ? throw new HttpRequestException("fetch failed", new System.Net.Sockets.SocketException()) : Ok());
            await client.Ask("oi");
            Assert.Equal(2, requests());
            Assert.Equal(new[] { "feito" }, done);
            Assert.Empty(errors);
        }
        finally { ChatClient.Pause = old; }
    }

    /// <summary>A connection that keeps failing is tried at most three times and then reported.</summary>
    [Fact]
    public async Task ADeadConnectionGivesUpAfterThreeTries()
    {
        var old = ChatClient.Pause;
        try
        {
            ChatClient.Pause = (_, _) => Task.CompletedTask;
            var (client, done, errors, requests) = Client(_ => throw new HttpRequestException("fetch failed",
                new HttpRequestException("No route to host", new System.Net.Sockets.SocketException())));
            await client.Ask("oi");
            Assert.Equal(3, requests());
            Assert.Empty(done);
            Assert.Contains("fetch failed", Assert.Single(errors));
        }
        finally { ChatClient.Pause = old; }
    }
}