using Android.App;
using Android.Content.PM;
using Android.Runtime;
using Android.Views;
using Android.Widget;
using System.Text.Json;

namespace GimDvr.AndroidApp;

public sealed partial class MainActivity
{
    Dialog? controlDialog;
    CancellationTokenSource? controlsCancellation,panCancellation;
    int controlsGeneration;
    string? controlledCamera;
    Button? controlSound;
    readonly NativePanLease pan=new();
    TaskCompletionSource<bool>? microphonePermission;
    const int NativeMicrophonePermission=8614;

    void CloseControls()
    {
        controlsGeneration++;controlsCancellation?.Cancel();controlsCancellation?.Dispose();controlsCancellation=null;
        StopPan();_ = Talk?.Stop();talkButton=null;talkStatus=null;controlledCamera=null;controlSound=null;
        var dialog=controlDialog;controlDialog=null;if(dialog?.IsShowing==true)dialog.Dismiss();
    }
    async Task ShowControls(CameraInfo camera)
    {
        if(!NativeUiPolicy.CanControl(Api.User?.Role)||!camera.Enabled)return;
        CloseControls();var generation=controlsGeneration;var cancellation=new CancellationTokenSource();controlsCancellation=cancellation;
        var dialog=new NativeControlDialog(this);controlDialog=dialog;controlledCamera=camera.Id;var body=Nui.Column(this,12);body.Background=Nui.Panel(Nui.Surface,14,this);
        var heading=Nui.Row(this);heading.AddView(Nui.Label(this,camera.Name,16),new LinearLayout.LayoutParams(0,Nui.Dp(this,40),1));heading.AddView(Nui.Button(this,"ปิด",CloseControls),Nui.Cell(this,64,40,0));body.AddView(heading,Nui.Fill(this));
        var status=Nui.Label(this,"กำลังอ่านการตั้งค่า…",12,Nui.Muted);body.AddView(status,Nui.Fill(this,32));
        var scroll=new ScrollView(this);scroll.AddView(body);dialog.SetContentView(scroll);dialog.DismissEvent+=(_,_)=>{if(controlDialog==dialog)CloseControls();};dialog.Show();dialog.Window?.SetBackgroundDrawableResource(global::Android.Resource.Color.Transparent);dialog.Window?.SetGravity(GravityFlags.Bottom);dialog.Window?.SetLayout(-1,-2);
        try
        {
            var state=await Api.Get($"cameras/{Uri.EscapeDataString(camera.Id)}/state",cancellation.Token);
            if(generation!=controlsGeneration||!dialog.IsShowing||paused)return;
            status.Text="";
            if(!Bool(state,"supported")){status.Text=Text(state,"reason","กล้องไม่รองรับการควบคุม");return;}
            var pad=Nui.Column(this);pad.SetGravity(GravityFlags.Center);var directions=new[]{new[]{"","up",""},new[]{"left","stop","right"},new[]{"","down",""}};
            foreach(var line in directions)
            {
                var row=Nui.Row(this);row.SetGravity(GravityFlags.Center);
                foreach(var direction in line)
                {
                    if(direction.Length==0){row.AddView(new View(this),Nui.Cell(this,52,44));continue;}
                    var button=Nui.Icon(this,direction,direction switch{"up"=>"แพนขึ้น","down"=>"แพนลง","left"=>"แพนซ้าย","right"=>"แพนขวา",_=>"หยุดแพน"});row.AddView(button,Nui.Cell(this,52,44));
                    if(direction=="stop")button.Click+=async(_,_)=>{StopPan();await SafeControl(()=>Api.Post($"cameras/{camera.Id}/ptz",new{direction="halt",token=Guid.NewGuid().ToString("D")}),status);};
                    else
                    {
                        button.Touch+=(_,e)=>{if(e.Event?.ActionMasked==MotionEventActions.Down){BeginPan(camera.Id,direction,status);e.Handled=true;}else if(e.Event?.ActionMasked is MotionEventActions.Up or MotionEventActions.PointerUp or MotionEventActions.Cancel){StopPan();e.Handled=true;}};
                        button.FocusChange+=(_,e)=>{if(!e.HasFocus)StopPan();};
                    }
                }
                pad.AddView(row,Nui.Fill(this,48));
            }
            body.AddView(pad,Nui.Fill(this));body.AddView(Nui.Label(this,"กดค้างเพื่อแพน",11,Nui.Muted),Nui.Fill(this,24));
            var talkRow=Nui.Row(this);talkButton=Nui.Button(this,"พูดออกลำโพง",()=>_ = ToggleNativeTalk(camera));talkRow.AddView(talkButton,new LinearLayout.LayoutParams(0,Nui.Dp(this,44),1));
            if(cards.TryGetValue(camera.Id,out var card)){var listen=Nui.Button(this,card.Listening?"ปิดเสียง":"เปิดเสียง");controlSound=listen;listen.Enabled=card.Sound.Enabled;listen.Click+=(_,_)=>ToggleListening(card);talkRow.AddView(listen,new LinearLayout.LayoutParams(0,Nui.Dp(this,44),1){LeftMargin=Nui.Dp(this,6)});}
            body.AddView(talkRow,Nui.Fill(this,48));talkStatus=Nui.Label(this,"ใช้ไมค์ของโทรศัพท์ ส่งไปที่ลำโพงกล้อง",11,Nui.Muted);body.AddView(talkStatus,Nui.Fill(this,28));
            var advanced=Nui.Column(this);advanced.Visibility=ViewStates.Gone;
            var expand=Nui.Button(this,"ตั้งค่ากล้อง");expand.Click+=(_,_)=>{advanced.Visibility=advanced.Visibility==ViewStates.Visible?ViewStates.Gone:ViewStates.Visible;expand.Text=advanced.Visibility==ViewStates.Visible?"ย่อการตั้งค่า":"ตั้งค่ากล้อง";};body.AddView(expand,Nui.Fill(this,42,4));body.AddView(advanced,Nui.Fill(this));
            AddSwitch(advanced,"IR / กลางคืน",state,"ir",true,camera,status,generation);
            AddVolume(advanced,"ไมโครโฟนกล้อง",state,"microphone",camera,status,generation);
            AddVolume(advanced,"ลำโพงกล้อง",state,"speaker",camera,status,generation);
            AddSwitch(advanced,"ตรวจจับ Motion",state,"motion",true,camera,status,generation);
            AddSwitch(advanced,"ตรวจจับ Human",state,"human",Bool(state,"humanSupported"),camera,status,generation);
            AddSwitch(advanced,"กรอบคน",state,"humanFrame",Bool(state,"humanFrameSupported"),camera,status,generation);
            AddSwitch(advanced,"ติดตามคน / หมุนตาม",state,"tracking",Bool(state,"trackingSupported"),camera,status,generation);
            body.AddView(Nui.Label(this,"ระดับเสียง 0 = ปิดเสียงกล้อง",11,Nui.Muted),Nui.Fill(this,24));
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(generation==controlsGeneration)status.Text=ex.Message;}
    }
    void AddSwitch(LinearLayout host,string label,JsonElement state,string name,bool supported,CameraInfo camera,TextView status,int generation)
    {
        var known=NativeUiPolicy.Binary(Text(state,name));var item=new Switch(this){Text=label,TextSize=13,Checked=known==true,Enabled=supported&&known.HasValue};item.SetTextColor(Nui.Text);host.AddView(item,Nui.Fill(this,44));bool updating=false;
        item.CheckedChange+=async(_,_)=>
        {
            if(updating||!item.Enabled)return;item.Enabled=false;
            try{var requested=item.Checked;var fresh=await SendCameraSetting(camera,name,requested?1:0);if(generation==controlsGeneration){known=NativeUiPolicy.Binary(Text(fresh,name));updating=true;item.Checked=known==true;updating=false;status.Text=!known.HasValue?"อ่านค่ากลับจากกล้องไม่ได้":known==requested?"":"กล้องยังไม่ยืนยันค่าที่เลือก";}}
            catch(Exception ex){if(generation==controlsGeneration){updating=true;item.Checked=known==true;updating=false;status.Text=ex.Message;}}
            finally{if(generation==controlsGeneration)item.Enabled=supported&&known.HasValue;}
        };
    }
    void AddVolume(LinearLayout host,string label,JsonElement state,string name,CameraInfo camera,TextView status,int generation)
    {
        var known=NativeUiPolicy.Volume(Text(state,name));var line=Nui.Row(this);line.AddView(Nui.Label(this,label,13),new LinearLayout.LayoutParams(0,-2,1));var value=Nui.Label(this,known?.ToString()??"—",12,Nui.Muted);line.AddView(value,new LinearLayout.LayoutParams(-2,-2));host.AddView(line,Nui.Fill(this,28));
        var slider=new SeekBar(this){Max=31,Progress=known??0,Enabled=known.HasValue};host.AddView(slider,Nui.Fill(this,40));slider.ProgressChanged+=(_,e)=>value.Text=e.Progress.ToString();
        slider.StopTrackingTouch+=async(_,_)=>
        {
            slider.Enabled=false;var requested=slider.Progress;
            try
            {
                var fresh=await SendCameraSetting(camera,name,requested);
                if(generation==controlsGeneration)
                {
                    known=NativeUiPolicy.Volume(Text(fresh,name));
                    if(known is {} actual){slider.Progress=actual;status.Text=actual==requested?"":"กล้องยังไม่ยืนยันระดับที่เลือก";}
                    else{value.Text="—";status.Text="อ่านระดับเสียงกลับจากกล้องไม่ได้ กรุณาเปิดแผงควบคุมใหม่";}
                }
            }
            catch(Exception ex){if(generation==controlsGeneration){value.Text=known?.ToString()??"—";if(known is {} previous)slider.Progress=previous;status.Text=ex.Message;}}
            finally{if(generation==controlsGeneration)slider.Enabled=known.HasValue;}
        };
    }
    async Task<JsonElement> SendCameraSetting(CameraInfo camera,string action,int value)
    {
        var token=controlsCancellation?.Token??foreground.Token;await Api.Post($"cameras/{camera.Id}/control",new{action,value},token);return await Api.Get($"cameras/{camera.Id}/state",token);
    }
    async Task SafeControl(Func<Task<JsonElement>> action,TextView status){try{await action();status.Text="";}catch(Exception ex){status.Text=ex.Message;}}
    void BeginPan(string camera,string direction,TextView error)
    {
        StopPan();var token=pan.Begin(camera,direction);var cancellation=new CancellationTokenSource();var ct=cancellation.Token;panCancellation=cancellation;
        _ = Task.Run(async()=>
        {
            try{while(pan.IsCurrent(token)&&!ct.IsCancellationRequested){await Api.Post($"cameras/{camera}/ptz",new{direction,token},ct);await Task.Delay(180,ct);}}
            catch(OperationCanceledException){}
            catch(Exception ex){Ui(()=>{if(pan.IsCurrent(token)){error.Text=ex.Message;StopPan();}});}
            finally{cancellation.Dispose();}
        });
    }
    void StopPan()
    {
        panCancellation?.Cancel();panCancellation=null;var stopped=pan.Stop();if(stopped is null)return;
        _ = Task.Run(async()=>{using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(2));try{await Api.Post($"cameras/{stopped.Value.Camera}/ptz",new{direction="stop",token=stopped.Value.Token},timeout.Token);}catch{}});
    }
    async Task ToggleNativeTalk(CameraInfo camera)
    {
        if(Talk.IsActive){await Talk.Stop();return;}
        var generation=controlsGeneration;var ticket=epoch.Ticket;
        try
        {
            if(!await EnsureMicrophonePermission(foreground.Token))return;
            if(paused||generation!=controlsGeneration||!epoch.Accepts(ticket))return;
            await Talk.Start(camera,controlsCancellation?.Token??foreground.Token);
        }
        catch(OperationCanceledException){}
        catch(Exception ex){Notice(ex.Message);}
    }
    async Task<bool> EnsureMicrophonePermission(CancellationToken ct)
    {
        if(CheckSelfPermission(global::Android.Manifest.Permission.RecordAudio)==Permission.Granted)return true;
        CancelMicrophonePermission();var request=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);microphonePermission=request;
        using var registration=ct.Register(()=>Ui(()=>{if(microphonePermission==request)CancelMicrophonePermission();}));
        RequestPermissions([global::Android.Manifest.Permission.RecordAudio],NativeMicrophonePermission);return await request.Task;
    }
    void CancelMicrophonePermission(){var request=microphonePermission;microphonePermission=null;request?.TrySetResult(false);}
    public override void OnRequestPermissionsResult(int requestCode,string[] permissions,[GeneratedEnum] Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode,permissions,grantResults);if(requestCode!=NativeMicrophonePermission)return;
        var request=microphonePermission;microphonePermission=null;
        request?.TrySetResult(!paused&&!destroying&&permissions.Length==1&&permissions[0]==global::Android.Manifest.Permission.RecordAudio&&grantResults.Length==1&&grantResults[0]==Permission.Granted);
    }
    static string Text(JsonElement json,string property,string fallback="")=>json.ValueKind==JsonValueKind.Object&&json.TryGetProperty(property,out var value)?value.ValueKind==JsonValueKind.String?value.GetString()??fallback:value.ToString():fallback;
    static bool Bool(JsonElement json,string property)=>json.ValueKind==JsonValueKind.Object&&json.TryGetProperty(property,out var value)&&value.ValueKind==JsonValueKind.True;
    sealed class NativeControlDialog(MainActivity activity):Dialog(activity)
    {
        public override void OnWindowFocusChanged(bool hasFocus)
        {
            base.OnWindowFocusChanged(hasFocus);if(hasFocus)return;
            activity.StopPan();_ = activity.Talk?.Stop();
        }
    }
}
