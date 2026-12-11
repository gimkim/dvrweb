namespace GimDvr.AndroidApp;

// This state is independent of Android views so asynchronous work can be checked
// before touching a new page, resumed activity, or replacement control dialog.
public sealed class NativeUiEpoch
{
    int generation;
    bool active=true;
    public int Ticket=>generation;
    public bool Accepts(int ticket)=>active&&ticket==generation;
    public void Advance()=>generation++;
    public void Pause(){active=false;generation++;}
    public void Resume(){active=true;generation++;}
}

public sealed class NativePanLease
{
    public string? Camera { get; private set; }
    public string? Token { get; private set; }
    public string? Direction { get; private set; }
    public string Begin(string camera,string direction)
    {
        if(direction is not ("up" or "down" or "left" or "right"))throw new ArgumentException("Invalid pan direction");
        Camera=camera;Direction=direction;return Token=Guid.NewGuid().ToString("D");
    }
    public bool IsCurrent(string token)=>Token==token;
    public (string Camera,string Token)? Stop()
    {
        var camera=Camera;var token=Token;Camera=Token=Direction=null;
        return camera is null||token is null?null:(camera,token);
    }
}

public static class NativeUiPolicy
{
    public static bool CanControl(string? role)=>role is "admin" or "operator";
    public static bool CanAdminister(string? role)=>role=="admin";
    public static bool? Binary(string? value)=>value switch{"1"=>true,"0"=>false,_=>null};
    public static int? Volume(string? value)=>int.TryParse(value,out var number)&&number is >=0 and <=31?number:null;
}
