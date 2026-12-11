using GimDvr;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

// Real loopback HTTP/cookies/WebSockets and production routes, fake camera transport.
// No camera address is contacted and no native library is loaded.
var root=Path.GetFullPath(Path.Combine("artifacts","talk-checks-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")));
Directory.CreateDirectory(root);
var logLines=new List<string>();var passed=0;
void Check(bool condition,string name){var line=(condition?"PASS ":"FAIL ")+name;Console.WriteLine(line);logLines.Add(line);if(!condition)throw new Exception(name);passed++;}
async Task Expect<T>(Func<Task> action,string name)where T:Exception{try{await action();throw new Exception("Expected "+typeof(T).Name+": "+name);}catch(T){Check(true,name);}}
async Task Until(Func<bool> condition,string name,int milliseconds=2500)
{var time=Stopwatch.StartNew();while(!condition()){if(time.ElapsedMilliseconds>milliseconds)throw new TimeoutException(name);await Task.Delay(10);}}

// Private IPC framing: actual helpers, fragmented reads, bounds, truncation, cancellation.
var body=Enumerable.Range(0,320).Select(n=>(byte)n).ToArray();
using(var wire=new MemoryStream()){
 await VstarcamTalkTransportFactory.WriteMessage(wire,body,default);
 Check(BinaryPrimitives.ReadInt32LittleEndian(wire.ToArray().AsSpan(0,4))==320,"IPC writes bounded little-endian length");
 await using var fragmented=new ShortReadStream(wire.ToArray());
 Check((await VstarcamTalkTransportFactory.ReadMessage(fragmented,default)).SequenceEqual(body),"IPC reads exactly across partial header and body reads");
}
foreach(var length in new[]{0,16385}){
 using var wire=new MemoryStream();await Expect<InvalidDataException>(()=>VstarcamTalkTransportFactory.WriteMessage(wire,new byte[length],default),"IPC rejects write length "+length);
 Check(wire.Length==0,"invalid IPC write emits no partial header or body");
}
using(var wire=new MemoryStream()){
 var maximum=new byte[16384];maximum[^1]=17;await VstarcamTalkTransportFactory.WriteMessage(wire,maximum,default);wire.Position=0;
 Check((await VstarcamTalkTransportFactory.ReadMessage(wire,default)).SequenceEqual(maximum),"IPC accepts the exact16KiB boundary");
}
foreach(var length in new[]{0,-1,16385,int.MaxValue}){
 var header=new byte[4];BinaryPrimitives.WriteInt32LittleEndian(header,length);using var wire=new MemoryStream(header);
 await Expect<InvalidDataException>(async()=>{await VstarcamTalkTransportFactory.ReadMessage(wire,default);},"IPC rejects declared length "+length+" before reading a body");
}
using(var wire=new MemoryStream(new byte[]{1,0,0}))await Expect<EndOfStreamException>(async()=>{await VstarcamTalkTransportFactory.ReadMessage(wire,default);},"IPC rejects a truncated header");
using(var wire=new MemoryStream(new byte[]{5,0,0,0,1,2}))await Expect<EndOfStreamException>(async()=>{await VstarcamTalkTransportFactory.ReadMessage(wire,default);},"IPC rejects a truncated body");
using(var cancel=new CancellationTokenSource()){
 cancel.Cancel();using var wire=new MemoryStream(new byte[]{1,0,0,0,5});
 await Expect<OperationCanceledException>(async()=>{await VstarcamTalkTransportFactory.ReadMessage(wire,cancel.Token);},"IPC framing honors cancellation");
}

