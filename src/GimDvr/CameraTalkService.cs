using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net.WebSockets;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;

namespace GimDvr;

public sealed record TalkCapability(bool Supported,string? Reason,int SampleRate=8000,string Transport="http");
public interface ICameraTalkTransport:IAsyncDisposable
{
    ValueTask Write(ReadOnlyMemory<byte> pcm,CancellationToken ct);
}
public interface ICameraTalkTransportFactory
{
    bool Available { get; }
    Task<ICameraTalkTransport> Open(Camera camera,CancellationToken ct);
}
public sealed record TalkSessionLimits
{
    public TimeSpan MaximumDuration { get; init; }=TimeSpan.FromMinutes(2);
    public TimeSpan IdleTimeout { get; init; }=TimeSpan.FromSeconds(5);
    public TimeSpan RevalidateInterval { get; init; }=TimeSpan.FromSeconds(1);
    public TimeSpan WriteTimeout { get; init; }=TimeSpan.FromMilliseconds(250);
}

public sealed class CameraTalkService(Store store,ICameraTalkTransportFactory transportFactory,TalkSessionLimits limits,IHostApplicationLifetime lifetime,ILogger<CameraTalkService> log):IAsyncDisposable
{
    public const int SampleRate=8000,FrameBytes=320;
    readonly ConcurrentDictionary<string,byte> active=new();
    readonly ConcurrentDictionary<string,ChunkSession> chunks=new();
    sealed class ChunkSession
    {
        public readonly string Id=Guid.NewGuid().ToString("N"),User,Stamp;
        public readonly Camera Camera;
        public readonly ICameraTalkTransport Transport;
        public readonly CancellationTokenSource Stop;
        public readonly CancellationToken Token;
        public readonly SemaphoreSlim Upload=new(1,1);
        public readonly Stopwatch Clock=Stopwatch.StartNew();
        public readonly TaskCompletionSource Closed=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public long Seen=Environment.TickCount64,Sent;
        public ulong Sequence;
        public int Closing;
        public Task Monitor=Task.CompletedTask;
        public ChunkSession(Camera camera,string user,string stamp,ICameraTalkTransport transport,CancellationToken stopping)
        {Camera=camera;User=user;Stamp=stamp;Transport=transport;Stop=CancellationTokenSource.CreateLinkedTokenSource(stopping);Token=Stop.Token;}
    }
    public TalkCapability Capability(Camera c)=>!c.Enabled?new(false,"กล้องถูกปิดใช้งาน"):
        c.Driver!="vstarcam"||string.IsNullOrWhiteSpace(c.Uid)?new(false,"กล้องนี้ยังไม่รองรับการพูดผ่านเว็บ"):
        c.TalkMode=="disabled"?new(false,"ปิดการพูดสำหรับกล้องนี้ไว้"):
        !transportFactory.Available?new(false,"เซิร์ฟเวอร์ยังไม่พร้อมเปิดช่องเสียงไปที่กล้อง"):new(true,null);
    public static bool SameOrigin(HttpRequest request)=>request.Headers.TryGetValue("Origin",out var origin)&&origin.Count==1&&origin[0]==$"{request.Scheme}://{request.Host}";
    bool StillAllowed(Camera c,ClaimsPrincipal principal)=>StillAllowed(c,principal.FindFirstValue(ClaimTypes.NameIdentifier),principal.FindFirstValue("stamp"));
    bool StillAllowed(Camera c,string? user,string? stamp)
    {
        var u=store.Users().Find(u=>u.Id==user);
        var current=store.Cameras().Find(x=>x.Id==c.Id);
        return u is {Enabled:true}&&u.Role is "admin" or "operator"&&u.Stamp==stamp&&current is {Enabled:true}&&current.Revision==c.Revision&&current.TalkMode!="disabled";
    }
    public async Task Handle(string id,HttpContext context)
    {
        if(!SameOrigin(context.Request)){context.Response.StatusCode=403;return;}
        if(!context.WebSockets.IsWebSocketRequest){context.Response.StatusCode=400;await context.Response.WriteAsJsonAsync(new{error="ต้องเปิดการเชื่อมต่อเสียงผ่าน WebSocket"});return;}
        var camera=store.Camera(id);var capability=Capability(camera);
        if(!capability.Supported){context.Response.StatusCode=422;await context.Response.WriteAsJsonAsync(new{error=capability.Reason});return;}
        if(!active.TryAdd(id,0)){context.Response.StatusCode=409;await context.Response.WriteAsJsonAsync(new{error="มีผู้กำลังพูดกับกล้องนี้อยู่"});return;}
        try
        {
            using var socket=await context.WebSockets.AcceptWebSocketAsync();
            using var stop=CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted,lifetime.ApplicationStopping);
            stop.CancelAfter(limits.MaximumDuration);
            // Receive cancellation aborts ManagedWebSocket. Keep it independent so
            // a failed startup can send its error and close frame before teardown.
            using var reads=new CancellationTokenSource();
            Task<ValueWebSocketReceiveResult>? pending=null;
            Task<ICameraTalkTransport>? opening=null;
            string? endReason=null;
            var validation=Task.Run(async()=>
            {
                try{while(!stop.IsCancellationRequested){await Task.Delay(limits.RevalidateInterval,stop.Token);if(!StillAllowed(camera,context.User)){endReason="สิทธิ์หรือการตั้งค่ากล้องเปลี่ยนแล้ว กรุณาเปิดการพูดใหม่";stop.Cancel();}}}
                catch(OperationCanceledException)when(stop.IsCancellationRequested){}
                catch(Exception ex){log.LogWarning("Cannot revalidate camera talk: {Type}",ex.GetType().Name);endReason="ตรวจสิทธิ์การพูดไม่สำเร็จ กรุณาเปิดใหม่";stop.Cancel();}
            });
            try
            {
                var frame=new byte[FrameBytes];
                // Observe a browser's graceful close while the native connection is opening.
                pending=socket.ReceiveAsync(frame.AsMemory(),reads.Token).AsTask();
                opening=transportFactory.Open(camera,stop.Token);
                if(await Task.WhenAny(opening,pending)==pending)
                {
                    var early=await pending;pending=null;
                    if(early.MessageType==WebSocketMessageType.Close)return;
                    throw new InvalidDataException("ช่องพูดยังไม่พร้อม กรุณาเปิดใหม่");
                }
                await using var transport=await opening;opening=null;
                if(!StillAllowed(camera,context.User))throw new UnauthorizedAccessException();
                await Json(socket,new{ready=true,sampleRate=SampleRate,frameSamples=160,maxSeconds=limits.MaximumDuration.TotalSeconds},stop.Token);
                var clock=Stopwatch.StartNew();long sent=0;
                while(socket.State==WebSocketState.Open&&!stop.IsCancellationRequested)
                {
                    var offset=0;
                    using(var idle=CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
                    {
                        idle.CancelAfter(limits.IdleTimeout);
                        while(true)
                        {
                            pending??=socket.ReceiveAsync(frame.AsMemory(offset),reads.Token).AsTask();
                            var part=await pending.WaitAsync(idle.Token);pending=null;
                            if(part.MessageType==WebSocketMessageType.Close)return;
                            if(part.MessageType!=WebSocketMessageType.Binary)throw new InvalidDataException("รูปแบบเสียงไม่ถูกต้อง");
                            offset+=part.Count;
                            if(part.EndOfMessage)break;
                            if(offset==FrameBytes)throw new InvalidDataException("แพ็กเก็ตเสียงมีขนาดเกินกำหนด");
                        }
                    }
                    if(offset!=FrameBytes)throw new InvalidDataException("ขนาดแพ็กเก็ตเสียงไม่ถูกต้อง");
                    sent+=offset;
                    if(sent>3200+clock.Elapsed.TotalSeconds*SampleRate*2)throw new InvalidDataException("เสียงส่งเร็วเกินกำหนด กรุณาเริ่มพูดใหม่");
                    using var write=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);write.CancelAfter(limits.WriteTimeout);
                    await transport.Write(frame,write.Token);
                }
            }
            catch(OperationCanceledException)when(!context.RequestAborted.IsCancellationRequested&&!lifetime.ApplicationStopping.IsCancellationRequested)
            {endReason??="สิ้นสุดการพูด กรุณากดเริ่มใหม่หากต้องการพูดต่อ";}
            catch(UnauthorizedAccessException){endReason="ไม่มีสิทธิ์พูดกับกล้องนี้แล้ว";}
            catch(InvalidDataException ex){endReason=ex.Message;}
            catch(Exception ex)when(ex is IOException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception)
            {log.LogWarning("Camera talk failed for {Camera}: {Type}",id,ex.GetType().Name);endReason="เปิดช่องเสียงไปที่กล้องไม่สำเร็จ กรุณาลองใหม่";}
            catch(WebSocketException){}
            catch(OperationCanceledException)when(context.RequestAborted.IsCancellationRequested||lifetime.ApplicationStopping.IsCancellationRequested){}
            finally
            {
                stop.Cancel();
                if(opening is not null)try{await using var unused=await opening;}catch(Exception ex)when(ex is OperationCanceledException or IOException or InvalidOperationException or WebSocketException){}
                await validation;
                using var closing=new CancellationTokenSource(TimeSpan.FromSeconds(1));
                try
                {
                    if(socket.State==WebSocketState.Open&&endReason is not null)await Json(socket,new{error=endReason},closing.Token);
                    if(socket.State is WebSocketState.Open or WebSocketState.CloseReceived)await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,"talk ended",closing.Token);
                    if(pending is not null)await pending.WaitAsync(closing.Token);
                }
                catch(Exception ex)when(ex is WebSocketException or OperationCanceledException){}
                finally
                {
                    reads.Cancel();
                    if(pending is not null)try{await pending;}catch(Exception ex)when(ex is WebSocketException or OperationCanceledException){}
                }
            }
        }
        finally{active.TryRemove(id,out _);}
    }
    static Task Json(WebSocket socket,object value,CancellationToken ct)=>socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(value),WebSocketMessageType.Text,true,ct);

    static async Task<bool> HttpRequestAllowed(HttpContext context)
    {
        if(!SameOrigin(context.Request)){await HttpError(context,403,"ต้นทางคำขอไม่ถูกต้อง");return false;}
        if(!context.Request.Headers.TryGetValue("X-DVR-Request",out var marker)||marker.Count!=1||marker[0]!="1")
        {await HttpError(context,400,"Missing request header");return false;}
        return true;
    }
    static async Task HttpError(HttpContext context,int status,string error)
    {
        if(context.Response.HasStarted||context.RequestAborted.IsCancellationRequested)return;
        context.Response.StatusCode=status;await context.Response.WriteAsJsonAsync(new{error},context.RequestAborted);
    }
    ChunkSession? Owned(string id,ClaimsPrincipal user)=>Guid.TryParseExact(id,"N",out _)&&chunks.TryGetValue(id,out var session)&&Volatile.Read(ref session.Closing)==0&&
        session.User==user.FindFirstValue(ClaimTypes.NameIdentifier)&&session.Stamp==user.FindFirstValue("stamp")?session:null;

    // HTTP chunks work through IIS without its optional WebSocket OS component.
    // The camera lock is shared with the WebSocket path above.
    public async Task CreateSession(string id,HttpContext context)
    {
        if(!await HttpRequestAllowed(context))return;
        Camera camera;
        try{camera=store.Camera(id);}catch(KeyNotFoundException){await HttpError(context,404,"ไม่พบกล้อง");return;}
        var capability=Capability(camera);
        if(!capability.Supported){await HttpError(context,422,capability.Reason!);return;}
        if(!active.TryAdd(id,0)){await HttpError(context,409,"มีผู้กำลังพูดกับกล้องนี้อยู่");return;}
        using var startup=CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted,lifetime.ApplicationStopping);
        startup.CancelAfter(limits.MaximumDuration);
        var validation=Task.Run(async()=>
        {
            try{while(!startup.IsCancellationRequested){await Task.Delay(limits.RevalidateInterval,startup.Token);if(!StillAllowed(camera,context.User))startup.Cancel();}}
            catch(OperationCanceledException)when(startup.IsCancellationRequested){}
            catch(Exception ex){log.LogWarning("Cannot revalidate opening talk: {Type}",ex.GetType().Name);startup.Cancel();}
        });
        Task<ICameraTalkTransport>? opening=null;ICameraTalkTransport? transport=null;ChunkSession? session=null;bool published=false;
        try
        {
            opening=transportFactory.Open(camera,startup.Token);
            transport=await opening.WaitAsync(startup.Token);opening=null;
            startup.Token.ThrowIfCancellationRequested();
            if(!StillAllowed(camera,context.User))throw new UnauthorizedAccessException();
            // This token deliberately does not include the completed creation request.
            session=new(camera,context.User.FindFirstValue(ClaimTypes.NameIdentifier)!,context.User.FindFirstValue("stamp")!,transport,lifetime.ApplicationStopping);transport=null;
            session.Stop.CancelAfter(limits.MaximumDuration);
            if(!chunks.TryAdd(session.Id,session))throw new IOException("Cannot allocate talk session");
            session.Monitor=MonitorSession(session);
            await context.Response.WriteAsJsonAsync(new{session=session.Id,ready=true,sampleRate=SampleRate,frameSamples=160,maxSeconds=limits.MaximumDuration.TotalSeconds},context.RequestAborted);
            await context.Response.Body.FlushAsync(context.RequestAborted);
            published=true;
        }
        catch(OperationCanceledException)when(context.RequestAborted.IsCancellationRequested||lifetime.ApplicationStopping.IsCancellationRequested){}
        catch(OperationCanceledException){await HttpError(context,503,"เปิดช่องเสียงไม่สำเร็จ กรุณาลองใหม่");}
        catch(UnauthorizedAccessException){await HttpError(context,403,"ไม่มีสิทธิ์พูดกับกล้องนี้แล้ว");}
        catch(Exception ex)when(ex is IOException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception or NotSupportedException)
        {log.LogWarning("HTTP talk startup failed for {Camera}: {Type}",id,ex.GetType().Name);await HttpError(context,503,"เปิดช่องเสียงไปที่กล้องไม่สำเร็จ กรุณาลองใหม่");}
        finally
        {
            startup.Cancel();await validation;
            if(!published)
            {
                if(session is not null)await CloseSession(session);
                else
                {
                    // Keep ownership until a late Open result has been reclaimed.
                    bool delegated=false;
                    if(opening is not null)try{transport=await opening.WaitAsync(TimeSpan.FromSeconds(3));}
                    catch(TimeoutException){_ = ReclaimLateOpening(opening,id);delegated=true;}
                    catch(Exception ex){log.LogWarning("Opening talk cleanup: {Type}",ex.GetType().Name);}
                    if(transport is not null)await DisposeTransport(transport);
                    if(!delegated)active.TryRemove(id,out _);
                }
            }
        }
    }
    async Task ReclaimLateOpening(Task<ICameraTalkTransport> opening,string camera)
    {
        try{await DisposeTransport(await opening);}catch(Exception ex){log.LogWarning("Late talk cleanup: {Type}",ex.GetType().Name);}
        finally{active.TryRemove(camera,out _);}
    }
    async Task MonitorSession(ChunkSession session)
    {
        try
        {
            while(!session.Stop.IsCancellationRequested)
            {
                if(Environment.TickCount64-Interlocked.Read(ref session.Seen)>=limits.IdleTimeout.TotalMilliseconds||!StillAllowed(session.Camera,session.User,session.Stamp))break;
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(10,Math.Min(limits.RevalidateInterval.TotalMilliseconds,limits.IdleTimeout.TotalMilliseconds/2))),session.Token);
            }
        }
        catch(OperationCanceledException)when(session.Stop.IsCancellationRequested){}
        catch(Exception ex){log.LogWarning("HTTP talk monitor failed: {Type}",ex.GetType().Name);}
        finally{await CloseSession(session);}
    }
    async Task DisposeTransport(ICameraTalkTransport transport,CancellationToken deadline=default)
    {
        try{var disposing=transport.DisposeAsync().AsTask();if(deadline.CanBeCanceled)await disposing.WaitAsync(deadline);else await disposing.WaitAsync(TimeSpan.FromSeconds(5));}
        catch(Exception ex){log.LogWarning("Talk disposal failed: {Type}",ex.GetType().Name);}
    }
    async Task CloseSession(ChunkSession session)
    {
        if(Interlocked.CompareExchange(ref session.Closing,1,0)!=0){await session.Closed.Task;return;}
        chunks.TryRemove(session.Id,out _);session.Stop.Cancel();bool entered=false;
        try
        {
            using var cleanup=new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try{await session.Upload.WaitAsync(cleanup.Token);entered=true;}catch(OperationCanceledException){}
            await DisposeTransport(session.Transport,cleanup.Token);
        }
        finally
        {
            if(entered)session.Upload.Release();active.TryRemove(session.Camera.Id,out _);
            session.Stop.Dispose();
            session.Closed.TrySetResult();
        }
    }
    public async Task UploadSession(string id,HttpContext context)
    {
        if(!await HttpRequestAllowed(context))return;
        var session=Owned(id,context.User);if(session is null){await HttpError(context,404,"ไม่พบช่องพูดหรือหมดอายุแล้ว");return;}
        if(!await session.Upload.WaitAsync(0,context.RequestAborted)){await HttpError(context,409,"กำลังส่งเสียงชุดก่อนหน้า");return;}
        bool close=false;
        try
        {
            if(session.Stop.IsCancellationRequested||!StillAllowed(session.Camera,context.User)){close=true;await HttpError(context,403,"ไม่มีสิทธิ์พูดกับกล้องนี้แล้ว");return;}
            if(!context.Request.Headers.TryGetValue("X-DVR-Sequence",out var sequence)||sequence.Count!=1||!ulong.TryParse(sequence[0],NumberStyles.None,CultureInfo.InvariantCulture,out var value)||value!=session.Sequence)
            {close=true;await HttpError(context,409,"ลำดับเสียงไม่ตรงกัน กรุณาเริ่มพูดใหม่");return;}
            if(!string.Equals(context.Request.ContentType?.Split(';',2)[0].Trim(),"application/octet-stream",StringComparison.OrdinalIgnoreCase))
            {close=true;await HttpError(context,415,"รูปแบบเสียงไม่ถูกต้อง");return;}
            var length=context.Request.ContentLength;
            if(length is >3200){close=true;await HttpError(context,413,"แพ็กเก็ตเสียงมีขนาดเกินกำหนด");return;}
            if(length.HasValue&&(length<FrameBytes||length%FrameBytes!=0)){close=true;await HttpError(context,400,"ขนาดแพ็กเก็ตเสียงไม่ถูกต้อง");return;}
            var maximum=context.Features.Get<IHttpMaxRequestBodySizeFeature>();if(maximum is {IsReadOnly:false})maximum.MaxRequestBodySize=3200;
            var pcm=new byte[3201];var count=0;
            using(var reading=CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted,session.Token))
            {
                reading.CancelAfter(limits.IdleTimeout);
                while(true){var read=await context.Request.Body.ReadAsync(pcm.AsMemory(count),reading.Token);if(read==0)break;count+=read;if(count>3200){close=true;await HttpError(context,413,"แพ็กเก็ตเสียงมีขนาดเกินกำหนด");return;}}
            }
            if(count<FrameBytes||count%FrameBytes!=0){close=true;await HttpError(context,400,"ขนาดแพ็กเก็ตเสียงไม่ถูกต้อง");return;}
            if(session.Sent+count>3200+session.Clock.Elapsed.TotalSeconds*SampleRate*2){close=true;await HttpError(context,429,"เสียงส่งเร็วเกินกำหนด กรุณาเริ่มพูดใหม่");return;}
            session.Token.ThrowIfCancellationRequested();
            for(var offset=0;offset<count;offset+=FrameBytes)
            {
                using var writing=CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted,session.Token);writing.CancelAfter(limits.WriteTimeout);
                await session.Transport.Write(pcm.AsMemory(offset,FrameBytes),writing.Token);
            }
            session.Sent+=count;session.Sequence++;Interlocked.Exchange(ref session.Seen,Environment.TickCount64);context.Response.StatusCode=204;
        }
        catch(BadHttpRequestException){close=true;await HttpError(context,413,"แพ็กเก็ตเสียงมีขนาดเกินกำหนด");}
        catch(OperationCanceledException){close=true;await HttpError(context,410,"ช่องพูดสิ้นสุดแล้ว กรุณาเริ่มใหม่");}
        catch(Exception ex)when(ex is IOException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {close=true;log.LogWarning("HTTP talk upload failed: {Type}",ex.GetType().Name);await HttpError(context,503,"ส่งเสียงไปที่กล้องไม่สำเร็จ กรุณาลองใหม่");}
        finally{session.Upload.Release();if(close)await CloseSession(session);}
    }
    public async Task DeleteSession(string id,HttpContext context)
    {
        if(!await HttpRequestAllowed(context))return;
        var session=Owned(id,context.User);if(session is null){await HttpError(context,404,"ไม่พบช่องพูดหรือหมดอายุแล้ว");return;}
        await CloseSession(session);context.Response.StatusCode=204;
    }
    public async ValueTask DisposeAsync()
    {
        try{await Task.WhenAll(chunks.Values.Select(CloseSession)).WaitAsync(TimeSpan.FromSeconds(5));}
        catch(TimeoutException){log.LogWarning("Talk shutdown cleanup deadline reached");}
    }
}

public static class CameraTalkEndpoints
{
    public static void MapCameraTalk(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/cameras/{id}/talk-capability",(string id,Store store,CameraTalkService talk)=>Results.Ok(talk.Capability(store.Camera(id)))).RequireAuthorization("control");
        app.MapGet("/api/cameras/{id}/talk",(string id,HttpContext context,CameraTalkService talk)=>talk.Handle(id,context)).RequireAuthorization("control");
        app.MapPost("/api/cameras/{id}/talk-sessions",(string id,HttpContext context,CameraTalkService talk)=>talk.CreateSession(id,context)).RequireAuthorization("control");
        app.MapPut("/api/talk-sessions/{id}",(string id,HttpContext context,CameraTalkService talk)=>talk.UploadSession(id,context)).RequireAuthorization("control");
        app.MapDelete("/api/talk-sessions/{id}",(string id,HttpContext context,CameraTalkService talk)=>talk.DeleteSession(id,context)).RequireAuthorization("control");
    }
}
