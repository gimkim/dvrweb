using GimDvr;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

// Uses the same real loopback server and production route mapping as the WS suite.
static class HttpChecks
{
 public static async Task<FakeTransport> Run(string address,Store store,FakeFactory factory,Client anonymous,Client viewer,Client op,Client other,Action<bool,string> check)
 {
  var origin=new Uri(address).GetLeftPart(UriPartial.Authority);var body=Enumerable.Range(0,320).Select(n=>(byte)n).ToArray();
  async Task Until(Func<bool> condition,string reason,int ms=2500){var watch=Stopwatch.StartNew();while(!condition()){if(watch.ElapsedMilliseconds>ms)throw new TimeoutException(reason);await Task.Delay(10);}}
  Camera Camera(string id)=>store.SaveCamera(new Camera{Id="http-"+id,Name=id,Driver="vstarcam",Host="192.168.255.254",Uid="FIXTURE-NO-CAMERA",Enabled=true,RecordingEnabled=false},"fixture-camera-password");
  async Task<Client> Auth(string name,string password="fixture-password"){var client=new Client(address);using var response=await client.Http.PostAsJsonAsync("fixture/login",new Login(name,password));response.EnsureSuccessStatusCode();return client;}
  HttpRequestMessage Request(HttpMethod method,string path,HttpContent? content=null,string? sequence=null,bool marker=true,string? requestedOrigin=null,bool omitOrigin=false)
  {var request=new HttpRequestMessage(method,path){Content=content};if(!omitOrigin)request.Headers.Add("Origin",requestedOrigin??origin);if(marker)request.Headers.Add("X-DVR-Request","1");if(sequence is not null)request.Headers.Add("X-DVR-Sequence",sequence);return request;}
  HttpContent Content(byte[] bytes,string type="application/octet-stream",bool chunked=false)
  {HttpContent content=chunked?new FragmentedContent(bytes):new ByteArrayContent(bytes);content.Headers.ContentType=new MediaTypeHeaderValue(type);return content;}
  async Task<HttpResponseMessage> Create(Client client,string camera,CancellationToken ct=default){using var request=Request(HttpMethod.Post,"api/cameras/"+camera+"/talk-sessions",JsonContent.Create(new{}));return await client.Http.SendAsync(request,ct);}
  async Task<string> Start(Client client,string camera){using var response=await Create(client,camera);response.EnsureSuccessStatusCode();using var value=JsonDocument.Parse(await response.Content.ReadAsStringAsync());var json=value.RootElement;var id=json.GetProperty("session").GetString()!;if(!Guid.TryParseExact(id,"N",out _)||!json.GetProperty("ready").GetBoolean()||json.GetProperty("sampleRate").GetInt32()!=8000)throw new Exception("Invalid HTTP talk readiness");return id;}
  async Task<HttpResponseMessage> Put(Client client,string id,string? sequence,byte[]? bytes=null,string type="application/octet-stream",bool chunked=false){using var request=Request(HttpMethod.Put,"api/talk-sessions/"+id,Content(bytes??body,type,chunked),sequence);return await client.Http.SendAsync(request);}
  async Task<HttpResponseMessage> Delete(Client client,string id){using var request=Request(HttpMethod.Delete,"api/talk-sessions/"+id);return await client.Http.SendAsync(request);}
  async Task Stop(Client client,string id,FakeTransport transport){using var response=await Delete(client,id);check(response.StatusCode==HttpStatusCode.NoContent,"HTTP DELETE acknowledges owner cleanup");await Until(()=>transport.Disposed,"HTTP delete disposes transport");}
  var normal=Camera("normal");var unknown=new string('a',32);
  foreach(var (client,status,name) in new[]{(anonymous,HttpStatusCode.Unauthorized,"anonymous"),(viewer,HttpStatusCode.Forbidden,"viewer")}){
   using(var response=await Create(client,normal.Id))check(response.StatusCode==status,"HTTP "+name+" cannot create talk");
   using(var response=await Put(client,unknown,"0"))check(response.StatusCode==status,"HTTP "+name+" cannot upload PCM");
   using(var response=await Delete(client,unknown))check(response.StatusCode==status,"HTTP "+name+" cannot delete talk");
  }
  using(var response=await op.Http.GetAsync("api/cameras/"+normal.Id+"/talk-capability")){using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync());check(json.RootElement.GetProperty("transport").GetString()=="http","capability advertises HTTP transport without requiring IIS WebSocket feature");}
  var createdBefore=factory.Created;
  foreach(var (method,path) in new[]{(HttpMethod.Post,"api/cameras/"+normal.Id+"/talk-sessions"),(HttpMethod.Put,"api/talk-sessions/"+unknown),(HttpMethod.Delete,"api/talk-sessions/"+unknown)})
  foreach(var mode in new[]{"missing-origin","cross-origin","missing-marker"}){
   using var request=Request(method,path,method==HttpMethod.Put?Content(body):null,method==HttpMethod.Put?"0":null,marker:mode!="missing-marker",requestedOrigin:mode=="cross-origin"?"http://other.invalid":null,omitOrigin:mode=="missing-origin");
   using var response=await op.Http.SendAsync(request);check(response.StatusCode==(mode=="missing-marker"?HttpStatusCode.BadRequest:HttpStatusCode.Forbidden),"HTTP "+method+" independently rejects "+mode);
  }
  check(factory.Created==createdBefore,"HTTP authorization/origin/header rejection never opens camera transport");
  {
   var id=await Start(op,normal.Id);var transport=factory.Last;await Task.Delay(70);
   using(var response=await Put(other,id,"0"))check(response.StatusCode==HttpStatusCode.NotFound,"another operator cannot upload owned HTTP session");
   using(var response=await Delete(other,id))check(response.StatusCode==HttpStatusCode.NotFound,"another operator cannot delete owned HTTP session");
   check(!transport.Disposed&&transport.Frames.Count==0,"foreign requests neither dispose nor forward owner audio");
   using(var response=await Put(op,id,"0"))check(response.StatusCode==HttpStatusCode.NoContent,"HTTP session survives completed POST request and accepts initial sequence0");
   var batch=body.Concat(body.Reverse()).ToArray();using(var response=await Put(op,id,"1",batch,chunked:true))check(response.StatusCode==HttpStatusCode.NoContent,"chunked HTTP request with fragmented body is accepted in order");
   check(transport.Frames.Count==3&&transport.Frames.First().SequenceEqual(body)&&transport.Frames.Last().SequenceEqual(body.Reverse()),"HTTP forwards exact320byte frames in order without combining their boundaries");
   using(var response=await Create(other,normal.Id))check(response.StatusCode==HttpStatusCode.Conflict,"HTTP session exclusively locks camera across users");
   using(var socket=new ClientWebSocket()){
    socket.Options.Cookies=other.Cookies;socket.Options.SetRequestHeader("Origin",origin);socket.Options.CollectHttpResponseDetails=true;
    try{await socket.ConnectAsync(new Uri(address.Replace("http://","ws://")+"/api/cameras/"+normal.Id+"/talk"),CancellationToken.None);throw new Exception("HTTP and WS both accepted");}catch(WebSocketException){check(socket.HttpStatusCode==HttpStatusCode.Conflict,"HTTP active camera also blocks WebSocket talk");}
   }
   await Stop(op,id,transport);
   using var next=new ClientWebSocket();next.Options.Cookies=op.Cookies;next.Options.SetRequestHeader("Origin",origin);await next.ConnectAsync(new Uri(address.Replace("http://","ws://")+"/api/cameras/"+normal.Id+"/talk"),CancellationToken.None);
   var bytes=new byte[4096];var ready=await next.ReceiveAsync(bytes.AsMemory(),CancellationToken.None);if(ready.MessageType!=WebSocketMessageType.Text)throw new Exception("WS readiness missing");
   using(var response=await Create(other,normal.Id))check(response.StatusCode==HttpStatusCode.Conflict,"WebSocket active camera also blocks HTTP talk");
   await next.CloseAsync(WebSocketCloseStatus.NormalClosure,"test complete",CancellationToken.None);await Until(()=>factory.Active==0,"cross transport cleanup");
  }
  foreach(var (name,sequence) in new[]{("duplicate","0"),("out-of-order","1"),("negative","-1"),("missing",(string?)null)}){
   var c=Camera("sequence-"+name);var id=await Start(op,c.Id);var transport=factory.Last;
   if(name=="duplicate"){using var first=await Put(op,id,"0");first.EnsureSuccessStatusCode();}
   using var rejected=await Put(op,id,sequence);check(rejected.StatusCode==HttpStatusCode.Conflict,"HTTP rejects "+name+" sequence");await Until(()=>transport.Disposed,"sequence closes session");check(transport.Frames.Count==(name=="duplicate"?1:0),"HTTP "+name+" sequence is never replayed or forwarded");
  }
  foreach(var (name,bytes,type,chunked,status) in new[]{("undersize",new byte[319],"application/octet-stream",false,HttpStatusCode.BadRequest),("nonmultiple",new byte[321],"application/octet-stream",false,HttpStatusCode.BadRequest),("empty",Array.Empty<byte>(),"application/octet-stream",false,HttpStatusCode.BadRequest),("known-oversize",new byte[3520],"application/octet-stream",false,HttpStatusCode.RequestEntityTooLarge),("chunked-oversize",new byte[3201],"application/octet-stream",true,HttpStatusCode.RequestEntityTooLarge),("wrong-mime",body,"text/plain",false,HttpStatusCode.UnsupportedMediaType)}){
   var c=Camera("body-"+name);var id=await Start(op,c.Id);var transport=factory.Last;using var response=await Put(op,id,"0",bytes,type,chunked);check(response.StatusCode==status,"HTTP rejects "+name+" PCM body");await Until(()=>transport.Disposed,"invalid body cleanup");check(transport.Frames.Count==0,"HTTP "+name+" body is bounded before native forwarding");
  }
  {
   var c=Camera("batch-limit");var id=await Start(op,c.Id);var transport=factory.Last;var batch=Enumerable.Repeat(body,10).SelectMany(x=>x).ToArray();using(var response=await Put(op,id,"0",batch))check(response.StatusCode==HttpStatusCode.NoContent&&transport.Frames.Count==10,"HTTP accepts exact3200byte maximum batch as ten PCM frames");
   using(var response=await Put(op,id,"1",batch))check(response.StatusCode==(HttpStatusCode)429,"HTTP rejects unpaced batch burst by realtime byte budget");await Until(()=>transport.Disposed,"burst cleanup");check(transport.Frames.Count==10,"HTTP rate rejection never forwards the rejected batch");
  }
  {
   var c=Camera("concurrent");factory.BlockWrites=true;var id=await Start(op,c.Id);var transport=factory.Last;factory.BlockWrites=false;var first=Put(op,id,"0");await transport.WriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
   using(var response=await Put(op,id,"1"))check(response.StatusCode==HttpStatusCode.Conflict,"HTTP allows only one in-flight upload for a camera");
   using(var response=await first)check(response.StatusCode==HttpStatusCode.Gone,"blocked HTTP native write has a bounded deadline");await Until(()=>transport.Disposed,"HTTP blocked write disposal");check(transport.WriteCanceled&&transport.Frames.Count==0,"HTTP blocked write is canceled and session disposed without PCM replay");
  }
  {
   var c=Camera("native-write-failure");factory.FailWrites=true;var id=await Start(op,c.Id);var transport=factory.Last;factory.FailWrites=false;using var response=await Put(op,id,"0");var text=await response.Content.ReadAsStringAsync();check(response.StatusCode==HttpStatusCode.ServiceUnavailable&&text.Contains("error")&&!text.Contains("NATIVE-SECRET-PATH"),"HTTP native write failure is generic and contains no transport internals");await Until(()=>transport.Disposed,"write failure disposal");
  }
  {
   var c=Camera("native-startup-failure");factory.FailOpen=true;using(var response=await Create(op,c.Id)){var text=await response.Content.ReadAsStringAsync();check(response.StatusCode==HttpStatusCode.ServiceUnavailable&&text.Contains("error")&&!text.Contains("NATIVE-SECRET-PATH"),"HTTP native startup failure is a generic503 before readiness");}factory.FailOpen=false;
   var id=await Start(op,c.Id);await Stop(op,id,factory.Last);check(true,"HTTP failed startup releases camera exclusivity");
  }
  foreach(var late in new[]{false,true}){
   var c=Camera(late?"cancel-late-creation":"cancel-creation");factory.BlockOpen=true;factory.ReturnAfterCancel=late;var count=factory.OpenCanceled;var created=factory.Created;using var cancel=new CancellationTokenSource();var creating=Create(op,c.Id,cancel.Token);await Until(()=>factory.Opening==1,"HTTP opening began");var watch=Stopwatch.StartNew();cancel.Cancel();try{using var ignored=await creating;throw new Exception("Canceled creation returned a response");}catch(OperationCanceledException){}
   await Until(()=>factory.Opening==0&&factory.Active==0,"HTTP canceled startup cleanup");factory.BlockOpen=false;factory.ReturnAfterCancel=false;
   check(factory.OpenCanceled==count+1&&watch.Elapsed<TimeSpan.FromMilliseconds(700),"HTTP aborted POST promptly cancels "+(late?"late-successful":"pending")+" native opening");
   if(late)check(factory.Created==created+1&&factory.Last.DisposeCalls==1&&factory.Last.Frames.Count==0,"HTTP late successful Open after aborted creation is disposed exactly once");
   var id=await Start(op,c.Id);await Stop(op,id,factory.Last);
  }
  {
   var c=Camera("idle");var id=await Start(op,c.Id);var transport=factory.Last;var watch=Stopwatch.StartNew();await Until(()=>transport.Disposed,"HTTP idle cleanup");check(watch.Elapsed<TimeSpan.FromSeconds(2),"HTTP lost creation response or abandoned session expires without any further request");using var response=await Put(op,id,"0");check(response.StatusCode==HttpStatusCode.NotFound,"HTTP expired session cannot resume microphone upload");
  }
  foreach(var kind in new[]{"role","stamp","disabled-user","camera-revision","camera-disabled"}){
   var name="http-revoke-"+kind;store.SaveUser(null,new(name,"operator",true,"fixture-password"));using var client=await Auth(name);var c=Camera("revoke-"+kind);var id=await Start(client,c.Id);var transport=factory.Last;using(var first=await Put(client,id,"0"))first.EnsureSuccessStatusCode();
   if(kind.StartsWith("camera-"))store.SaveCamera(c with{Name="revision changed",Enabled=kind!="camera-disabled"},null);
   else{var user=store.Users().Single(u=>u.Username==name);store.SaveUser(user.Id,new(user.Username,kind=="role"?"viewer":"operator",kind!="disabled-user",kind=="stamp"?"changed-password":null));}
   var watch=Stopwatch.StartNew();await Until(()=>transport.Disposed,"HTTP permission monitor");check(watch.Elapsed<TimeSpan.FromMilliseconds(250),"HTTP monitor revokes "+kind+" before the idle deadline without a new request");
  }
  {
   var c=Camera("maximum-duration");var id=await Start(op,c.Id);var transport=factory.Last;var watch=Stopwatch.StartNew();var sequence=0;
   while(!transport.Disposed){using var response=await Put(op,id,(sequence++).ToString());if(response.StatusCode!=HttpStatusCode.NoContent)break;await Task.Delay(60);}
   await Until(()=>transport.Disposed,"HTTP duration limit");check(watch.Elapsed>=TimeSpan.FromMilliseconds(1300)&&watch.Elapsed<TimeSpan.FromSeconds(3),"HTTP maximum duration ends continuing valid PCM without relying on request lifetime");
  }
  var shutdown=Camera("shutdown");await Start(op,shutdown.Id);return factory.Last;
 }
 sealed class FragmentedContent(byte[] bytes):HttpContent
 {
  protected override bool TryComputeLength(out long length){length=0;return false;}
  protected override async Task SerializeToStreamAsync(Stream stream,TransportContext? context){for(int offset=0;offset<bytes.Length;offset+=73){await stream.WriteAsync(bytes.AsMemory(offset,Math.Min(73,bytes.Length-offset)));await stream.FlushAsync();}}
 }
}
