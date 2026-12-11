using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using GimDvr.AndroidApp;

var passed=0;var failed=0;
void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS "+name);passed++;}
async Task Case(string name,Func<Task> body){try{await body();}catch(Exception error){failed++;Console.WriteLine("FAIL "+name+": "+error.GetType().Name+" "+error.Message);}}
async Task Throws<T>(Func<Task> body,string name)where T:Exception{try{await body();}catch(T){Check(true,name);return;}throw new Exception(name+" did not reject");}
void Reject(Action body,string name){try{body();}catch(ArgumentException){Check(true,name);return;}throw new Exception(name+" did not reject");}
HttpResponseMessage Json(string body,HttpStatusCode status=HttpStatusCode.OK,string? cookie=null,string mime="application/json")
{
 var result=new HttpResponseMessage(status){Content=new StringContent(body,Encoding.UTF8,mime)};
 if(cookie is not null)result.Headers.TryAddWithoutValidation("Set-Cookie","GimDvr.Session="+cookie+"; Path=/gimdvr; Secure; HttpOnly");return result;
}
const string UserA="{\"id\":\"a\",\"username\":\"alpha\",\"role\":\"admin\"}";
const string UserB="{\"id\":\"b\",\"username\":\"bravo\",\"role\":\"operator\"}";

