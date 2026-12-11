using Android.Content;
using Android.Content.PM;
using Android.Media;
using Android.OS;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using OperationCanceledException=System.OperationCanceledException;
namespace GimDvr.AndroidApp;
public sealed class NativeTalk:IAsyncDisposable
{
    sealed class Run(CameraInfo camera,CancellationToken ct)
    {
        public readonly CameraInfo Camera=camera;
        public readonly CancellationTokenSource Stop=CancellationTokenSource.CreateLinkedTokenSource(ct);
        public readonly ConcurrentQueue<byte[]> Queue=new();
        public readonly SemaphoreSlim Available=new(0);
        public readonly TaskCompletionSource Closed=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public AudioRecord? Recorder;
        public Task? Capture,Send;
        public string? Session;
        public int Buffered,Closing;
    }
    readonly Context context;
    readonly DvrApi api;
    readonly SemaphoreSlim startGate=new(1,1);
    readonly Handler ui=new(Looper.MainLooper!);
    Run? current;
    public bool IsActive=>current is {Closing:0};
    public string? CameraId=>current?.Camera.Id;
    public event Action<string>? StateChanged,Error;
    public NativeTalk(Context context,DvrApi api){this.context=context.ApplicationContext!;this.api=api;}
    void State(string text)=>ui.Post(()=>StateChanged?.Invoke(text));
    void Fail(string text)=>ui.Post(()=>Error?.Invoke(text));
    public async Task Start(CameraInfo camera,CancellationToken ct=default)
    {
        await startGate.WaitAsync(ct);Run? run=null;
        try
        {
            await Stop();
            if(api.User?.CanControl!=true)throw new UnauthorizedAccessException("ไม่มีสิทธิ์พูดกับกล้อง");
            if(context.CheckSelfPermission(global::Android.Manifest.Permission.RecordAudio)!=Permission.Granted)throw new UnauthorizedAccessException("กรุณาอนุญาตใช้ไมโครโฟน");
            run=new(camera,ct);run.Stop.CancelAfter(TimeSpan.FromMinutes(2));current=run;var token=run.Stop.Token;State("กำลังเปิดช่องพูด…");
            var capability=await api.Get("cameras/"+Uri.EscapeDataString(camera.Id)+"/talk-capability",token);
            if(!capability.Flag("supported"))throw new IOException(capability.Text("reason","กล้องยังไม่รองรับการพูด"));
            var ready=await api.Post("cameras/"+Uri.EscapeDataString(camera.Id)+"/talk-sessions",null,token);var id=ready.Text("session");
            if(Regex.IsMatch(id,"^[a-f0-9]{32}$"))run.Session=id;
            if(!ready.Flag("ready")||ready.Number("sampleRate")!=8000||!Regex.IsMatch(id,"^[a-f0-9]{32}$"))throw new IOException("ข้อมูลช่องพูดไม่ถูกต้อง");
            if(token.IsCancellationRequested||!ReferenceEquals(current,run)){await Delete(id);token.ThrowIfCancellationRequested();return;}
            if(!NativeAudioRoute.Acquire(context,"talk"))throw new IOException("มีแอปอื่นกำลังใช้เสียงอยู่");
            var rate=0;var minimum=0;
            foreach(var candidate in new[]{8000,16000,48000,44100}){var size=AudioRecord.GetMinBufferSize(candidate,ChannelIn.Mono,global::Android.Media.Encoding.Pcm16bit);if(size>0){rate=candidate;minimum=size;break;}}
            if(rate==0)throw new IOException("อุปกรณ์ไม่รองรับรูปแบบไมโครโฟน");
            run.Recorder=new AudioRecord(AudioSource.VoiceCommunication,rate,ChannelIn.Mono,global::Android.Media.Encoding.Pcm16bit,Math.Max(rate/5,minimum*2));
            if(run.Recorder.State!=global::Android.Media.State.Initialized)throw new IOException("เปิดไมโครโฟนไม่สำเร็จ");
            token.ThrowIfCancellationRequested();run.Recorder.StartRecording();NativeAudioRoute.Lost+=AudioLost;
            var owned=run;run.Capture=Task.Run(()=>Capture(owned,rate,token));run.Send=Task.Run(()=>Send(owned,token));
            State("กำลังพูด · แตะหยุด");_ = Complete(run,token);
        }
        catch(Exception ex)
        {
            if(run is not null){Interlocked.CompareExchange(ref current,null,run);await Close(run);}
            if(ex is not OperationCanceledException){Fail(ex.Message);throw;}
        }
        finally{startGate.Release();}
    }
    void Capture(Run run,int rate,CancellationToken ct)
    {
        var pcm=new NativePcm(rate);var input=new byte[rate/50*2];
        try
        {
            while(!ct.IsCancellationRequested)
            {
                var offset=0;
                while(offset<input.Length&&!ct.IsCancellationRequested){var count=run.Recorder!.Read(input,offset,input.Length-offset);if(count<=0){if(ct.IsCancellationRequested)return;throw new IOException("อ่านไมโครโฟนไม่สำเร็จ");}offset+=count;}
                if(ct.IsCancellationRequested)return;
                pcm.Feed(input,frame=>{if(Interlocked.Add(ref run.Buffered,320)>6400){Interlocked.Add(ref run.Buffered,-320);throw new IOException("เครือข่ายส่งเสียงไม่ทัน กรุณาพูดใหม่");}run.Queue.Enqueue(frame);run.Available.Release();});
            }
        }
        catch(Exception ex){if(!ct.IsCancellationRequested)Fail(ex.Message);run.Stop.Cancel();}
        finally{Array.Clear(input);}
    }
    async Task Send(Run run,CancellationToken ct)
    {
        ulong sequence=0;
        try
        {
            while(!ct.IsCancellationRequested)
            {
                await run.Available.WaitAsync(ct);
                if(Volatile.Read(ref run.Buffered)<1600)await Task.Delay(80,ct);
                var frames=new List<byte[]>(10);while(frames.Count<10&&run.Queue.TryDequeue(out var frame))frames.Add(frame);
                if(frames.Count==0)continue;
                var body=new byte[frames.Count*320];for(var i=0;i<frames.Count;i++)Buffer.BlockCopy(frames[i],0,body,i*320,320);
                try{await api.UploadAudio(run.Session!,sequence++,body,ct);}finally{Interlocked.Add(ref run.Buffered,-body.Length);Array.Clear(body);foreach(var frame in frames)Array.Clear(frame);}
            }
        }
        catch(Exception ex){if(!ct.IsCancellationRequested)Fail(ex.Message);run.Stop.Cancel();}
    }
    async Task Complete(Run run,CancellationToken ct)
    {
        try{await Task.WhenAny(run.Capture!,run.Send!,Task.Delay(Timeout.Infinite,ct));}catch(OperationCanceledException){}
        Interlocked.CompareExchange(ref current,null,run);await Close(run);
    }
    void AudioLost(){var run=current;if(run is not null)run.Stop.Cancel();}
    public async Task Stop(){var run=Interlocked.Exchange(ref current,null);if(run is not null)await Close(run);}
    async Task Close(Run run)
    {
        if(Interlocked.CompareExchange(ref run.Closing,1,0)!=0){await run.Closed.Task;return;}
        try
        {
            run.Stop.Cancel();NativeAudioRoute.Lost-=AudioLost;
            if(run.Recorder is not null)try{run.Recorder.Stop();}catch{}
            if(run.Capture is not null&&run.Send is not null)try{await Task.WhenAll(run.Capture,run.Send).WaitAsync(TimeSpan.FromSeconds(1));}catch{}
            if(run.Recorder is not null){try{run.Recorder.Release();}catch{}run.Recorder.Dispose();run.Recorder=null;}
            NativeAudioRoute.Release("talk");
            while(run.Queue.TryDequeue(out var frame))Array.Clear(frame);
            if(run.Session is not null)await Delete(run.Session);
            State("หยุดพูดแล้ว");
        }
        finally{run.Stop.Dispose();run.Available.Dispose();run.Closed.TrySetResult();}
    }
    async Task Delete(string id){try{using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(3));await api.Delete("talk-sessions/"+id,timeout.Token);}catch{}}
    public async ValueTask DisposeAsync(){await Stop();startGate.Dispose();ui.Dispose();}
}
