// The local HTTP services on 127.0.0.1.
using System.Text.Json.Nodes;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using System.Text;
using Piloto.Connection;
using Piloto.Infrastructure;
using Piloto.Compat;
namespace Piloto.Models;
/// <summary>
/// The local services over HTTP on 127.0.0.1: MonstarX Studio, Ollama, whisper-server and the
/// MiniCPM server. Discovers models, checks whether the service is ready and transcribes speech with whisper-server.
/// </summary>
/// <remarks>
/// The primary constructor receives a test HttpClient (null in production: a client with no proxy and no redirects).
/// Used by LocalVision, MiniCPM, ChatClient (local Whisper) and Settings.
/// </remarks>
internal sealed class LocalServices(HttpClient? testClient=null)
{
    // The Ollama vision models offered first when installed.
    static readonly string[] PreferredVision = ["qwen3-vl:2b-instruct", "qwen3-vl:4b-instruct"];
    // The injected request: the caller's signal reaches it unchanged.
    readonly Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>>? send;
    /// <summary>A LocalServices whose requests go through the injected function (the caller's signal arrives unchanged).</summary>
    internal LocalServices(Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> request):this((HttpClient?)null)=>send=
        request;
    Task<HttpResponseMessage> Send(HttpRequestMessage request,CancellationToken ct)
    {
        if(send==null)ChatRequests.NodeHeaders(request);
        return send!=null?send(request,ct):(testClient??Network).SendAsync(request,ct);
    }
    static readonly HttpClient Network=
        new(new HttpClientHandler{AllowAutoRedirect=false,UseProxy=false,UseCookies=false,
        AutomaticDecompression=System.Net.DecompressionMethods.All}){Timeout=Timeout.InfiniteTimeSpan};
    static readonly Dictionary<string,int> Ports=new(){["studio"]=8080,["whisper"]=8178,["minicpm"]=9060,["ollama"]=11434};
    /// <summary>endpoint(name, env): the port comes from PILOTO_&lt;NAME&gt;_PORT in the given environment; throws for an unknown service.</summary>
    internal static string Endpoint(string service,IReadOnlyDictionary<string,string?> env){
        if(!Ports.ContainsKey(service))throw new ArgumentException("Unknown local service.");
        return Endpoint(service,env.GetValueOrDefault(Providers.EnvPrefix+service.ToUpperInvariant()+"_PORT") is {Length:>0} port?port
            :Ports[service].ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
    /// <summary>A LocalServices whose requests go through the injected request function (ChatRequest).</summary>
    internal static LocalServices With(ChatRequest request)=>
        new((message,ct)=>request(message.RequestUri!.AbsoluteUri,message.Method,null,message.Content,"error",ct));
    /// <summary>
    /// The service's base URL (http://127.0.0.1:port); without <c>port</c>, reads PILOTO_&lt;NAME&gt;_PORT from the environment (or from the
    /// isolated environment) and falls back to the default port. Throws ArgumentException for an unknown service or an invalid port.
    /// </summary>
    internal static string Endpoint(string service,string? port=null){
        if(!Ports.TryGetValue(service,out var fallback))throw new ArgumentException("Unknown local service.");
        // Isolated launches read no real environment (Providers.IsolatedEnv).
        var variable=Providers.EnvPrefix+service.ToUpperInvariant()+"_PORT";
        port??=Providers.IsolatedEnv is { } isolated?isolated.GetValueOrDefault(variable):Providers.ReadEnvironment(variable);
        if(string.IsNullOrEmpty(port))port=fallback.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if(!Regex.IsMatch(port,@"\A[1-9][0-9]{0,4}\z")
            ||int.Parse(port,System.Globalization.CultureInfo.InvariantCulture)>65535)throw new ArgumentException("Invalid local port for "
            +service+".");
        return "http://127.0.0.1:"+port;
    }
    /// <summary>Whether <c>name</c> is a valid local model name (Ollama format) and not a cloud model.</summary>
    internal static bool Model(string? name)=>name!=null&&Regex.IsMatch(name,@"\A[a-zA-Z_0-9][a-zA-Z_0-9.:/-]{0,159}\z")
        &&!Regex.IsMatch(name,@"(?:^|[-:/.])cloud(?:$|[:/.-])",RegexOptions.IgnoreCase);
    /// <summary>
    /// Whether <c>id</c> is a valid Studio model id: /^[\p{L}\p{N}][\p{L}\p{N} ._+:()/-]{0,159}$/u counts code points,
    /// so letters outside the BMP count once.
    /// </summary>
    internal static bool StudioId(string? id){
        if(id==null)return false;
        var runes=id.EnumerateRunes().ToArray();
        // \p{L} and \p{N} of the reference's Unicode 17.
        static bool Alnum(Rune r)=>Unicode17.IsLetter(r.Value)||Unicode17.IsNumber(r.Value);
        return runes.Length is >=1 and <=160&&Alnum(runes[0])
            &&runes.Skip(1).All(r=>Alnum(r)||r.Value<128&&" ._+:()/-".Contains((char)r.Value));
    }
    /// <summary>The string value of a JSON node, or null if it is not a string.</summary>
    internal static string? Text(JsonNode? node)=>node is JsonValue v&&v.TryGetValue<string>(out var s)?s:null;
    /// <summary>The JavaScript truthiness of a JSON value.</summary>
    internal static bool Truthy(JsonNode? n)=>n switch{
        null=>false,
        JsonValue v when v.TryGetValue<bool>(out var b)=>b,
        JsonValue v when v.TryGetValue<string>(out var s)=>s.Length>0,
        JsonValue v when v.TryGetValue<double>(out var d)=>d!=0&&!double.IsNaN(d),
        _=>true};
    static bool Remote(JsonNode? item)=>item is JsonObject o&&(Truthy(o["remote_host"])||Truthy(o["remote_model"]));
    // Get: 3 s, no redirects; a non-2xx status fails with the service name.
    async Task<JsonNode?> Get(string service,string path,CancellationToken token,object? data=null){
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);limit.CancelAfter(TimeSpan.FromSeconds(3));
        using var request=new HttpRequestMessage(data==null?HttpMethod.Get:HttpMethod.Post,Endpoint(service)+path);
        if(data!=null)
        {
            request.Content=new StringContent(Js.Stringify(data),Encoding.UTF8);
            request.Content.Headers.ContentType=new MediaTypeHeaderValue("application/json");
        }
        using var response=await Send(request,limit.Token);
        if(!response.IsSuccessStatusCode)throw new InvalidDataException(service+" returned "+(int)response.StatusCode);
        return Js.Parse(await Js.Utf8(response.Content,limit.Token));
    }
    /// <summary>The id of the model loaded in MonstarX Studio; throws with guidance for the user if there is none with vision.</summary>
    public async Task<string> StudioModel(CancellationToken ct){
        var fail="Load a vision model in MonstarX Studio and check its local API on "+Endpoint("studio")+".";
        JsonNode? data;
        try
        {
            data=await Get("studio","/v1/models",ct);
        }
        catch(Exception)when(!ct.IsCancellationRequested){throw new InvalidDataException(fail);}
        var entry=(data as JsonObject)?["data"] is JsonArray{Count:>0} rows?rows[0]:null;
        var studio=entry as JsonObject;
        if(Text(studio?["owned_by"])!="monstarx-studio"||!StudioId(Text(studio?["id"])))throw new InvalidDataException(fail);
        if(studio!["capabilities"] is JsonObject caps&&caps["vision"] is JsonValue v&&v.TryGetValue<bool>(out var vision)&&!vision)
            throw new InvalidDataException("This Studio model can’t see the screen. For Qwen4, choose 10 GB Memory Saver or turn it off.");
        return Text(studio["id"])!;
    }
    /// <summary>Checks that the Ollama model is installed, local (not cloud) and has vision; throws with the message to show.</summary>
    public async Task VerifyOllama(string model,CancellationToken ct){
        if(!Model(model))throw new InvalidDataException("Choose a locally installed Ollama model.");
        JsonNode? info;
        try{info=await Get("ollama","/api/show",ct,new{model});}
        catch(Exception)when(!ct.IsCancellationRequested)
        {
            throw new InvalidDataException("Start Ollama and install "+model+" before sending a screenshot.");
        }
        if(Remote(info))throw new InvalidDataException("Ollama cloud models are disabled in local mode.");
        if((info as JsonObject)?["capabilities"] is not JsonArray caps
            ||!caps.Any(n=>Text(n)=="vision"))throw new InvalidDataException("Choose an installed Ollama model with vision support.");
    }
    /// <summary>
    /// Checks the service's /health (whisper or minicpm; MiniCPM must also be the Studio server, engine "comni");
    /// throws "Start … first" when it is not ready, including when the check was aborted.
    /// </summary>
    public async Task Ready(string service,CancellationToken ct){
        // get(...).catch(() => null): an aborted check also ends in the "Start …" message.
        JsonNode? health=null;
        try{health=await Get(service,"/health",ct);}catch(Exception){}
        var h=health as JsonObject;
        if(Text(h?["status"])!="ok"||service=="minicpm"
            &&Text(h!["engine"])!="comni")
            throw new InvalidDataException("Start "+(service=="minicpm"?"Studio’s loopback-only MiniCPM server":"whisper-server")+" on "
                +Endpoint(service)+" first. See the local setup guide.");
    }
    /// <summary>True if whisper-server answers ready; false otherwise (only the cancellation of <c>ct</c> propagates).</summary>
    internal async Task<bool> WhisperReady(CancellationToken ct){
        try{await Ready("whisper",ct);return true;}catch(Exception)when(!ct.IsCancellationRequested){return false;}
    }
    /// <summary>The result of Discover: models found, error message ("" if none) and whether local voice is available.</summary>
    internal record Discovery(string[] Models,string Error,bool Speech);
    /// <summary>
    /// Lists the models of a local provider (studio, ollama or minicpm) for Settings, and checks whisper-server
    /// when <c>checkVoice</c>. Errors become the <c>Discovery.Error</c> message instead of an exception.
    /// </summary>
    public async Task<Discovery> Discover(string service,CancellationToken ct,bool checkVoice=true){
        if(service is not ("studio" or "ollama" or "minicpm"))throw new ArgumentException("Unknown local provider.");
        var speech=service!="minicpm"&&checkVoice?WhisperReady(ct):Task.FromResult(false);
        string[] names=[];string error="";
        try{
            if(service=="studio")names=[await StudioModel(ct)];
            else if(service=="ollama"){
                var list=await Get("ollama","/api/tags",ct);
                var models=(list as JsonObject)?["models"] as JsonArray??[];
                names=models.Where(m=>m is JsonObject&&Model(Text(m["name"]))&&!Remote(m)).Select(m=>Text(m!["name"])!).ToArray();
                if(names.Length==0)error="Install a local vision model in Ollama.";
            }
            else await Ready("minicpm",ct);
        }catch(Exception ex)when(!ct.IsCancellationRequested){error=service=="ollama"?"Start Ollama to list installed models.":ex.Message;}
        return new(names,error,service=="minicpm"?error=="":await speech);
    }
    /// <summary>
    /// Suggests a verified Ollama model (preferring PreferredVision), the Studio
    /// model and whether local voice exists; empty strings when there are none.
    /// </summary>
    internal async Task<(string Ollama,string Studio,bool Speech)> Suggest(CancellationToken ct){
        var ollama=Discover("ollama",ct,false);var studio=Discover("studio",ct,false);var voice=WhisperReady(ct);
        // Promise.all: every discovery finishes before any model metadata is read.
        await Task.WhenAll(ollama,studio,voice);
        var all=(await ollama).Models;
        var top=PreferredVision.Where(all.Contains).Concat(all).Distinct().Take(4).ToArray();
        var checkedNames=await Task.WhenAll(top.Select(async id=>{
            try{await VerifyOllama(id,ct);return id;}catch(Exception)when(!ct.IsCancellationRequested){return "";}
        }));
        return (checkedNames.FirstOrDefault(x=>x!="")??"",(await studio).Models.FirstOrDefault()??"",await voice);
    }
    static readonly Dictionary<string,string> Hints=new(){
        ["ar"]="الحاسوب، الآلة الحاسبة، المتصفح، البريد، الإعدادات، التقويم.",
        ["hi"]="डेस्कटॉप, कैलकुलेटर, ब्राउज़र, ईमेल, सेटिंग्स, कैलेंडर।",
        ["ja"]="デスクトップ、電卓、ブラウザ、メール、設定、カレンダー。",
        ["ko"]="데스크톱, 계산기, 브라우저, 메일, 설정, 달력."
    };
    /// <summary>
    /// Transcribes a WAV with whisper-server (/inference, 30 s limit) in the given language and returns the text cleaned by
    /// <c>Cleaned</c>. Throws with the message to show when the language has no model or the server fails.
    /// </summary>
    internal async Task<string> Transcribe(byte[] wav,string language,CancellationToken ct){
        var code=Languages.Token(language)??throw new InvalidDataException(
            "Whisper has no speech model for this language. Type a command or choose another connection.");
        using var form=new MultipartFormDataContent();
        // FormData as undici encodes it: quoted names, a typed file part and untyped text fields.
        var file=new ByteArrayContent(wav);
        file.Headers.ContentType=new MediaTypeHeaderValue("audio/wav");
        file.Headers.ContentDisposition=new ContentDispositionHeaderValue("form-data"){Name="\"file\"",FileName="\"command.wav\""};
        form.Add(file);
        void Field(string name,string value){
            var part=new ByteArrayContent(Encoding.UTF8.GetBytes(value));
            part.Headers.ContentDisposition=new ContentDispositionHeaderValue("form-data"){Name="\""+name+"\""};
            form.Add(part);
        }
        Field("response_format","json");Field("temperature","0");Field("language",code);Field("translate","false");
        Hints.TryGetValue(code,out var hint);
        if(hint!=null)Field("prompt",hint);
        // AbortSignal.any([signal, timeout(30000)]): stays linked to the caller's signal after the reply.
        var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);limit.CancelAfter(TimeSpan.FromSeconds(30));
        using var request=new HttpRequestMessage(HttpMethod.Post,Endpoint("whisper")+"/inference"){Content=form};
        HttpResponseMessage res;
        try{res=await Send(request,limit.Token);}
        catch(HttpRequestException e)when(e.Message=="fetch failed"
            ||send==null){throw new InvalidDataException("Local Whisper disconnected. Restart whisper-server and try again.");}
        catch(OperationCanceledException)when(!ct.IsCancellationRequested)
        {
            throw new TimeoutException("The operation was aborted due to timeout");
        }
        using(res){
            if(!res.IsSuccessStatusCode)throw new InvalidDataException("Local speech recognition failed. Check whisper-server.");
            JsonNode? data;
            try{data=Js.Parse(await Js.Utf8(res.Content,limit.Token));}
            catch(Exception)when(!ct.IsCancellationRequested)
            {
                throw new InvalidDataException("Local speech recognition failed. Check whisper-server.");
            }
            var text=Text((data as JsonObject)?["text"])??throw new InvalidDataException("Missing local transcript.");
            return Cleaned(text,hint);
        }
    }
    /// <summary>
    /// The text cleanup after recognition: removes the final punctuation, the echo of the vocabulary hint and the
    /// usual Whisper noise ("Thank you.", "[Music]", "(silence)", "♪…"). Shared with the built-in Whisper.
    /// </summary>
    internal static string Cleaned(string text,string? hint=null){
        var trimmed=Js.Trim(Regex.Replace(Js.Trim(text),@"[.!?。]+\z",""));
        if(hint!=null&&Regex.Replace(hint,@"[.。]+\z","")==trimmed)return "";
        return Regex.IsMatch(trimmed,
            @"\A(?:\[[^\r\n  ]*\]|\([^\r\n  ]*\)|♪[^\r\n  ]*" +
            @"|you|thank you|thanks for watching)\z",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)?"":trimmed;
    }
}
