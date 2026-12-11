using GimDvr.AndroidApp;
using System.Text.Json;

var passed=0;
void Check(bool ok,string name){if(!ok)throw new InvalidOperationException(name);Console.WriteLine("PASS "+name);passed++;}
void Reject(Action action,string name){try{action();throw new InvalidOperationException(name);}catch(ArgumentException){Check(true,name);}}
var start=DateTimeOffset.Parse("2026-11-10T10:00:00+07:00");
NativeRecording Row(string id,bool? motion=null,bool? human=null,string state="pending",int second=0)=>new(id,"camera","Camera",start.AddSeconds(second),60,100,state,motion,human);
var unknown=Row("unknown");var no=Row("no",false,false,"complete");var motion=Row("motion",true,false,"complete");var human=Row("human",false,true,"complete");var partial=Row("partial",true,null,"partial");
Check(NativeRecordingLogic.Matches(unknown,false,false)&&NativeRecordingLogic.Matches(no,false,false),"no filter retains unknown and negative results");
Check(!NativeRecordingLogic.Matches(unknown,true,false)&&!NativeRecordingLogic.Matches(no,true,true),"selected filters exclude unknown and negative evidence");
Check(NativeRecordingLogic.Matches(motion,true,false)&&!NativeRecordingLogic.Matches(human,true,false),"Motion requires positive motion evidence");
Check(NativeRecordingLogic.Matches(human,false,true)&&!NativeRecordingLogic.Matches(motion,false,true),"Human requires positive human evidence");
Check(NativeRecordingLogic.Matches(human,true,true)&&NativeRecordingLogic.Matches(motion,true,true),"both selected uses positive OR semantics");
Check(NativeRecordingLogic.Matches(partial,true,true),"positive partial evidence is retained without claiming complete coverage");
var export=NativeRecordingLogic.ExportIds(new[]{Row("c",true,null,second:30),Row("b",true,null),Row("a",false,true),Row("b",true,null),unknown},true,true);
Check(export.SequenceEqual(new[]{"a","b","c"}),"export snapshots positive IDs across ordered results and deduplicates");
Check(NativeRecordingLogic.StartOffset(motion,start.AddSeconds(20))==20&&NativeRecordingLogic.EndOffset(motion,start.AddSeconds(45))==45,"playback trims only selected clip boundaries");
Check(NativeRecordingLogic.StartOffset(motion,start.AddMinutes(-1))==0&&NativeRecordingLogic.EndOffset(motion,start.AddHours(1))==60,"playback offsets clamp to original media duration");
var path=NativeRecordingLogic.RangePath("front&door",start,start.AddHours(1),1000);
Check(path.Contains("camera=front%26door")&&path.Contains("offset=1000")&&path.Contains("03%3A00%3A00"),"range query escapes camera, emits UTC and preserves pagination");
Check(NativeRecordingLogic.RangePath("x",start,start.AddHours(1),0)==NativeRecordingLogic.RangePath("x",start.ToUniversalTime(),start.AddHours(1).ToUniversalTime(),0),"equivalent timezone offsets yield the same search interval");
Reject(()=>NativeRecordingLogic.RangePath("",start,start.AddHours(1),0),"empty camera rejected");
Reject(()=>NativeRecordingLogic.RangePath("x",start,start,0),"empty time range rejected");
Reject(()=>NativeRecordingLogic.RangePath("x",start,start.AddSeconds(-1),0),"reversed time range rejected");
Reject(()=>NativeRecordingLogic.RangePath("x",start,start.AddHours(1),-1),"negative pagination rejected");
var pages=new List<int>();var progress=new List<int>();
var all=await NativeRecordingLogic.FetchAll((offset,ct)=>{pages.Add(offset);IReadOnlyList<NativeRecording> rows=Enumerable.Range(offset,Math.Min(1000,2001-offset)).Select(i=>Row("id"+i,second:i)).ToArray();return Task.FromResult(rows);},CancellationToken.None,n=>progress.Add(n));
Check(pages.SequenceEqual(new[]{0,1000,2000})&&all.Count==2001&&progress.SequenceEqual(new[]{1000,2000,2001}),"search fetches all1000-item pages before completing");
Check(all[0].Id=="id0"&&all[^1].Id=="id2000","all-page results remain chronologically ordered");
using(var stop=new CancellationTokenSource())
{
    var calls=0;try{await NativeRecordingLogic.FetchAll((offset,ct)=>{calls++;IReadOnlyList<NativeRecording> rows=Enumerable.Range(0,1000).Select(i=>Row("id"+i)).ToArray();return Task.FromResult(rows);},stop.Token,_=>stop.Cancel());throw new Exception("Cancellation ignored");}catch(OperationCanceledException){Check(calls==1,"canceled search cannot fetch subsequent pages or produce partial success");}
}
using(var json=JsonDocument.Parse("{\"id\":\"clip\",\"cameraId\":\"c\",\"cameraName\":\"C\",\"start\":\"2026-11-10T10:00:00+07:00\",\"duration\":60,\"bytes\":100}"))
{
    var parsed=NativeRecording.Parse(json.RootElement);Check(parsed.Motion is null&&parsed.Human is null&&parsed.DetectionState=="pending","absent detection metadata remains unknown");
    Check(parsed.Start==start,"recording timestamps preserve their instant");
}
using(var json=JsonDocument.Parse("{\"id\":\"clip\",\"cameraId\":\"c\",\"cameraName\":\"C\",\"start\":\"2026-11-10T10:00:00+07:00\",\"duration\":60,\"bytes\":100,\"detection\":{\"state\":\"complete\",\"motion\":false,\"human\":true}}"))
{var parsed=NativeRecording.Parse(json.RootElement);Check(parsed.Motion==false&&parsed.Human==true,"positive and explicit negative detection flags remain distinct");}
Check(NativeRecordingLogic.ValidDownloadPath("recordings/abc_123-DEF/download","video/mp4"),"catalogued MP4 download route allowed");
var job=new string('a',32);Check(NativeRecordingLogic.ValidDownloadPath("recording-exports/"+job+"/download","video/x-matroska")&&NativeRecordingLogic.ExportId("recording-exports/"+job+"/download")==job,"owned MKV route and cleanup ID allowed");
foreach(var bad in new[]{"https://evil.invalid/recordings/x/download","../recordings/x/download","recordings/x/download?next=evil","recordings/x/download\n","recordings/x%2f../download","recordings/x/video","/recordings/x/download","recordings/x/download#evil"})Check(!NativeRecordingLogic.ValidDownloadPath(bad,"video/mp4"),"reject untrusted/non-download route: "+bad.Replace("\n","newline"));
Check(!NativeRecordingLogic.ValidDownloadPath("recordings/x/download","image/jpeg")&&!NativeRecordingLogic.ValidDownloadPath("recording-exports/"+job+"/download","video/mp4"),"MIME must match the validated resource class");
var safe=NativeRecordingLogic.SafeName("../../ภาพ กล้อง.mp4","mp4");Check(!safe.Contains('/')&&!safe.Contains('\\')&&safe.EndsWith(".mp4"),"SAF suggested names cannot inject filesystem paths");
Console.WriteLine($"{passed} native recording logic checks passed; no Android, camera, browser or production connection.");
