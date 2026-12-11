using GimDvr.AndroidApp;

var passed=0;
void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS "+text);passed++;}
var ui=new NativeUiEpoch();var load=ui.Ticket;
Check(ui.Accepts(load),"current foreground result is accepted");
ui.Advance();Check(!ui.Accepts(load),"navigation invalidates an older loading result");
var control=ui.Ticket;ui.Advance();Check(!ui.Accepts(control),"a replacement control page ignores its predecessor's callback");
var permission=ui.Ticket;ui.Pause();Check(!ui.Accepts(permission),"backgrounding invalidates a delayed microphone grant");
Check(!ui.Accepts(ui.Ticket),"a new callback cannot enter the UI while paused");
ui.Resume();Check(!ui.Accepts(permission)&&ui.Accepts(ui.Ticket),"resume permits only newly issued work");
var refreshed=ui.Ticket;ui.Pause();ui.Resume();Check(!ui.Accepts(refreshed),"a second suspend cycle cannot revive prior camera work");
var lease=new NativePanLease();Check(lease.Stop() is null,"idle pan release sends no phantom movement token");
var first=lease.Begin("front-door","left");Check(Guid.TryParse(first,out _),"movement receives a unique server-compatible token");
Check(lease.IsCurrent(first)&&lease.Camera=="front-door"&&lease.Direction=="left","held direction owns exactly one camera token");
var released=lease.Stop();Check(released is {Camera:"front-door"}&&released.Value.Token==first,"release returns the exact held camera and token");
Check(!lease.IsCurrent(first)&&lease.Camera is null&&lease.Token is null,"release prevents a late callback from renewing movement");
var second=lease.Begin("side","up");Check(second!=first&&!lease.IsCurrent(first)&&lease.IsCurrent(second),"a new press cannot inherit a closed lease");
var before=lease.Token;try{lease.Begin("side","unknown");throw new Exception("accepted invalid direction");}catch(ArgumentException){Check(lease.Token==before,"invalid direction cannot replace an existing press");}
lease.Stop();Check(lease.Stop() is null,"duplicate release is idempotent");
Check(NativeUiPolicy.CanControl("admin")&&NativeUiPolicy.CanControl("operator"),"administrator and operator can open native controls");
Check(!NativeUiPolicy.CanControl("viewer")&&!NativeUiPolicy.CanControl(null)&&!NativeUiPolicy.CanControl("other"),"viewer and unknown roles do not receive control actions");
Check(NativeUiPolicy.CanAdminister("admin")&&!NativeUiPolicy.CanAdminister("operator")&&!NativeUiPolicy.CanAdminister("viewer"),"management is administrator-only");
Check(NativeUiPolicy.Binary("1")==true&&NativeUiPolicy.Binary("0")==false,"known camera binary states are distinct");
Check(NativeUiPolicy.Binary(null) is null&&NativeUiPolicy.Binary("broken") is null&&NativeUiPolicy.Binary("2") is null,"missing or malformed camera state remains unknown");
Check(NativeUiPolicy.Volume("0")==0&&NativeUiPolicy.Volume("31")==31,"camera volume range preserves both endpoints");
Check(NativeUiPolicy.Volume("-1") is null&&NativeUiPolicy.Volume("32") is null&&NativeUiPolicy.Volume("broken") is null,"invalid volume does not become a writable guessed zero");
Console.WriteLine($"{passed} native UI policy checks passed; no Android/device/browser/production activity occurred.");
