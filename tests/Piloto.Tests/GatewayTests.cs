using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Piloto.Models;
namespace Piloto.Tests;
/// <summary>
/// The custom gateway (accepted and refused URLs) and the block with stream refusals read byte by byte.
/// </summary>
internal static partial class Scenarios{
    static void UrlTests(){
        const string root="https://gateway.example.com/team/v1";
        foreach(string url in new[]{root,"http://127.0.0.1:8000","http://[::1]:8080/v1","http://localhost:3000/api"}){
            Check(GatewayUrl.Normalize(url+"///")==url,"trailing slash");
            Check(GatewayUrl.Normalize(url+"/chat/completions/")==url,"full route");
        }
        foreach(string? url in new string?[]{null,"","example.com","file:///tmp/a","https:gateway.example.com",
            "https://user:pass@gateway.example.com",root+"?key=example",root+"#token",root+"/chat/completions/chat/completions",
            "http://localhost.example.com","http://127.0.0.1.example.org","http://192.168.0.9:8000","http://[::]"}){
            // Through saveConfig, with its exact messages.
            try{SaveCustom([],new{baseUrl=url});Check(false,"accepted "+url);}
            catch(ArgumentException e)
            {
                Check(System.Text.RegularExpressions.Regex.IsMatch(e.Message,"base URL|HTTPS"), "message "+e.Message);
            }
        }
        Exception? blank=null;try{SaveCustom([],new{model="  "});}catch(Exception e){blank=e;}
        Check(blank is InvalidOperationException&&blank.Message.Contains("model"),"blank model rejected");
    }
    sealed class Split(byte[] bytes):MemoryStream(bytes){
        public override ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken token=default)=>base.ReadAsync(buffer[..1],token);
    }
    static async Task Streams(){
        static string Event(object x)=>"data: "+JsonSerializer.Serialize(x)+"\n\n";
        static string Delta(object delta,string? finish=null,string id="one")=>
            Event(new{id,choices=new[]{new{delta,finish_reason=finish}}});
        static object Tool(string args,string id="a",int index=0)=>
            new{tool_calls=new[]{new{id,index,type="function",function=new{name="desktop",arguments=args}}}};
        static async Task<JsonNode?> Parse(string data,bool sse=true,Action<string>? preview=null,CancellationToken ct=default,
            bool split=false){
            var bytes=Encoding.UTF8.GetBytes(data);
            using var response=new HttpResponseMessage(){Content=split?new StreamContent(new Split(bytes)):new ByteArrayContent(bytes)};
            if(sse)response.Content.Headers.ContentType=new("text/event-stream");
            return await ChatStream.Read(response,ct,preview);
        }
        async Task Refuse(string value,bool sse=true){
            try{await Parse(value,sse);Check(false,"unsafe stream accepted");}
            catch(InvalidDataException ex){Check(!ex.Message.Contains("private"),"redaction");}
        }
        string finish=Delta(new{},"tool_calls"),pending=Delta(Tool("{}"));
        var complete=JsonSerializer.Serialize(new{choices=new[]{new{message=Tool("{}"),finish_reason="tool_calls"}}});
        Check((await Parse(complete,false))?["tool_calls"]!=null,"non-stream");
        await Refuse(complete.Replace("reason\":\"tool_calls","reason\":\"length"),false);
        await Refuse("private",false);
        var previews=new List<string>();
        var text="data: {\"choices\": [\r\ndata: {\"delta\":{\"content\":\"오늘\"}}]}\r\n\r\n"
            +"data: {\"choices\":[{\"delta\":{\"content\":\" 🌻\"},\"finish_reason\":\"stop\"}]}\r\r";
        Check((await Parse(text,true,previews.Add,split:true))?["content"]?.ToString()=="오늘 🌻"
            &&previews.SequenceEqual(new[]{"오늘","오늘 🌻"}),"utf8");
        Check((await Parse(pending+finish+"event: error\n\n"))?["tool_calls"]?[0]?["id"]?.ToString()=="a","terminal");
        Check((await Parse(Event(new{choices=Array.Empty<object>()})+Delta(Tool("{}"),"tool_calls")))?["tool_calls"]!=null,"last fragment");
        foreach(string data in new[]{pending,pending+"data: [DONE]\n\n",pending+finish.TrimEnd(),pending+Delta(new{},"length"),
            pending+Delta(new{},"stop"),pending+Delta(new{},"content_filter"),pending+Delta(new{refusal="no"},"tool_calls"),
            pending+Delta(new{error="private"},"tool_calls"),pending+Delta(new{},"tool_calls","two"),
            pending+Event(new{error="private",choices=Array.Empty<object>()})+finish,pending+"event: error\ndata: {}\n\n"+finish,
            pending+"data: private\n\n"+finish,pending+Delta(Tool("",index:1))+finish,pending+Delta(Tool("","other"))+finish,
            Delta(new{tool_calls=new object[]{new{},new{}}})+finish,Delta(new{tool_calls=new[]{new{type="command"}}})+finish,
            Event(new{choices=new[]{new{index=1,delta=Tool("{}")}}})+finish,Event(new{choices=new object[]{new{},new{}}})+finish,
            Delta(Tool("{\"private\":"))+finish,Delta(Tool("[]"))+finish,
            Delta(new{tool_calls=new[]{new{function=new{arguments=new{}}}}})+finish,Delta(Tool("{}",""))+finish,
            Delta(new{content="only"},"tool_calls"),"data: "+new string('x',1024*1024)})await Refuse(data);
        using var stop=new CancellationTokenSource();
        try{await Parse(Delta(new{content="stop"})+pending+finish,true,_=>stop.Cancel(),stop.Token);Check(false,"cancel");}
        catch(OperationCanceledException){Check(true,"cancelled");}
    }
}
