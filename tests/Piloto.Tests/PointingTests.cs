using Piloto.Actions;
namespace Piloto.Tests;
/// <summary>
/// Pointing by OCR, word matching and reading with the isolated Tesseract (block "pointing").
/// </summary>
internal static partial class Scenarios{
    static void Ocr(){
        Pointing.Word first=new("Open",.9,new(10,10,40,20),false),last=new("Files",.8,new(60,12,30,20),true);
        Check(Pointing.Match([first,last],"the Open Files button",100,100)==new Point(500,210),"OCR center");
        Check(Pointing.Match([first,last,first,last],"Open Files",100,100)==null,"duplicate");
        Check(Pointing.Match([first,last with{Confidence=.5}],"Open Files",100,100)==null,"weak");
        Check(Pointing.Match([first,last],"Open",100,100)==null,"partial");
        Check(Pointing.Match([first with{Text="ll",Confidence=.2},last],"Files",100,100)!=null,"noise");
        using var image=new Bitmap(600,180);
        using(var g=Graphics.FromImage(image)){
            g.Clear(Color.FromArgb(15,50,105));using var font=new Font("Arial",28);
            g.DrawString("Open Files",font,Brushes.White,160,56);
        }
        var result=Pointing.Read(image,"Open Files",CancellationToken.None,8000).GetAwaiter().GetResult();
        Check(result.HasValue,"isolated Tesseract");
    }
}
