using System.Text.Json.Nodes;
using Piloto.Infrastructure;
using Piloto.Actions;
namespace Piloto.Tests;
/// <summary>The language catalog, quick phrases per language and key chords (block "languages").</summary>
internal static partial class Scenarios{
    static void LanguageTests(){
        Check(Languages.Catalog.Length==185&&Languages.Catalog.Count(x=>x.token!=null)==106,"catalog");
        foreach(var row in Languages.Catalog){
            Check(Languages.Code(row.id)==row.id&&Languages.Instructions(row.id).Contains(row.label),"valid id "+row.id);
            Check(Languages.Token(row.id)==row.token,"valid token");
        }
        foreach(var (language,key,text) in Languages.Phrases()){
            foreach(string code in new[]{"auto",language}){
                var p=Languages.Quick(text+"。  ",code);
                Check(p!=null&&key switch{"up"=>p.y==600,"down"=>p.y==-600,"calculator"=>p.value=="calc",
                    "browser"=>p.value=="https://www.google.com",_=>false},"phrase "+language+" "+text);
                Check(Languages.Quick(text+" and click",code)==null,"exact");
            }
        }
        Check(Languages.Quick("向上滚动","zh-Hant")?.y==600&&Languages.Quick("向下捲動","zh-Hans")?.y==-600,"Chinese");
        Check(Languages.Quick("مَرِّرْ لِلْأَسْفَلِ","ar")?.y==-600&&Languages.Quick("افتح المتصفح","de")==null,"Arabic");
        Check(Languages.Quick("Abre a calculadora","pt-PT")?.value=="calc","Portuguese");
        Check(Languages.Instructions("untrusted input")==Languages.Instructions(null),"no injection");
        Check(Languages.Examples("zh-Hant").First()=="向下捲動","examples");
        Check(Native.Chord("shift+home").Select(s=>(s.Key,s.Flags)).SequenceEqual(new (ushort,uint)[]{(16,0),(36,1),(36,3),(16,2)}),
            "shift home");
        Check(Native.Chord("ctrl+shift+left").Select(s=>(s.Key,s.Flags))
            .SequenceEqual(new (ushort,uint)[]{(17,0),(16,0),(37,1),(37,3),(16,2),(17,2)}),"ctrl shift");
        foreach(var name in new[]{"pageup","pagedown","end","home","left","up","right","down","delete"})Check(Native.Chord(name)
            .Select(k=>k.Flags).SequenceEqual(new uint[]{1,3}),"extended");
        Check(Native.Unicode("!%&'(").All(s=>s.Key==0&&s.Flags is 4 or 6),"unicode");
        foreach(var bad in new[]{"f13","shift","alt+","a+b","ctrl+--help","__proto__"})Check(!Native.IsChord(bad),"bad key");
        foreach(var good in new[]{"primary+[","Ctrl + Shift + T","meta+]","escape"})Check(Native.IsChord(good),"valid key");
        foreach(var invalid in new[]{"""{"action":"shell"}""","""{"action":"click","x":1}""","""{"action":"move","x":-1,"y":0}""",
            """{"action":"box","x":900,"y":30,"w":200,"h":5}""","""{"action":"scroll","dy":3001}""","""{"action":"press","text":"a+b"}""",
            """{"action":"open","text":"/tmp"}"""}){
            try
            {
                DesktopCommands.ParseDesktop(JsonNode.Parse("["+invalid+"]"));
                Check(false,"invalid action");
            }
            catch(InvalidDataException){Check(true,"rejected");}
        }
        Check(DesktopCommands.ResolveProgram("Google Chrome.app")=="Google Chrome","Chrome alias");
        Check(WindowsApps.Requested("abra o google chrome")=="google chrome"&&WindowsApps.Requested("não abra o Google Chrome")==null,
            "chrome launch");
        var duplicate=new WindowsApp[]{new("Example","1","test"),new("Example","2","test")};
        Check(DesktopCommands.ResolveProgram("Example",duplicate)=="example"&&DesktopCommands.ResolveProgram("Meu editor",[])=="meu editor",
            "picker fallback");
        Check(DesktopCommands.ResolveProgram("Editor beta",[new("Editor Beta","1","test")])=="Editor Beta","dynamic app");
        Check(WindowsApps.Find(duplicate,"example").Length==2,"ambiguity");
        foreach(var name in new[]{"A Story","Notas - Beta","Editor: Pro","Paint and Draw","Wow!","Programa X.exe"}){
            var entry=new WindowsApp(name,"example","test");
            Check(WindowsApps.ByTitle([entry],WindowsApps.Literal("Piloto, abra "+name)).Single()==entry,"exact launch "+name);
        }
        foreach(var request in new[]{"não abra Example","abra Example --test","abra Example e clique","abra Example/extra"})
            Check(WindowsApps.ByTitle(duplicate,WindowsApps.Literal(request)).Length==0,"no partial launch "+request);
    }
}