await Case("login/cookies",async()=>{
 var vault=new Vault();var handler=new FakeHandler(request=>Task.FromResult(request.Path=="login"?Json("{}",cookie:"ticket-alpha"):Json(UserA)));
 using var api=new DvrApi(vault,handler);var user=await api.Login("alpha","fixture-password");
 Check(handler.Requests.Count==2&&handler.Requests[0].Method=="POST"&&handler.Requests[0].Path=="login"&&handler.Requests[1].Path=="me","login POST then native account GET");
 using var body=JsonDocument.Parse(handler.Requests[0].Body);Check(body.RootElement.GetProperty("username").GetString()=="alpha"&&body.RootElement.GetProperty("password").GetString()=="fixture-password"&&body.RootElement.GetProperty("rememberDevice").GetBoolean(),"login body preserves explicit credentials and remembers device");
 Check(handler.Requests.All(r=>r.Headers.GetValueOrDefault("Origin")=="https://gimgim.ddns.net"&&r.Headers.GetValueOrDefault("X-DVR-Request")=="1"),"all native requests carry exact Origin and request marker");
 Check(!handler.Requests[0].Headers.ContainsKey("Cookie")&&handler.Requests[1].Headers.GetValueOrDefault("Cookie")=="GimDvr.Session=ticket-alpha","Set-Cookie forwarded only on subsequent same-origin request");
 Check(vault.Value=="ticket-alpha"&&vault.Writes==1&&!vault.Value.Contains("fixture-password"),"session-store abstraction receives cookie only, never login password");
 Check(user.Id=="a"&&api.User==user&&user.CanControl&&user.IsAdmin,"native account exposes actual server role");
 Check(api.MediaHeaders["Cookie"]=="GimDvr.Session=ticket-alpha"&&!api.MediaHeaders.Values.Any(v=>v.Contains("fixture-password")),"native recorded media gets cookie headers without password");
 Check(handler.Requests.All(r=>!r.Uri.OriginalString.Contains("ticket-alpha")&&!r.Uri.OriginalString.Contains("fixture-password")),"credentials/ticket never enter request URI");
});
await Case("restore/sliding",async()=>{
 var vault=new Vault("saved-ticket");var handler=new FakeHandler(r=>Task.FromResult(Json(UserB,cookie:"renewed-ticket")));
 using var api=new DvrApi(vault,handler);var user=await api.Restore();
 Check(handler.Requests.First().Headers.GetValueOrDefault("Cookie")=="GimDvr.Session=saved-ticket"&&handler.Requests.Count==2&&handler.Requests[1].Path=="session/remember","persisted session reused and upgraded after account validation");
 Check(user is {Id:"b",CanControl:true,IsAdmin:false}&&vault.Value=="renewed-ticket"&&vault.Writes==1,"sliding cookie update persists and restores operator");
});
await Case("empty restore",async()=>{var handler=new FakeHandler(r=>throw new Exception("unexpected request"));using var api=new DvrApi(new Vault(),handler);Check(await api.Restore() is null&&handler.Requests.Count==0,"empty vault does not call authenticated API");});
await Case("remembered restore restart",async()=>{
 var vault=new Vault("old-valid-ticket");
 using(var api=new DvrApi(vault,new FakeHandler(r=>Task.FromResult(r.Path=="session/remember"?Json("{}",cookie:"durable-ticket"):Json(UserA)))))await api.Restore();
 Check(vault.Value=="durable-ticket","restore upgrades an existing ticket without storing or requesting a password");
 using(var restarted=new DvrApi(vault,new FakeHandler(r=>Task.FromResult(Json(UserA)))))Check((await restarted.Restore())?.Id=="a"&&restarted.MediaHeaders["Cookie"]=="GimDvr.Session=durable-ticket","fresh native API instance restores upgraded ticket after process restart");
 using(var offline=new DvrApi(vault,new FakeHandler(r=>throw new HttpRequestException("offline fixture")))){await Throws<HttpRequestException>(async()=>{await offline.Restore();},"offline restore reports connection failure");Check(vault.Value=="durable-ticket","offline restore preserves durable ticket for later retry");}
});
await Case("invalid persisted cookie",()=>{var vault=new Vault("bad;cookie");using var api=new DvrApi(vault,new FakeHandler(r=>throw new Exception("unexpected request")));Check(vault.Value is null&&api.MediaHeaders["Cookie"]=="","malformed persisted cookie is discarded without an outgoing request");return Task.CompletedTask;});
await Case("roles/models",()=>{
 Check(new UserInfo{Role="viewer"} is {CanControl:false,IsAdmin:false}&&new UserInfo{Role="Admin"} is {CanControl:false,IsAdmin:false},"viewer and unknown case role cannot control");
 Check(new UserInfo{Role="operator"} is {CanControl:true,IsAdmin:false}&&new UserInfo{Role="admin"} is {CanControl:true,IsAdmin:true},"operator/admin flags match exact server roles");
 var camera=new CameraInfo{Id="new",Name="Native"};var serialized=JsonSerializer.Serialize(camera,new JsonSerializerOptions(JsonSerializerDefaults.Web));
 Check(!serialized.Contains("status")&&!serialized.Contains("secret",StringComparison.OrdinalIgnoreCase)&&JsonDocument.Parse(serialized).RootElement.GetProperty("rtspPort").GetInt32()==10554,"default CameraInfo serializes safely without undefined status or camera secret");
 var roundtrip=JsonSerializer.Deserialize<CameraInfo>("{\"id\":\"front-door\",\"name\":\"Front\",\"enabled\":false,\"status\":{\"running\":true}}",new JsonSerializerOptions(JsonSerializerDefaults.Web));
 Check(roundtrip is {Id:"front-door",Enabled:false}&&roundtrip.Status.Flag("running"),"camera model reads server status without inventing enabled state");
 using var doc=JsonDocument.Parse("{\"number\":12,\"yes\":true,\"text\":\"true\",\"bad\":null}");Check(doc.RootElement.Number("number")==12&&doc.RootElement.Flag("yes")&&!doc.RootElement.Flag("text")&&doc.RootElement.Text("bad","fallback")=="fallback","native JSON helpers retain strict boolean and unknown semantics");return Task.CompletedTask;
});
await Case("logout",async()=>{var vault=new Vault("ticket");var h=new FakeHandler(r=>Task.FromResult(r.Path is "me" or "session/remember"?Json(UserA):Json("{}")));using var api=new DvrApi(vault,h);await api.Restore();await api.Logout();Check(api.User is null&&vault.Value is null&&!api.MediaHeaders["Cookie"].Contains("ticket")&&h.Requests.Last().Path=="logout","logout POST clears native user and persisted session");});
await Case("logout network failure",async()=>{var vault=new Vault("ticket");using var api=new DvrApi(vault,new FakeHandler(r=>throw new HttpRequestException("fixture network failure")));await Throws<HttpRequestException>(()=>api.Logout(),"logout reports network failure");Check(vault.Value is null&&api.User is null&&api.MediaHeaders["Cookie"]=="","logout clears local session even if server is unavailable");});

