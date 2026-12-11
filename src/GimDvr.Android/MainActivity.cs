using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Widget;
using Android.Graphics;
using OperationCanceledException=System.OperationCanceledException;

namespace GimDvr.AndroidApp;

[Activity(Label="GimDVR",MainLauncher=true,Exported=true,ScreenOrientation=ScreenOrientation.Portrait,
    ConfigurationChanges=ConfigChanges.Orientation|ConfigChanges.ScreenSize|ConfigChanges.KeyboardHidden)]
public sealed partial class MainActivity:Activity
{
    internal DvrApi Api { get; private set; }=null!;
    internal NativeFileSaves Saves { get; private set; }=null!;
    internal NativeTalk Talk { get; private set; }=null!;
    LinearLayout shell=null!,navigation=null!;
    FrameLayout content=null!;
    NativeRecordingsView? recordings;
    readonly Dictionary<string,LiveCard> cards=new();
    List<CameraInfo> cameras=[];
    readonly NativeUiEpoch epoch=new();
    CancellationTokenSource foreground=new();
    Task pauseCleanup=Task.CompletedTask;
    System.Threading.Timer? statusTimer;
    string tab="live";
    bool paused,destroying,home;
    Dialog? fullscreen;
    LiveCard? fullscreenCard;
    FrameLayout? fullscreenHost;
    Button? talkButton;
    TextView? talkStatus;
    Button? fullscreenSound;

    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        Api=new DvrApi(this);Saves=new NativeFileSaves(this,Api);Talk=new NativeTalk(this,Api);
        Saves.Notice+=Notice;Talk.StateChanged+=TalkChanged;Talk.Error+=Notice;
        Api.SessionExpired+=()=>Ui(()=>{if(!home)return;_ = SessionEnded();});
        Window?.SetFlags(WindowManagerFlags.KeepScreenOn,WindowManagerFlags.KeepScreenOn);
        ShowLoading();_ = Restore();
    }
    void Ui(Action action){if(destroying)return;RunOnUiThread(()=>{if(!destroying)action();});}
    void Notice(string text)=>Ui(()=>Nui.Toast(this,text));
    void SetRoot(View root)
    {
        root.SetBackgroundColor(Nui.Background);root.SetOnApplyWindowInsetsListener(new Insets());SetContentView(root);
    }
    void ShowLoading()
    {
        var box=Nui.Column(this,24);box.SetGravity(GravityFlags.Center);
        box.AddView(Nui.Label(this,"GimDVR",24),Nui.Fill(this,44));box.AddView(new ProgressBar(this),new LinearLayout.LayoutParams(Nui.Dp(this,32),Nui.Dp(this,32)));SetRoot(box);
    }
    async Task Restore()
    {
        var ticket=epoch.Ticket;
        try{var user=await Api.Restore(foreground.Token);if(!epoch.Accepts(ticket))return;if(user is null)ShowLogin();else await ShowHome();}
        catch(OperationCanceledException){}
        catch(Exception ex){if(epoch.Accepts(ticket))ShowConnectionError(ex.Message);}
    }
    void ShowConnectionError(string message)
    {
        home=false;var box=Nui.Column(this,24);box.SetGravity(GravityFlags.Center);
        box.AddView(Nui.Label(this,"เชื่อมต่อ GimDVR ไม่สำเร็จ",20),Nui.Fill(this,48));
        box.AddView(Nui.Label(this,message,13,Nui.Muted),Nui.Fill(this,-2,18));
        box.AddView(Nui.Button(this,"ลองเชื่อมต่ออีกครั้ง",()=>{ShowLoading();_ = Restore();},primary:true),Nui.Fill(this,46,10));
        box.AddView(Nui.Button(this,"เข้าสู่ระบบ",ShowLogin),Nui.Fill(this,44));SetRoot(box);
    }
    async Task SessionEnded(){home=false;epoch.Advance();Saves.CancelDownloads();CloseForms();ExitFullscreen();CloseControls();recordings?.Release();recordings=null;await StopMedia();ShowLogin();}
    void ShowLogin()
    {
        home=false;
        var scroll=new ScrollView(this){FillViewport=true};var outer=Nui.Column(this,24);outer.SetGravity(GravityFlags.Center);scroll.AddView(outer);
        var form=Nui.Column(this,20);form.Background=Nui.Panel(Nui.Surface,14,this);outer.AddView(form,Nui.Fill(this));
        form.AddView(Nui.Label(this,"GimDVR",26),Nui.Fill(this,44));form.AddView(Nui.Label(this,"กล้องที่บ้าน",14,Nui.Muted),Nui.Fill(this,28,18));
        var user=Nui.Input(this,"ชื่อผู้ใช้");var password=Nui.Input(this,"รหัสผ่าน",password:true);
        user.SetAutofillHints("username");password.SetAutofillHints("password");
        form.AddView(user,Nui.Fill(this,50,10));form.AddView(password,Nui.Fill(this,50,14));
        var error=Nui.Label(this,"",12,Nui.Danger);form.AddView(error,Nui.Fill(this));
        var submit=Nui.Button(this,"เข้าสู่ระบบ",primary:true);form.AddView(submit,Nui.Fill(this,46));
        submit.Click+=async(_,_)=>
        {
            if(string.IsNullOrWhiteSpace(user.Text)||string.IsNullOrEmpty(password.Text)){error.Text="ระบุชื่อผู้ใช้และรหัสผ่าน";return;}
            submit.Enabled=false;error.Text="";var ticket=epoch.Ticket;
            try{await Api.Login(user.Text!,password.Text!,foreground.Token);password.Text="";if(epoch.Accepts(ticket))await ShowHome();}
            catch(OperationCanceledException){}
            catch(Exception ex){if(epoch.Accepts(ticket))error.Text=ex.Message;}
            finally{if(epoch.Accepts(ticket))submit.Enabled=true;}
        };
        SetRoot(scroll);
    }
    async Task ShowHome()
    {
        if(Api.User is null){ShowLogin();return;}
        home=true;
        shell=Nui.Column(this);var header=Nui.Row(this);header.SetPadding(Nui.Dp(this,12),0,Nui.Dp(this,8),0);header.SetBackgroundColor(Nui.Surface);
        header.AddView(Nui.Label(this,"GimDVR",19),new LinearLayout.LayoutParams(0,-1,1));
        var user=Nui.Label(this,Api.User.Username,12,Nui.Muted);user.SetMaxLines(1);user.SetMaxWidth(Nui.Dp(this,112));user.Ellipsize=global::Android.Text.TextUtils.TruncateAt.End;user.SetPadding(0,0,Nui.Dp(this,10),0);header.AddView(user,new LinearLayout.LayoutParams(-2,-1));
        header.AddView(Nui.Icon(this,"more","บัญชีและเมนู",ShowAccountMenu),Nui.Cell(this,40,40,0));shell.AddView(header,Nui.Fill(this,48));
        content=new FrameLayout(this);shell.AddView(content,new LinearLayout.LayoutParams(-1,0,1));navigation=Nui.Row(this);navigation.SetPadding(Nui.Dp(this,6),Nui.Dp(this,4),Nui.Dp(this,6),Nui.Dp(this,4));navigation.SetBackgroundColor(Nui.Surface);
        foreach(var item in new[]{("live","ภาพสด"),("recordings","ย้อนหลัง"),("settings","ตั้งค่า")})
        {
            var target=item.Item1;var button=Nui.Button(this,item.Item2,()=>_ = Navigate(target));button.Tag=target;var p=new LinearLayout.LayoutParams(0,Nui.Dp(this,44),1){LeftMargin=Nui.Dp(this,3),RightMargin=Nui.Dp(this,3)};navigation.AddView(button,p);
        }
        shell.AddView(navigation,Nui.Fill(this,52));SetRoot(shell);await Navigate(tab);
    }
    async Task Navigate(string target)
    {
        if(!home||paused)return;
        CloseForms();CloseControls();ExitFullscreen();tab=target;epoch.Advance();var navigationTicket=epoch.Ticket;
        await StopLive();recordings?.Pause();
        if(paused||destroying||!epoch.Accepts(navigationTicket)||tab!=target)return;
        for(var i=0;i<navigation.ChildCount;i++)if(navigation.GetChildAt(i) is Button b){var selected=b.Tag?.ToString()==tab;b.SetTextColor(selected?Nui.Background:Nui.Muted);b.Background=Nui.Panel(selected?Nui.Accent:Nui.Raised,8,this);}
        content.RemoveAllViews();
        if(target=="recordings")
        {
            recordings??=new NativeRecordingsView(this,Api,Saves);if(recordings.Parent is ViewGroup parent)parent.RemoveView(recordings);content.AddView(recordings,new FrameLayout.LayoutParams(-1,-1));recordings.Resume();return;
        }
        if(target=="settings"){RenderSettings();return;}
        var ticket=epoch.Ticket;var loading=Nui.Label(this,"กำลังโหลดกล้อง…",14,Nui.Muted);loading.Gravity=GravityFlags.Center;content.AddView(loading,new FrameLayout.LayoutParams(-1,-1));
        try{cameras=await Api.Cameras(foreground.Token);if(epoch.Accepts(ticket)&&tab=="live"){RenderLive();StartStatusTimer();}}
        catch(OperationCanceledException){}
        catch(Exception ex){if(epoch.Accepts(ticket)){loading.Text=ex.Message;loading.Click+=(_,_)=>_ = Navigate("live");}}
    }
    sealed class LiveCard(CameraInfo camera,LinearLayout root,NativeVideoFrame frame,Button sound,ImageButton power,TextView status)
    {
        public readonly CameraInfo Camera=camera;public readonly LinearLayout Root=root;public readonly NativeVideoFrame Frame=frame;public readonly Button Sound=sound;public readonly ImageButton Power=power;public readonly TextView Status=status;
        public NativeCameraView? Player;public NativeLiveSession? Session;public bool Viewing,Listening;public int Generation;
    }
    void RenderLive()
    {
        cards.Clear();content.RemoveAllViews();
        var scroll=new ScrollView(this);var list=Nui.Column(this,8);scroll.AddView(list);content.AddView(scroll,new FrameLayout.LayoutParams(-1,-1));
        if(cameras.Count==0){list.AddView(Nui.Label(this,"ยังไม่มีกล้อง",14,Nui.Muted));return;}
        foreach(var camera in cameras)
        {
            var root=Nui.Column(this);root.Background=Nui.Panel(Nui.Surface,10,this);var header=Nui.Row(this);header.SetPadding(Nui.Dp(this,6),0,Nui.Dp(this,10),0);
            var power=Nui.Icon(this,"power","เปิด/ปิดการดูภาพ");header.AddView(power,Nui.Cell(this,38,38));
            var name=Nui.Label(this,camera.Name,14);name.SetMaxLines(1);name.Ellipsize=global::Android.Text.TextUtils.TruncateAt.End;header.AddView(name,new LinearLayout.LayoutParams(0,-1,1));
            var status=Nui.Label(this,"",10,Nui.Accent);header.AddView(status,new LinearLayout.LayoutParams(-2,-1));
            if(camera.RecordingEnabled){var rec=Nui.Label(this,"  REC",10,Nui.Danger);header.AddView(rec,new LinearLayout.LayoutParams(-2,-1));}
            root.AddView(header,Nui.Fill(this,40));
            var frame=new NativeVideoFrame(this);frame.SetBackgroundColor(Color.Black);root.AddView(frame,Nui.Fill(this));
            var actions=Nui.Row(this);actions.SetPadding(Nui.Dp(this,6),Nui.Dp(this,4),Nui.Dp(this,6),Nui.Dp(this,4));
            var sound=Nui.Button(this,"เปิดเสียง");var card=new LiveCard(camera,root,frame,sound,power,status);cards[camera.Id]=card;
            if(NativeUiPolicy.CanControl(Api.User?.Role)){var control=Nui.Button(this,"ควบคุม",()=>_ = ShowControls(camera));var p=new LinearLayout.LayoutParams(0,Nui.Dp(this,40),1){RightMargin=Nui.Dp(this,4)};actions.AddView(control,p);}
            actions.AddView(sound,new LinearLayout.LayoutParams(0,Nui.Dp(this,40),1){RightMargin=Nui.Dp(this,4)});
            actions.AddView(Nui.Icon(this,"snapshot","บันทึกภาพ",()=>Snapshot(card)),Nui.Cell(this,40,40));actions.AddView(Nui.Icon(this,"full","เต็มจอ",()=>EnterFullscreen(card)),Nui.Cell(this,40,40,0));root.AddView(actions,Nui.Fill(this));
            list.AddView(root,Nui.Fill(this,-2,8));name.Click+=(_,_)=>EnterFullscreen(card);sound.Click+=(_,_)=>ToggleListening(card);
            var prefs=GetSharedPreferences("native-viewing",FileCreationMode.Private)!;card.Viewing=camera.Enabled&&prefs.GetBoolean((Api.User?.Id??"")+"/"+camera.Id,true);power.Enabled=camera.Enabled;
            power.Click+=(_,_)=>{card.Viewing=!card.Viewing;prefs.Edit()!.PutBoolean((Api.User?.Id??"")+"/"+camera.Id,card.Viewing)!.Apply();_ = SetViewing(card);};_ = SetViewing(card);
        }
    }
    async Task SetViewing(LiveCard card)
    {
        var generation=++card.Generation;var previous=card.Session;var player=card.Player;card.Session=null;card.Player=null;card.Listening=false;UpdateCard(card);
        if(previous is not null)try{await previous.StopAsync();}catch{}if(player is not null){if(player.Parent is ViewGroup parent)parent.RemoveView(player);player.Release();}
        if(generation!=card.Generation||!card.Viewing||paused||tab!="live"||destroying)return;
        var view=new NativeCameraView(this);card.Player=view;card.Frame.AddView(view,new FrameLayout.LayoutParams(-1,-1));var session=new NativeLiveSession(Api,view,card.Camera);card.Session=session;
        session.Status+=state=>Ui(()=>{if(card.Session==session&&!paused){card.Status.Text=state=="live"?"สด":"";UpdateCard(card);}});
        session.Error+=message=>Ui(()=>{if(card.Session==session&&!paused){card.Status.Text="";card.Status.ContentDescription=message;}});
        session.ListeningChanged+=enabled=>Ui(()=>{if(card.Session==session){card.Listening=enabled;UpdateCard(card);}});
        view.SnapshotCreated+=image=>Ui(()=>{if(!paused&&card.Session==session)Saves.SaveImage(image,$"GimDVR-{card.Camera.Id}-{DateTime.Now:yyyyMMdd-HHmmss}.jpg");});
        try{await session.Start();}catch(Exception ex){if(card.Session==session&&!paused)Notice(ex.Message);}
    }
    void UpdateCard(LiveCard card)
    {
        card.Listening=card.Session?.IsListening==true;card.Power.Alpha=card.Viewing?1f:.4f;card.Sound.Enabled=card.Viewing&&card.Player?.HasAudio==true;card.Sound.Text=card.Listening?"ปิดเสียง":"เปิดเสียง";card.Sound.SetTextColor(card.Listening?Nui.Accent:Nui.Text);
        if(fullscreenCard==card&&fullscreenSound is not null){fullscreenSound.Text=card.Sound.Text;fullscreenSound.Enabled=card.Sound.Enabled;fullscreenSound.SetTextColor(card.Listening?Nui.Accent:Nui.Text);}
        if(controlledCamera==card.Camera.Id&&controlSound is not null){controlSound.Text=card.Sound.Text;controlSound.Enabled=card.Sound.Enabled;}
        if(!card.Viewing)card.Status.Text="";
    }
    void ToggleListening(LiveCard card)
    {
        if(card.Session is null||card.Player?.HasAudio!=true){Notice("กล้องยังไม่มีเสียงพร้อมฟัง");return;}
        try{card.Listening=!card.Listening;card.Session.SetListening(card.Listening);UpdateCard(card);}
        catch(Exception ex){card.Listening=false;UpdateCard(card);Notice(ex.Message);}
    }
    void Snapshot(LiveCard card){if(card.Session is null)Notice("เปิดภาพกล้องก่อนบันทึกภาพ");else if(!card.Session.HasFrame)Notice("รอภาพจากกล้องก่อนบันทึกภาพ");else card.Session.Snapshot();}
    async Task StopLive()
    {
        statusTimer?.Dispose();statusTimer=null;
        var stopping=new List<Task>();foreach(var card in cards.Values){card.Generation++;var session=card.Session;card.Session=null;card.Listening=false;if(session is not null)stopping.Add(session.StopAsync());UpdateCard(card);}
        try{await Task.WhenAll(stopping);}catch{}
    }
    void StartStatusTimer(){statusTimer?.Dispose();statusTimer=new System.Threading.Timer(_=>Ui(()=>{if(!paused&&tab=="live")foreach(var card in cards.Values)UpdateCard(card);}),null,0,1000);}
    void EnterFullscreen(LiveCard card)
    {
        if(fullscreen is not null||card.Player is null)return;
        CloseControls();fullscreenCard=card;
        var dialog=new Dialog(this,global::Android.Resource.Style.ThemeMaterialNoActionBar);fullscreen=dialog;var box=new FrameLayout(this);box.SetBackgroundColor(Color.Black);fullscreenHost=box;
        if(card.Player.Parent is ViewGroup parent)parent.RemoveView(card.Player);box.AddView(card.Player,new FrameLayout.LayoutParams(-1,-1));
        var top=Nui.Row(this);top.SetPadding(Nui.Dp(this,8),Nui.Dp(this,6),Nui.Dp(this,8),Nui.Dp(this,6));top.AddView(Nui.Icon(this,"back","กลับหน้ารวม",ExitFullscreen),Nui.Cell(this));top.AddView(Nui.Label(this,card.Camera.Name,15),new LinearLayout.LayoutParams(0,Nui.Dp(this,44),1));box.AddView(top,new FrameLayout.LayoutParams(-1,-2,GravityFlags.Top));
        var actions=Nui.Row(this);actions.SetPadding(Nui.Dp(this,8),0,Nui.Dp(this,8),Nui.Dp(this,10));
        if(NativeUiPolicy.CanControl(Api.User?.Role))actions.AddView(Nui.Button(this,"ควบคุม",()=>_ = ShowControls(card.Camera)),Nui.Cell(this,92));
        var sound=Nui.Button(this,card.Listening?"ปิดเสียง":"เปิดเสียง");fullscreenSound=sound;sound.Enabled=card.Sound.Enabled;sound.Click+=(_,_)=>ToggleListening(card);actions.AddView(sound,Nui.Cell(this,92));actions.AddView(Nui.Icon(this,"snapshot","บันทึกภาพ",()=>Snapshot(card)),Nui.Cell(this));box.AddView(actions,new FrameLayout.LayoutParams(-2,-2,GravityFlags.Bottom|GravityFlags.Right));
        dialog.SetContentView(box);dialog.DismissEvent+=(_,_)=>ReturnFromFullscreen(card,dialog);dialog.Show();dialog.Window?.SetLayout(-1,-1);HideSystemBars(dialog.Window,true);RequestedOrientation=ScreenOrientation.SensorLandscape;
    }
    void ExitFullscreen(){var current=fullscreen;fullscreen=null;CloseControls();current?.Dismiss();}
    void ReturnFromFullscreen(LiveCard card,Dialog dialog)
    {
        if(fullscreen==dialog)fullscreen=null;CloseControls();if(card.Player?.Parent is ViewGroup parent)parent.RemoveView(card.Player);
        if(!destroying&&card.Player is not null)card.Frame.AddView(card.Player,new FrameLayout.LayoutParams(-1,-1));fullscreenCard=null;fullscreenHost=null;fullscreenSound=null;RequestedOrientation=ScreenOrientation.Portrait;
    }
    static void HideSystemBars(Window? window,bool hide)
    {
        if(window is null)return;
        if(OperatingSystem.IsAndroidVersionAtLeast(30)){var controller=window.InsetsController;if(controller is not null){controller.SystemBarsBehavior=(int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;if(hide)controller.Hide(WindowInsets.Type.SystemBars());else controller.Show(WindowInsets.Type.SystemBars());}}
        else{if(hide)window.SetFlags(WindowManagerFlags.Fullscreen,WindowManagerFlags.Fullscreen);else window.ClearFlags(WindowManagerFlags.Fullscreen);}
    }
    protected override void OnPause()
    {
        paused=true;epoch.Pause();foreground.Cancel();CancelMicrophonePermission();CloseForms();CloseControls();recordings?.Pause();pauseCleanup=StopMedia();base.OnPause();
    }
    async Task StopMedia(){Task speech;try{speech=Talk.Stop();}catch{speech=Task.CompletedTask;}try{await Task.WhenAll(StopLive(),speech);}catch{}}
    protected override async void OnResume()
    {
        base.OnResume();if(Api is null||!paused)return;paused=false;epoch.Resume();foreground.Dispose();foreground=new();
        try{await pauseCleanup;if(destroying||paused)return;if(home){if(tab=="recordings")recordings?.Resume();else if(tab=="live"){ExitFullscreen();await Navigate("live");}}else _ = Restore();}catch(Exception ex){Notice(ex.Message);}
    }
    public override void OnBackPressed()
    {
        if(controlDialog?.IsShowing==true){CloseControls();return;}if(fullscreen is not null){ExitFullscreen();return;}if(home&&tab!="live"){_ = Navigate("live");return;}MoveTaskToBack(true);
    }
    protected override void OnActivityResult(int requestCode,Result resultCode,Intent? data){base.OnActivityResult(requestCode,resultCode,data);Saves?.OnActivityResult(requestCode,resultCode,data);}
    protected override void OnDestroy()
    {
        destroying=true;foreground.Cancel();CancelMicrophonePermission();CloseForms();CloseControls();ExitFullscreen();recordings?.Release();statusTimer?.Dispose();Saves?.Dispose();
        _ = StopMedia().ContinueWith(_=>Api.Dispose());base.OnDestroy();
    }
    void TalkChanged(string state)=>Ui(()=>{if(talkButton is not null){talkButton.Text=Talk.IsActive?"หยุดพูด":"พูดออกลำโพง";talkButton.SetTextColor(Talk.IsActive?Nui.Danger:Nui.Text);}if(talkStatus is not null)talkStatus.Text=state;});
    sealed class Insets:Java.Lang.Object,View.IOnApplyWindowInsetsListener
    {
        public WindowInsets OnApplyWindowInsets(View view,WindowInsets insets)
        {
            if(OperatingSystem.IsAndroidVersionAtLeast(30)){var safe=insets.GetInsets(WindowInsets.Type.SystemBars()|WindowInsets.Type.DisplayCutout());view.SetPadding(safe.Left,safe.Top,safe.Right,safe.Bottom);}return insets;
        }
    }
}
