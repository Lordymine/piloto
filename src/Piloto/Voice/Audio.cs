// Audio blocks, PCM conversions and WAV.
using System.Runtime.InteropServices;
namespace Piloto.Voice;
/// <summary>
/// Cuts the microphone's 16-bit mono PCM into 20 ms blocks (rate/25 bytes) and converts between PCM, float and WAV. Used by the
/// transcribing microphone (VoiceInput), by the live client's microphone (VoiceService), by the live conversation's
/// (ConversationService) and by the cloud transcribers (WAV).
/// </summary>
internal sealed class Audio(int rate){
    readonly byte[] frame=new byte[rate/25];
    int offset;
    int started;
    /// <summary>A review transition drops the partial block: no block mixes audio from both sides of it.</summary>
    public void Reset(){lock(frame)offset=0;}
    /// <summary>
    /// Each block carries the generation of its first fragment; a block crossed by a transition is dropped. Reads the generation now and
    /// continues through the overload with <c>entry</c>.
    /// </summary>
    public void Push(ReadOnlySpan<byte> pcm,Func<int> generation,Action<byte[],int> submit)=>Push(pcm,generation(),generation,submit);
    /// <summary>
    /// entry: the generation read when the device delivered these bytes, before any wait for the lock. Runs on the NAudio callback
    /// thread; submit receives (block, generation) only if the generation did not change.
    /// </summary>
    public void Push(ReadOnlySpan<byte> pcm,int entry,Func<int> generation,Action<byte[],int> submit){
        lock(frame){
            // A transition while this callback waited: its bytes belong to no current generation.
            if(entry!=generation()){offset=0;return;}
            while(!pcm.IsEmpty){
                if(offset==0)started=entry;
                int n=Math.Min(frame.Length-offset,pcm.Length);
                pcm[..n].CopyTo(frame.AsSpan(offset));offset+=n;pcm=pcm[n..];
                if(offset==frame.Length){offset=0;if(started==generation())submit(frame.ToArray(),started);}
            }
        }
    }
    /// <summary>Variant without generation and without lock: cuts into 20 ms blocks and hands each one to submit, on the caller's thread.</summary>
    public void Push(ReadOnlySpan<byte> pcm,Action<byte[]> submit){
        while(!pcm.IsEmpty){
            int n=Math.Min(frame.Length-offset,pcm.Length);
            pcm[..n].CopyTo(frame.AsSpan(offset));offset+=n;pcm=pcm[n..];
            if(offset==frame.Length){offset=0;submit(frame.ToArray());}
        }
    }
    /// <summary>Converts float samples (-1 to 1, clipped) into little-endian 16-bit PCM.</summary>
    public static byte[] Pcm(ReadOnlySpan<float> input){
        var bytes=new byte[input.Length*2];
        var words=MemoryMarshal.Cast<byte,short>(bytes.AsSpan());
        for(int i=0;i<input.Length;i++)words[i]=(short)(Math.Clamp(input[i],-1f,1f)*32767);
        return bytes;
    }
    /// <summary>Converts 16-bit PCM into float samples from -1 to 1 (input of local Whisper and of the cloud transcribers).</summary>
    public static float[] Floats(byte[] bytes){
        var words=MemoryMarshal.Cast<byte,short>(bytes.AsSpan());
        var result=new float[words.Length];
        for(int i=0;i<result.Length;i++)result[i]=words[i]/32768f;
        return result;
    }
    /// <summary>Wraps 16-bit mono PCM in a WAV file (44-byte RIFF header); rate in Hz, 24000 by default.</summary>
    public static byte[] Wave(byte[] pcm,int rate=24000){
        using var output=new MemoryStream();
        using var writer=new BinaryWriter(output);
        writer.Write("RIFF"u8);writer.Write(pcm.Length+36);writer.Write("WAVEfmt "u8);writer.Write(16);
        writer.Write((short)1);writer.Write((short)1);writer.Write(rate);writer.Write(rate*2);
        writer.Write((short)2);writer.Write((short)16);writer.Write("data"u8);writer.Write(pcm.Length);writer.Write(pcm);
        return output.ToArray();
    }
}