foreach(var action in new[]{"get","upload","download"})await Case("401 "+action,async()=>{
 var vault=new Vault("ticket");var expired=0;var h=new FakeHandler(r=>Task.FromResult(r.Path is "me" or "session/remember"?Json(UserA):Json("{\"error\":\"expired\"}",HttpStatusCode.Unauthorized)));
 using var api=new DvrApi(vault,h);await api.Restore();api.SessionExpired+=()=>expired++;
 Func<Task> request=action switch{"upload"=>()=>api.UploadAudio(new string('a',32),0,new byte[320],default),"download"=>async()=>{using var response=await api.Download("recordings/id/download");},_=>async()=>{await api.Get("cameras");}};
 await Throws<ApiException>(request,"401 "+action+" rejects operation");Check(vault.Value is null&&api.User is null&&expired==1&&api.MediaHeaders["Cookie"]=="","401 "+action+" clears ticket/user and raises expiration exactly once");
});
await Case("401 oversize",async()=>{var vault=new Vault("ticket");using var api=new DvrApi(vault,new FakeHandler(r=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized){Content=new StringContent(new string('x',4*1024*1024+1))})));var expired=0;api.SessionExpired+=()=>expired++;try{await api.Get("me");}catch(Exception){}Check(vault.Value is null&&expired==1,"401 invalidates auth even if its error body is oversized");});
await Case("403 preserve",async()=>{var vault=new Vault("ticket");var expired=0;using var api=new DvrApi(vault,new FakeHandler(r=>Task.FromResult(r.Path is "me" or "session/remember"?Json(UserA):Json("<html>INTERNAL_COOKIE_MARKER</html>",HttpStatusCode.Forbidden,mime:"text/html"))));await api.Restore();api.SessionExpired+=()=>expired++;ApiException? error=null;try{await api.Get("users");}catch(ApiException e){error=e;}Check(error?.StatusCode==HttpStatusCode.Forbidden&&!error.Message.Contains("INTERNAL_COOKIE_MARKER"),"403 HTML error never leaks raw response internals");Check(vault.Value=="ticket"&&api.User?.Id=="a"&&expired==0,"403 permission denial preserves valid cookie/account");});
await Case("restore403 preserve",async()=>{var vault=new Vault("ticket");using var api=new DvrApi(vault,new FakeHandler(r=>Task.FromResult(Json("{}",HttpStatusCode.Forbidden))));try{await api.Restore();}catch(ApiException){}Check(vault.Value=="ticket","restore403 does not erase a still-valid ticket");});
await Case("redirect",async()=>{var h=new FakeHandler(r=>{var v=Json("",HttpStatusCode.Redirect);v.Headers.Location=new Uri("https://outside.invalid/private");return Task.FromResult(v);});using var api=new DvrApi(new Vault("ticket"),h);await Throws<ApiException>(async()=>{await api.Get("me");},"redirect response is rejected");Check(h.Requests.Count==1&&h.Requests.Single().Uri.Host==DvrApi.BaseUri.Host,"redirect cannot send credentials to another host");});
await Case("response syntax and MIME",async()=>{
 using(var api=new DvrApi(new Vault(),new FakeHandler(r=>Task.FromResult(Json("not json"))))){await Throws<IOException>(async()=>{await api.Get("me");},"malformed JSON is rejected");}
 using(var api=new DvrApi(new Vault(),new FakeHandler(r=>Task.FromResult(Json("{}",mime:"text/html"))))){await Throws<IOException>(async()=>{await api.Get("me");},"success with non-JSON MIME is rejected");}
 using(var api=new DvrApi(new Vault(),new FakeHandler(r=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent))))){Check((await api.Delete("webrtc/id")).ValueKind==JsonValueKind.Object,"empty successful response does not require JSON MIME/body");}
});
await Case("bounded responses",async()=>{
 var content=new GeneratedContent(4*1024*1024+1,true);using(var api=new DvrApi(new Vault(),new FakeHandler(r=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=content})))){await Throws<IOException>(async()=>{await api.Get("me");},"known oversized JSON response rejected");Check(content.BytesRead==0,"known oversize rejected without buffering body");}
 content=new GeneratedContent(4*1024*1024+1,false);using(var api=new DvrApi(new Vault(),new FakeHandler(r=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=content})))){await Throws<IOException>(async()=>{await api.Get("me");},"unknown-length response bounded while reading");Check(content.BytesRead<=4*1024*1024+8192,"streamed oversize allocates/reads at most one buffer beyond limit");}
});
await Case("cancellation",async()=>{var vault=new Vault("ticket");using var api=new DvrApi(vault,new FakeHandler(async(r,ct)=>{await Task.Delay(Timeout.Infinite,ct);return Json("{}");}));using var stop=new CancellationTokenSource(30);var watch=Stopwatch.StartNew();await Throws<OperationCanceledException>(async()=>{await api.Get("me",stop.Token);},"caller cancellation reaches HTTP handler");Check(watch.Elapsed<TimeSpan.FromSeconds(1)&&vault.Value=="ticket","cancellation is prompt and does not invalidate auth");});
await Case("audio bytes",async()=>{var bytes=Enumerable.Range(0,3200).Select(i=>(byte)(i%251)).ToArray();var h=new FakeHandler(r=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent)));using var api=new DvrApi(new Vault("ticket"),h);await api.UploadAudio(new string('a',32),17,bytes,default);var req=h.Requests.Single();Check(req.Method=="PUT"&&req.Path=="talk-sessions/"+new string('a',32)&&req.Headers.GetValueOrDefault("X-DVR-Sequence")=="17"&&req.ContentType=="application/octet-stream"&&req.Body.SequenceEqual(bytes),"audio upload preserves bytes, standard MIME and monotonic sequence header");Check(req.Headers.GetValueOrDefault("Origin")=="https://gimgim.ddns.net"&&req.Headers.GetValueOrDefault("X-DVR-Request")=="1"&&req.Headers.GetValueOrDefault("Cookie")=="GimDvr.Session=ticket","audio upload has exact native auth/CSRF headers");});
await Case("download streaming",async()=>{var content=new GeneratedContent(8*1024*1024,false);using var api=new DvrApi(new Vault("ticket"),new FakeHandler(r=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=content})));using var response=await api.Download("recordings/test/download");Check(content.BytesRead==0&&response.StatusCode==HttpStatusCode.OK,"download returns header-completed stream without buffering whole file");});
await Case("download failed body disposal",async()=>{var content=new GeneratedContent(16385,true);using var api=new DvrApi(new Vault("ticket"),new FakeHandler(r=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError){Content=content})));await Throws<IOException>(async()=>{using var response=await api.Download("recordings/test/download");},"oversized download error body rejects safely");Check(content.Disposed,"rejected download response is disposed even if error-body parsing fails");});