var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{["Dvr:DataRoot"]=Path.Combine(root,"data")}).Build();
var paths=new Paths(config,new Env(root));
var store=new Store(paths,DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(paths.Data,"keys"))));
foreach(var (name,role) in new[]{("operator","operator"),("other-operator","operator"),("viewer","viewer"),("test-admin","admin"),("role-change","operator"),("stamp-change","operator"),("user-disable","operator")})store.SaveUser(null,new(name,role,true,"fixture-password"));
Camera Camera(string name)=>store.SaveCamera(new Camera{Id=name,Name=name,Driver="vstarcam",Host="192.168.255.254",Uid="FIXTURE-NO-CAMERA",Enabled=true,RecordingEnabled=false},"fixture-camera-password");
var camera=Camera("normal");
var factory=new FakeFactory();
var limits=new TalkSessionLimits{MaximumDuration=TimeSpan.FromMilliseconds(1800),IdleTimeout=TimeSpan.FromMilliseconds(450),RevalidateInterval=TimeSpan.FromMilliseconds(30),WriteTimeout=TimeSpan.FromMilliseconds(100)};
var builder=WebApplication.CreateBuilder(new WebApplicationOptions{ContentRootPath=root,EnvironmentName="Development"});
builder.WebHost.UseUrls("http://127.0.0.1:0");builder.Logging.ClearProviders();builder.Logging.SetMinimumLevel(LogLevel.Error);
builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(root,"http-keys"))).SetApplicationName("TalkChecks");
builder.Services.AddSingleton(store);builder.Services.AddSingleton<ICameraTalkTransportFactory>(factory);builder.Services.AddSingleton(limits);builder.Services.AddSingleton<CameraTalkService>();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o=>{
 o.Cookie.Name="TalkChecks.Session";o.Cookie.SecurePolicy=CookieSecurePolicy.None;o.Cookie.HttpOnly=true;o.Cookie.SameSite=SameSiteMode.Strict;
 o.Events.OnRedirectToLogin=ctx=>{ctx.Response.StatusCode=401;return Task.CompletedTask;};o.Events.OnRedirectToAccessDenied=ctx=>{ctx.Response.StatusCode=403;return Task.CompletedTask;};
 o.Events.OnValidatePrincipal=ctx=>{var user=store.Users().Find(u=>u.Id==ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier));if(user is null||!user.Enabled||user.Stamp!=ctx.Principal?.FindFirstValue("stamp"))ctx.RejectPrincipal();return Task.CompletedTask;};
});
builder.Services.AddAuthorization(o=>o.AddPolicy("control",p=>p.RequireRole("admin","operator")));
await using var app=builder.Build();
app.UseRouting();app.UseAuthentication();app.UseAuthorization();app.UseWebSockets();
app.MapPost("/fixture/login",async(Login input,HttpContext ctx)=>{
 var user=store.Users().SingleOrDefault(u=>u.Username==input.Username);
 if(user is null||!user.Enabled||!Store.Verify(input.Password,user.Hash))return Results.Unauthorized();
 var identity=new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,user.Id),new Claim(ClaimTypes.Name,user.Username),new Claim(ClaimTypes.Role,user.Role),new Claim("stamp",user.Stamp)},CookieAuthenticationDefaults.AuthenticationScheme);
 await ctx.SignInAsync(new ClaimsPrincipal(identity));return Results.Ok();
});
app.MapCameraTalk();await app.StartAsync();
var address=app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
var origin=new Uri(address).GetLeftPart(UriPartial.Authority);var socketRoot=address.Replace("http://","ws://");
Client Client()=>new(address);
async Task<Client> Auth(string user){var client=Client();using var result=await client.Http.PostAsJsonAsync("fixture/login",new Login(user,"fixture-password"));result.EnsureSuccessStatusCode();return client;}
ClientWebSocket NewSocket(Client client,string? requestedOrigin=null,bool omitOrigin=false){var socket=new ClientWebSocket();socket.Options.Cookies=client.Cookies;socket.Options.CollectHttpResponseDetails=true;if(!omitOrigin)socket.Options.SetRequestHeader("Origin",requestedOrigin??origin);return socket;}
async Task<ClientWebSocket> Connect(Client client,string id){var socket=NewSocket(client);using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(3));try{await socket.ConnectAsync(new Uri(socketRoot+"/api/cameras/"+id+"/talk"),deadline.Token);return socket;}catch{socket.Dispose();throw;}}
async Task<ClientWebSocket> Reconnect(Client client,string id){var watch=Stopwatch.StartNew();while(true){var socket=NewSocket(client);try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(3));await socket.ConnectAsync(new Uri(socketRoot+"/api/cameras/"+id+"/talk"),deadline.Token);return socket;}catch(WebSocketException)when(socket.HttpStatusCode==HttpStatusCode.Conflict&&watch.Elapsed<TimeSpan.FromMilliseconds(1500)){socket.Dispose();await Task.Delay(10);}catch{socket.Dispose();throw;}}}
async Task<JsonElement> Ready(ClientWebSocket socket){var message=await Receive(socket);if(message.Kind!=WebSocketMessageType.Text)throw new Exception("Expected talk readiness");var value=JsonDocument.Parse(message.Body).RootElement.Clone();if(!value.TryGetProperty("ready",out var ready)||!ready.GetBoolean())throw new Exception("Talk not ready: "+Encoding.UTF8.GetString(message.Body));return value;}
async Task Reject(Client client,string id,HttpStatusCode expected,string name,string? requestedOrigin=null,bool omitOrigin=false){using var socket=NewSocket(client,requestedOrigin,omitOrigin);try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(3));await socket.ConnectAsync(new Uri(socketRoot+"/api/cameras/"+id+"/talk"),deadline.Token);throw new Exception("Unexpected WebSocket acceptance");}catch(WebSocketException){Check(socket.HttpStatusCode==expected,name+" (HTTP"+(int)socket.HttpStatusCode+")");}}
async Task<string> End(ClientWebSocket socket,bool allowAbort=false){var messages=new List<string>();try{for(int i=0;i<8;i++){var message=await Receive(socket);if(message.Kind==WebSocketMessageType.Close)return string.Join("\n",messages);messages.Add(Encoding.UTF8.GetString(message.Body));}}catch(WebSocketException)when(allowAbort){return string.Join("\n",messages)+" [connection closed]";}throw new Exception("Talk did not close");}
async Task Closed(ClientWebSocket socket){if(socket.State==WebSocketState.Open)await socket.CloseAsync(WebSocketCloseStatus.NormalClosure,"fixture complete",CancellationToken.None);await Until(()=>factory.Active==0,"transport cleanup");}
async Task<Message> Receive(ClientWebSocket socket){using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(3));using var message=new MemoryStream();var bytes=new byte[4096];while(true){var part=await socket.ReceiveAsync(bytes.AsMemory(),deadline.Token);if(part.MessageType==WebSocketMessageType.Close){if(socket.State==WebSocketState.CloseReceived)try{await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,"ack",deadline.Token);}catch(WebSocketException){}return new(part.MessageType,[]);}await message.WriteAsync(bytes.AsMemory(0,part.Count),deadline.Token);if(part.EndOfMessage)return new(part.MessageType,message.ToArray());}}

