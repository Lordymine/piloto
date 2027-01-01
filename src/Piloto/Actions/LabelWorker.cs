using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;
using Tesseract;
namespace Piloto.Actions;
/// <summary>
/// The OCR helper process (Tesseract) used to find words on the screen.
/// </summary>
/// <remarks>
/// Runs in a separate process of Piloto itself, started with <c>--ocr</c> (App/Program.cs); it talks over
/// stdin/stdout.
/// </remarks>
internal static class LabelWorker{
    /// <summary>
    /// Binarizes the BGRA image (w×h, 4 bytes per pixel) in place: contrasting text of either polarity becomes black, the rest
    /// white, comparing each pixel with the mean of a 32 px window.
    /// </summary>
    internal static void Mask(byte[] data,int w,int h){
        int stride=w+1;
        var integral=new int[stride*(h+1)];
        var gray=new byte[w*h];
        for(int y=0;y<h;y++){
            int row=0;
            for(int x=0;x<w;x++){
                int i=y*w+x,k=i*4;
                gray[i]=(byte)((data[k]+data[k+1]*6+data[k+2]*3)/10);
                row+=gray[i];
                integral[(y+1)*stride+x+1]=integral[y*stride+x+1]+row;
            }
        }
        for(int y=0;y<h;y++){
            int top=Math.Max(0,y-16),bottom=Math.Min(y+16,h),a=top*stride,b=bottom*stride;
            for(int x=0;x<w;x++){
                int left=Math.Max(0,x-16),right=Math.Min(w,x+16),i=y*w+x;
                double mean=(integral[b+right]-integral[b+left]-integral[a+right]+integral[a+left])/(double)((right-left)*(bottom-top));
                bool ink=gray[i]>194&&gray[i]>mean+33&&mean<165 || gray[i]<95&&gray[i]<mean-33&&mean>120;
                data[i*4]=data[i*4+1]=data[i*4+2]=ink?(byte)0:(byte)255;
                data[i*4+3]=255;
            }
        }
    }
    /// <summary>
    /// Entry point of the <c>--ocr</c> mode: reads width, height and the BGRA pixels from stdin, applies <c>Mask</c>, runs
    /// Tesseract (<c>Installation.Tessdata</c>, English) and writes the words' JSON to stdout (text, confidence 0–1, box, end of
    /// line). Errors go to stderr with exit code 1.
    /// </summary>
    internal static void Run(){
        try{
            using var input=new BinaryReader(Console.OpenStandardInput());
            int w=input.ReadInt32(),h=input.ReadInt32();
            if(w<=0||h<=0||(long)w*h>4000000)return;
            var bytes=input.ReadBytes(w*h*4);
            if(bytes.Length!=w*h*4)return;
            Mask(bytes,w,h);
            using var image=new Bitmap(w,h);
            var data=image.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            try{Marshal.Copy(bytes,0,data.Scan0,bytes.Length);}finally{image.UnlockBits(data);}
            using var png=new MemoryStream();
            image.Save(png,System.Drawing.Imaging.ImageFormat.Png);
            using var pix=Pix.LoadFromMemory(png.ToArray());
            string dir=Piloto.Infrastructure.Installation.Tessdata;
            using var engine=new TesseractEngine(dir,"eng",EngineMode.LstmOnly);
            using var page=engine.Process(pix,PageSegMode.SparseText);
            using var it=page.GetIterator();it.Begin();
            List<Pointing.Word> words=[];
            do{
                if(!it.TryGetBoundingBox(PageIteratorLevel.Word,out var r))continue;
                words.Add(new(it.GetText(PageIteratorLevel.Word)??"",it.GetConfidence(PageIteratorLevel.Word)/100d,
                    new Rectangle(r.X1,r.Y1,r.Width,r.Height),it.IsAtFinalOf(PageIteratorLevel.TextLine,PageIteratorLevel.Word)));
            }while(it.Next(PageIteratorLevel.Word));
            JsonSerializer.Serialize(Console.OpenStandardOutput(),words);
        }catch(Exception e){Console.Error.WriteLine(e.GetType().Name);Environment.ExitCode=1;}
    }
}

