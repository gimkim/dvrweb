using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using System.Collections.Concurrent;
using System.Net;
using Environment=System.Environment;

namespace GimDvr.AndroidApp;

[Service(Exported=false,ForegroundServiceType=ForegroundService.TypeDataSync)]
public sealed class NativeDownloadService:Service
{
    const string Channel="gimdvr.downloads",Cancel="gimdvr.download.cancel";
    sealed class Job(string path,string url,string mime,string name,string destination,IReadOnlyDictionary<string,string> headers,Action<bool>? completed)
    {
        public readonly string Id=Guid.NewGuid().ToString("N"),Path=path,Url=url,Mime=mime,Name=name,Destination=destination;
        public readonly IReadOnlyDictionary<string,string> Headers=headers.ToDictionary(x=>x.Key,x=>x.Value,StringComparer.OrdinalIgnoreCase);
        public readonly Action<bool>? Completed=completed;
        public readonly CancellationTokenSource Stop=new(TimeSpan.FromMinutes(30));
        public readonly int Notification=Interlocked.Increment(ref nextNotification);
        public long Bytes,Total;
        public int Started;
    }
    static readonly ConcurrentDictionary<string,Job> Jobs=new();
    static int nextNotification=6000;
    int foregroundId;
    public static void Enqueue(Context context,string path,string url,string mime,string name,string destination,IReadOnlyDictionary<string,string> headers,Action<bool>? completed)
    {
        if(!NativeRecordingLogic.ValidDownloadPath(path,mime)||!Uri.TryCreate(url,UriKind.Absolute,out var uri)||uri.Scheme!="https"||uri.Host!=DvrApi.BaseUri.Host||uri.Port!=443||uri.AbsolutePath!=new Uri(DvrApi.BaseUri,"api/"+path).AbsolutePath||uri.Query.Length>0||uri.Fragment.Length>0)throw new ArgumentException("Invalid native download");
        if(Jobs.Count>=3)throw new InvalidOperationException("กำลังดาวน์โหลดเต็มจำนวนแล้ว");
        var job=new Job(path,url,mime,name,destination,headers,completed);if(!Jobs.TryAdd(job.Id,job))throw new IOException();
        try{var intent=new Intent(context,typeof(NativeDownloadService));intent.PutExtra("job",job.Id);context.StartForegroundService(intent);}
        catch{Jobs.TryRemove(job.Id,out _);job.Stop.Dispose();throw;}
    }
    public static void CancelAll(Context context){foreach(var job in Jobs.Values)try{job.Stop.Cancel();}catch(ObjectDisposedException){}}
    public override IBinder? OnBind(Intent? intent)=>null;
    public override StartCommandResult OnStartCommand(Intent? intent,StartCommandFlags flags,int startId)
    {
        EnsureChannel();var id=intent?.GetStringExtra("job");
        if(intent?.Action==Cancel){if(id is not null&&Jobs.TryGetValue(id,out var canceled))canceled.Stop.Cancel();return StartCommandResult.NotSticky;}
        if(id is null||!Jobs.TryGetValue(id,out var job)){if(Jobs.IsEmpty)StopSelf();return StartCommandResult.NotSticky;}
        if(Interlocked.Exchange(ref job.Started,1)!=0)return StartCommandResult.NotSticky;
        if(foregroundId==0){foregroundId=job.Notification;StartForeground(job.Notification,Build(job,"เริ่มดาวน์โหลด…",false));}
        _ = Run(job);return StartCommandResult.NotSticky;
    }
    void EnsureChannel()=>((NotificationManager)GetSystemService(NotificationService)!).CreateNotificationChannel(new NotificationChannel(Channel,"ดาวน์โหลดวิดีโอ",NotificationImportance.Low));
    Notification Build(Job job,string text,bool finished,bool failed=false)
    {
        var builder=new Notification.Builder(this,Channel).SetContentTitle(finished?(failed?"บันทึกไม่สำเร็จ":"บันทึกไฟล์แล้ว"):job.Name).SetContentText(text).SetSmallIcon(finished?global::Android.Resource.Drawable.StatSysDownloadDone:global::Android.Resource.Drawable.StatSysDownload).SetOnlyAlertOnce(true).SetOngoing(!finished).SetAutoCancel(finished);
        if(!finished)
        {
            builder.SetProgress(100,job.Total>0?(int)Math.Clamp(job.Bytes*100/job.Total,0,100):0,job.Total<=0);
            var cancel=new Intent(this,typeof(NativeDownloadService));cancel.SetAction(Cancel);cancel.PutExtra("job",job.Id);
            var pending=PendingIntent.GetService(this,job.Notification,cancel,PendingIntentFlags.UpdateCurrent|PendingIntentFlags.Immutable);
            builder.AddAction(new Notification.Action.Builder(global::Android.Graphics.Drawables.Icon.CreateWithResource(this,global::Android.Resource.Drawable.IcMenuCloseClearCancel),"ยกเลิก",pending).Build());
        }
        else if(!failed)
        {
            var view=new Intent(Intent.ActionView);view.SetDataAndType(global::Android.Net.Uri.Parse(job.Destination),job.Mime);view.AddFlags(ActivityFlags.GrantReadUriPermission|ActivityFlags.NewTask);
            builder.SetContentIntent(PendingIntent.GetActivity(this,job.Notification,view,PendingIntentFlags.UpdateCurrent|PendingIntentFlags.Immutable));
        }
        return builder.Build();
    }
    void Notify(Job job,string text,bool finished=false,bool failed=false)=>((NotificationManager)GetSystemService(NotificationService)!).Notify(job.Notification,Build(job,text,finished,failed));
    async Task Run(Job job)
    {
        var ok=false;
        try
        {
            using var handler=new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false};using var client=new HttpClient(handler){Timeout=Timeout.InfiniteTimeSpan};
            using var request=new HttpRequestMessage(HttpMethod.Get,job.Url);foreach(var header in job.Headers)request.Headers.TryAddWithoutValidation(header.Key,header.Value);
            using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,job.Stop.Token);
            if(response.StatusCode!=HttpStatusCode.OK||response.Content.Headers.ContentType?.MediaType!=job.Mime)throw new IOException("Download rejected");
            job.Total=response.Content.Headers.ContentLength??0;
            await using(var input=await response.Content.ReadAsStreamAsync(job.Stop.Token))
            using(var output=ContentResolver!.OpenOutputStream(global::Android.Net.Uri.Parse(job.Destination)!,"w")??throw new IOException())
            {
                var buffer=new byte[128*1024];var last=Environment.TickCount64;
                while(true){var count=await input.ReadAsync(buffer,job.Stop.Token);if(count==0)break;await output.WriteAsync(buffer.AsMemory(0,count),job.Stop.Token);job.Bytes+=count;if(Environment.TickCount64-last>=500){Notify(job,$"{job.Bytes/1048576d:F1} MB"+(job.Total>0?$" / {job.Total/1048576d:F1} MB":""));last=Environment.TickCount64;}}
                await output.FlushAsync(job.Stop.Token);
                if(job.Total>0&&job.Bytes!=job.Total)throw new IOException("Incomplete download");
            }
            ok=true;Notify(job,job.Name,true);
            var export=NativeRecordingLogic.ExportId(job.Path);
            if(export is not null)try{using var cancel=new HttpRequestMessage(HttpMethod.Delete,new Uri(DvrApi.BaseUri,"api/recording-exports/"+export));foreach(var header in job.Headers)cancel.Headers.TryAddWithoutValidation(header.Key,header.Value);cancel.Headers.TryAddWithoutValidation("X-DVR-Request","1");using var cleanup=new CancellationTokenSource(TimeSpan.FromSeconds(10));using var deleted=await client.SendAsync(cancel,cleanup.Token);}catch{}
        }
        catch
        {
            try{global::Android.Provider.DocumentsContract.DeleteDocument(ContentResolver!,global::Android.Net.Uri.Parse(job.Destination)!);}catch{}
            Notify(job,job.Stop.IsCancellationRequested?"ยกเลิกการดาวน์โหลดแล้ว":"ตรวจเครือข่าย พื้นที่ว่าง และเข้าสู่ระบบอีกครั้ง",true,true);
        }
        finally
        {
            Jobs.TryRemove(job.Id,out _);job.Stop.Dispose();try{job.Completed?.Invoke(ok);}catch{}
            new Handler(Looper.MainLooper!).Post(()=>{
                if(Jobs.IsEmpty){StopForeground(StopForegroundFlags.Detach);foregroundId=0;StopSelf();}
                else if(foregroundId==job.Notification){var next=Jobs.Values.FirstOrDefault();if(next is not null){foregroundId=next.Notification;StartForeground(next.Notification,Build(next,"กำลังดาวน์โหลด…",false));}}
            });
        }
    }
    public override void OnDestroy(){foreach(var job in Jobs.Values)try{job.Stop.Cancel();}catch(ObjectDisposedException){}base.OnDestroy();}
}
