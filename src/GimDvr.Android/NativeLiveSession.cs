using System.Text.RegularExpressions;

namespace GimDvr.AndroidApp;

public sealed class NativeLiveSession:IAsyncDisposable
{
    readonly DvrApi api;
    readonly NativeCameraView view;
    readonly CameraInfo camera;
    readonly CancellationTokenSource lifetime=new();
    readonly CancellationToken lifetimeToken;
    CancellationTokenSource? attempt;
    string? session;
    int generation,retries;
    bool started,stopped,listening,retrying;
    public bool IsListening=>listening;
    public bool HasFrame{get;private set;}
    public event Action<bool>? ListeningChanged;
    public event Action<string>? Status,Error;
    public NativeLiveSession(DvrApi api,NativeCameraView view,CameraInfo camera){this.api=api;this.view=view;this.camera=camera;lifetimeToken=lifetime.Token;}
    public Task Start()
    {
        if(started||stopped)return Task.CompletedTask;started=true;
        view.OfferCreated+=Offer;view.StateChanged+=State;view.Error+=Failed;NativeAudioRoute.Lost+=AudioLost;
        Begin();return Task.CompletedTask;
    }
    void Begin()
    {
        if(stopped)return;attempt?.Cancel();attempt?.Dispose();attempt=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);generation++;
        HasFrame=false;view.SetListening(listening);Status?.Invoke("");view.Connect();
    }
    async void Offer(string sdp)
    {
        var current=generation;var cancellation=attempt;if(stopped||cancellation is null)return;
        string? created=null;
        try
        {
            await api.Post("cameras/"+Uri.EscapeDataString(camera.Id)+"/watch?mode=overview",null,cancellation.Token);
            var answer=await api.Post("cameras/"+Uri.EscapeDataString(camera.Id)+"/webrtc",new{sdp},cancellation.Token);
            created=answer.Text("session");var remote=answer.Text("sdp");
            if(!Regex.IsMatch(created,"^[a-f0-9]{32}$")||!remote.StartsWith("v=0",StringComparison.Ordinal))throw new IOException("ข้อมูลภาพสดไม่ถูกต้อง");
            if(stopped||current!=generation){await Delete(created);return;}
            session=created;created=null;view.SetAnswer(remote,answer.Flag("audio")||remote.Contains(" opus/48000",StringComparison.OrdinalIgnoreCase));_ = Lease(current,session,cancellation.Token);
        }
        catch(OperationCanceledException)when(cancellation.IsCancellationRequested){}
        catch(Exception ex){if(!stopped&&current==generation)Failed(ex.Message);}
        finally{if(created is not null)await Delete(created);}
    }
    async Task Lease(int current,string id,CancellationToken ct)
    {
        try{while(!ct.IsCancellationRequested){await Task.Delay(3000,ct);await api.Put("webrtc/"+Uri.EscapeDataString(id),null,ct);}}
        catch(OperationCanceledException)when(ct.IsCancellationRequested){}
        catch(Exception ex){if(!stopped&&current==generation)Failed(ex.Message);}
    }
    void State(string state)
    {
        if(stopped)return;
        if(state=="live"){HasFrame=true;retries=0;Status?.Invoke("live");}
        else if(state is "connecting" or "disconnected")Status?.Invoke("");
        if(state=="live"&&listening)view.SetListening(true);
    }
    async void Failed(string message)
    {
        if(stopped||retrying)return;retrying=true;attempt?.Cancel();generation++;
        var previous=session;session=null;if(previous is not null)await Delete(previous);
        Error?.Invoke(string.IsNullOrEmpty(message)?"เชื่อมต่อภาพสดใหม่":message);Status?.Invoke("");
        try{await Task.Delay(Math.Min(15000,3000*(1<<Math.Min(retries++,3))),lifetimeToken);if(!stopped)Begin();}
        catch(OperationCanceledException){}
        finally{retrying=false;}
    }
    public void SetListening(bool enabled)
    {
        if(stopped)return;
        if(enabled&&!NativeAudioRoute.Acquire(view.Context!,"listen:"+camera.Id)){Error?.Invoke("ขณะนี้เปิดเสียงไม่ได้ มีการใช้เสียงในแอปอื่น");return;}
        listening=enabled;view.SetListening(enabled);if(!enabled)NativeAudioRoute.Release("listen:"+camera.Id);ListeningChanged?.Invoke(enabled);
    }
    void AudioLost(){SetListening(false);Status?.Invoke("");}
    public void Snapshot(){if(!stopped&&HasFrame)view.RequestSnapshot();}
    async Task Delete(string id)
    {
        if(!Regex.IsMatch(id,"^[a-f0-9]{32}$"))return;
        try{using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(2));await api.Delete("webrtc/"+id,timeout.Token);}catch{}
    }
    public async Task StopAsync()
    {
        if(stopped)return;stopped=true;generation++;lifetime.Cancel();attempt?.Cancel();
        view.OfferCreated-=Offer;view.StateChanged-=State;view.Error-=Failed;NativeAudioRoute.Lost-=AudioLost;
        listening=false;view.SetListening(false);NativeAudioRoute.Release("listen:"+camera.Id);view.Release();
        var previous=session;session=null;if(previous is not null)await Delete(previous);
        attempt?.Dispose();lifetime.Dispose();
    }
    public async ValueTask DisposeAsync()=>await StopAsync();
}
