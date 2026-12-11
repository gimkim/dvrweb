using Android.App;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using System.Globalization;
using System.Net;
using System.Text.Json;

namespace GimDvr.AndroidApp;

public sealed class NativeRecordingsView:LinearLayout
{
    readonly Activity activity;
    readonly DvrApi api;
    readonly NativeFileSaves saves;
    readonly Spinner camera;
    readonly LinearLayout filters;
    readonly Button fromButton,toButton,search,playAll,export,cancelExport;
    readonly CheckBox motion,human;
    readonly TextView status,count,exportStatus;
    readonly ProgressBar exportProgress;
    readonly RecordingAdapter adapter;
    readonly global::Android.Content.ISharedPreferences preferences;
    readonly string exportKey;
    readonly HandlerLoop refresh=new();
    List<CameraInfo> cameras=[];
    List<NativeRecording> rows=[];
    DateTimeOffset from=DateTimeOffset.Now.AddHours(-1),to=DateTimeOffset.Now;
    (string Camera,DateTimeOffset From,DateTimeOffset To)? searched;
    CancellationTokenSource? query,exportPolling;
    NativeRecordingPlayer? player;
    string? exportId;
    string exportState="";
    int generation,exportGeneration;
    bool visible,released,complete,searching,exportCreating;

    public NativeRecordingsView(Activity activity,DvrApi api,NativeFileSaves saves):base(activity)
    {
        this.activity=activity;this.api=api;this.saves=saves;preferences=activity.GetSharedPreferences("native-recordings",global::Android.Content.FileCreationMode.Private)!;exportKey="export."+(api.User?.Id??"unknown");var remembered=preferences.GetString(exportKey,null);if(System.Text.RegularExpressions.Regex.IsMatch(remembered??"",@"\A[a-f0-9]{32}\z"))exportId=remembered;Orientation=Orientation.Vertical;SetPadding(Dp(10),Dp(6),Dp(10),0);SetBackgroundColor(RecUi.Background);
        camera=new Spinner(activity);AddView(camera,new LayoutParams(-1,Dp(44)));
        filters=new LinearLayout(activity){Orientation=Orientation.Vertical,Visibility=ViewStates.Gone};AddView(filters,new LayoutParams(-1,-2));
        var dates=RecUi.Row(activity);fromButton=RecUi.Button(activity,"");toButton=RecUi.Button(activity,"");dates.AddView(fromButton,new LayoutParams(0,Dp(52),1));dates.AddView(toButton,new LayoutParams(0,Dp(52),1));filters.AddView(dates);
        var toggles=RecUi.Row(activity);motion=new CheckBox(activity){Text="Motion",TextSize=12};human=new CheckBox(activity){Text="Human",TextSize=12};motion.SetTextColor(RecUi.Text);human.SetTextColor(RecUi.Text);search=RecUi.Button(activity,"ค้นหา");toggles.AddView(motion,new LayoutParams(0,Dp(44),1));toggles.AddView(human,new LayoutParams(0,Dp(44),1));toggles.AddView(search,new LayoutParams(Dp(88),Dp(44)));filters.AddView(toggles);
        var actions=RecUi.Row(activity);playAll=RecUi.Button(activity,"เล่นทั้งหมด");export=RecUi.Button(activity,"รวม MKV");count=RecUi.Label(activity,"",12);actions.AddView(playAll,new LayoutParams(-2,Dp(42)));actions.AddView(export,new LayoutParams(-2,Dp(42)));actions.AddView(count,new LayoutParams(0,-1,1));AddView(actions);
        status=RecUi.Label(activity,"เลือกกล้องเพื่อค้นหาวิดีโอ",12);AddView(status,new LayoutParams(-1,-2));
        var exportLine=RecUi.Row(activity);exportStatus=RecUi.Label(activity,"",12);cancelExport=RecUi.Button(activity,"ยกเลิก");cancelExport.Visibility=ViewStates.Gone;exportLine.AddView(exportStatus,new LayoutParams(0,-2,1));exportLine.AddView(cancelExport,new LayoutParams(-2,Dp(40)));AddView(exportLine);
        exportProgress=new ProgressBar(activity,null,global::Android.Resource.Attribute.ProgressBarStyleHorizontal){Max=100,Visibility=ViewStates.Gone};AddView(exportProgress,new LayoutParams(-1,Dp(4)));
        var list=new ListView(activity){DividerHeight=Dp(1),CacheColorHint=RecUi.Background};adapter=new RecordingAdapter(this);list.Adapter=adapter;AddView(list,new LayoutParams(-1,0,1));
        fromButton.Click+=(_,_)=>PickDate(true);toButton.Click+=(_,_)=>PickDate(false);search.Click+=async(_,_)=>await Search();playAll.Click+=(_,_)=>Play(Visible().FirstOrDefault(),true);
        motion.CheckedChange+=(_,_)=>Apply();human.CheckedChange+=(_,_)=>Apply();export.Click+=async(_,_)=>{if(exportState=="ready"&&exportId is not null)SaveExport();else await BeginExport();};cancelExport.Click+=async(_,_)=>await CancelExport();
        camera.ItemSelected+=(_,e)=>{filters.Visibility=e.Position>0?ViewStates.Visible:ViewStates.Gone;if(e.Position>0&&(searched is null||searched.Value.Camera!=cameras[e.Position-1].Id)){StopQuery();rows=[];searched=null;complete=false;Apply();_ = CancelExport();status.Text="เลือกช่วงเวลา แล้วกดค้นหา";}};
        Dates();Apply();_ = LoadCameras();
    }
    int Dp(float value)=>RecUi.Dp(activity,value);
    void Ui(Action action){if(!released&&!activity.IsFinishing&&!activity.IsDestroyed)activity.RunOnUiThread(()=>{if(!released)action();});}
    void Dates(){fromButton.Text="เริ่ม\n"+from.ToString("dd MMM HH:mm",CultureInfo.GetCultureInfo("th-TH"));toButton.Text="สิ้นสุด\n"+to.ToString("dd MMM HH:mm",CultureInfo.GetCultureInfo("th-TH"));}
    void PickDate(bool start)
    {
        var original=(start?from:to).LocalDateTime;
        new DatePickerDialog(activity,(_,date)=>new TimePickerDialog(activity,(_,time)=>{var chosen=new DateTime(date.Year,date.Month+1,date.DayOfMonth,time.HourOfDay,time.Minute,0,DateTimeKind.Local);if(start)from=new DateTimeOffset(chosen);else to=new DateTimeOffset(chosen);Dates();},original.Hour,original.Minute,true).Show(),original.Year,original.Month-1,original.Day).Show();
    }
    async Task LoadCameras()
    {
        try{var result=await api.Get("cameras");var options=new JsonSerializerOptions(JsonSerializerDefaults.Web);var data=JsonSerializer.Deserialize<List<CameraInfo>>(result.GetRawText(),options)??[];Ui(()=>UpdateCameras(data));}catch(Exception e){Ui(()=>status.Text=e.Message);}
    }
    public void UpdateCameras(IReadOnlyList<CameraInfo> data)
    {
        var selected=camera.SelectedItemPosition>0&&camera.SelectedItemPosition<=cameras.Count?cameras[camera.SelectedItemPosition-1].Id:null;
        cameras=data.ToList();camera.Adapter=new ArrayAdapter<string>(activity,global::Android.Resource.Layout.SimpleSpinnerDropDownItem,new[]{"เลือกกล้อง"}.Concat(cameras.Select(c=>c.Name)).ToArray());
        if(selected is not null)camera.SetSelection(cameras.FindIndex(c=>c.Id==selected)+1);
    }
    async Task<IReadOnlyList<NativeRecording>> Page(string id,DateTimeOffset begin,DateTimeOffset end,int offset,CancellationToken ct)
    {
        var json=await api.Get(NativeRecordingLogic.RangePath(id,begin,end,offset),ct);
        if(json.ValueKind!=JsonValueKind.Array)throw new IOException("ผลค้นหาไม่ถูกต้อง");return json.EnumerateArray().Select(NativeRecording.Parse).ToArray();
    }
    async Task Search()
    {
        var selected=camera.SelectedItemPosition-1;if(searching||released||selected<0||selected>=cameras.Count)return;
        if(to<=from){status.Text="เวลาสิ้นสุดต้องมากกว่าเวลาเริ่ม";return;}
        StopQuery();var current=++generation;var source=query=new CancellationTokenSource();var token=source.Token;var id=cameras[selected].Id;var begin=from;var end=to;
        searched=(id,begin,end);complete=false;searching=true;rows=[];Apply();status.Text="กำลังค้นหา…";await CancelExport();if(released||current!=generation||token.IsCancellationRequested)return;
        try
        {
            var result=await NativeRecordingLogic.FetchAll((offset,ct)=>Page(id,begin,end,offset,ct),token,n=>Ui(()=>{if(current==generation)status.Text=$"กำลังอ่าน {n:N0} ไฟล์…";}));
            Ui(()=>{if(current!=generation)return;rows=result;complete=true;searching=false;Apply();status.Text=rows.Count==0?"ไม่พบไฟล์ในช่วงนี้":"เรียงเก่าไปใหม่ · แตะคลิปเพื่อเล่น";ScheduleRefresh();});
        }
        catch(OperationCanceledException){}
        catch(Exception e){Ui(()=>{if(current==generation){searching=false;status.Text=e.Message;Apply();}});}
    }
    void StopQuery(){generation++;query?.Cancel();query?.Dispose();query=null;refresh.Cancel();searching=false;}
    NativeRecording[] Visible()=>rows.Where(r=>NativeRecordingLogic.Matches(r,motion.Checked,human.Checked)).ToArray();
    void Apply()
    {
        var selected=Visible();adapter.Rows=selected;adapter.NotifyDataSetChanged();count.Text=$"{selected.Length:N0}/{rows.Count:N0}";playAll.Enabled=selected.Length>0&&complete;export.Enabled=(exportState=="ready"&&exportId is not null)||(selected.Length>0&&complete&&!exportCreating&&exportState is not ("queued" or "checking" or "merging"));search.Enabled=!searching;
    }
    void ScheduleRefresh()
    {
        refresh.Cancel();if(!visible||!complete||searched is null||rows.All(r=>r.DetectionState=="complete"))return;
        var current=generation;refresh.After(10000,async()=>{
            if(!visible||released||current!=generation||searched is not {} range)return;
            try
            {
                var updates=await NativeRecordingLogic.FetchAll((offset,ct)=>Page(range.Camera,range.From,range.To,offset,ct),query?.Token??CancellationToken.None);
                var map=updates.ToDictionary(r=>r.Id,StringComparer.Ordinal);Ui(()=>{if(current!=generation)return;rows=rows.Select(r=>map.TryGetValue(r.Id,out var found)?r with{DetectionState=found.DetectionState,Motion=found.Motion,Human=found.Human}:r).ToList();Apply();ScheduleRefresh();});
            }
            catch(OperationCanceledException){}
            catch{Ui(ScheduleRefresh);}
        });
    }
    void Play(NativeRecording? row,bool all=false)
    {
        if(row is null||searched is not {} range)return;player?.Close();var items=Visible();var index=Array.FindIndex(items,r=>r.Id==row.Id);if(index<0)return;
        player=new NativeRecordingPlayer(activity,api,saves,items,index,range.From,range.To,all);player.Show();
    }
    async Task BeginExport()
    {
        if(exportCreating||searched is not {} range||!complete)return;var ids=NativeRecordingLogic.ExportIds(rows,motion.Checked,human.Checked);if(ids.Length==0)return;
        var canceling=CancelExport();var intent=exportGeneration;exportCreating=true;Apply();await canceling;
        if(released)return;
        if(intent!=exportGeneration||exportId is not null){if(intent==exportGeneration){exportCreating=false;Apply();}return;}
        var current=++exportGeneration;exportCreating=true;exportState="queued";cancelExport.Visibility=ViewStates.Visible;exportProgress.Visibility=ViewStates.Visible;exportProgress.Indeterminate=true;exportStatus.Text=$"กำลังเตรียม {ids.Length:N0} ไฟล์…";Apply();
        try
        {
            var job=await api.Post("recording-exports",new{camera=range.Camera,from=range.From,to=range.To,recordingIds=ids});var id=job.Text("id");
            if(released||current!=exportGeneration){if(id.Length>0)try{await api.Delete("recording-exports/"+Uri.EscapeDataString(id));}catch{}return;}
            if(!System.Text.RegularExpressions.Regex.IsMatch(id,@"\A[a-f0-9]{32}\z"))throw new IOException("ข้อมูลไฟล์เตรียมไม่ถูกต้อง");exportId=id;preferences.Edit()!.PutString(exportKey,id)!.Apply();exportCreating=false;UpdateExport(job);if(visible)StartExportPolling();
        }
        catch(Exception e){Ui(()=>{if(current==exportGeneration){exportCreating=false;exportState="error";exportStatus.Text=e.Message;exportProgress.Visibility=ViewStates.Gone;Apply();}});}
    }
    void UpdateExport(JsonElement job)
    {
        exportState=job.Text("state");exportProgress.Indeterminate=exportState is "queued" or "checking";exportProgress.Progress=job.Number("percent");
        var bytes=job.TryGetProperty("bytes",out var size)&&size.TryGetInt64(out var total)?total:0;
        exportStatus.Text=exportState switch{"checking"=>$"ตรวจไฟล์ {job.Number("checkedFiles")}/{job.Number("files")}","merging"=>$"กำลังรวมไฟล์ {job.Number("percent")}%","ready"=>$"พร้อม {job.Number("files"):N0} ไฟล์ · {bytes/1048576d:F1} MB","error"=>job.Text("error","เตรียมไฟล์ไม่สำเร็จ"),_=>"รอคิวเตรียมไฟล์…"};
        export.Text=exportState=="ready"?"บันทึก MKV":"รวม MKV";exportProgress.Visibility=exportState is "ready" or "error"?ViewStates.Gone:ViewStates.Visible;cancelExport.Visibility=exportId is null?ViewStates.Gone:ViewStates.Visible;Apply();
    }
    void StartExportPolling()
    {
        exportPolling?.Cancel();exportPolling?.Dispose();var source=exportPolling=new CancellationTokenSource();var current=exportGeneration;var id=exportId;if(id is null)return;
        _ = Task.Run(async()=>{
            var failures=0;
            while(!source.IsCancellationRequested&&current==exportGeneration)
            {
                try{var job=await api.Get("recording-exports/"+Uri.EscapeDataString(id),source.Token);failures=0;Ui(()=>{if(current==exportGeneration)UpdateExport(job);});if(job.Text("state") is "ready" or "error")return;}
                catch(OperationCanceledException){return;}
                catch(ApiException e)when(e.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone){Ui(()=>{if(current==exportGeneration){ClearExport();exportStatus.Text="ไฟล์เตรียมหมดอายุแล้ว ค้นหาและเตรียมใหม่ได้";}});return;}
                catch(Exception e){if(++failures>=5){Ui(()=>exportStatus.Text=e.Message+" · แตะยกเลิกแล้วลองใหม่");return;}}
                try{await Task.Delay(1500,source.Token);}catch(OperationCanceledException){return;}
            }
        });
    }
    void SaveExport()
    {
        if(exportId is not {} id)return;var current=exportGeneration;
        saves.SaveDownload("recording-exports/"+id+"/download","GimDVR-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".mkv","video/x-matroska",ok=>Ui(()=>{if(current!=exportGeneration)return;if(ok){ClearExport();exportStatus.Text="บันทึกไฟล์แล้ว";}}));
    }
    void ClearExport(){exportId=null;preferences.Edit()!.Remove(exportKey)!.Apply();exportCreating=false;exportState="";export.Text="รวม MKV";exportStatus.Text="";exportProgress.Visibility=ViewStates.Gone;cancelExport.Visibility=ViewStates.Gone;Apply();}
    async Task CancelExport()
    {
        exportGeneration++;exportPolling?.Cancel();exportPolling?.Dispose();exportPolling=null;var old=exportId;
        if(old is not null)try{await api.Delete("recording-exports/"+Uri.EscapeDataString(old));}
        catch(ApiException e)when(e.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone){}
        catch(Exception e){exportStatus.Text="ยกเลิกไม่สำเร็จ · "+e.Message;cancelExport.Visibility=ViewStates.Visible;return;}
        ClearExport();
    }
    public void Pause(){visible=false;StopQuery();player?.Close();player=null;exportPolling?.Cancel();}
    public void Resume(){if(released)return;visible=true;if(searched is not null&&!complete&&!searching)_=Search();else ScheduleRefresh();if(exportId is not null)StartExportPolling();}
    public void Release(){if(released)return;Pause();released=true;refresh.Dispose();/* A prepared export survives picker/background and expires server-side if abandoned. */}

    sealed class RecordingAdapter(NativeRecordingsView owner):BaseAdapter<NativeRecording>
    {
        public NativeRecording[] Rows=[];
        public override int Count=>Rows.Length;
        public override NativeRecording this[int position]=>Rows[position];
        public override long GetItemId(int position)=>position;
        public override View GetView(int position,View? convertView,ViewGroup? parent)
        {
            var row=Rows[position];var line=RecUi.Row(owner.activity);line.SetPadding(0,owner.Dp(4),0,owner.Dp(4));
            var text=new LinearLayout(owner.activity){Orientation=Orientation.Vertical};var title=RecUi.Label(owner.activity,row.Start.ToLocalTime().ToString("dd MMM HH:mm:ss",CultureInfo.GetCultureInfo("th-TH")),14);text.AddView(title);
            var flags=new List<string>();if(row.Motion==true)flags.Add("Motion");if(row.Human==true)flags.Add("Human");var label=flags.Count>0?string.Join(" · ",flags):row.DetectionState=="complete"?"ไม่พบเหตุการณ์":"ยังวิเคราะห์ไม่ครบ";
            text.AddView(RecUi.Label(owner.activity,$"{row.Duration:F0} วินาที · {row.Bytes/1048576d:F1} MB · {label}",11));line.AddView(text,new LayoutParams(0,-2,1));var play=RecUi.Button(owner.activity,"เล่น");var save=RecUi.Button(owner.activity,"บันทึก");play.Click+=(_,_)=>owner.Play(row);save.Click+=(_,_)=>owner.saves.SaveDownload("recordings/"+Uri.EscapeDataString(row.Id)+"/download","GimDVR-"+row.Start.ToLocalTime().ToString("yyyyMMdd-HHmmss")+"."+row.Format,row.Mime);line.AddView(play,new LayoutParams(owner.Dp(56),owner.Dp(44)));line.AddView(save,new LayoutParams(owner.Dp(68),owner.Dp(44)));return line;
        }
    }
}

internal static class RecUi
{
    public static readonly Color Background=Color.Rgb(16,23,28),Text=Color.Rgb(222,232,236),Muted=Color.Rgb(145,166,176),Surface=Color.Rgb(28,40,47);
    public static int Dp(global::Android.Content.Context c,float value)=>(int)Math.Round(value*c.Resources!.DisplayMetrics!.Density);
    public static LinearLayout Row(global::Android.Content.Context c){var row=new LinearLayout(c){Orientation=Orientation.Horizontal};row.SetGravity(GravityFlags.CenterVertical);return row;}
    public static TextView Label(global::Android.Content.Context c,string text,float size){var view=new TextView(c){Text=text,TextSize=size,Gravity=GravityFlags.CenterVertical};view.SetTextColor(size>=14?Text:Muted);view.SetPadding(Dp(c,4),Dp(c,3),Dp(c,4),Dp(c,3));return view;}
    public static Button Button(global::Android.Content.Context c,string text){var view=new Button(c){Text=text,TextSize=12};view.SetAllCaps(false);view.SetTextColor(Text);view.SetMinWidth(0);view.SetMinimumWidth(0);view.SetPadding(Dp(c,8),0,Dp(c,8),0);var background=new GradientDrawable();background.SetColor(Surface);background.SetCornerRadius(Dp(c,7));view.Background=background;view.LayoutParameters=new LinearLayout.LayoutParams(-2,Dp(c,44)){LeftMargin=Dp(c,2),RightMargin=Dp(c,2)};return view;}
}

internal sealed class HandlerLoop:IDisposable
{
    readonly global::Android.OS.Handler handler=new(global::Android.OS.Looper.MainLooper!);Java.Lang.IRunnable? pending;
    public void After(int milliseconds,Func<Task> action){Cancel();pending=new Java.Lang.Runnable(async()=>{pending=null;await action();});handler.PostDelayed(pending,milliseconds);}
    public void Cancel(){if(pending is not null)handler.RemoveCallbacks(pending);pending=null;}
    public void Dispose(){Cancel();handler.Dispose();}
}