using var anonymous=Client();using var op=await Auth("operator");using var other=await Auth("other-operator");using var viewer=await Auth("viewer");using var admin=await Auth("test-admin");
async Task StartupDisconnect(bool graceful){
 var c=Camera("startup-disconnect-"+(graceful?"graceful":"abort"));factory.BlockOpen=true;using var socket=await Connect(op,c.Id);await Until(()=>factory.Opening==1,"delayed startup entered");var count=factory.OpenCanceled;var watch=Stopwatch.StartNew();
 if(graceful)await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,"user stopped before readiness",CancellationToken.None);else socket.Abort();
 await Until(()=>factory.Opening==0,"delayed startup cancellation");factory.BlockOpen=false;
 Check(factory.OpenCanceled==count+1&&watch.Elapsed<TimeSpan.FromMilliseconds(600),(graceful?"graceful stop":"aborted connection")+" before readiness promptly cancels startup ("+(int)watch.Elapsed.TotalMilliseconds+"ms)");
}
async Task StartupFailure(){
 var c=Camera("startup-failure");factory.FailOpen=true;using(var socket=await Connect(op,c.Id)){
  var message=await Receive(socket);var error=Encoding.UTF8.GetString(message.Body);
  Check(message.Kind==WebSocketMessageType.Text&&error.Contains("error")&&!error.Contains("NATIVE-SECRET-PATH")&&!error.Contains("fixture-camera-password"),"startup failure returns generic error without transport internals");await End(socket,true);
 }factory.FailOpen=false;using var next=await Reconnect(op,c.Id);await Ready(next);await Closed(next);Check(true,"failed startup releases exclusive camera slot");
}
async Task LateStartupOwnership(bool abort){
 var c=Camera("late-startup-"+(abort?"abort":"close"));factory.BlockOpen=true;factory.ReturnAfterCancel=true;var created=factory.Created;using var socket=await Connect(op,c.Id);await Until(()=>factory.Opening==1,"late startup entered");
 if(abort)socket.Abort();else await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,"stop while native connects",CancellationToken.None);
 await Until(()=>factory.Created>created&&factory.Active==0&&factory.Opening==0,"late startup resource ownership");factory.BlockOpen=false;factory.ReturnAfterCancel=false;
 Check(factory.Last.Disposed&&factory.Last.DisposeCalls==1&&factory.Last.Frames.Count==0,"late successful startup after "+(abort?"abort":"graceful close")+" is disposed exactly once without forwarding");
}
(CancellationTokenSource Cancel,Task Sender) KeepAlive(ClientWebSocket socket){
 var cancel=new CancellationTokenSource();var sender=Task.Run(async()=>{try{while(!cancel.IsCancellationRequested&&socket.State==WebSocketState.Open){await socket.SendAsync(body.AsMemory(),WebSocketMessageType.Binary,true,cancel.Token);await Task.Delay(60,cancel.Token);}}catch(Exception ex)when(ex is OperationCanceledException or WebSocketException){}});return(cancel,sender);
}
try{
 if(args.Contains("--disconnect-startup-only")){await StartupDisconnect(true);Console.WriteLine($"{passed} focused talk checks passed. Evidence: {root}");return;}
 if(args.Contains("--startup-failure-only")){await StartupFailure();Console.WriteLine($"{passed} focused talk checks passed. Evidence: {root}");return;}
 using(var response=await anonymous.Http.GetAsync("api/cameras/normal/talk-capability"))Check(response.StatusCode==HttpStatusCode.Unauthorized,"anonymous capability is401");
 await Reject(anonymous,"normal",HttpStatusCode.Unauthorized,"anonymous talk is401");
 using(var response=await viewer.Http.GetAsync("api/cameras/normal/talk-capability"))Check(response.StatusCode==HttpStatusCode.Forbidden,"viewer capability is403");
 await Reject(viewer,"normal",HttpStatusCode.Forbidden,"viewer talk is403");
 foreach(var client in new[]{op,admin}){using var response=await client.Http.GetAsync("api/cameras/normal/talk-capability");var value=await response.Content.ReadFromJsonAsync<TalkCapability>();Check(response.IsSuccessStatusCode&&value is{Supported:true,SampleRate:8000},"operator/admin receive explicit PCM capability");var json=await response.Content.ReadAsStringAsync();Check(!json.Contains("fixture-camera-password")&&!json.Contains("192.168.")&&!json.Contains("FIXTURE-NO-CAMERA"),"capability exposes no camera address, UID or credentials");}
 await Reject(op,"normal",HttpStatusCode.Forbidden,"WebSocket rejects missing Origin",omitOrigin:true);
 await Reject(op,"normal",HttpStatusCode.Forbidden,"WebSocket rejects another Origin",requestedOrigin:"http://example.invalid");
 using(var request=new HttpRequestMessage(HttpMethod.Get,"api/cameras/normal/talk")){request.Headers.Add("Origin",origin);using var response=await op.Http.SendAsync(request);Check(response.StatusCode==HttpStatusCode.BadRequest,"same-origin HTTP request still requires WebSocket upgrade");}

 using(var socket=await Connect(op,"normal")){
  var ready=await Ready(socket);var transport=factory.Last;
  Check(ready.GetProperty("sampleRate").GetInt32()==8000&&ready.GetProperty("frameSamples").GetInt32()==160&&transport.Frames.Count==0,"readiness precedes any PCM forwarding and advertises exact frame shape");
  await socket.SendAsync(body.AsMemory(),WebSocketMessageType.Binary,true,CancellationToken.None);await Until(()=>transport.Frames.Count==1,"first frame");
  Check(transport.Frames.Single().SequenceEqual(body),"exact320byte PCM frame reaches transport without alteration");
  var fragmented=body.Reverse().ToArray();await socket.SendAsync(fragmented.AsMemory(0,91),WebSocketMessageType.Binary,false,CancellationToken.None);await Task.Delay(20);
  Check(transport.Frames.Count==1,"partial WebSocket frame is not forwarded early");
  await socket.SendAsync(fragmented.AsMemory(91,119),WebSocketMessageType.Binary,false,CancellationToken.None);await socket.SendAsync(fragmented.AsMemory(210),WebSocketMessageType.Binary,true,CancellationToken.None);await Until(()=>transport.Frames.Count==2,"fragmented frame");
  Check(transport.Frames.Last().SequenceEqual(fragmented),"fragmented WebSocket message becomes one exact PCM frame");
  await Reject(other,"normal",HttpStatusCode.Conflict,"one talk session per camera across different users");
  await Closed(socket);Check(transport.Disposed,"normal close disposes transport");
 }
 using(var socket=await Reconnect(other,"normal")){await Ready(socket);await Closed(socket);Check(true,"normal close releases exclusive camera slot for another user");}
 foreach(var (name,bytes,type) in new[]{("undersize",new byte[319],WebSocketMessageType.Binary),("oversize",new byte[321],WebSocketMessageType.Binary),("empty",Array.Empty<byte>(),WebSocketMessageType.Binary),("text",Encoding.UTF8.GetBytes("do not treat text as microphone data"),WebSocketMessageType.Text)}){
  var c=Camera(name);using var socket=await Connect(op,c.Id);await Ready(socket);var transport=factory.Last;
  await socket.SendAsync(bytes.AsMemory(),type,true,CancellationToken.None);var error=await End(socket);await Until(()=>transport.Disposed,name+" cleanup");
  Check(error.Contains("error")&&transport.Frames.Count==0,name+" message is rejected before forwarding and releases transport");
 }
 {
  var c=Camera("fragment-overflow");using var socket=await Connect(op,c.Id);await Ready(socket);var transport=factory.Last;
  await socket.SendAsync(new byte[320].AsMemory(),WebSocketMessageType.Binary,false,CancellationToken.None);var error=await End(socket);await Until(()=>transport.Disposed,"fragment overflow cleanup");
  Check(error.Contains("error")&&transport.Frames.Count==0,"full buffer with unfinished message is rejected without waiting for an overflow fragment");
 }
 {
  var c=Camera("burst");using var socket=await Connect(op,c.Id);await Ready(socket);var transport=factory.Last;
  for(var n=0;n<80;n++)try{await socket.SendAsync(body.AsMemory(),WebSocketMessageType.Binary,true,CancellationToken.None);}catch(WebSocketException){break;}
  var error=await End(socket,true);await Until(()=>transport.Disposed,"burst cleanup");Check(transport.Frames.Count<80&&(error.Contains("เร็วเกิน")||error.Contains("connection closed")),"realtime byte budget rejects an unpaced PCM burst");
 }
 {
  var c=Camera("disconnect");using(var socket=await Connect(op,c.Id)){await Ready(socket);var transport=factory.Last;socket.Abort();await Until(()=>transport.Disposed,"disconnect cleanup");Check(true,"aborted client connection disposes camera transport");}
  using var next=await Reconnect(op,c.Id);await Ready(next);await Closed(next);Check(true,"aborted connection releases camera slot");
 }
 {
  var c=Camera("idle");using var socket=await Connect(op,c.Id);await Ready(socket);var transport=factory.Last;var watch=Stopwatch.StartNew();await End(socket,true);await Until(()=>transport.Disposed,"idle cleanup");
  Check(watch.Elapsed<TimeSpan.FromSeconds(2),"idle microphone times out and disposes transport");
 }
 {
  var c=Camera("blocked-write");factory.BlockWrites=true;using var socket=await Connect(op,c.Id);await Ready(socket);var transport=factory.Last;factory.BlockWrites=false;
  await socket.SendAsync(body.AsMemory(),WebSocketMessageType.Binary,true,CancellationToken.None);await transport.WriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));var watch=Stopwatch.StartNew();var error=await End(socket);await Until(()=>transport.Disposed,"blocked write cleanup");
  Check(error.Contains("error")&&transport.WriteCanceled&&watch.Elapsed<TimeSpan.FromSeconds(2),"blocked transport write observes deadline and disposes resources");
 }
 foreach(var (name,change) in new(string,Action<UserRow>)[]{("role-change",u=>store.SaveUser(u.Id,new(u.Username,"viewer",true,null))),("stamp-change",u=>store.SaveUser(u.Id,new(u.Username,u.Role,true,"new-fixture-password"))),("user-disable",u=>store.SaveUser(u.Id,new(u.Username,u.Role,false,null)))}){
  using var client=await Auth(name);var c=Camera(name);using var socket=await Connect(client,c.Id);await Ready(socket);var transport=factory.Last;var pumping=KeepAlive(socket);await Until(()=>transport.Frames.Count>0,"revocation keepalive");var user=store.Users().Single(u=>u.Username==name);change(user);var watch=Stopwatch.StartNew();
  try{await End(socket,true);}finally{pumping.Cancel.Cancel();await pumping.Sender;pumping.Cancel.Dispose();}await Until(()=>transport.Disposed,name+" revocation");
  Check(watch.Elapsed<TimeSpan.FromMilliseconds(700),name+" promptly revokes an active microphone despite continuing PCM");
 }
 foreach(var disable in new[]{false,true}){
  var c=Camera(disable?"camera-disable":"camera-revision");using var socket=await Connect(op,c.Id);await Ready(socket);var transport=factory.Last;var pumping=KeepAlive(socket);await Until(()=>transport.Frames.Count>0,"camera revision keepalive");store.SaveCamera(c with{Enabled=!disable,Name="changed"},null);var watch=Stopwatch.StartNew();
  try{await End(socket,true);}finally{pumping.Cancel.Cancel();await pumping.Sender;pumping.Cancel.Dispose();}await Until(()=>transport.Disposed,"camera revalidation");
  Check(watch.Elapsed<TimeSpan.FromMilliseconds(700),disable?"camera disable promptly revokes continuing PCM":"camera revision change promptly revokes continuing PCM");
 }
 await StartupFailure();
 foreach(var kind in new[]{"disabled","generic","missing-uid","talk-disabled","unavailable"}){
  var c=Camera("unsupported-"+kind);c=store.SaveCamera(c with{Enabled=kind!="disabled",Driver=kind=="generic"?"rtsp":"vstarcam",Uid=kind=="missing-uid"?null:c.Uid,TalkMode=kind=="talk-disabled"?"disabled":"auto"},null);
  factory.Available=kind!="unavailable";using var response=await op.Http.GetAsync("api/cameras/"+c.Id+"/talk-capability");var value=await response.Content.ReadFromJsonAsync<TalkCapability>();Check(value is{Supported:false,Reason:not null},kind+" capability is explicitly unsupported");await Reject(op,c.Id,HttpStatusCode.UnprocessableEntity,kind+" cannot allocate a WebSocket talk session");factory.Available=true;
 }
 {
  var c=Camera("maximum-duration");using var socket=await Connect(op,c.Id);await Ready(socket);var transport=factory.Last;using var pumping=new CancellationTokenSource();
  var sender=Task.Run(async()=>{try{while(!pumping.IsCancellationRequested&&socket.State==WebSocketState.Open){await socket.SendAsync(body.AsMemory(),WebSocketMessageType.Binary,true,pumping.Token);await Task.Delay(60,pumping.Token);}}catch(Exception ex)when(ex is OperationCanceledException or WebSocketException){}});
  var watch=Stopwatch.StartNew();await End(socket,true);pumping.Cancel();await sender;await Until(()=>transport.Disposed,"maximum duration cleanup");
  Check(watch.Elapsed>=TimeSpan.FromMilliseconds(1300)&&watch.Elapsed<TimeSpan.FromSeconds(3),"absolute talk duration closes an otherwise active stream");
 }
 await StartupDisconnect(false);await StartupDisconnect(true);
 await LateStartupOwnership(true);await LateStartupOwnership(false);
 var httpShutdown=await HttpChecks.Run(address,store,factory,anonymous,viewer,op,other,Check);
 {
  var c=Camera("shutdown");using var socket=await Connect(op,c.Id);await Ready(socket);var transport=factory.Last;using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(3));var stopping=app.StopAsync(deadline.Token);await End(socket,true);await stopping;await Until(()=>factory.Active==0,"all talk shutdown cleanup");Check(transport.Disposed&&factory.Active==0,"server shutdown closes microphone and disposes active transport");Check(httpShutdown.Disposed,"server shutdown disposes HTTP session independently of a completed POST request");
 }
 Console.WriteLine($"{passed} talk checks passed. Evidence: {root}");
}
finally{await app.StopAsync();await File.WriteAllLinesAsync(Path.Combine(root,"checks.log"),logLines);}

