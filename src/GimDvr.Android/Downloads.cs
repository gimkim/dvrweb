using Android.App;
using Android.Content;
using Android.Widget;

namespace GimDvr.AndroidApp;

// Native Storage Access Framework; no browser or broad storage permission.
public sealed class NativeFileSaves(Activity activity,DvrApi api):IDisposable
{
    public const int RequestCode=1042;
    sealed record Pending(string Name,string Mime,byte[]? Image,string? Path,Action<bool>? Completed);
    Pending? pending;
    bool disposed;
    public bool PickerActive=>pending is not null;
    public event Action<string>? Notice;
    void Notify(string message){if(!disposed)activity.RunOnUiThread(()=>{if(Notice is {} notice)notice(message);else Toast.MakeText(activity,message,ToastLength.Short)?.Show();});}
    public void SaveImage(byte[] jpeg,string name)
    {
        if(jpeg.Length is <3 or >24*1024*1024||jpeg[0]!=255||jpeg[1]!=216||jpeg[2]!=255){Notify("ข้อมูลภาพไม่ถูกต้องหรือใหญ่เกินไป");return;}
        Choose(new(NativeRecordingLogic.SafeName(name,"jpg"),"image/jpeg",jpeg,null,null));
    }
    public void SaveDownload(string path,string name,string mime,Action<bool>? completed=null)
    {
        if(!NativeRecordingLogic.ValidDownloadPath(path,mime)){Notify("ไม่อนุญาตลิงก์ดาวน์โหลดนี้");completed?.Invoke(false);return;}
        Choose(new(NativeRecordingLogic.SafeName(name,mime=="video/mp4"?"mp4":"mkv"),mime,null,path,completed));
    }
    void Choose(Pending next)
    {
        if(disposed||activity.IsFinishing||activity.IsDestroyed){next.Completed?.Invoke(false);return;}
        if(pending is not null){Notify("กำลังเลือกที่บันทึกไฟล์ก่อนหน้า");next.Completed?.Invoke(false);return;}
        pending=next;
        try
        {
            var intent=new Intent(Intent.ActionCreateDocument);intent.AddCategory(Intent.CategoryOpenable);intent.SetType(next.Mime);intent.PutExtra(Intent.ExtraTitle,next.Name);
            intent.AddFlags(ActivityFlags.GrantReadUriPermission|ActivityFlags.GrantWriteUriPermission|ActivityFlags.GrantPersistableUriPermission);
            activity.StartActivityForResult(intent,RequestCode);
        }
        catch{pending=null;Notify("เปิดหน้าบันทึกไฟล์ไม่ได้");next.Completed?.Invoke(false);}
    }
    public bool OnActivityResult(int requestCode,Result resultCode,Intent? data)
    {
        if(requestCode!=RequestCode)return false;
        var item=pending;pending=null;
        if(item is null)return true;
        if(disposed||resultCode!=Result.Ok||data?.Data is null){if(disposed&&resultCode==Result.Ok&&data?.Data is {} abandoned)Delete(abandoned);item.Completed?.Invoke(false);return true;}
        var destination=data.Data;
        try{activity.ContentResolver!.TakePersistableUriPermission(destination,data.Flags&(ActivityFlags.GrantReadUriPermission|ActivityFlags.GrantWriteUriPermission));}catch{}
        if(item.Image is not null){_ = SaveImageAsync(item,destination);return true;}
        try
        {
            NativeDownloadService.Enqueue(activity,item.Path!,api.Url(item.Path!).AbsoluteUri,item.Mime,item.Name,destination.ToString()!,api.MediaHeaders,item.Completed);
            Notify("กำลังดาวน์โหลดในเบื้องหลัง…");
            if(OperatingSystem.IsAndroidVersionAtLeast(33)&&activity.CheckSelfPermission("android.permission.POST_NOTIFICATIONS")!=global::Android.Content.PM.Permission.Granted)
            {
                var preferences=activity.GetSharedPreferences("native-downloads",global::Android.Content.FileCreationMode.Private)!;
                if(!preferences.GetBoolean("notification-asked",false))
                {
                    preferences.Edit()!.PutBoolean("notification-asked",true)!.Apply();
                    try{activity.RequestPermissions(["android.permission.POST_NOTIFICATIONS"],1043);}catch{}
                }
            }
        }
        catch{Delete(destination);Notify("เริ่มดาวน์โหลดไม่สำเร็จ");item.Completed?.Invoke(false);}
        return true;
    }
    async Task SaveImageAsync(Pending item,global::Android.Net.Uri destination)
    {
        var ok=false;
        try
        {
            await Task.Run(async()=>{using var output=activity.ContentResolver!.OpenOutputStream(destination,"w")??throw new IOException();await output.WriteAsync(item.Image!);await output.FlushAsync();});
            ok=true;Notify("บันทึกภาพแล้ว");
        }
        catch{Delete(destination);Notify("บันทึกภาพไม่สำเร็จ");}
        finally{item.Completed?.Invoke(ok);}
    }
    void Delete(global::Android.Net.Uri destination){try{global::Android.Provider.DocumentsContract.DeleteDocument(activity.ContentResolver!,destination);}catch{}}
    public void CancelDownloads()=>NativeDownloadService.CancelAll(activity);
    public void Dispose(){disposed=true;var old=pending;pending=null;old?.Completed?.Invoke(false);Notice=null;}
}
