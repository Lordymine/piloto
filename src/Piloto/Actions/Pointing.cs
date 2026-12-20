using System.Text.RegularExpressions;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using System.Text.Json;
using System.Diagnostics;
namespace Piloto.Actions;
/// <summary>
/// Finds a text label on the screen by OCR (separate process <c>Piloto.exe --ocr</c>) and returns its
/// center in 0–1000. Used for "point to …" when the accessibility map does not find the control.
/// </summary>
internal static class Pointing{
    /// <summary>An OCR word: text, confidence (0–1), rectangle in pixels and whether it is the last one on the line.</summary>
    internal record Word(string Text,double Confidence,Rectangle Rect,bool Last);
    static string Clean(string text)=>Regex.Replace(text.ToLowerInvariant(),"[^a-z0-9]+"," ").Trim();
    /// <summary>
    /// Looks for the target in the OCR lines (without "the" and without the button/link/tab suffix) and returns the center in 0–1000, or
    /// null if it is not found, found more than once, the confidence is low or the target is not ASCII.
    /// </summary>
    internal static Point? Match(IEnumerable<Word> words,string target,int width,int height){
        string full=Regex.Replace(Clean(target),"^the ",""),shortName=Regex.Replace(full," (?:button|link|tab)$","");
        if(shortName.Length<2||target.Any(c=>c>127))return null;
        List<Word> line=[];Point? found=null;
        foreach(var word in words){
            var text=Clean(word.Text);
            if(text!="")line.Add(word with{Text=text});
            if(!word.Last)continue;
            if(line.Count>1&&line[0].Confidence<.65&&line[0].Text is "ii" or "ll" or "il" or "li" or "1")line.RemoveAt(0);
            string caption=string.Join(" ",line.Select(w=>w.Text));
            if((caption==full||caption==shortName)&&line.All(w=>w.Confidence>=.78)){
                int x=(int)Math.Floor(.5+500d*(line[0].Rect.Left+line[^1].Rect.Right)/width);
                int y=(int)Math.Floor(.5+500d*(line.Min(w=>w.Rect.Top)+line.Max(w=>w.Rect.Bottom))/height);
                if(x is >=0 and <=1000 && y is >=0 and <=1000){
                    if(found!=null)return null;
                    found=new Point(x,y);
                }
            }
            line.Clear();
        }
        return found;
    }
    /// <summary>The OCR words of a frame and its size in pixels.</summary>
    internal sealed record Words(Word[] List,int Width,int Height);
    // readWords(frame, signal): the OCR words of one data URL frame, or null after 700 ms, a failure or Stop.
    // Decoding, the OCR process and the pixel upload never run on the caller's thread.
    /// <summary>
    /// readWords(frame, signal): the OCR words of a data URL frame, or null after 700 ms, a failure or Stop. Decoding
    /// and OCR run in the background, never on the caller's thread. Used by the Gemini client.
    /// </summary>
    internal static Task<Words?> ReadWords(string? frame,CancellationToken signal)=>
        string.IsNullOrEmpty(frame)||signal.IsCancellationRequested?Task.FromResult<Words?>(null)
            :Task.Run(()=>ReadWordsOff(frame,signal),CancellationToken.None);
    static async Task<Words?> ReadWordsOff(string frame,CancellationToken signal){
        try{
            var comma=frame.IndexOf(',');
            if(!frame.StartsWith("data:image/",StringComparison.Ordinal)||comma<0)return null;
            using var stream=new MemoryStream(Convert.FromBase64String(frame[(comma+1)..]));
            using var image=new Bitmap(stream);
            if(image.Width==0||image.Height==0||(long)image.Width*image.Height>4000000)return null;
            var words=await Ocr(image,signal);
            return words==null?null:new Words(words,image.Width,image.Height);
        // readWords() always resolves: null after any failure, including one racing Stop.
        }catch(Exception){return null;}
    }
    // readLabel(frame, target, signal, read): find one target on a frame.
    /// <summary>
    /// readLabel(frame, target, signal, read): finds a target on a data URL frame; <c>read</c> replaces the OCR in tests.
    /// </summary>
    internal static async Task<Point?> ReadLabel(string? frame,string target,CancellationToken signal,Func<string?,CancellationToken,
        Task<Words?>>? read=null){
        var r=await (read??ReadWords)(frame,signal);
        return r==null?null:Match(r.List,target,r.Width,r.Height);
    }
    /// <summary>Finds a label in a bitmap (up to 4 MP, ASCII text) with the OCR limited to <c>timeout</c> ms; null if not found.</summary>
    internal static async Task<Point?> Read(Bitmap frame,string label,CancellationToken token,int timeout=700){
        if((long)frame.Width*frame.Height>4000000||label.Any(c=>c>127))return null;
        var words=await Ocr(frame,token,timeout);
        return words==null?null:Match(words,label,frame.Width,frame.Height);
    }
    // Local display only. Never use this result to click, type or authorize a desktop operation.
    internal static Rectangle? VisibleLabel(IEnumerable<Word> words, string target) =>
        LocateLine(words, target, out _, out _);

