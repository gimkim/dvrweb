using Android.App;
using Android.Content.PM;
using Android.Views;
using Android.Widget;

namespace GimDvr.AndroidApp;

// Authenticated platform VideoView/MediaPlayer; no HTML or browser player.
internal sealed class NativeRecordingPlayer
{
    readonly Activity activity;
    readonly DvrApi api;
    readonly NativeFileSaves saves;
    readonly NativeRecording[] rows;
    readonly DateTimeOffset from,to;
    readonly Dialog dialog;
    readonly VideoView video;
    readonly MediaController media;
    readonly TextView title,status;
    readonly CheckBox auto;
    readonly HandlerLoop boundary=new();
    readonly ScreenOrientation previousOrientation;
    int index;
    bool closed,finishing;
    CancellationTokenSource? audioLoad;
    NativeRecordingAudio? audio;
    void StopAudio()
    {
        audioLoad?.Cancel();
        audioLoad?.Dispose();
        audioLoad = null;
        audio?.Dispose();
        audio = null;
    }
    async Task LoadAudio(NativeRecording row)
    {
        var source = audioLoad = new CancellationTokenSource();
        var token = source.Token;
        var next = new NativeRecordingAudio();
        try
        {
            await next.Load(api,row.Id,token);
            if (!token.IsCancellationRequested) { audio = next; return; }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception) { if (!token.IsCancellationRequested) status.Text = "เปิดเสียงคลิปไม่ได้"; }
        next.Dispose();
    }
    public NativeRecordingPlayer(Activity activity,DvrApi api,NativeFileSaves saves,NativeRecording[] rows,int index,DateTimeOffset from,DateTimeOffset to,bool playAll)
    {
        this.activity=activity;this.api=api;this.saves=saves;this.rows=rows;this.index=index;this.from=from;this.to=to;previousOrientation=activity.RequestedOrientation;
        dialog=new Dialog(activity,global::Android.Resource.Style.ThemeMaterialNoActionBar);var root=new LinearLayout(activity){Orientation=Orientation.Vertical};root.SetBackgroundColor(RecUi.Background);root.SetPadding(RecUi.Dp(activity,8),RecUi.Dp(activity,8),RecUi.Dp(activity,8),RecUi.Dp(activity,8));
        var header=RecUi.Row(activity);title=RecUi.Label(activity,"",14);var close=RecUi.Button(activity,"ปิด");header.AddView(title,new LinearLayout.LayoutParams(0,RecUi.Dp(activity,44),1));header.AddView(close,new LinearLayout.LayoutParams(RecUi.Dp(activity,56),RecUi.Dp(activity,44)));root.AddView(header);
        var area=new FrameLayout(activity);video=new VideoView(activity);area.AddView(video,new FrameLayout.LayoutParams(-1,-1,GravityFlags.Center));root.AddView(area,new LinearLayout.LayoutParams(-1,0,1));media=new MediaController(activity);media.SetAnchorView(video);video.SetMediaController(media);
        status=RecUi.Label(activity,"กำลังเปิดคลิป…",12);root.AddView(status,new LinearLayout.LayoutParams(-1,-2));
        var controls=RecUi.Row(activity);var previous=RecUi.Button(activity,"ก่อนหน้า");var next=RecUi.Button(activity,"ถัดไป");var save=RecUi.Button(activity,"บันทึก");auto=new CheckBox(activity){Text="เล่นต่อ",TextSize=12,Checked=playAll};auto.SetTextColor(RecUi.Text);controls.AddView(previous,new LinearLayout.LayoutParams(0,RecUi.Dp(activity,44),1));controls.AddView(next,new LinearLayout.LayoutParams(0,RecUi.Dp(activity,44),1));controls.AddView(save,new LinearLayout.LayoutParams(0,RecUi.Dp(activity,44),1));controls.AddView(auto,new LinearLayout.LayoutParams(-2,RecUi.Dp(activity,44)));root.AddView(controls);
        dialog.SetContentView(root);close.Click+=(_,_)=>Close();dialog.DismissEvent+=(_,_)=>Cleanup();previous.Click+=(_,_)=>Move(-1);next.Click+=(_,_)=>Move(1);save.Click+=(_,_)=>{var row=rows[this.index];saves.SaveDownload("recordings/"+Uri.EscapeDataString(row.Id)+"/download","GimDVR-"+row.Start.ToLocalTime().ToString("yyyyMMdd-HHmmss")+"."+row.Format,row.Mime);};
        video.Prepared+=(_,_)=>{if(closed)return;var offset=NativeRecordingLogic.StartOffset(rows[this.index],from);if(offset>0)video.SeekTo((int)Math.Min(int.MaxValue,offset*1000));status.Text="เลื่อนแถบด้านล่างเพื่อเลือกเวลา";video.Start();CheckBoundary();};
        video.Completion+=(_,_)=>Finish();video.Error+=(_,e)=>{e.Handled=true;if(closed)return;status.Text="เปิดคลิปไม่ได้ ตรวจเครือข่าย การรองรับวิดีโอ หรือดาวน์โหลดไฟล์ไปเปิด";boundary.Cancel();StopAudio();};
    }
    public void Show(){dialog.Show();dialog.Window?.SetLayout(-1,-1);dialog.Window?.AddFlags(WindowManagerFlags.KeepScreenOn|WindowManagerFlags.Fullscreen);activity.RequestedOrientation=ScreenOrientation.SensorLandscape;Open();}
    void Open()
    {
        if(closed)return;StopAudio();finishing=false;boundary.Cancel();video.StopPlayback();var row=rows[index];title.Text=row.CameraName+" · "+row.Start.ToLocalTime().ToString("dd/MM HH:mm:ss");status.Text="กำลังเปิดคลิป…";
        video.SetVideoURI(global::Android.Net.Uri.Parse(api.Url("recordings/"+Uri.EscapeDataString(row.Id)+"/video").AbsoluteUri),api.MediaHeaders.ToDictionary(x=>x.Key,x=>x.Value));video.RequestFocus();if(row.Format=="mkv")_ = LoadAudio(row);
    }
    void CheckBoundary()
    {
        if(closed||finishing)return;audio?.Sync(video.IsPlaying,video.CurrentPosition);var end=NativeRecordingLogic.EndOffset(rows[index],to);if(video.IsPlaying&&video.CurrentPosition>=end*1000){Finish();return;}
        boundary.After(250,()=>{CheckBoundary();return Task.CompletedTask;});
    }
    void Finish(){if(closed||finishing)return;finishing=true;video.Pause();audio?.Sync(false,0);boundary.Cancel();if(auto.Checked&&index+1<rows.Length){index++;Open();}else status.Text=index+1>=rows.Length?"เล่นครบช่วงที่เลือกแล้ว":"จบคลิป";}
    void Move(int direction){var next=index+direction;if(next<0||next>=rows.Length){status.Text=direction>0?"ถึงไฟล์สุดท้ายแล้ว":"ถึงไฟล์แรกแล้ว";return;}index=next;Open();}
    public void Close(){if(closed)return;dialog.Dismiss();Cleanup();}
    void Cleanup(){if(closed)return;closed=true;StopAudio();boundary.Dispose();media.Hide();video.StopPlayback();activity.RequestedOrientation=previousOrientation;dialog.Dispose();}
}
