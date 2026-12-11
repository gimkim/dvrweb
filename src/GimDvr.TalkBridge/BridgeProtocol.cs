using System.Buffers.Binary;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Diagnostics;

namespace GimDvr.TalkBridge;

internal sealed record TalkHandshake(string Host,int HttpPort,int RtspPort,string Uid,string Username,string Password,string Nonce);
internal sealed class BridgeException(string code):Exception(code){public string Code{get;}=code;}
internal static partial class BridgeProtocol
{
    public const int PcmBlockBytes=1024;
    public static bool ValidPipeName(string name)=>Regex.IsMatch(name,"^[A-Za-z0-9_-]{16,180}$");
    static bool Ansi(string? value,int max,bool empty=false)=>value is not null&&(empty||value.Length>0)&&value.Length<=max&&value.All(c=>c is >= ' ' and <= '~');
    public static void Validate(TalkHandshake h){
        if(!System.Net.IPAddress.TryParse(h.Host,out var ip)||ip.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork)throw new BridgeException("invalid-handshake");
        var b=ip.GetAddressBytes();if(!(b[0]==10||b[0]==192&&b[1]==168||b[0]==172&&b[1] is >=16 and <=31))throw new BridgeException("invalid-handshake");
        // Installed SDK copies identifier/user/password into fixed 64/256/64-byte buffers.
        // Use stricter common limits across both identifier implementations and reject embedded NUL.
        if(h.HttpPort is <1 or >65535||h.RtspPort is <1 or >65535||!Ansi(h.Uid,63)||!Ansi(h.Username,63)||!Ansi(h.Password,63)||!Regex.IsMatch(h.Nonce??"","^[A-Za-z0-9_-]{16,128}$"))throw new BridgeException("invalid-handshake");
    }
    public static async Task<TalkHandshake> ReadHandshake(Stream stream,CancellationToken ct){
        var prefix=new byte[4];await stream.ReadExactlyAsync(prefix,ct);var size=BinaryPrimitives.ReadInt32LittleEndian(prefix);
        if(size is <=0 or >8192)throw new BridgeException("invalid-handshake");
        var bytes=new byte[size];await stream.ReadExactlyAsync(bytes,ct);
        TalkHandshake h;
        try{h=JsonSerializer.Deserialize<TalkHandshake>(bytes,new JsonSerializerOptions{PropertyNameCaseInsensitive=true})??throw new BridgeException("invalid-handshake");}
        catch(JsonException){throw new BridgeException("invalid-handshake");}
        Array.Clear(bytes);Validate(h);return h;
    }
    public static async Task WriteMessage(Stream stream,object value,CancellationToken ct){
        var body=JsonSerializer.SerializeToUtf8Bytes(value);var prefix=new byte[4];BinaryPrimitives.WriteInt32LittleEndian(prefix,body.Length);
        await stream.WriteAsync(prefix,ct);await stream.WriteAsync(body,ct);await stream.FlushAsync(ct);
    }
    public static Task CopyPcmBlocks(Stream input,Action<byte[]> send,CancellationToken ct){
        var clock=Stopwatch.StartNew();
        return CopyPcmBlocks(input,send,ct,()=>clock.Elapsed,(delay,token)=>Task.Delay(delay,token));
    }
    internal static async Task CopyPcmBlocks(Stream input,Action<byte[]> send,CancellationToken ct,Func<TimeSpan> elapsed,Func<TimeSpan,CancellationToken,Task> delay){
        var block=new byte[PcmBlockBytes];var used=0;TimeSpan? next=null;
        var period=TimeSpan.FromSeconds((double)PcmBlockBytes/(8000*2));
        try{while(true){
            var count=await input.ReadAsync(block.AsMemory(used),ct);if(count==0)return;used+=count;
            if(used!=block.Length)continue;
            // HTTP/browser delivery is batched. Keep one64ms initial reserve, then
            // pace each codec block by actual send start rather than replaying an
            // old deadline after a source or native-write stall.
            next??=elapsed()+period;var wait=next.Value-elapsed();
            if(wait>TimeSpan.Zero)await delay(wait,ct);
            ct.ThrowIfCancellationRequested();var sentAt=elapsed();send(block);used=0;next=sentAt+period;
        }}
        finally{Array.Clear(block);}
    }
}