    static Rectangle? LocateLine(IEnumerable<Word> words, string target, out bool ambiguous, out Rectangle? weak)
    {
        ambiguous = false;
        weak = null;
        static string Key(string value)
        {
            var decomposed = value.Normalize(System.Text.NormalizationForm.FormD);
            string folded = Regex.Replace(decomposed, @"\p{Mn}", "").ToLowerInvariant();
            return Regex.Replace(Regex.Replace(folded.Trim(), @"\s*\.\s*", "."), @"\s+", " ");
        }
        string label = Regex.Replace(Key(target), @"^(?:botao|the) | (?:button|link|tab)$", "");
        if (label.Length < 2 || !label.Any(char.IsLetterOrDigit)) return null;
        List<Word> line = [];
        Rectangle? found = null;
        foreach (var word in words)
        {
            if (!string.IsNullOrWhiteSpace(word.Text)) line.Add(word);
            if (!word.Last) continue;
            if (Key(string.Join(" ", line.Select(w => w.Text))) == label)
            {
                if (found != null || weak != null || line.Any(w => w.Rect.Width < 1 || w.Rect.Height < 1))
                {
                    ambiguous = true;
                    return null;
                }
                var area = line.Select(w => w.Rect).Aggregate(Rectangle.Union);
                if (line.Any(w => w.Confidence < .78)) weak = area;
                else found = area;
            }
            line.Clear();
        }
        return found;
    }

    internal static async Task<Rectangle?> ReadArea(Bitmap frame, string label, CancellationToken token)
    {
        var words = await Ocr(frame, token, 4000);
        var hit = LocateLine(words ?? [], label, out bool ambiguous, out var weak);
        if (ambiguous || token.IsCancellationRequested || hit != null) return hit;
        try
        {
            var engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null || frame.Width > OcrEngine.MaxImageDimension || frame.Height > OcrEngine.MaxImageDimension)
                return null;
            using var writer = new Windows.Storage.Streams.DataWriter();
            writer.WriteBytes(Review.Capture(frame, new Plan("ocr", "", 0, 0)).Pixels);
            using var pixels = SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(), BitmapPixelFormat.Bgra8,
                frame.Width, frame.Height, BitmapAlphaMode.Ignore);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(3000);
            var result = await engine.RecognizeAsync(pixels).AsTask(timeout.Token);
            // Windows OCR provides word bounds without a confidence score. Require a unique complete line.
            var lines = result.Lines.SelectMany(line => line.Words.Select((word, index) =>
            {
                var r = word.BoundingRect;
                var rect = Rectangle.FromLTRB((int)r.Left, (int)r.Top, (int)Math.Ceiling(r.Right), (int)Math.Ceiling(r.Bottom));
                return new Word(word.Text, 1, rect, index == line.Words.Count - 1);
            }));
            var second = VisibleLabel(lines, label);
            return weak == null || second != null && weak.Value.IntersectsWith(second.Value) ? second : null;
        }
        catch (Exception e) when (e is OperationCanceledException or System.Runtime.InteropServices.ExternalException or
            InvalidOperationException or ArgumentException or UnauthorizedAccessException) { return null; }
    }

    static async Task<Word[]?> Ocr(Bitmap frame,CancellationToken token,int timeout=700){
        var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Piloto.exe"),"--ocr"){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true
        };
        foreach(string name in info.Environment.Keys.ToArray())
            if(!new[]{"SYSTEMROOT","TEMP","TMP","WINDIR","PATH","DOTNET_ROOT"
                }.Contains(name,StringComparer.OrdinalIgnoreCase))info.Environment.Remove(name);
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(timeout);
        try{
            using var proc=Process.Start(info)!;
            using var stop=limit.Token.Register(()=>{try{proc.Kill(true);}catch(InvalidOperationException){}});
            var result=proc.StandardOutput.ReadToEndAsync(limit.Token);
            var errors=proc.StandardError.ReadToEndAsync(limit.Token);
            var bytes=Review.Capture(frame,new Plan("ocr","",0,0)).Pixels;
            var input=proc.StandardInput.BaseStream;
            await input.WriteAsync(BitConverter.GetBytes(frame.Width),limit.Token);
            await input.WriteAsync(BitConverter.GetBytes(frame.Height),limit.Token);
            await input.WriteAsync(bytes,limit.Token);
            proc.StandardInput.Close();
            await proc.WaitForExitAsync(limit.Token);
            await errors;
            return JsonSerializer.Deserialize<Word[]>(await result);
        }catch(Exception){return null;}
    }
}
