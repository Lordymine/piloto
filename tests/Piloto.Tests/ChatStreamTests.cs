// Chat streams, open-stream cases: terminal release before EOF, metadata and idle Stop.
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
namespace Piloto.Tests;
/// <summary>
/// Support for the open-stream streaming cases: a body that only advances when the test sends bytes, and the fake SSE and
/// JSON responses.
/// </summary>
internal static partial class Scenarios
{
    // A response body that stays open until the test sends more bytes, like a ReadableStream controller.
    sealed class LiveBody : Stream
    {
        readonly Channel<byte[]> chunks = Channel.CreateUnbounded<byte[]>();
        byte[] rest = [];
        public int Closed;
        // locked: a read is in progress; Waiting completes once everything sent was consumed and a read waits for more.
        public bool Locked;
        volatile bool blocked;
        int sent, consumed;
        // Resolves once every chunk sent so far was consumed and a read is blocked waiting for more.
        public async Task Waiting()
        {
            var until = Environment.TickCount64 + 2000;
            while (!(blocked && Volatile.Read(ref consumed) == Volatile.Read(ref sent) && rest.Length == 0))
            {
                if (Environment.TickCount64 > until) throw new TimeoutException("reader never waited");
                await Task.Delay(5);
            }
        }
        public void Send(string text) => Send(Encoding.UTF8.GetBytes(text));
        public void Send(byte[] bytes) { Interlocked.Increment(ref sent); chunks.Writer.TryWrite(bytes); }
        // Like a ReadableStream source, the body ignores the reader's token: only cancel() (Dispose) releases a pending read.
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            Locked = true;
            try
            {
                if (rest.Length == 0)
                {
                    blocked = true;
                    try { rest = await chunks.Reader.ReadAsync(CancellationToken.None); Interlocked.Increment(ref consumed); }
                    catch (System.Threading.Channels.ChannelClosedException) { throw new ObjectDisposedException(nameof(LiveBody)); }
                    finally { blocked = false; }
                }
            }
            finally { Locked = false; }
            int n = Math.Min(buffer.Length, rest.Length);
            rest.AsSpan(0, n).CopyTo(buffer.Span);
            rest = rest[n..];
            return n;
        }
        bool disposed;
        // cancel() of a ReadableStream runs once, however many owners release the body.
        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed) { disposed = true; Closed++; chunks.Writer.TryComplete(); }
            base.Dispose(disposing);
        }
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter()
            .GetResult();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
    static HttpResponseMessage Sse(Stream body)
    {
        var response = new HttpResponseMessage { Content = new StreamContent(body) };
        response.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("Text/Event-Stream ; charset=utf-8");
        return response;
    }
    static HttpResponseMessage Json(object payload) =>
        new() { Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json") };
}