await Case("API URL guards",()=>{
 foreach(var path in new[]{"", " ", "/me", "//outside.invalid/x", "\\\\outside\\x", "https://u:p@outside.invalid/x", "../me", "a/../me", "a/./me", "%2e%2e/me", "a/%2E%2E/me", "%2f%2foutside.invalid/x", "a/%5c../me", "me#fragment", "me\nX:bad"})Reject(()=>NativeApiRules.ApiUrl(path),"reject unsafe API path "+path.Replace('\n',' '));
 var good=NativeApiRules.ApiUrl("recording-range?camera=front-door&from=2026-11-10T10%3A00%3A00%2B07%3A00");Check(good.Scheme=="https"&&good.Host=="gimgim.ddns.net"&&good.AbsolutePath=="/gimdvr/api/recording-range","encoded date filters stay on exact HTTPS API origin");
 foreach(var uri in new[]{"http://gimgim.ddns.net/gimdvr/api/me","https://outside.invalid/gimdvr/api/me","https://gimgim.ddns.net:444/gimdvr/api/me","https://u:p@gimgim.ddns.net/gimdvr/api/me","https://gimgim.ddns.net/gimdvr/api-other/me","https://gimgim.ddns.net/gallery/"})Check(!NativeApiRules.SameServer(new Uri(uri)),"media origin rejects "+uri.Replace("u:p@","[userinfo]@"));
 Check(NativeApiRules.SameServer(good),"own API media origin is accepted");return Task.CompletedTask;
});
foreach(var path in new[]{"a/%252e%252e/me","a/%252f../me","me%","me%GG"})await Case("malformed URL "+path,()=>{Reject(()=>NativeApiRules.ApiUrl(path),"reject nested/malformed encoding "+path);return Task.CompletedTask;});

