using System.Buffers.Binary;
using System.Text.Json;

namespace GimDvr.TalkBridge;

internal static class BridgeChecks
{
    static int count;
    static void Check(bool condition,string name){if(!condition)throw new InvalidOperationException(name);count++;Console.WriteLine("PASS "+name);}
    public static async Task<int> Run(){
        try{
            var handshake=new TalkHandshake("192.168.1.21",80,10554,"fixture-camera","admin","fixture-password","0123456789abcdef");
            BridgeProtocol.Validate(handshake);Check(true,"private IPv4 and bounded native strings");
            foreach(var bad in new[]{handshake with{Password="abc\0def"},handshake with{Password=new string('a',64)},handshake with{Username="ü"},handshake with{Host="8.8.8.8"},handshake with{Uid=""},handshake with{Nonce="bad"}}){try{BridgeProtocol.Validate(bad);throw new InvalidOperationException("validation accepted");}catch(BridgeException){Check(true,"reject invalid native handshake");}}
            using var encoded=new MemoryStream();await BridgeProtocol.WriteMessage(encoded,handshake,CancellationToken.None);encoded.Position=0;
            using var fragmented=new FragmentedStream(encoded.ToArray(),3);Check(await BridgeProtocol.ReadHandshake(fragmented,CancellationToken.None)==handshake,"fragmented length-prefixed handshake");
            var tooLarge=new byte[4];BinaryPrimitives.WriteInt32LittleEndian(tooLarge,8193);try{await BridgeProtocol.ReadHandshake(new MemoryStream(tooLarge),CancellationToken.None);throw new InvalidOperationException("oversize accepted");}catch(BridgeException){Check(true,"bound handshake allocation");}
            using var empty=new MemoryStream();await BridgeProtocol.CopyPcmBlocks(empty,_=>throw new Exception("sent empty audio"),CancellationToken.None);Check(true,"EOF without audio sends no block");
            var pcm=Enumerable.Range(0,320*10).Select(i=>(byte)i).ToArray();var sent=new List<byte[]>();using var input=new FragmentedStream(pcm,320);
            await BridgeProtocol.CopyPcmBlocks(input,b=>sent.Add(b.ToArray()),CancellationToken.None);
            Check(sent.Count==3&&sent.All(b=>b.Length==1024),"aggregate20ms PCM into SDK1024byte blocks");
            Check(sent.SelectMany(b=>b).SequenceEqual(pcm.Take(3072)),"preserve PCM bytes across frame boundaries");
            var now=TimeSpan.Zero;var starts=new List<TimeSpan>();
            Task Advance(TimeSpan duration,CancellationToken token){token.ThrowIfCancellationRequested();now+=duration;return Task.CompletedTask;}
            using(var batched=new MemoryStream(new byte[1024*3]))await BridgeProtocol.CopyPcmBlocks(batched,_=>starts.Add(now),CancellationToken.None,()=>now,Advance);
            Check(starts.Select(t=>t.TotalMilliseconds).SequenceEqual(new double[]{64,128,192}),"pace batched PCM with64ms initial reserve and cadence");
            now=TimeSpan.Zero;starts.Clear();
            using(var stalled=new MemoryStream(new byte[1024*3]))await BridgeProtocol.CopyPcmBlocks(stalled,_=>{starts.Add(now);if(starts.Count==1)now+=TimeSpan.FromMilliseconds(250);},CancellationToken.None,()=>now,Advance);
            Check(starts.Select(t=>t.TotalMilliseconds).SequenceEqual(new double[]{64,314,378}),"resume after native stall without catchup burst");
            now=TimeSpan.Zero;starts.Clear();using(var cancel=new CancellationTokenSource())using(var batched=new MemoryStream(new byte[1024*3])){
                async Task CancelSecondWait(TimeSpan duration,CancellationToken token){if(starts.Count==1)cancel.Cancel();await Advance(duration,token);}
                try{await BridgeProtocol.CopyPcmBlocks(batched,_=>starts.Add(now),cancel.Token,()=>now,CancelSecondWait);throw new InvalidOperationException("pacing cancellation ignored");}catch(OperationCanceledException){Check(starts.Count==1,"cancel during pacing prevents queued speech transmission");}
            }
            Check(BridgeProtocol.ValidPipeName("gimdvr-talk-0123456789abcdef")&&!BridgeProtocol.ValidPipeName(@"..\unsafe")&&!BridgeProtocol.ValidPipeName("short"),"bounded local pipe names");
            var state=new AdpcmReference();var zeros=state.Encode(new byte[1024],true);Check(zeros.Data.Take(256).All(b=>b==0)&&zeros.Predictor==0&&zeros.Index==0,"native-equivalent ADPCM zero baseline");
            Check(Eye4Native.ReadAdpcmVersion("var support_adpcm_version=3;\r\n")==3&&Eye4Native.ReadAdpcmVersion("support_adpcm_version=2\r\n")==2&&Eye4Native.ReadAdpcmVersion("support_pigeon_push=1")==0,"parse Eye4 ADPCM capability with legacy default");
            try{Eye4Native.ReadAdpcmVersion("support_adpcm_version=4;");throw new InvalidOperationException("codec accepted");}catch(BridgeException){Check(true,"reject unknown ADPCM mode");}
            try{Eye4Native.ReadAdpcmVersion("support_adpcm_version=broken;");throw new InvalidOperationException("malformed codec accepted");}catch(BridgeException){Check(true,"reject malformed ADPCM capability");}
            Check(Eye4Native.ReadAdpcmVersion("var support_adpcm_version='3';\r\n")==3&&Eye4Native.ReadAdpcmVersion("support_adpcm_version=\"2\";\0\0")==2,"accept complete quoted ADPCM scalar and trailing terminator");
            foreach(var malformed in new[]{"support_adpcm_version=2147483648;","support_adpcm_version=999999999999999999999999;","support_adpcm_version=-1;","support_adpcm_version=3broken;","support_adpcm_version=3.0;","support_adpcm_version='3\";","support_adpcm_version=3;support_adpcm_version=2;","support_adpcm_version=0;result=error;","result=error;support_pigeon_push=1;","<html>support_pigeon_push=1;</html>","result=ok;","","unexpected reply","support_pigeon_push=broken;"}){
                try{Eye4Native.ReadAdpcmVersion(malformed);throw new InvalidOperationException("invalid factory/codec accepted");}catch(BridgeException){Check(true,"reject invalid factory/ADPCM response");}
            }
            Console.WriteLine($"{count} checks passed; no native initialization or camera/network access.");return 0;
        }catch(Exception ex){Console.Error.WriteLine("FAIL "+ex.GetType().Name+": "+ex.Message);return 1;}
    }
    public static int ProbeNative(string? directory){
        if(directory is null)return 2;
        try{
            // Codec-only probe: never calls P2PAPI_Initial/CreateInstance/Connect/StartTalk.
            using var native=new Eye4Native(directory);var reference=new AdpcmReference();
            for(var n=0;n<3;n++){
                var pcm=new byte[1024];for(var i=0;i<512;i++)BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i*2),(short)(Math.Sin((i+n*512)*.137)*18000));
                var actual=native.EncodePcm(pcm,n==0);var expected=reference.Encode(pcm,n==0);
                Check(actual.Data.SequenceEqual(expected.Data)&&actual.Predictor==expected.Predictor&&actual.Index==expected.Index,"native stdcall encoder/state matches reference block"+n);
            }
            var reset=native.EncodePcm(new byte[1024],true);Check(reset.Data.Take(256).All(b=>b==0)&&reset.Predictor==0&&reset.Index==0,"native first-block reset");
            Console.WriteLine("Native codec-only ABI checks passed; no SDK initialization, camera session or audio transmission.");return 0;
        }catch(Exception ex){Console.Error.WriteLine("FAIL codec-only "+ex.GetType().Name+(ex is BridgeException b?": "+b.Code:""));return 1;}
    }
    sealed class FragmentedStream(byte[] data,int chunk):MemoryStream(data){
        public override ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken cancellationToken=default)=>base.ReadAsync(buffer[..Math.Min(buffer.Length,chunk)],cancellationToken);
    }
    // Independent test oracle translated from the inspected installed Eye4 encoder, not used for transport.
    sealed class AdpcmReference
    {
        static readonly int[] Steps=[7,8,9,10,11,12,13,14,16,17,19,21,23,25,28,31,34,37,41,45,50,55,60,66,73,80,88,97,107,118,130,143,157,173,190,209,230,253,279,307,337,371,408,449,494,544,598,658,724,796,876,963,1060,1166,1282,1411,1552,1707,1878,2066,2272,2499,2749,3024,3327,3660,4026,4428,4871,5358,5894,6484,7132,7845,8630,9493,10442,11487,12635,13899,15289,16818,18500,20350,22385,24623,27086,29794,32767];
        static readonly int[] IndexChanges=[-1,-1,-1,-1,2,4,6,8];
        int predictor,index;
        public(byte[] Data,int Predictor,int Index)Encode(byte[] pcm,bool reset){
            if(reset){predictor=0;index=0;}var output=new byte[264];
            for(var i=0;i<pcm.Length/2;i++){
                var delta=BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i*2))-predictor;var negative=delta<0;if(negative)delta=-delta;
                var step=Steps[index];var code=Math.Min(7,delta*4/step);var diff=step*code/4+step/8;predictor=Math.Clamp(predictor+(negative?-diff:diff),-32768,32767);index=Math.Clamp(index+IndexChanges[code],0,88);
                var nibble=code|(negative?8:0);if(i%2==0)output[i/2]=(byte)(nibble<<4);else output[i/2]|=(byte)nibble;
            }
            BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(256),predictor);BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(260),index);return(output,predictor,index);
        }
    }
}
