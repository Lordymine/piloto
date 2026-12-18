using System.Text.Json;
using Piloto.Models;
using Piloto.Voice;
namespace Piloto.Tests;
/// <summary>
/// Ports, discovery and verification of the local services and local vision against a loopback-only fake server (block
/// "local services and vision").
/// </summary>
internal static partial class Scenarios{
    sealed class LocalMock:HttpMessageHandler{
        internal Func<string,string,string> Handle=(_,_)=>"{}";
        internal List<(string Path,string Body)> Log=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){
            Check(request.RequestUri?.Host=="127.0.0.1"&&request.Headers.Authorization==null,"loopback only");
            var data=request.Content==null?"":await request.Content.ReadAsStringAsync(token);
            string path=request.RequestUri!.AbsolutePath;
            Log.Add((path,data));
            return new HttpResponseMessage{Content=new StringContent(Handle(path,data))};
        }
    }
    static async Task Reject(Func<Task> func){
        try{await func();Check(false,"request unexpectedly accepted");}
        catch(InvalidDataException){Check(true,"rejected");}
    }
    static async Task LocalTests(){
        using var mock=new LocalMock();using var http=new HttpClient(mock);
        var local=new LocalServices(http);
        var ct=CancellationToken.None;
        foreach(string port in new[]{"0","0001","-1","65536","80/path","8080\n","localhost:100"}){
            try{LocalServices.Endpoint("ollama",port);Check(false,"port "+port);}catch(ArgumentException){Check(true,"rejected port");}
        }
        Check(LocalServices.Endpoint("studio","65535")=="http://127.0.0.1:65535","max port");
        foreach(string json in new[]{"null","bad","{}","{\"data\":\"bad\",\"capabilities\":\"vision\"}"}){
            mock.Handle=(_,_)=>json;
            await Reject(()=>local.StudioModel(ct));await Reject(()=>local.VerifyOllama("qwen",ct));
            await Reject(()=>local.Transcribe([],"pt-BR",ct));
        }
        foreach(string tag in new[]{"n:cloud","cloud/model","x/cloud-v1","cloud","invalid name","/remote"}){
            int count=mock.Log.Count;
            await Reject(()=>local.VerifyOllama(tag,ct));Check(mock.Log.Count==count,"no request for remote name");
        }
        const string studio="""{"data":[{"id":"Qwen 4+test","owned_by":"monstarx-studio","capabilities":{"vision":true}}]}""";
        const string vision="""{"capabilities":["vision"]}""";
        mock.Handle=(path,body)=>path switch{
            "/health"=>"""{"status":"ok"}""","/v1/models"=>studio,
            "/api/tags"=>
                """{"models":[null,5,{},{"name":"text"},{"name":"qwen3-vl:4b-instruct"},{"name":"qwen3-vl:2b-instruct"},{"name":"cloud:y"},{"name":"x","remote_host":"external"}]}""",
            "/api/show"=>body.Contains("text")?"{}":vision,_=>"{}"};
        var suggested=await local.Suggest(ct);
        Check(suggested==("qwen3-vl:2b-instruct","Qwen 4+test",true),"local suggestion");
        Check((await local.Discover("ollama",ct)).Models.Length==3,"filter");
        await Reject(()=>local.Ready("minicpm",ct));
        mock.Handle=(_,_)=>$$"""{"status":"ok","engine":"comni"}""";
        await local.Ready("minicpm",ct);
        mock.Handle=(_,_)=>"""{"remote_model":"qwen","capabilities":["vision"]}""";
        await Reject(()=>local.VerifyOllama("test",ct));
        mock.Handle=(_,_)=>studio.Replace("true","false");await Reject(()=>local.StudioModel(ct));
        foreach(string sample in new[]{"[Music]","(silence)","♪ music","thank you!","thanks for watching"}){
            mock.Handle=(_,_)=>JsonSerializer.Serialize(new{text=sample});
            Check(await local.Transcribe([],"pt-BR",ct)=="","noise");
        }
        int requests=mock.Log.Count;
        await Reject(()=>local.Transcribe([],"ig",ct));Check(mock.Log.Count==requests,"unsupported token");
        mock.Handle=(_,_)=>"""{"text":"Olá!"}""";
        Check(await local.Transcribe(Audio.Wave([0,0],16000),"pt-BR",ct)=="Olá"&&mock.Log.Last().Body.Contains("RIFF"),"wave");
        var point=LocalVision.Marker("[(502, 193)]","Tab")[0];
        Check(point.action=="label"&&point.x==502&&point.y==193,"label only");
        foreach(string invalid in new[]{"[0,-1]","[0,1001]","click [1,3]","[4,3] now","[1,2,3]"}){
            await Reject(()=>Task.FromResult(LocalVision.Marker(invalid,"button")));
        }
    }
}
