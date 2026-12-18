// The speech segmenter of the microphone.
using System.Runtime.InteropServices;
namespace Piloto.Voice;
/// <summary>
/// Splits the microphone into utterances. Takes 20 ms blocks (rate/25 bytes), detects the start (4 loud blocks, with up to 14 of
/// prefix) and the end (a pause of 18 blocks, 13 with early recognition, or the cap of 1500 blocks = 30 s).
/// </summary>
internal sealed class Speech(int rate, CancellationToken session,Func<byte[],CancellationToken,Task<string>>? recognize=null)
{
    readonly Queue<byte[]> parts=new();
    int loud,quiet,attempts;
    bool active;
    CancellationTokenSource? speculative;
    Task<string?>? early;
    /// <summary>Start: an utterance began; Prepare: the pause is 7 blocks from the end, when early recognition starts.</summary>
    public Action? Start,Prepare;
    /// <summary>
    /// A complete utterance: the PCM (Clip), the early recognition in progress (Pending, or null) and the owner of its cancellation (Source).
    /// </summary>
    public readonly record struct Turn(byte[] Clip,Task<string?>? Pending,CancellationTokenSource? Source){
        /// <summary>
        /// The utterance's text: the early recognition's when it produced something, otherwise decode over the Clip. Cancelling ct
        /// also cancels the early one.
        /// </summary>
        public async Task<string> Transcript(Func<byte[],CancellationToken,Task<string>> decode,CancellationToken ct){
            using var ownership=Source;
            using var registration=ct.Register(()=>ownership?.Cancel());
            var text=Pending==null?null:await Pending.WaitAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            return !string.IsNullOrEmpty(text)?text:await decode(Clip,ct).ConfigureAwait(false);
        }
    }
    static async Task<string?> Attempt(Func<byte[],CancellationToken,Task<string>> decode,byte[] pcm,CancellationToken ct){
        try{return await decode(pcm,ct).ConfigureAwait(false);}catch(Exception){return null;}
    }
    void Discard(){speculative?.Cancel();speculative?.Dispose();speculative=null;early=null;}
    /// <summary>Forgets the current utterance and cancels the early recognition.</summary>
    public void Reset(){Discard();parts.Clear();active=false;quiet=loud=attempts=0;}
    readonly NoiseGate gate=new();
    /// <summary>The RMS of a 16-bit PCM block (0 to 32768).</summary>
    public static double Rms(byte[] block){
        long power=0;
        foreach(int v in MemoryMarshal.Cast<byte,short>(block))power+=(long)v*v;
        return Math.Sqrt(power/(double)Math.Max(1,block.Length/2));
    }
    /// <summary>
    /// Takes a 20 ms block and returns the utterance when it ends, otherwise null. Blocks of another size, or after the session ends,
    /// are ignored.
    /// </summary>
    public Turn? Push(byte[] frame){
        if(frame.Length!=rate/25||session.IsCancellationRequested)return null;
        bool speaking=gate.Loud(frame);
        parts.Enqueue(frame);
        if(!active){
            if(parts.Count>14)parts.Dequeue();
            loud=speaking?loud+1:0;
            if(loud>=4)
            {
                var prefix=parts.ToArray();
                Start?.Invoke();
                parts.Clear();
                foreach(var part in prefix)parts.Enqueue(part);
                active=true;
            }
            return null;
        }
        if(speaking&&early!=null)Discard();
        quiet=speaking?0:quiet+1;
        int pause=recognize==null?18:13;
        if(quiet==pause-7){
            Prepare?.Invoke();
            if(recognize!=null&&parts.Count<=150&&attempts<2){
                attempts++;
                speculative=CancellationTokenSource.CreateLinkedTokenSource(session);
                early=Attempt(recognize,parts.SelectMany(b=>b).ToArray(),speculative.Token);
            }
        }
        if(quiet<pause&&parts.Count<1500)return null;
        var turn=new Turn(parts.SelectMany(b=>b).ToArray(),early,speculative);
        early=null;speculative=null;Reset();
        return turn;
    }
}

/// <summary>
/// In a noisy room, a fixed RMS threshold of 380 is not enough: steady background noise above
/// it never lets an utterance end (it runs to the 30 s cap) and each burst looks like a new utterance. The gate keeps that threshold in
/// silence and raises it to twice the noise amplitude (4× the power) when the quietest 20 ms block of the last 5 s is louder: speech
/// always drops between words, steady noise does not.
/// </summary>
internal sealed class NoiseGate
{
    const int Window = 250;
    readonly double[] ring = new double[Window];
    int count, next;
    /// <summary>Whether the 20 ms block holds speech (above the adaptive threshold); also feeds the 5 s window that measures the noise.</summary>
    internal bool Loud(byte[] block)
    {
        double power = 0;
        int samples = block.Length / 2;
        for (int i = 0; i + 1 < block.Length; i += 2) { double v = BitConverter.ToInt16(block, i); power += v * v; }
        power /= Math.Max(1, samples);
        ring[next] = power; next = (next + 1) % Window; if (count < Window) count++;
        // Learned over a full 5 s window: a sustained utterance never becomes "noise" (only steady sound does), and speech
        // may start at the first block.
        double floor = count < Window ? 0 : ring.Min();
        return power > Math.Max(380.0 * 380.0, floor * 4);
    }
}
