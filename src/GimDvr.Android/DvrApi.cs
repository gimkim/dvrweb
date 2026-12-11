using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace GimDvr.AndroidApp;

public sealed partial class DvrApi:IDisposable
{
    public static Uri BaseUri=>NativeApiRules.Server;
    readonly CookieContainer cookies=new();
    readonly HttpClient client;
    readonly INativeSessionStore vault;
    readonly object sessionGate=new();
    string? persisted;
    int authEpoch;
    static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    public UserInfo? User{get;private set;}
    public event Action? SessionExpired;
    public DvrApi(INativeSessionStore sessionStore,HttpMessageHandler? handler=null)
    {
        vault=sessionStore;
        var saved=vault.Read();
        if(!string.IsNullOrEmpty(saved))try{cookies.Add(BaseUri,new Cookie("GimDvr.Session",saved,"/gimdvr",BaseUri.Host){Secure=true,HttpOnly=true});persisted=saved;}catch{vault.Clear();}
        client=new(handler??new HttpClientHandler{UseCookies=false,AllowAutoRedirect=false}){Timeout=Timeout.InfiniteTimeSpan};
        client.DefaultRequestHeaders.TryAddWithoutValidation("Origin",BaseUri.GetLeftPart(UriPartial.Authority));
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-DVR-Request","1");
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GimDvrNative/2.1.0");
    }
    public Uri Url(string path)=>NativeApiRules.ApiUrl(path);
    public IReadOnlyDictionary<string,string> MediaHeaders=>new Dictionary<string,string>{{"Cookie",cookies.GetCookieHeader(BaseUri)},{"Origin",BaseUri.GetLeftPart(UriPartial.Authority)},{"User-Agent","GimDvrNative/2.1.0"}};
    int Epoch{get{lock(sessionGate)return authEpoch;}}
    int AttachCookie(HttpRequestMessage request){lock(sessionGate){var value=cookies.GetCookieHeader(request.RequestUri!);if(!string.IsNullOrEmpty(value))request.Headers.TryAddWithoutValidation("Cookie",value);return authEpoch;}}
    void ReceiveCookies(HttpResponseMessage response,int epoch)
    {
        lock(sessionGate){if(epoch!=authEpoch)return;if(response.Headers.TryGetValues("Set-Cookie",out var headers))foreach(var header in headers)try{cookies.SetCookies(BaseUri,header);}catch(CookieException){}Persist();}
    }
    void Unauthorized(HttpStatusCode status,int epoch){if(status!=HttpStatusCode.Unauthorized)return;lock(sessionGate){if(epoch!=authEpoch)return;Clear();}SessionExpired?.Invoke();}
    void Persist()
    {
        lock(sessionGate)
        {
            var ticket=cookies.GetCookies(BaseUri).Cast<Cookie>().FirstOrDefault(c=>c.Name=="GimDvr.Session"&&!c.Expired)?.Value;
            if(ticket==persisted)return;
            if(string.IsNullOrEmpty(ticket))vault.Clear();else vault.Write(ticket);
            persisted=ticket;
        }
    }
    public async Task<UserInfo?> Restore(CancellationToken ct=default)
    {
        if(string.IsNullOrEmpty(cookies.GetCookieHeader(BaseUri)))return null;
        var epoch=Epoch;
        try{var json=await Get("me",ct);if(epoch!=Epoch)return User;await Post("session/remember",null,ct);lock(sessionGate){if(epoch!=authEpoch)return User;return User=ParseUser(json);}}catch(ApiException e)when(e.StatusCode==HttpStatusCode.Unauthorized){return null;}
    }
    public async Task<UserInfo> Login(string username,string password,CancellationToken ct=default)
    {
        Clear();var epoch=Epoch;
        await Post("login",new{username,password,rememberDevice=true},ct);var json=await Get("me",ct);lock(sessionGate){if(epoch!=authEpoch)throw new OperationCanceledException("Account changed");return User=ParseUser(json);}
    }
    static UserInfo ParseUser(JsonElement json)=>new(){Id=json.Text("id"),Username=json.Text("username"),Role=json.Text("role","viewer")};
    public async Task Logout(CancellationToken ct=default){var epoch=Epoch;try{await Post("logout",null,ct);}finally{lock(sessionGate){if(epoch==authEpoch)Clear();}}}
    void Clear(){lock(sessionGate){authEpoch++;foreach(Cookie cookie in cookies.GetCookies(BaseUri))cookie.Expired=true;vault.Clear();persisted=null;User=null;}}
    public async Task<List<CameraInfo>> Cameras(CancellationToken ct=default)
    {
        var value=await Get("cameras",ct);return JsonSerializer.Deserialize<List<CameraInfo>>(value,Json)??[];
    }
    public Task<JsonElement> Get(string path,CancellationToken ct=default)=>Send(HttpMethod.Get,path,null,ct);
    public Task<JsonElement> Post(string path,object? value=null,CancellationToken ct=default)=>Send(HttpMethod.Post,path,value,ct);
    public Task<JsonElement> Put(string path,object? value=null,CancellationToken ct=default)=>Send(HttpMethod.Put,path,value,ct);
    public Task<JsonElement> Delete(string path,CancellationToken ct=default)=>Send(HttpMethod.Delete,path,null,ct);
    async Task<JsonElement> Send(HttpMethod method,string path,object? value,CancellationToken ct)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(path.EndsWith("/talk-sessions",StringComparison.Ordinal)?TimeSpan.FromSeconds(40):TimeSpan.FromSeconds(30));
        using var request=new HttpRequestMessage(method,Url(path));
        if(value is not null){request.Content=new StringContent(JsonSerializer.Serialize(value,Json),Encoding.UTF8,"application/json");}
        var epoch=AttachCookie(request);using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,deadline.Token);ReceiveCookies(response,epoch);
        if(!response.IsSuccessStatusCode)Unauthorized(response.StatusCode,epoch);
        var bytes=await ReadBounded(response.Content,4*1024*1024,deadline.Token);
        if(!response.IsSuccessStatusCode)throw Error(response.StatusCode,bytes);
        if(bytes.Length==0)return JsonSerializer.SerializeToElement(new{});
        var mime=response.Content.Headers.ContentType?.MediaType;
        if(mime is null||!(mime.Equals("application/json",StringComparison.OrdinalIgnoreCase)||mime.EndsWith("+json",StringComparison.OrdinalIgnoreCase)))throw new IOException("เซิร์ฟเวอร์ตอบรูปแบบข้อมูลไม่ถูกต้อง");
        try{using var document=JsonDocument.Parse(bytes);return document.RootElement.Clone();}catch(JsonException){throw new IOException("เซิร์ฟเวอร์ตอบข้อมูลไม่ถูกต้อง");}
    }
    public async Task UploadAudio(string session,ulong sequence,byte[] pcm,CancellationToken ct)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(5));
        using var request=new HttpRequestMessage(HttpMethod.Put,Url("talk-sessions/"+Uri.EscapeDataString(session)));
        request.Headers.TryAddWithoutValidation("X-DVR-Sequence",sequence.ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Content=new ByteArrayContent(pcm);request.Content.Headers.ContentType=new MediaTypeHeaderValue("application/octet-stream");
        var epoch=AttachCookie(request);using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,deadline.Token);ReceiveCookies(response,epoch);
        if(response.StatusCode!=HttpStatusCode.NoContent){Unauthorized(response.StatusCode,epoch);throw Error(response.StatusCode,await ReadBounded(response.Content,16384,deadline.Token));}
    }
    public async Task<HttpResponseMessage> Download(string path,CancellationToken ct=default)
    {
        using var request=new HttpRequestMessage(HttpMethod.Get,Url(path));
        var epoch=AttachCookie(request);var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);ReceiveCookies(response,epoch);
        if(!response.IsSuccessStatusCode){try{Unauthorized(response.StatusCode,epoch);var bytes=await ReadBounded(response.Content,16384,ct);throw Error(response.StatusCode,bytes);}finally{response.Dispose();}}
        return response;
    }
    static ApiException Error(HttpStatusCode status,byte[] bytes)
    {
        string? message=null;try{using var json=JsonDocument.Parse(bytes);message=json.RootElement.Text("error");}catch(JsonException){}
        if(string.IsNullOrWhiteSpace(message))message=status switch{HttpStatusCode.Unauthorized=>"กรุณาเข้าสู่ระบบใหม่",HttpStatusCode.Forbidden=>"ไม่มีสิทธิ์ทำรายการนี้",HttpStatusCode.NotFound=>"ไม่พบข้อมูลหรือหมดอายุแล้ว",_=>"ติดต่อเซิร์ฟเวอร์ไม่สำเร็จ กรุณาลองใหม่"};
        return new(status,message);
    }
    static async Task<byte[]> ReadBounded(HttpContent content,int limit,CancellationToken ct)
    {
        if(content.Headers.ContentLength>limit)throw new IOException("ข้อมูลตอบกลับมีขนาดเกินกำหนด");
        await using var source=await content.ReadAsStreamAsync(ct);using var output=new MemoryStream();var buffer=new byte[8192];
        while(true){var read=await source.ReadAsync(buffer,ct);if(read==0)break;if(output.Length+read>limit)throw new IOException("ข้อมูลตอบกลับมีขนาดเกินกำหนด");output.Write(buffer,0,read);}return output.ToArray();
    }
    public void Dispose()=>client.Dispose();
}
