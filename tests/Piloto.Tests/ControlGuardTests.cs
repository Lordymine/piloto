using Piloto.Actions;
namespace Piloto.Tests;
/// <summary>
/// The guard's control map: normalization, private labels and what goes to the model
/// (block "control-guard map").
/// </summary>
internal static partial class Scenarios{
    // The control names actually serialized in the hint, read back with a JSON parser.
    static List<string> SharedNames(string hint){
        int at=hint.IndexOf("[[",StringComparison.Ordinal);
        if(at<0)return [];
        return Piloto.Compat.Js.Parse(hint[at..]) is System.Text.Json.Nodes.JsonArray rows?rows.Select(r=>(string?)r?[1]??"").ToList():[];
    }
    static void ControlGuards(){
        var bounds=new Rectangle(-100,10,1000,500);
        Map.Entry one=new("internal-id","  Send   message ","button",new(-90,20,40,20));
        var items=Map.Build("private-window",
            [one,one with{Role="edit"},one with{Area=new(0,0,20,20)},one with{Name="password"},one with{Id=""}],bounds);
        Check(items.Count==1&&items[0].Name=="Send message"&&items[0].X==30&&items[0].Y==40,"bounds + normalization");
        var hint=Map.Hints(items);
        Check(!hint.Contains("internal-id")&&!hint.Contains("private-window")&&hint.Contains("Send message"),"private identity");
        Check(Map.Hit(items,10,20)!=null&&Map.Hit(items,50,40)==null,"edge");
        Check(Map.Hit([items[0],items[0]],30,40)==null,"ambiguous");
        foreach(string name in new[]{"sk-abc","password","token","OTP","secret","www.example.org","123456","test@example.org","a\u200eb",
            "https://example.org",new string('a',26)})
            Check(Map.Clean(name)=="","private label");
        // A Portuguese secret word resolves locally (Map.Clean) and is never shared with a model.
        Check(Map.Clean("Alterar senha")=="Alterar senha","Portuguese name resolves locally");
        var senha=new Map.Item("w",items[0].Target with { Name="Alterar senha" },"Alterar senha",items[0].Area,items[0].X,items[0].Y);
        Check(!Map.Hints([senha,items[0]]).Contains("senha")&&Map.Hints([senha,items[0]]).Contains("Send message"),"never shared");
        foreach(var name in new[]{"senha_atual","senha2","MinhaSenha","DicaDeSenha","TrocaDeSenha","GerenciadorDeSenhas","SENHAatual",
            "SENHAAtual","URLSenha","SenhaAtual","CÓDIGOdeVERIFICAÇÃOAtual","URLCódigoDEverificação","SENHAS","SenhaSegura",
            "MinhaSenhaSalva","SenhaSecreta","se\u1ACFnha","\U00016EBBSenha",
            "Código de verificação".Normalize(System.Text.NormalizationForm.FormD),"CODIGO DE VERIFICACAO"})
        {
            var hidden=new Map.Item("w",items[0].Target with { Name=name },name,items[0].Area,items[0].X,items[0].Y);
            Check(!SharedNames(Map.Hints([hidden,items[0]])).Contains(name)
                &&SharedNames(Map.Hints([hidden,items[0]])).Contains("Send message"),"variant: "+name);
        }
        foreach(var name in new[]{"Desenhar","Redesenhar","Resenha","DESENHAR","novasenha","\U00016EBBsenha"})
        {
            var shown=new Map.Item("w",items[0].Target with { Name=name },name,items[0].Area,items[0].X,items[0].Y);
            Check(SharedNames(Map.Hints([shown])).Contains(name),"never hides: "+name);
        }
        Check(Map.Find(items,Map.PointTarget("Point to the Send message button.", "auto", strict: true)!)==items[0],"point");
        Check(Map.PointTarget("请指出保存按钮", "auto", strict: true)?.Button=="保存"&&Map.PointTarget("指出保存按钮然后指出退出按钮", "auto", strict: true)==null,
            "exact Chinese");
        using var frame=new Bitmap(800,600);
        var review=Review.Capture(frame,new Plan("clicar","",500,500));
        Check(review.Area==new Rectangle(280,246,240,108),"crop");
        using(var drawing=Graphics.FromImage(frame))drawing.FillRectangle(Brushes.White,0,0,50,50);
        Check(review.Matches(frame),"outside");
        using(var drawing=Graphics.FromImage(frame))drawing.FillRectangle(Brushes.White,395,295,20,20);
        Check(!review.Matches(frame),"changed target");
    }
}
