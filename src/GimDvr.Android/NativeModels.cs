using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GimDvr.AndroidApp;

public interface INativeSessionStore
{
    string? Read();
    void Write(string value);
    void Clear();
}

public sealed record UserInfo
{
    public string Id{get;init;}="";
    public string Username{get;init;}="";
    public string Role{get;init;}="viewer";
    public bool CanControl=>Role is "admin" or "operator";
    public bool IsAdmin=>Role=="admin";
}
public sealed record CameraInfo
{
    public string Id{get;init;}="";
    public string Name{get;init;}="Camera";
    public string Driver{get;init;}="vstarcam";
    public string Host{get;init;}="";
    public int HttpPort{get;init;}=80;
    public int RtspPort{get;init;}=10554;
    public string RtspPath{get;init;}="/tcp/av0_0";
    public string Username{get;init;}="admin";
    public string? Uid{get;init;}
    public string? MacAddress{get;init;}
    public bool Enabled{get;init;}=true;
    public bool RecordingEnabled{get;init;}
    public string RecordingRoot{get;init;}="";
    public int? RetentionDays{get;init;}
    public int Revision{get;init;}
    public string TalkMode{get;init;}="auto";
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public JsonElement Status{get;init;}
}
public sealed class ApiException(HttpStatusCode status,string message):Exception(message)
{
    public HttpStatusCode StatusCode{get;}=status;
}
public static class NativeJson
{
    public static string Text(this JsonElement value,string name,string fallback="")=>value.ValueKind==JsonValueKind.Object&&value.TryGetProperty(name,out var field)?field.ValueKind switch{JsonValueKind.String=>field.GetString()??fallback,JsonValueKind.Number=>field.GetRawText(),JsonValueKind.True=>"true",JsonValueKind.False=>"false",_=>fallback}:fallback;
    public static bool Flag(this JsonElement value,string name)=>value.ValueKind==JsonValueKind.Object&&value.TryGetProperty(name,out var field)&&field.ValueKind==JsonValueKind.True;
    public static int Number(this JsonElement value,string name,int fallback=0)=>int.TryParse(value.Text(name),System.Globalization.NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out var result)?result:fallback;
}
public static class NativeApiRules
{
    public static readonly Uri Server=new("https://gimgim.ddns.net/gimdvr/");
    public static Uri ApiUrl(string path)
    {
        if(string.IsNullOrWhiteSpace(path)||path.Length>8192||path.StartsWith('/')||path.StartsWith('\\')||path.Contains('\\')||path.Contains('#')||path.Contains("://",StringComparison.Ordinal)||path.Any(char.IsControl))throw new ArgumentException("ที่อยู่คำขอไม่ถูกต้อง");
        var decoded=Uri.UnescapeDataString(path.Split('?',2)[0]);
        if(decoded.Split('/').Any(p=>p is "." or "..")||decoded.Contains('\\')||decoded.Contains('%')||decoded.StartsWith('/'))throw new ArgumentException("ที่อยู่คำขอไม่ถูกต้อง");
        var result=new Uri(Server,"api/"+path);
        if(result.Scheme!=Server.Scheme||result.Host!=Server.Host||result.Port!=Server.Port||!result.AbsolutePath.StartsWith("/gimdvr/api/",StringComparison.Ordinal)||!string.IsNullOrEmpty(result.UserInfo))throw new ArgumentException("ไม่อนุญาตคำขอนอกเซิร์ฟเวอร์");
        return result;
    }
    public static bool SameServer(Uri uri)=>uri.Scheme==Server.Scheme&&uri.Host==Server.Host&&uri.Port==443&&string.IsNullOrEmpty(uri.UserInfo)&&uri.AbsolutePath.StartsWith("/gimdvr/api/",StringComparison.Ordinal);
}
