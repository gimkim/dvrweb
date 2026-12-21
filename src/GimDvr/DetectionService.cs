using System.Diagnostics;
using System.Text.Json;

namespace GimDvr;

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
        var jobs=local.Select(_=>Task.CompletedTask).ToArray();
        RemoteDetection? remote=null;
        Task retry=Task.CompletedTask;
        (string Url,string? Secret) current=("",null);
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            do
            {
                var (settings,secret)=store.DetectionConfig(config);
                if(current!=(settings.RemoteUrl,secret))
                {
                    remote?.Dispose();
                    await retry;
                    remote=null;
                    current=(settings.RemoteUrl,secret);
                    if(settings.RemoteUrl!="" && secret!=null)
                    {
                        try
                        {
                            remote=new(settings.RemoteUrl,store.ReadMotionKey(settings.RemoteUrl,secret),
                                config["Dvr:DetectionRemoteCertificateSha256"],diagnostics.Write);
                            await remote.Probe(ct);
                        }
                        catch(Exception e) when(!ct.IsCancellationRequested){diagnostics.Write("remote_config_error",new{errorType=e.GetType().Name});}
                    }
                }
                // Retries must not stall the local queue when the network times out.
                if(retry.IsCompleted && remote?.Due(settings.RetrySeconds)==true)retry=remote.Probe(ct);
                var target=remote?.Available==true?remote:null;
                var limit=target==null?settings.Workers:settings.RemoteWorkers;
                var ready=File.Exists(python)&&File.Exists(model);
                for(int i=0;i<local.Length;i++)
                {
                    if((i>=settings.Workers || target!=null) && gates[i].Wait(0))
                    {
                        try{await local[i].DisposeAsync();}finally{gates[i].Release();}
                    }
                    if(jobs[i].IsCompleted)await jobs[i];
                }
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
                    var recording=store.ClaimDetection(Interlocked.Increment(ref scheduleTurn)%4==0);
                    if(recording==null){workerState="idle";break;}
                    jobs[lane]=ProcessClip(lane,recording,target,ct);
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

        async Task ProcessClip(int lane,Recording recording,RemoteDetection? target,CancellationToken ct)
        {
            workerState="processing";activeRecordings[lane]=recording.Id;
            var watch=Stopwatch.StartNew();
            diagnostics.Write("clip_start",new{lane,recordingId=recording.Id,cameraId=recording.CameraId,videoSeconds=recording.Duration,
                ageAtStartSeconds=Math.Round((DateTimeOffset.UtcNow-recording.Start.AddSeconds(recording.Duration)).TotalSeconds,2)});

            try
            {
                var result=target==null?null:await target.Analyze(recording,ct);
                if(result==null)
                {
                    ct.ThrowIfCancellationRequested();
                    if(!File.Exists(python)||!File.Exists(model))
                    {
                        store.SaveDetection(recording.Id,new("pending"));
                        return;
                    }
                    var slot=lane%concurrency;
                    await gates[slot].WaitAsync(ct);
                    try
                    {
                        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
                        timeout.CancelAfter(TimeSpan.FromMinutes(5));
                        var reply=await local[slot].Request(new{path=recording.Path,duration=recording.Duration,readrate=readRate},timeout.Token);
                        result=reply.Deserialize<DetectionResult>(Json)??throw new IOException("No result");
                    }
                    finally{gates[slot].Release();}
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