sealed record Login(string Username,string Password);
sealed record Message(WebSocketMessageType Kind,byte[] Body);
sealed class Client:IDisposable
{
 public readonly CookieContainer Cookies=new();public readonly HttpClient Http;
 public Client(string url){Http=new(new HttpClientHandler{CookieContainer=Cookies,AllowAutoRedirect=false,UseProxy=false}){BaseAddress=new Uri(url+"/"),Timeout=TimeSpan.FromSeconds(3)};}
 public void Dispose()=>Http.Dispose();
}
sealed class FakeFactory:ICameraTalkTransportFactory
{
 public bool Available{get;set;}=true;public bool FailOpen,BlockWrites,BlockOpen,ReturnAfterCancel,FailWrites;public int Active,Opening,OpenCanceled,Created;public FakeTransport Last=null!;
 public async Task<ICameraTalkTransport> Open(Camera camera,CancellationToken ct){ct.ThrowIfCancellationRequested();if(FailOpen)throw new IOException("NATIVE-SECRET-PATH fixture-camera-password");if(BlockOpen){var returnAfterCancel=ReturnAfterCancel;Interlocked.Increment(ref Opening);try{await Task.Delay(Timeout.Infinite,ct);}catch(OperationCanceledException){Interlocked.Increment(ref OpenCanceled);if(!returnAfterCancel)throw;await Task.Delay(30);}finally{Interlocked.Decrement(ref Opening);}}Interlocked.Increment(ref Active);Last=new(this,BlockWrites,FailWrites);Interlocked.Increment(ref Created);return Last;}
}
sealed class FakeTransport(FakeFactory owner,bool blocked,bool fail=false):ICameraTalkTransport
{
 public readonly ConcurrentQueue<byte[]> Frames=new();public readonly TaskCompletionSource WriteStarted=new(TaskCreationOptions.RunContinuationsAsynchronously);public bool WriteCanceled;int disposed;public int DisposeCalls;
 public bool Disposed=>Volatile.Read(ref disposed)!=0;
 public async ValueTask Write(ReadOnlyMemory<byte> pcm,CancellationToken ct){WriteStarted.TrySetResult();if(fail)throw new IOException("NATIVE-SECRET-PATH");if(blocked)try{await Task.Delay(Timeout.Infinite,ct);}catch(OperationCanceledException){WriteCanceled=true;throw;}Frames.Enqueue(pcm.ToArray());}
 public ValueTask DisposeAsync(){Interlocked.Increment(ref DisposeCalls);if(Interlocked.Exchange(ref disposed,1)==0)Interlocked.Decrement(ref owner.Active);return ValueTask.CompletedTask;}
}
sealed class ShortReadStream(byte[] bytes):MemoryStream(bytes)
{
 public override ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken ct=default)=>base.ReadAsync(buffer[..Math.Min(3,buffer.Length)],ct);
}
sealed class Env(string root):IWebHostEnvironment
{
 public string EnvironmentName{get;set;}="Development";public string ApplicationName{get;set;}="TalkChecks";public string WebRootPath{get;set;}=Path.Combine(root,"wwwroot");public IFileProvider WebRootFileProvider{get;set;}=new NullFileProvider();public string ContentRootPath{get;set;}=root;public IFileProvider ContentRootFileProvider{get;set;}=new NullFileProvider();
}