async Task Race(bool newLogin,bool unauthorized)
{
 var vault=new Vault("ticket-a");var waiting=new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);var began=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var meCount=0;
 var h=new FakeHandler(request=>{
  if(request.Path=="login")return Task.FromResult(Json("{}",cookie:"ticket-b"));
  if(request.Path=="logout")return Task.FromResult(Json("{}"));
  if(request.Path=="me"&&Interlocked.Increment(ref meCount)>1)return Task.FromResult(Json(UserB));
  began.TrySetResult();return waiting.Task;
 });
 using var api=new DvrApi(vault,h);var expired=0;api.SessionExpired+=()=>expired++;
 var old=api.Restore();await began.Task;
 if(newLogin)await api.Login("bravo","fixture-new-password");else await api.Logout();
 waiting.SetResult(unauthorized?Json("{}",HttpStatusCode.Unauthorized):Json(UserA,cookie:"stale-ticket-a"));
 UserInfo? stale=null;try{stale=await old;}catch(OperationCanceledException){}catch(ApiException e)when(e.StatusCode==HttpStatusCode.Unauthorized){}
 if(newLogin){Check(api.User?.Id=="b"&&vault.Value=="ticket-b"&&api.MediaHeaders["Cookie"]=="GimDvr.Session=ticket-b","late "+(unauthorized?"401":"cookie/user response")+" cannot replace new login");Check(expired==0&&(stale is null||stale.Id=="b"),"old auth generation cannot expire/render over new account");}
 else Check(api.User is null&&vault.Value is null&&api.MediaHeaders["Cookie"]==""&&stale is null,"late GetMe/SetCookie cannot restore logged-out account");
}
await Case("late response after logout",()=>Race(false,false));
await Case("late response after login",()=>Race(true,false));
await Case("late401 after login",()=>Race(true,true));
await Case("late logout after new login",async()=>{
 var vault=new Vault("ticket-a");var waiting=new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);var began=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var signedIn=false;
 var handler=new FakeHandler(request=>{if(request.Path=="logout"){began.TrySetResult();return waiting.Task;}if(request.Path=="login"){signedIn=true;return Task.FromResult(Json("{}",cookie:"ticket-b"));}return Task.FromResult(Json(signedIn?UserB:UserA));});
 using var api=new DvrApi(vault,handler);await api.Restore();var logout=api.Logout();await began.Task;await api.Login("bravo","fixture-new-password");waiting.SetResult(Json("{}"));await logout;
 Check(api.User?.Id=="b"&&vault.Value=="ticket-b"&&api.MediaHeaders["Cookie"]=="GimDvr.Session=ticket-b","late logout completion cannot clear newer account/cookie");
});

byte[] Samples(int count,Func<int,short> sample){var bytes=new byte[count*2];for(var i=0;i<count;i++)BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i*2,2),sample(i));return bytes;}
List<byte[]> Resample(int rate,byte[] input,params int[] chunks)
{
 var result=new List<byte[]>();var pcm=new NativePcm(rate);var offset=0;var part=0;
 while(offset<input.Length){var count=Math.Min(chunks.Length==0?input.Length:chunks[part++%chunks.Length],input.Length-offset);pcm.Feed(input.AsSpan(offset,count),result.Add);offset+=count;}return result;
}
await Case("PCM8k identity",()=>{var input=Samples(160,i=>i%3==0?short.MinValue:i%3==1?short.MaxValue:(short)(i*17-1400));var frames=Resample(8000,input);Check(frames.Count==1&&frames[0].SequenceEqual(input),"8k PCM identity preserves signed extrema and little-endian bytes");Check(Resample(8000,input,1,3,7,11).Single().SequenceEqual(input),"odd byte fragments preserve sample boundaries exactly");return Task.CompletedTask;});
foreach(var rate in new[]{8000,16000,44100,48000,192000})await Case("PCM rate "+rate,()=>{
 var input=Samples(rate,i=>(short)Math.Round(12000*Math.Sin(2*Math.PI*440*i/rate)));
 var whole=Resample(rate,input);var pieces=Resample(rate,input,1,13,256,3,67,1024);
 Check(whole.Count==50&&whole.All(f=>f.Length==320),rate+"Hz one second produces exactly50x320byte8k frames");
 Check(whole.SelectMany(x=>x).SequenceEqual(pieces.SelectMany(x=>x)),rate+"Hz fragmented and whole input produce identical PCM");
 var output=whole.SelectMany(x=>x).ToArray();var decoded=Enumerable.Range(0,output.Length/2).Select(i=>(double)BinaryPrimitives.ReadInt16LittleEndian(output.AsSpan(i*2,2))).ToArray();
 var crossings=Enumerable.Range(1,decoded.Length-1).Count(i=>decoded[i-1]<=0&&decoded[i]>0);var rms=Math.Sqrt(decoded.Select(x=>x*x).Average());
 Check(Math.Abs(crossings-440)<=1&&rms is >8000 and <9000&&Math.Abs(decoded.Average())<2,rate+"Hz resampling preserves440Hz signal/DC level");return Task.CompletedTask;
});
await Case("PCM DC/partial",()=>{var dc=Resample(44100,Samples(44100,i=>12345),17,1,640);Check(dc.Count==50&&dc.SelectMany(f=>Enumerable.Range(0,160).Select(i=>BinaryPrimitives.ReadInt16LittleEndian(f.AsSpan(i*2,2)))).All(v=>v==12345),"fractional44100Hz conversion preserves constant sample amplitude");Check(Resample(8000,new byte[319]).Count==0&&Resample(8000,new byte[321]).Count==1,"incomplete trailing byte/frame is not emitted as speech");foreach(var rate in new[]{-1,0,7999,192001})Reject(()=>new NativePcm(rate),"reject unsupported PCM rate "+rate);return Task.CompletedTask;});
await Case("PCM buffer ownership",()=>{var input=Samples(1600,i=>(short)300);var frames=Resample(8000,input);Check(frames.Distinct(ReferenceEqualityComparer.Instance).Count()==10,"every emitted PCM frame has independent ownership");frames[0][0]=255;Check(frames.Skip(1).All(f=>BinaryPrimitives.ReadInt16LittleEndian(f)==300),"mutating sent frame cannot corrupt queued/future PCM frames");return Task.CompletedTask;});

