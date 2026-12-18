using Piloto.Voice;
namespace Piloto.Tests;
/// <summary>
/// PCM and WAV audio, speech detection and early transcription with retry (block "speech").
/// </summary>
internal static partial class Scenarios{
    static async Task VoiceBlocks(){
        byte[] loud=Audio.Pcm(Enumerable.Repeat(.5f,320).ToArray()),silence=new byte[640];
        Check(loud.Length==640&&Speech.Rms(loud)>380,"PCM");
        var frames=new List<byte[]>();var audio=new Audio(16000);
        audio.Push(loud.AsSpan(0,63),frames.Add);audio.Push(loud.AsSpan(63),frames.Add);
        Check(frames.Single().SequenceEqual(loud),"split");
        var wav=Audio.Wave(loud,16000);
        Check(BitConverter.ToInt32(wav,24)==16000&&BitConverter.ToInt32(wav,40)==640&&wav.Length==684,"WAV");
        int starts=0,prepares=0;
        var attempts=new List<CancellationToken>();
        Task<string> Decode(byte[] b,CancellationToken ct){attempts.Add(ct);return Task.FromResult("Piloto");}
        var engine=new Speech(16000,CancellationToken.None,Decode){Start=()=>starts++,Prepare=()=>prepares++};
        Speech.Turn? Feed(byte[] block,int count){
            Speech.Turn? turn=null;
            for(int n=0;n<count;n++)turn=engine.Push(block)??turn;
            return turn;
        }
        Check(Feed(loud,3)==null&&starts==0,"no short noise");
        Feed(silence,17);Feed(loud,4);Feed(silence,6);
        Check(starts==1&&prepares==1&&attempts.Count==1,"early");
        Feed(loud,1);Check(attempts[0].IsCancellationRequested,"resumed");
        Feed(silence,6);Feed(loud,1);Feed(silence,6);
        Check(attempts.Count==2&&attempts[1].IsCancellationRequested,"two tries");
        var turn=Feed(silence,7)!.Value;
        Check(await turn.Transcript(Decode,CancellationToken.None)=="Piloto"&&attempts.Count==3,"complete retry");
        Feed(loud,4);turn=Feed(silence,13)!.Value;
        Check(await turn.Transcript(Decode,CancellationToken.None)=="Piloto"&&attempts.Count==4,"reuse");
        Feed(loud,151);turn=Feed(silence,13)!.Value;
        Check(turn.Pending==null,"long");
        engine=new Speech(16000,CancellationToken.None,(_,_)=>Task.FromException<string>(new IOException()));
        Feed(loud,4);turn=Feed(silence,13)!.Value;
        Check(await turn.Transcript(Decode,CancellationToken.None)=="Piloto","fallback");
        engine=new Speech(16000,CancellationToken.None);
        Feed(loud,4);Check(Feed(silence,17)==null,"cloud boundary");
        turn=Feed(silence,1)!.Value;
        Check(turn.Pending==null&&turn.Clip.Length==22*640,"cloud no early upload");
        // A speech-like signal (dips between words) still runs to the 30 s cap; a constant tone is steady noise.
        byte[] dip=Audio.Pcm(Enumerable.Repeat(.005f,320).ToArray());
        Speech.Turn? capped=null;
        for(int n=0;n<1500&&capped==null;n++)capped=engine.Push(n%11==10?dip:loud);
        Check(capped?.Clip.Length==1500*640,"30s");
        // Steady background noise above 380 RMS, speech on top, then the noise again: the utterance ends at the pause.
        byte[] noise=Audio.Pcm(Enumerable.Repeat(.03f,320).ToArray());
        engine=new Speech(16000,CancellationToken.None);
        Feed(noise,300);
        Check(Speech.Rms(noise)>380&&Feed(noise,300)==null,"steady noise is no speech once learned");
        int noisyStarts=0;engine.Start=()=>noisyStarts++;
        Feed(loud,20);
        Check(noisyStarts==1&&Feed(noise,30) is {} ended&&ended.Clip.Length<=60*640,"speech in noise ends at the pause");
    }
}


