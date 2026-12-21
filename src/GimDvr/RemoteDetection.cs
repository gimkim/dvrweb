using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace GimDvr;

public sealed class RemoteDetection:IDisposable
{
    readonly HttpClient client;
    readonly Action<string,object> events;
    int available=-1;
    long failedAt;
    public sealed record Check(bool Ready, DateTimeOffset At, string? Error);
    volatile Check? lastCheck;
    public Check? LastCheck => lastCheck;
    public int Capacity { get; private set; }=4;
    public int AnalysisRevision { get; private set; }=1;
    long successTicks;
    public DateTimeOffset? LastSuccess => Interlocked.Read(ref successTicks) is >0 and var ticks
        ? new DateTimeOffset(ticks,TimeSpan.Zero) : null;
    public bool ShouldRefresh => Available && lastCheck is { } check &&
        DateTimeOffset.UtcNow - check.At >= TimeSpan.FromSeconds(30);

    static string Describe(Exception error) => error switch
    {
        HttpRequestException { StatusCode: { } code } => (int)code switch
        {
            401 or 403 => $"HTTP {(int)code} · ตรวจสอบ API Key และสิทธิ์เข้าใช้",
            404 => "HTTP 404 · ไม่พบปลายทาง ตรวจสอบ URL",
            503 => "HTTP 503 · บริการยังไม่พร้อม",
            >= 300 and < 400 => $"HTTP {(int)code} · ใช้ URL ปลายทางโดยตรง",
            _ => $"HTTP {(int)code}"
        },
        HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } => "ค้นหาชื่อเครื่องไม่สำเร็จ (DNS)",
        HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } => "เชื่อมต่อ TLS ไม่สำเร็จ ตรวจสอบชื่อเครื่องและใบรับรอง",
        HttpRequestException { InnerException: System.Net.Sockets.SocketException socket } => $"เชื่อมต่อไม่ได้ ({socket.SocketErrorCode})",
        OperationCanceledException => "หมดเวลารอการตอบกลับ",
        JsonException => "รูปแบบคำตอบไม่ถูกต้อง ตรวจสอบ URL ของ MotionService",
        InvalidDataException => "ผลตรวจจาก MotionService ไม่ครบ",
        _ => $"ติดต่อบริการไม่สำเร็จ ({error.GetType().Name})"
    };
    public bool Due(int seconds)=>!Available && (Volatile.Read(ref available)<0 ||
        System.Diagnostics.Stopwatch.GetElapsedTime(Interlocked.Read(ref failedAt)).TotalSeconds>=seconds);
    public bool Available=>Volatile.Read(ref available)==1;
    static readonly JsonSerializerOptions Json=new(){PropertyNameCaseInsensitive=true};
    public RemoteDetection(string url,string key,string? pin,Action<string,object> events,HttpMessageHandler? handler=null)
    {
        this.events=events;
        var uri=new Uri(url.TrimEnd('/')+"/");
        if(uri.Scheme!="https"||!string.IsNullOrEmpty(uri.UserInfo))throw new ArgumentException("Remote detection requires HTTPS");
        handler??=new HttpClientHandler{AllowAutoRedirect=false,ServerCertificateCustomValidationCallback=(_,cert,_,errors)=>TrustedCertificate(cert,errors,pin)};
        client=new(handler){BaseAddress=uri,Timeout=Timeout.InfiniteTimeSpan,MaxResponseContentBufferSize=65536};
        client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",key);
    }
    public static bool TrustedCertificate(X509Certificate2? cert,SslPolicyErrors errors,string? pin)
    {
        if(string.IsNullOrWhiteSpace(pin))return errors==SslPolicyErrors.None;
        return cert is not null&&DateTime.UtcNow>=cert.NotBefore.ToUniversalTime()&&DateTime.UtcNow<cert.NotAfter.ToUniversalTime()
            &&string.Equals(Convert.ToHexString(SHA256.HashData(cert.RawData)),pin,StringComparison.OrdinalIgnoreCase);
    }
    void Set(bool next,string reason,string? error=null)
    {
        lastCheck=new(next,DateTimeOffset.UtcNow,error);
        if(!next)Interlocked.Exchange(ref failedAt,System.Diagnostics.Stopwatch.GetTimestamp());
        if(Interlocked.Exchange(ref available,next?1:0)!=(next?1:0))events("remote_status",new{available=next,reason});
    }
    public async Task Probe(CancellationToken ct)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            using var response=await client.GetAsync("health",timeout.Token);
            response.EnsureSuccessStatusCode();
            var health=await response.Content.ReadFromJsonAsync<RemoteHealth>(timeout.Token);
            if(health is not {Protocol:1}) Set(false,"protocol","บริการตอบกลับด้วย protocol ที่ไม่รองรับ");
            else if(!health.Ready) Set(false,"not_ready","เครื่องประมวลผลยังไม่พร้อม");
            else
            {
                Capacity=Math.Clamp(health.Capacity,1,DetectionSettings.MaxRemoteWorkers);
                AnalysisRevision=health.AnalysisRevision;
                Set(true,"ready");
            }
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception e){Set(false,"probe_failed","ตรวจการเชื่อมต่อ · "+Describe(e));}
    }
    public async Task<DetectionResult?> Analyze(Recording recording,CancellationToken ct,bool remoteOnly=false)
    {
        if(!Available)return null;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(120));
        try
        {
            await using var stream=new FileStream(recording.Path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);
            if(stream.Length>256L*1024*1024||recording.Duration is <=0 or >180)return null;
            using var body=new StreamContent(stream);body.Headers.ContentType=new("application/octet-stream");
            using var response=await client.PostAsync("analyze?duration="+recording.Duration.ToString("R",CultureInfo.InvariantCulture),body,timeout.Token);
            response.EnsureSuccessStatusCode();
            var result=await response.Content.ReadFromJsonAsync<DetectionResult>(Json,timeout.Token);
            if(result is not {State:"complete",Motion:not null,Human:not null} ||
                result.Frames<Math.Max(2,(int)(recording.Duration*2)-1) ||
                result.HumanSamples<2 || !double.IsFinite(result.Confidence))
            {
                // The catalog retries partial clips separately. Keep other remote jobs flowing.
                if(remoteOnly && result?.State is "partial" or "complete")
                    return new DetectionResult("partial",Frames:result.Frames,HumanSamples:result.HumanSamples,
                        Error:result.Error is "decode_incomplete" or "insufficient_samples" ? result.Error : "remote_incomplete",Version:"remote");
                if(remoteOnly && result?.State=="error")
                    return new DetectionResult("error",Error:"remote_clip_error",Version:"remote");
                throw new InvalidDataException("Incomplete remote result");
            }
            Interlocked.Exchange(ref successTicks,DateTimeOffset.UtcNow.Ticks);
            events("remote_complete",new{recordingId=recording.Id,result.Device,result.Decoder});
            return result;
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(FileNotFoundException){return new DetectionResult("error",Error:"file_unavailable");}
        catch(DirectoryNotFoundException){return new DetectionResult("error",Error:"file_unavailable");}
        catch(Exception e){Set(false,"request_failed","วิเคราะห์คลิป · "+Describe(e));events("remote_fallback",new{recordingId=recording.Id,errorType=e.GetType().Name});return null;}
    }
    public void Dispose()=>client.Dispose();
    sealed record RemoteHealth(bool Ready,int Protocol,int Capacity=4,int AnalysisRevision=1);
}