Console.WriteLine($"Native core checks: {passed} passed, {failed} failed; fake HTTP and portable PCM only.");
Environment.ExitCode=failed==0?0:1;

sealed class Vault(string? value=null):INativeSessionStore
{
 public string? Value=value;public int Writes,Clears;
 public string? Read()=>Value;
 public void Write(string ticket){Value=ticket;Writes++;}
 public void Clear(){Value=null;Clears++;}
}
sealed record RequestSnapshot(string Method,Uri Uri,Dictionary<string,string> Headers,string? ContentType,byte[] Body)
{
 public string Path=>Uri.AbsolutePath["/gimdvr/api/".Length..];
}
sealed class FakeHandler:HttpMessageHandler
{
 readonly Func<RequestSnapshot,CancellationToken,Task<HttpResponseMessage>> respond;
 public readonly List<RequestSnapshot> Requests=[];
 public FakeHandler(Func<RequestSnapshot,Task<HttpResponseMessage>> callback):this((request,ct)=>callback(request)){}
 public FakeHandler(Func<RequestSnapshot,CancellationToken,Task<HttpResponseMessage>> callback)=>respond=callback;
 protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
 {
  var snapshot=new RequestSnapshot(request.Method.Method,request.RequestUri!,request.Headers.ToDictionary(h=>h.Key,h=>string.Join(",",h.Value),StringComparer.OrdinalIgnoreCase),request.Content?.Headers.ContentType?.MediaType,request.Content is null?[]:await request.Content.ReadAsByteArrayAsync(cancellationToken));
  lock(Requests)Requests.Add(snapshot);return await respond(snapshot,cancellationToken);
 }
}
sealed class GeneratedContent(int length,bool known):HttpContent
{
 public long BytesRead;public bool Disposed;
 protected override void Dispose(bool disposing){Disposed=true;base.Dispose(disposing);}
 protected override bool TryComputeLength(out long result){result=length;return known;}
 protected override Task SerializeToStreamAsync(Stream stream,TransportContext? context)=>throw new NotSupportedException();
 protected override Task<Stream> CreateContentReadStreamAsync()=>Task.FromResult<Stream>(new GeneratedStream(this,length));
 protected override Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken)=>CreateContentReadStreamAsync();
 sealed class GeneratedStream(GeneratedContent owner,int length):Stream
 {
  int read;public override bool CanRead=>true;public override bool CanSeek=>false;public override bool CanWrite=>false;public override long Length=>throw new NotSupportedException();public override long Position{get=>read;set=>throw new NotSupportedException();}
  public override int Read(byte[] buffer,int offset,int count){var take=Math.Min(count,length-read);Array.Fill(buffer,(byte)'x',offset,take);read+=take;owner.BytesRead+=take;return take;}
  public override ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken cancellationToken=default){cancellationToken.ThrowIfCancellationRequested();var take=Math.Min(buffer.Length,length-read);buffer.Span[..take].Fill((byte)'x');read+=take;owner.BytesRead+=take;return ValueTask.FromResult(take);}
  public override void Flush(){}public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();public override void SetLength(long value)=>throw new NotSupportedException();public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
 }
}
