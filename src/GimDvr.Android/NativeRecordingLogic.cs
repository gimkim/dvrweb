using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GimDvr.AndroidApp;

public sealed record NativeRecording(string Id,string CameraId,string CameraName,DateTimeOffset Start,double Duration,long Bytes,string DetectionState,bool? Motion,bool? Human,string Format="mp4")
{
    public string Mime => Format=="mkv" ? "video/x-matroska" : "video/mp4";
    public static NativeRecording Parse(JsonElement value)
    {
        var detection=value.TryGetProperty("detection",out var d)&&d.ValueKind==JsonValueKind.Object?d:default;
        bool? Flag(string name)=>detection.ValueKind==JsonValueKind.Object&&detection.TryGetProperty(name,out var f)&&f.ValueKind is JsonValueKind.True or JsonValueKind.False?f.GetBoolean():null;
        return new(value.GetProperty("id").GetString()!,value.GetProperty("cameraId").GetString()!,value.GetProperty("cameraName").GetString()!,value.GetProperty("start").GetDateTimeOffset(),value.GetProperty("duration").GetDouble(),value.GetProperty("bytes").GetInt64(),detection.ValueKind==JsonValueKind.Object&&detection.TryGetProperty("state",out var s)?s.GetString()??"pending":"pending",Flag("motion"),Flag("human"),value.TryGetProperty("format",out var format)&&format.GetString()=="mkv"?"mkv":"mp4");
    }
}

public static class NativeRecordingLogic
{
    public static bool Matches(NativeRecording recording,bool motion,bool human)=>(!motion&&!human)||(motion&&recording.Motion==true)||(human&&recording.Human==true);
    public static string RangePath(string camera,DateTimeOffset from,DateTimeOffset to,int offset)
    {
        if(string.IsNullOrWhiteSpace(camera)||to<=from||offset<0)throw new ArgumentException("เลือกกล้องและช่วงเวลาให้ถูกต้อง");
        return "recording-range?camera="+Uri.EscapeDataString(camera)+"&from="+Uri.EscapeDataString(from.ToUniversalTime().ToString("O",CultureInfo.InvariantCulture))+"&to="+Uri.EscapeDataString(to.ToUniversalTime().ToString("O",CultureInfo.InvariantCulture))+"&offset="+offset.ToString(CultureInfo.InvariantCulture);
    }
    public static double StartOffset(NativeRecording recording,DateTimeOffset from)=>Math.Clamp((from-recording.Start).TotalSeconds,0,Math.Max(0,recording.Duration));
    public static double EndOffset(NativeRecording recording,DateTimeOffset to)=>Math.Clamp((to-recording.Start).TotalSeconds,0,Math.Max(0,recording.Duration));
    public static string[] ExportIds(IEnumerable<NativeRecording> recordings,bool motion,bool human)=>recordings.Where(r=>Matches(r,motion,human)).OrderBy(r=>r.Start).ThenBy(r=>r.Id,StringComparer.Ordinal).Select(r=>r.Id).Distinct(StringComparer.Ordinal).ToArray();
    public static async Task<List<NativeRecording>> FetchAll(Func<int,CancellationToken,Task<IReadOnlyList<NativeRecording>>> page,CancellationToken ct,Action<int>? progress=null)
    {
        var found=new Dictionary<string,NativeRecording>(StringComparer.Ordinal);
        for(var offset=0;;offset+=1000){ct.ThrowIfCancellationRequested();var batch=await page(offset,ct);ct.ThrowIfCancellationRequested();foreach(var row in batch)found[row.Id]=row;progress?.Invoke(found.Count);if(batch.Count<1000)break;}
        return found.Values.OrderBy(r=>r.Start).ThenBy(r=>r.Id,StringComparer.Ordinal).ToList();
    }
    public static bool ValidDownloadPath(string path,string mime)=>mime switch
    {
        "video/mp4"=>Regex.IsMatch(path,@"\Arecordings/[a-zA-Z0-9_-]{1,128}/download\z",RegexOptions.CultureInvariant),
        "video/x-matroska"=>Regex.IsMatch(path,@"\A(?:recording-exports/[a-f0-9]{32}|recordings/[a-zA-Z0-9_-]{1,128})/download\z",RegexOptions.CultureInvariant),
        _=>false
    };
    public static string? ExportId(string path)=>Regex.Match(path,@"\Arecording-exports/([a-f0-9]{32})/download\z",RegexOptions.CultureInvariant) is {Success:true} match?match.Groups[1].Value:null;
    public static string SafeName(string name,string extension)
    {
        var value=Regex.Replace(name,@"[^a-zA-Z0-9_.-]","_");if(value.Length>110)value=value[..110];
        return value.EndsWith("."+extension,StringComparison.OrdinalIgnoreCase)?value:$"GimDVR-{DateTime.Now:yyyyMMdd-HHmmss}.{extension}";
    }
}
