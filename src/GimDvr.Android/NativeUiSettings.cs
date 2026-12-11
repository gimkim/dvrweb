using Android.App;
using Android.Content;
using Android.Views;
using Android.Widget;
using System.Globalization;
using System.Text.Json;

namespace GimDvr.AndroidApp;

public sealed partial class MainActivity
{
    readonly HashSet<Dialog> forms=[];
    void CloseForms()
    {
        foreach(var dialog in forms.ToArray())if(dialog.IsShowing)dialog.Dismiss();
        forms.Clear();
    }
    void ShowAccountMenu()
    {
        if(Api.User is null)return;
        var menu=new AlertDialog.Builder(this);menu.SetTitle(Api.User.Username);menu.SetItems(["เปลี่ยนรหัสผ่าน","ออกจากระบบ"],(_,e)=>{if(e.Which==0)ShowChangePassword();else _ = Logout();});menu.Show();
    }
    async Task Logout()
    {
        home=false;epoch.Advance();CloseForms();CloseControls();ExitFullscreen();recordings?.Release();recordings=null;Saves.CancelDownloads();await StopMedia();
        try{await Api.Logout();}catch(Exception ex){Notice(ex.Message);}cards.Clear();ShowLogin();
    }
    void RenderSettings()
    {
        var scroll=new ScrollView(this);var list=Nui.Column(this,12);scroll.AddView(list);content.AddView(scroll,new FrameLayout.LayoutParams(-1,-1));
        list.AddView(Nui.Label(this,"บัญชี",17),Nui.Fill(this,38));
        list.AddView(Nui.Label(this,$"{Api.User?.Username} · {RoleLabel(Api.User?.Role)}",13,Nui.Muted),Nui.Fill(this,34,8));
        list.AddView(Nui.Button(this,"เปลี่ยนรหัสผ่าน",ShowChangePassword),Nui.Fill(this,44,8));
        if(NativeUiPolicy.CanAdminister(Api.User?.Role))
        {
            list.AddView(Nui.Label(this,"ผู้ดูแลระบบ",17),Nui.Fill(this,42));
            list.AddView(Nui.Button(this,"จัดการกล้อง",()=>_ = ShowCameraManagement()),Nui.Fill(this,44,8));
            list.AddView(Nui.Button(this,"จัดการผู้ใช้",()=>_ = ShowUsers()),Nui.Fill(this,44,8));
            list.AddView(Nui.Button(this,"วิเคราะห์คลิปบน NAS",()=>_ = ShowDetectionSettings()),Nui.Fill(this,44,8));
            list.AddView(Nui.Button(this,"สถานะและกิจกรรม",()=>_ = ShowSystem()),Nui.Fill(this,44,8));
        }
        list.AddView(Nui.Button(this,"ออกจากระบบ",()=>_ = Logout()),Nui.Fill(this,44,16));
        list.AddView(Nui.Label(this,"GimDVR · Android native\nภาพและเสียงผ่านเซิร์ฟเวอร์ในบ้าน",12,Nui.Muted),Nui.Fill(this));
    }
    static string RoleLabel(string? role)=>role switch{"admin"=>"ผู้ดูแล","operator"=>"ผู้ควบคุม",_=>"ผู้ดู"};
    (Dialog Dialog,LinearLayout Form,TextView Error) FormDialog(string title)
    {
        var dialog=new Dialog(this);forms.Add(dialog);dialog.DismissEvent+=(_,_)=>forms.Remove(dialog);var outer=Nui.Column(this,14);outer.Background=Nui.Panel(Nui.Surface,12,this);
        var heading=Nui.Row(this);heading.AddView(Nui.Label(this,title,17),new LinearLayout.LayoutParams(0,Nui.Dp(this,42),1));heading.AddView(Nui.Button(this,"ปิด",dialog.Dismiss),Nui.Cell(this,60,40,0));outer.AddView(heading,Nui.Fill(this));
        var scroll=new ScrollView(this);var form=Nui.Column(this);scroll.AddView(form);outer.AddView(scroll,new LinearLayout.LayoutParams(-1,0,1));var error=Nui.Label(this,"",12,Nui.Danger);outer.AddView(error,Nui.Fill(this));
        dialog.SetContentView(outer);dialog.Show();dialog.Window?.SetBackgroundDrawableResource(global::Android.Resource.Color.Transparent);dialog.Window?.SetLayout(-1,(int)((Resources?.DisplayMetrics?.HeightPixels??800)*.84));dialog.Window?.SetGravity(GravityFlags.Bottom);dialog.Window?.SetSoftInputMode(SoftInput.AdjustResize);
        return(dialog,form,error);
    }
    EditText AddField(LinearLayout form,string label,string? value=null,bool password=false)
    {
        form.AddView(Nui.Label(this,label,12,Nui.Muted),Nui.Fill(this,28));var input=Nui.Input(this,label,value,password);form.AddView(input,Nui.Fill(this,44,5));return input;
    }
    Switch AddFlag(LinearLayout form,string label,bool value)
    {var field=new Switch(this){Text=label,TextSize=13,Checked=value};field.SetTextColor(Nui.Text);form.AddView(field,Nui.Fill(this,44));return field;}
    Spinner AddChoice(LinearLayout form,string label,IReadOnlyList<string> items,int selected=0)
    {
        form.AddView(Nui.Label(this,label,12,Nui.Muted),Nui.Fill(this,28));var field=new Spinner(this);var adapter=new ArrayAdapter<string>(this,global::Android.Resource.Layout.SimpleSpinnerItem,items.ToArray());adapter.SetDropDownViewResource(global::Android.Resource.Layout.SimpleSpinnerDropDownItem);field.Adapter=adapter;field.SetSelection(selected);form.AddView(field,Nui.Fill(this,44,5));return field;
    }
    void ShowChangePassword()
    {
        var ui=FormDialog("เปลี่ยนรหัสผ่าน");var current=AddField(ui.Form,"รหัสผ่านปัจจุบัน",password:true);var next=AddField(ui.Form,"รหัสผ่านใหม่",password:true);var confirm=AddField(ui.Form,"ยืนยันรหัสผ่านใหม่",password:true);var save=Nui.Button(this,"บันทึก",primary:true);ui.Form.AddView(save,Nui.Fill(this,44,8));
        save.Click+=async(_,_)=>
        {
            if(string.IsNullOrEmpty(next.Text)||next.Text!=confirm.Text){ui.Error.Text="ระบุรหัสใหม่ให้ตรงกัน";return;}save.Enabled=false;
            try{await Api.Post("password",new{current=current.Text,newPassword=next.Text},foreground.Token);current.Text=next.Text=confirm.Text="";ui.Dialog.Dismiss();Notice("เปลี่ยนรหัสผ่านแล้ว กรุณาเข้าสู่ระบบใหม่");await Logout();}
            catch(Exception ex){ui.Error.Text=ex.Message;}finally{save.Enabled=true;}
        };
    }
    async Task ShowCameraManagement()
    {
        var ui=FormDialog("จัดการกล้อง");ui.Form.AddView(Nui.Button(this,"เพิ่มกล้อง",()=>ShowCameraEditor(null)),Nui.Fill(this,44,8));
        try
        {
            cameras=await Api.Cameras(foreground.Token);
            foreach(var camera in cameras)
            {
                var row=Nui.Row(this);row.SetPadding(0,Nui.Dp(this,4),0,Nui.Dp(this,4));var name=Nui.Label(this,$"{camera.Name}\n{camera.Host} · {(camera.Enabled?"เปิด":"ปิด")}",13);row.AddView(name,new LinearLayout.LayoutParams(0,-2,1));row.AddView(Nui.Button(this,"แก้ไข",()=>ShowCameraEditor(camera)),Nui.Cell(this,76));ui.Form.AddView(row,Nui.Fill(this,56));
            }
        }
        catch(Exception ex){ui.Error.Text=ex.Message;}
    }
    void ShowCameraEditor(CameraInfo? camera)
    {
        var ui=FormDialog(camera is null?"เพิ่มกล้อง":"ตั้งค่ากล้อง");
        var id=AddField(ui.Form,"รหัสกล้อง",camera?.Id??"camera-"+Guid.NewGuid().ToString("N")[..8]);id.Enabled=camera is null;
        var name=AddField(ui.Form,"ชื่อ",camera?.Name);var driver=AddChoice(ui.Form,"ไดรเวอร์",["VStarcam","RTSP"],camera?.Driver=="rtsp"?1:0);
        var host=AddField(ui.Form,"IP กล้องใน LAN",camera?.Host);host.InputType=global::Android.Text.InputTypes.ClassPhone;
        var http=AddField(ui.Form,"พอร์ตควบคุม",(camera?.HttpPort??80).ToString());var rtsp=AddField(ui.Form,"พอร์ต RTSP",(camera?.RtspPort??10554).ToString());
        var path=AddField(ui.Form,"RTSP path",camera?.RtspPath??"/tcp/av0_0");var username=AddField(ui.Form,"ชื่อผู้ใช้กล้อง",camera?.Username??"admin");var password=AddField(ui.Form,camera is null?"รหัสผ่านกล้อง":"รหัสผ่านกล้องใหม่ · ว่างไว้เพื่อคงเดิม",password:true);
        var uid=AddField(ui.Form,"UID",camera?.Uid);var mac=AddField(ui.Form,"MAC address",camera?.MacAddress);var enabled=AddFlag(ui.Form,"เปิดใช้งานกล้อง",camera?.Enabled??true);
        var recording=AddFlag(ui.Form,"เปิดบันทึก",camera?.RecordingEnabled??false);var root=AddField(ui.Form,"โฟลเดอร์บันทึกบน NAS",camera?.RecordingRoot);var retention=AddField(ui.Form,"เก็บกี่วัน · ว่าง = ไม่จำกัด",camera?.RetentionDays?.ToString());
        var save=Nui.Button(this,"บันทึก",primary:true);ui.Form.AddView(save,Nui.Fill(this,44,10));
        save.Click+=async(_,_)=>
        {
            try
            {
                if(!int.TryParse(http.Text,out var httpPort)||!int.TryParse(rtsp.Text,out var rtspPort))throw new InvalidDataException("พอร์ตต้องเป็นตัวเลข");
                int? days=null;if(!string.IsNullOrWhiteSpace(retention.Text)){if(!int.TryParse(retention.Text,out var parsed)||parsed<1)throw new InvalidDataException("จำนวนวันต้องมากกว่า 0");days=parsed;}
                save.Enabled=false;
                var value=new{id=id.Text?.Trim(),name=name.Text?.Trim(),driver=driver.SelectedItemPosition==1?"rtsp":"vstarcam",host=host.Text?.Trim(),httpPort,rtspPort,rtspPath=path.Text?.Trim(),username=username.Text,uid=uid.Text?.Trim(),macAddress=mac.Text?.Trim(),enabled=enabled.Checked,recordingEnabled=recording.Checked,recordingRoot=root.Text?.Trim()??"",retentionDays=days,revision=camera?.Revision??1,talkMode=camera?.TalkMode??"auto"};
                await Api.Post("cameras",new{camera=value,password=string.IsNullOrEmpty(password.Text)?null:password.Text},foreground.Token);password.Text="";ui.Dialog.Dismiss();cameras=await Api.Cameras(foreground.Token);Notice("บันทึกกล้องแล้ว");
            }
            catch(Exception ex){ui.Error.Text=ex.Message;}finally{save.Enabled=true;}
        };
        if(camera is not null)
        {
            var delete=Nui.Button(this,"ลบกล้อง");delete.SetTextColor(Nui.Danger);ui.Form.AddView(delete,Nui.Fill(this,44));
            delete.Click+=(_,_)=>{var confirmation=new AlertDialog.Builder(this);confirmation.SetTitle("ลบรายการกล้อง?");confirmation.SetMessage("ไฟล์บันทึกเดิมจะไม่ถูกลบ");confirmation.SetNegativeButton("ยกเลิก",(_,_)=>{});confirmation.SetPositiveButton("ลบ",async(_,_)=>{try{await Api.Delete($"cameras/{Uri.EscapeDataString(camera.Id)}",foreground.Token);ui.Dialog.Dismiss();Notice("ลบรายการกล้องแล้ว");}catch(Exception ex){ui.Error.Text=ex.Message;}});confirmation.Show();};
        }
    }
    async Task ShowUsers()
    {
        var ui=FormDialog("จัดการผู้ใช้");ui.Form.AddView(Nui.Button(this,"เพิ่มผู้ใช้",()=>ShowUserEditor(null)),Nui.Fill(this,44,8));
        try{var users=await Api.Get("users",foreground.Token);foreach(var user in users.EnumerateArray()){var item=user.Clone();var button=Nui.Button(this,$"{Text(item,"username")} · {RoleLabel(Text(item,"role"))}{(Bool(item,"enabled")?"":" · ปิด")}",()=>ShowUserEditor(item));ui.Form.AddView(button,Nui.Fill(this,48,6));}}
        catch(Exception ex){ui.Error.Text=ex.Message;}
    }
    void ShowUserEditor(JsonElement? user)
    {
        var ui=FormDialog(user is null?"เพิ่มผู้ใช้":"แก้ไขผู้ใช้");var name=AddField(ui.Form,"ชื่อผู้ใช้",user is {} u?Text(u,"username"):"");
        var selected=user is {} existing?Text(existing,"role"):"viewer";var role=AddChoice(ui.Form,"สิทธิ์",["ผู้ดู","ผู้ควบคุม","ผู้ดูแล"],selected=="admin"?2:selected=="operator"?1:0);var enabled=AddFlag(ui.Form,"เปิดใช้งาน",user is null||Bool(user.Value,"enabled"));var password=AddField(ui.Form,user is null?"รหัสผ่าน":"รหัสผ่านใหม่ · ว่างไว้เพื่อคงเดิม",password:true);var save=Nui.Button(this,"บันทึก",primary:true);ui.Form.AddView(save,Nui.Fill(this,44,8));
        save.Click+=async(_,_)=>{save.Enabled=false;try{var input=new{username=name.Text,role=role.SelectedItemPosition switch{2=>"admin",1=>"operator",_=>"viewer"},enabled=enabled.Checked,password=string.IsNullOrEmpty(password.Text)?null:password.Text};if(user is {} value)await Api.Put($"users/{Uri.EscapeDataString(Text(value,"id"))}",input,foreground.Token);else await Api.Post("users",input,foreground.Token);password.Text="";ui.Dialog.Dismiss();Notice("บันทึกผู้ใช้แล้ว");}catch(Exception ex){ui.Error.Text=ex.Message;}finally{save.Enabled=true;}};
    }
    async Task ShowDetectionSettings()
    {
        var ui=FormDialog("วิเคราะห์คลิปบน NAS");
        try
        {
            var settings=await Api.Get("detection-settings",foreground.Token);var workers=AddField(ui.Form,"จำนวน worker · 1–4",Text(settings,"workers"));var speed=AddField(ui.Form,"ความเร็วอ่าน · 0 = ไม่จำกัด",Text(settings,"readRate"));
            workers.InputType=global::Android.Text.InputTypes.ClassNumber;speed.InputType=global::Android.Text.InputTypes.ClassNumber|global::Android.Text.InputTypes.NumberFlagDecimal;
            ui.Form.AddView(Nui.Label(this,"ผล Motion/Human ของไฟล์บันทึก แยกจากการตรวจจับในตัวกล้อง",12,Nui.Muted),Nui.Fill(this,-2,10));var save=Nui.Button(this,"บันทึก",primary:true);ui.Form.AddView(save,Nui.Fill(this,44));
            save.Click+=async(_,_)=>{try{if(!int.TryParse(workers.Text,out var count)||!double.TryParse(speed.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var rate))throw new InvalidDataException("กรอกตัวเลขให้ถูกต้อง");save.Enabled=false;await Api.Put("detection-settings",new{workers=count,readRate=rate},foreground.Token);ui.Dialog.Dismiss();Notice("บันทึกแล้ว");}catch(Exception ex){ui.Error.Text=ex.Message;}finally{save.Enabled=true;}};
        }
        catch(Exception ex){ui.Error.Text=ex.Message;}
    }
    async Task ShowSystem()
    {
        var ui=FormDialog("สถานะและกิจกรรม");
        try
        {
            var status=await Api.Get("system",foreground.Token);if(status.TryGetProperty("webrtc",out var rtc))ui.Form.AddView(Nui.Label(this,$"{Text(status,"machine")}\nภาพสด: {(Bool(rtc,"ready")?"พร้อม":"กำลังเตรียม")} · กำลังดู {Text(rtc,"activeSessions","0")} ช่อง",14),Nui.Fill(this,-2,14));
            ui.Form.AddView(Nui.Label(this,"กิจกรรมล่าสุด",15),Nui.Fill(this,36));var rows=await Api.Get("audit",foreground.Token);
            foreach(var row in rows.EnumerateArray().Take(100))
            {
                var when=Text(row,"time",Text(row,"at",Text(row,"timeUtc")));if(DateTimeOffset.TryParse(when,out var time))when=time.LocalDateTime.ToString("dd/MM HH:mm");
                var line=Nui.Label(this,$"{when} · {Text(row,"actor",Text(row,"username"))}\n{Text(row,"action")} {Text(row,"detail")}",12,Nui.Muted);line.SetPadding(0,Nui.Dp(this,7),0,Nui.Dp(this,7));ui.Form.AddView(line,Nui.Fill(this));
            }
        }
        catch(Exception ex){ui.Error.Text=ex.Message;}
    }
}
