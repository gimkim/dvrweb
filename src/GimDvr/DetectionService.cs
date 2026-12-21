using System.Diagnostics;
using System.Text.Json;

namespace GimDvr;

public sealed record DetectionStatus(string Revision,DateTimeOffset Updated,string Route,int? RemoteCapacity,
    RemoteDetection.Check? Connection,int RemoteJobs,int LocalJobs,DateTimeOffset? LastRemoteSuccess)
{
    public static DetectionStatus? Read(Paths paths,Store store,IConfiguration config)
    {
        var revision=store.DetectionConfig(config).Revision;
        try
        {
            using var file=new FileStream(Path.Combine(paths.Runtime,"detection-status.json"),
                FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            var status=JsonSerializer.Deserialize<DetectionStatus>(file);
            return status?.Revision==revision && DateTimeOffset.UtcNow-status.Updated<TimeSpan.FromSeconds(20)
                ? status : null;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){return null;}
    }
}

// Completed files reuse the recorder input with no extra camera connection or video encoding.
// Bounded persistent detector lanes; one owner lock excludes IIS recycle overlap.
public sealed class DetectionService(Store store,Paths paths,IConfiguration config,ILogger<DetectionService> log):BackgroundService
{
    static readonly JsonSerializerOptions Json=new(){PropertyNameCaseInsensitive=true};
    readonly DetectionLog diagnostics=new(Path.Combine(paths.Data,"logs","detection"),log);
    readonly Stopwatch uptime=Stopwatch.StartNew();
    readonly object metricsGate=new();
    long completed,partial,failed;
    double completedVideoSeconds,totalWorkSeconds,lastVideoSeconds,lastSummarySeconds;
    string workerState="starting";
    readonly System.Collections.Concurrent.ConcurrentDictionary<int,string> activeRecordings=new();
    int scheduleTurn;
    double readRate=>store.DetectionSettings(config).ReadRate;
    int concurrency=>store.DetectionSettings(config).Workers;
    void Summary()
    {
        object stats;
        lock(metricsGate)
        {
            var elapsed=uptime.Elapsed.TotalSeconds;var window=elapsed-lastSummarySeconds;
            stats=new{workerState=activeRecordings.IsEmpty?workerState:"processing",concurrency,readRate,activeJobs=activeRecordings.Count,currentRecordings=activeRecordings.Values.ToArray(),uptimeSeconds=Math.Round(elapsed,2),windowSeconds=Math.Round(window,2),completed,partial,failed,
                completedVideoSeconds=Math.Round(completedVideoSeconds,2),totalWorkSeconds=Math.Round(totalWorkSeconds,2),
                completedVideoSecondsPerWallSecond=window>0?Math.Round((completedVideoSeconds-lastVideoSeconds)/window,3):0,
                lifetimeVideoSecondsPerWallSecond=elapsed>0?Math.Round(completedVideoSeconds/elapsed,3):0};
            lastVideoSeconds=completedVideoSeconds;lastSummarySeconds=elapsed;
        }
        try{diagnostics.Write("summary",new{stats,queue=store.DetectionQueueSnapshot()});}
        catch(Exception e){diagnostics.Write("summary_error",new{errorType=e.GetType().Name});}
    }
    async Task Heartbeat(CancellationToken ct)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(60));
        try{while(await timer.WaitForNextTickAsync(ct))Summary();}catch(OperationCanceledException) when(ct.IsCancellationRequested){}
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        diagnostics.Write("service_start",new{externalMedia=paths.ExternalMedia,enabled=config.GetValue<bool?>("Dvr:DetectionEnabled")!=false,preferredDevice=config["Dvr:DetectionDevice"]??"GPU"});
        if(paths.ExternalMedia){diagnostics.Write("service_skipped",new{reason="external_media_owner"});return;}
        var runtime=config["Dvr:DetectionRuntime"]??Path.Combine(Path.GetDirectoryName(paths.Data)!,"GimDvrDetection");
        var python=Path.Combine(runtime,"python.exe");
        if(config.GetValue<bool?>("Dvr:DetectionEnabled")==false){diagnostics.Write("service_skipped",new{reason="disabled"});return;}
        var script=Path.Combine(AppContext.BaseDirectory,"Detection","detect.py");
        var model=Path.Combine(runtime,"models","person.xml");
        Directory.CreateDirectory(paths.Runtime);
        using var heartbeatStop=CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var heartbeat=Heartbeat(heartbeatStop.Token);
        Summary();
        try
        {
        while(!stoppingToken.IsCancellationRequested)
        {
            try
            {
                workerState="waiting_owner";
                using var gate=new FileStream(Path.Combine(paths.Runtime,"detection.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
                diagnostics.Write("owner_acquired",new{});
                store.ResetInterruptedDetections();
                await Schedule(python,script,model,stoppingToken);
            }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception e){workerState="retrying";diagnostics.Write("worker_error",new{errorType=e.GetType().Name});log.LogWarning("Detection worker unavailable ({Type}); retrying",e.GetType().Name);}
            try{await Task.Delay(TimeSpan.FromSeconds(15),stoppingToken);}catch(OperationCanceledException){break;}
        }
        }
        finally{heartbeatStop.Cancel();await heartbeat;workerState="stopped";Summary();diagnostics.Write("service_stop",new{});}
    }

    // Only the scheduler claims recordings. Each local process has its own gate so
    // simultaneous remote failures still respect the NAS limit.
    async Task Schedule(string python,string script,string model,CancellationToken ct)
    {
        var local=Enumerable.Range(0,4).Select(_=>new DetectionProcess(python,script,model,paths.Ffmpeg,
            config["Dvr:DetectionDevice"]??"GPU",events:diagnostics.Write)).ToArray();
        var gates=local.Select(_=>new SemaphoreSlim(1,1)).ToArray();
        var jobs=Enumerable.Repeat(Task.CompletedTask,DetectionSettings.MaxRemoteWorkers).ToArray();
        bool checkedUpgrade=false;
        RemoteDetection? remote=null;
        Task retry=Task.CompletedTask;
        string? revision=null;
        (string Url,string? Secret) destination=("",null);
        int remoteJobs=0,localJobs=0;
        var statusFile=Path.Combine(paths.Runtime,"detection-status.json");
        RemoteDetection.Check? configError=null;
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            do
            {
                var (settings,secret,nextRevision)=store.DetectionConfig(config);
                if(revision!=nextRevision)
                {
                    await retry;
                    if(destination!=(settings.RemoteUrl,secret))
                    {
                        destination=(settings.RemoteUrl,secret);
                        remote?.Dispose();
                        remote=null;
                    }
                    revision=nextRevision;
                    configError=null;
                    if(settings.RemoteUrl!="")
                    {
                        try
                        {
                            if(secret==null)throw new InvalidOperationException();
                            remote??=new(settings.RemoteUrl,store.ReadMotionKey(settings.RemoteUrl,secret),
                                config["Dvr:DetectionRemoteCertificateSha256"],diagnostics.Write);
                            await remote.Probe(ct);
                        }
                        catch(Exception e) when(!ct.IsCancellationRequested)
                        {
                            configError=new(false,DateTimeOffset.UtcNow,"อ่านค่าบริการไม่ได้ กรุณาบันทึก URL และ API Key อีกครั้ง");
                            diagnostics.Write("remote_config_error",new{errorType=e.GetType().Name});
                        }
                    }
                }
                // Retries must not stall the local queue when the network times out.
                if(retry.IsCompleted && remote!=null && (remote.Due(settings.RetrySeconds)||remote.ShouldRefresh))
                    retry=remote.Probe(ct);
                var target=remote?.Available==true?remote:null;
                var limit=target==null?settings.Workers:Math.Min(settings.RemoteWorkers,target.Capacity);
                if(!checkedUpgrade && target is {AnalysisRevision:>=2})
                {
                    if(jobs.Any(job=>!job.IsCompleted))continue;
                    var count=store.RetryLegacyDetections();
                    if(count>0)diagnostics.Write("remote_upgrade_retry",new{count});
                    checkedUpgrade=true;
                }
                var ready=File.Exists(python)&&File.Exists(model);
                var paused=settings.RemoteUrl!="" && settings.PauseWhenOffline && target==null;
                var route=target!=null?"remote":paused?"paused":ready?"local":"unavailable";
                var status=new DetectionStatus(revision,DateTimeOffset.UtcNow,route,target?.Capacity,configError??remote?.LastCheck,
                    Volatile.Read(ref remoteJobs),Volatile.Read(ref localJobs),remote?.LastSuccess);
                try
                {
                    File.WriteAllText(statusFile+".tmp",JsonSerializer.Serialize(status));
                    File.Move(statusFile+".tmp",statusFile,true);
                }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException)
                {
                    log.LogDebug("Cannot publish detection status: {Type}",e.GetType().Name);
                }
                for(int i=0;i<local.Length;i++)
                {
                    if((i>=settings.Workers || target!=null) && gates[i].Wait(0))
                    {
                        try{await local[i].DisposeAsync();}finally{gates[i].Release();}
                    }
                }
                foreach(var job in jobs)if(job.IsCompleted)await job;
                if(paused){workerState="paused";continue;}
                if(target==null&&!ready)
                {
                    if(workerState!="waiting_runtime")diagnostics.Write("runtime_missing",new{pythonPresent=File.Exists(python),modelPresent=File.Exists(model)});
                    workerState="waiting_runtime";
                    continue;
                }
                var free=limit-jobs.Count(job=>!job.IsCompleted);
                for(int lane=0;lane<limit && free>0;lane++)
                {
                    if(!jobs[lane].IsCompleted)continue;
                    ct.ThrowIfCancellationRequested();
                    if(target is {Available:false})break;
                    var recording=store.ClaimDetection(Interlocked.Increment(ref scheduleTurn)%4==0);
                    if(recording==null){workerState="idle";break;}
                    jobs[lane]=ProcessClip(lane,recording,target,settings.PauseWhenOffline,ct);
                    free--;
                }
            }while(await timer.WaitForNextTickAsync(ct));
        }
        finally
        {
            try{await Task.WhenAll(jobs.Append(retry));}
            finally
            {
                remote?.Dispose();
                foreach(var detector in local)await detector.DisposeAsync();
                foreach(var gate in gates)gate.Dispose();
            }
        }

        async Task ProcessClip(int lane,Recording recording,RemoteDetection? target,bool remoteOnly,CancellationToken ct)
        {
            workerState="processing";activeRecordings[lane]=recording.Id;
            var watch=Stopwatch.StartNew();
            diagnostics.Write("clip_start",new{lane,recordingId=recording.Id,cameraId=recording.CameraId,videoSeconds=recording.Duration,
                ageAtStartSeconds=Math.Round((DateTimeOffset.UtcNow-recording.Start.AddSeconds(recording.Duration)).TotalSeconds,2)});

            try
            {
                DetectionResult? result=null;
                if(target!=null)
                {
                    Interlocked.Increment(ref remoteJobs);
                    try{result=await target.Analyze(recording,ct,remoteOnly);}
                    finally{Interlocked.Decrement(ref remoteJobs);}
                }
                if(result==null)
                {
                    ct.ThrowIfCancellationRequested();
                    if(target!=null && store.DetectionSettings(config) is {PauseWhenOffline:true,RemoteUrl.Length:>0})
                    {
                        if(recording.Duration is <=0 or >180 || recording.Bytes>256L*1024*1024)
                            store.SaveDetection(recording.Id,new("error",Error:"remote_clip_limit"));
                        else store.DeferDetection(recording.Id);
                        return;
                    }
                    if(!File.Exists(python)||!File.Exists(model))
                    {
                        store.SaveDetection(recording.Id,new("pending"));
                        return;
                    }
                    var slot=lane%concurrency;
                    await gates[slot].WaitAsync(ct);
                    Interlocked.Increment(ref localJobs);
                    try
                    {
                        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
                        timeout.CancelAfter(TimeSpan.FromMinutes(5));
                        var reply=await local[slot].Request(new{path=recording.Path,duration=recording.Duration,readrate=readRate},timeout.Token);
                        result=reply.Deserialize<DetectionResult>(Json)??throw new IOException("No result");
                    }
                    finally{Interlocked.Decrement(ref localJobs);gates[slot].Release();}
                }
                store.SaveDetection(recording.Id,result);
                lock(metricsGate){totalWorkSeconds+=watch.Elapsed.TotalSeconds;if(result.State=="complete"){completed++;completedVideoSeconds+=recording.Duration;}else if(result.State=="partial")partial++;else failed++;}
                diagnostics.Write("clip_finish",new{lane,recordingId=recording.Id,cameraId=recording.CameraId,videoSeconds=recording.Duration,
                    elapsedSeconds=Math.Round(watch.Elapsed.TotalSeconds,3),videoSecondsPerWorkSecond=Math.Round(recording.Duration/Math.Max(watch.Elapsed.TotalSeconds,0.001),3),result});
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested){diagnostics.Write("clip_cancelled",new{lane,recordingId=recording.Id,elapsedSeconds=watch.Elapsed.TotalSeconds});store.SaveDetection(recording.Id,new("pending"));throw;}
            catch(Exception e){lock(metricsGate){failed++;totalWorkSeconds+=watch.Elapsed.TotalSeconds;}diagnostics.Write("clip_error",new{lane,recordingId=recording.Id,elapsedSeconds=watch.Elapsed.TotalSeconds,errorType=e.GetType().Name,timeout=e is OperationCanceledException});store.SaveDetection(recording.Id,new("error",Error:"worker_failed"));}
            finally{activeRecordings.TryRemove(lane,out _);}
            workerState="between_clips";
        }
    }
}
