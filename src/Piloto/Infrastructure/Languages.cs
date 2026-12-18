// Display names and Whisper tokens are exported at build preparation.
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Piloto.Actions;
using Piloto.Compat;
namespace Piloto.Infrastructure;
/// <summary>
/// The speech languages: names, Whisper tokens and the quick-command phrases, from embedded resources generated when
/// the build is prepared.
/// </summary>
internal static class Languages
{
    /// <summary>
    /// A catalog language: id ("pt-BR", "auto"…), English name, native name and Whisper token (null when Whisper does not have the
    /// language).
    /// </summary>
    internal sealed record Language(string id,string label,string native,string? token){
        /// <summary>The text in the language list: "Automatic" (translated), or "name • native name".</summary>
        public override string ToString()=>id=="auto"?I18n.Tr("Automatic"):label==native?label:$"{label} • {native}";
    }
    static JsonNode Load(string name){
        using var resource=typeof(Languages).Assembly.GetManifestResourceStream(name)??throw new InvalidDataException(name);
        return JsonNode.Parse(resource)!;
    }
    /// <summary>All languages, in catalog order (the piloto.catalog resource).</summary>
    internal static readonly Language[] Catalog=Load("piloto.catalog").Deserialize<Language[]>()!;
    static readonly Dictionary<string,Language> Entries=Catalog.ToDictionary(row=>row.id);
    static readonly JsonObject Book=Load("piloto.phrases").AsObject();
    static readonly Dictionary<string,(string Action,HashSet<string> Codes)> Commands=new();
    static Languages(){
        foreach(var (id,key,text) in Phrases()){
            string word=Normalize(text);
            if(!Commands.TryGetValue(word,out var hit))Commands[word]=hit=(key,new());
            if(hit.Action!=key)throw new InvalidDataException("Conflicting commands in the catalog.");
            hit.Codes.Add(Shortcut(id));
        }
    }
    /// <summary>Each quick-command phrase in the book: (language, action "up"/"down"/"calculator"/"browser", text).</summary>
    public static IEnumerable<(string Id,string Key,string Text)> Phrases(){
        foreach(var row in Book)
            foreach(string command in new[]{"up","down","calculator","browser"}){
                var node=row.Value![command]!;
                if(node is JsonArray a){foreach(var option in a)yield return(row.Key,command,option!.ToString());}
                else yield return(row.Key,command,node.ToString());
            }
    }
    static string Normalize(string s){
        var text=Regex.Replace(Js.Lower(Js.Normalize(s)).Replace('’','\''),@"[\u064B-\u0652\u0640]","");
        return Js.Trim(Regex.Replace(Js.Trim(Regex.Replace(text,Js.Re(@"\s+")," ")),@"[。.!！?？؟۔।።]+$",""));
    }
    /// <summary>The id when it is a known language; otherwise "auto".</summary>
    internal static string Code(string? id)=>id!=null&&Entries.ContainsKey(id)?id:"auto";
    /// <summary>The language's Whisper token ("auto" for automatic; null when Whisper does not have it).</summary>
    internal static string? Token(string? id)=>Code(id)=="auto"?"auto":Entries[id!].token;
    static string Row(string id)=>id switch{"zh-Hans"=>"zh","pt-PT"=>"pt",_=>id};
    static string Shortcut(string id)=>id=="zh-Hant"?"zh":Row(id);
    /// <summary>A text from the language's phrase book by key, or null.</summary>
    internal static string? Status(string language,string key)=>Book[Row(Code(language))]?[key]?.ToString();
    /// <summary>Command examples in the language (one per action), shown as suggestions in the bar and in Settings.</summary>
    internal static IEnumerable<string> Examples(string language){
        foreach(string field in new[]{"down","up","calculator","browser"}){
            var n=Book[Row(Code(language))]?[field];
            if(n!=null)yield return n is JsonArray a?a[0]!.ToString():n.ToString();
        }
    }
    /// <summary>The language instruction appended to the model's prompt (reply in the request's language or in the chosen language).</summary>
    internal static string Instructions(string? language){
        var id=Code(language);
        return (id=="auto"?"Reply in the language of the latest spoken or typed request, regardless of the screen language.":
            $"Expect spoken and typed requests in {Entries[id].label} and reply in {Entries[id].label}.")+
            " Honor explicit language requests. Preserve literal text, names and UI labels. Keep tool names, parameters, app IDs and " +
                "shortcut keys unchanged.";
    }
    /// <summary>A quick command recognized without a model (scroll, open the calculator or the browser), or null.</summary>
    internal static Plan? Quick(string input,string language){
        if(!Commands.TryGetValue(Normalize(input),out var hit))return null;
        var code=Code(language);
        if(code!="auto"&&!hit.Codes.Contains(Shortcut(code))&&!hit.Codes.Contains("en"))return null;
        return hit.Action switch{
            "up"=>new("rolar","Para cima",0,600),"down"=>new("rolar","Para baixo",0,-600),
            "calculator"=>new("abrir","calc",0,0),"browser"=>new("abrir","https://www.google.com",0,0),_=>null};
    }
}
