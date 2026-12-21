using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
namespace GimDvr;

public record DetectionSettings(int Workers=1,double ReadRate=4,string RemoteUrl="",int RemoteWorkers=1,int RetrySeconds=15,bool PauseWhenOffline=false)
{
    public const int MaxRemoteWorkers=16;
    public void Validate()
    {
        if(Workers<1||Workers>4||!double.IsFinite(ReadRate)||ReadRate<0||ReadRate>32)
            throw new ArgumentException("จำนวน worker ต้องเป็น 1–4 และความเร็วอ่านต้องเป็น 0–32 เท่า (0 = ไม่จำกัด)");
        if(RemoteWorkers is <1 or >MaxRemoteWorkers || RetrySeconds is <1 or >3600)
            throw new ArgumentException($"Motion Service ต้องมี 1–{MaxRemoteWorkers} งาน และลองใหม่ทุก 1–3600 วินาที");
        if(RemoteUrl is null || RemoteUrl!="" && (RemoteUrl.Length>2048 || !Uri.TryCreate(RemoteUrl,UriKind.Absolute,out var uri)
            || uri.Scheme!="https" || uri.UserInfo!="" || uri.Query!="" || uri.Fragment!="" || !uri.IsWellFormedOriginalString()))
            throw new ArgumentException("ใช้ URL แบบ HTTPS โดยไม่มีชื่อผู้ใช้ รหัสผ่าน query หรือ fragment");
    }
}
public sealed record DetectionUpdate(int Workers,double ReadRate,string RemoteUrl="",int RemoteWorkers=1,int RetrySeconds=15,string? ApiKey=null,bool PauseWhenOffline=false)
{
    public DetectionSettings Settings()=>new(Workers,ReadRate,RemoteUrl?.Trim()??"",RemoteWorkers,RetrySeconds,PauseWhenOffline);
}
public sealed partial class Store
{
    internal (DetectionSettings Settings,string? Secret,string Revision) DetectionConfig(IConfiguration config)
    {
        using var db=Open();using var cmd=db.CreateCommand();cmd.CommandText="SELECT json FROM settings WHERE key='detection'";
        if(cmd.ExecuteScalar() is string json)
        {
            var node=JsonNode.Parse(json)!;
            return (node.Deserialize<DetectionSettings>()!,node["ProtectedKey"]?.GetValue<string>(),node["Revision"]?.GetValue<string>()??"");
        }
        return (new(Math.Clamp(config.GetValue<int?>("Dvr:DetectionConcurrency")??1,1,4),Math.Clamp(config.GetValue<double?>("Dvr:DetectionReadRate")??4,0,32)),null,"");
    }
    public DetectionSettings DetectionSettings(IConfiguration config)=>DetectionConfig(config).Settings;
    IDataProtector MotionKey(string url)=>protector.CreateProtector("MotionService.v1",url);
    internal string ReadMotionKey(string url,string secret)=>MotionKey(url).Unprotect(secret);
    public void SaveDetectionSettings(DetectionSettings value,string? apiKey=null)
    {
        value.Validate();
        using var db=Open();
        using var tx=db.BeginTransaction();
        using var cmd=db.CreateCommand();cmd.Transaction=tx;
        var node=JsonSerializer.SerializeToNode(value)!;
        node["Revision"]=Guid.NewGuid().ToString("N");
        if(value.RemoteUrl!="")
        {
            if(string.IsNullOrEmpty(apiKey))
            {
                cmd.CommandText="SELECT json FROM settings WHERE key='detection'";
                if(cmd.ExecuteScalar() is not string json || JsonNode.Parse(json)!["ProtectedKey"]?.GetValue<string>() is not string secret
                    || JsonSerializer.Deserialize<DetectionSettings>(json)!.RemoteUrl!=value.RemoteUrl)
                    throw new ArgumentException("กรอก API Key เมื่อกำหนดหรือเปลี่ยน URL");
                node["ProtectedKey"]=secret;
            }
            else
            {
                if(apiKey.Length is <32 or >512 || apiKey.Any(c=>c<'!'||c>'~'))throw new ArgumentException("API Key ต้องเป็นอักขระ ASCII 32–512 ตัว ไม่มีช่องว่าง");
                node["ProtectedKey"]=MotionKey(value.RemoteUrl).Protect(apiKey);
            }
        }
        cmd.CommandText="INSERT INTO settings VALUES('detection',$json) ON CONFLICT(key) DO UPDATE SET json=$json";
        Param(cmd,"$json",node.ToJsonString());cmd.ExecuteNonQuery();tx.Commit();
    }
}
