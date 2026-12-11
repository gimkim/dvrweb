using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace GimDvr.TalkBridge;

internal sealed class Eye4Native:IDisposable
{
    // Private runtime binaries from the installed Eye4/925 distribution; never included in source.
    public static readonly IReadOnlyDictionary<string,string> RequiredNativeFiles=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
        ["P2PAPI.dll"]="b4cff45231993fbd6f0f3b1960a87069d9e9d00508285b2fdde66b8f7aefa712",
        ["DevDll_925.dll"]="0a7dd5321c9b9f65af337746c1585796cb968c7be1c3437b12eb7db0274188f1",
        ["PPCS_API.dll"]="a7292f1d4ff35c269440258d2142ee330ac54a508bd57189e5f38ccf1687b0e4",
        ["XqP2P_API.dll"]="544783a5d161a0e9ba1da275935929d43aa5063b65a682f0992ce66563d93f80",
        ["libfaad2.dll"]="c9ffeb08dbdc37737692fefd45015746e014d17212a0b1fa15176ff3947d4af3",
        ["avcodec-58.dll"]="8819ed2a3e1ddd04ffccd41fe011d9735bc888234b8bced65961230c39c056c4",
        ["avutil-56.dll"]="56fa0bd88df75c1ba320a532344172e280e2b15612208aedcec1f56df337db6c",
        ["swscale-5.dll"]="7c8e3ee8974d4629e8901346eebdb3e2a49236e277a3979fdb172b0b4183d0b3",
        ["swresample-3.dll"]="37bf763d62ed4581d2fe8c5e052c418b448ec16b29c66ba22a22aed93066cbd8"};

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate int NoArgs();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate int Create(out int handle);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate int HandleCall(int handle);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl,CharSet=CharSet.Ansi)]delegate int ConnectCall(int handle,[MarshalAs(UnmanagedType.LPStr)]string uid,[MarshalAs(UnmanagedType.LPStr)]string user,[MarshalAs(UnmanagedType.LPStr)]string password,int flags);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate int SetCallback(int handle,IntPtr callback,IntPtr user);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate void MessageCallback(int handle,int type,IntPtr payload,int size,IntPtr user);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate int TalkData(int handle,[In]byte[] bytes,int length);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate int SendMessage(int handle,int type,[In]byte[] data,int length);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int EncodeAudio(IntPtr unused,[In]byte[] pcm,int length,int reset,[Out]byte[] encoded,out int encodedLength,out int predictor,out int index);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool SetDefaultDllDirectories(uint flags);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr AddDllDirectory(string directory);
    [DllImport("kernel32.dll")]static extern bool RemoveDllDirectory(IntPtr cookie);

    readonly List<IntPtr> libraries=[];
    readonly IntPtr directoryCookie;
    readonly NoArgs initial,deinitial;
    readonly Create create;
    readonly HandleCall close,destroy,startTalk,stopTalk;
    readonly ConnectCall connect;
    readonly SetCallback setMessage;
    readonly TalkData talkData;
    readonly SendMessage sendMessage;
    readonly EncodeAudio encode;
    readonly MessageCallback callback;
    readonly TaskCompletionSource<bool> connected=new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly TaskCompletionSource<int> codec=new(TaskCreationOptions.RunContinuationsAsynchronously);
    int handle=-1;bool initialized,talking,firstBlock=true,disposed;
    int adpcmVersion;
    volatile bool connectionLost;

    public Eye4Native(string directory){
        if(!OperatingSystem.IsWindows()||IntPtr.Size!=4)throw new BridgeException("native-architecture");
        directory=Path.GetFullPath(directory);
        foreach(var item in RequiredNativeFiles){
            var path=Path.Combine(directory,item.Key);if(!File.Exists(path))throw new BridgeException("native-missing");
            using var file=File.OpenRead(path);if(!Convert.ToHexString(SHA256.HashData(file)).Equals(item.Value,StringComparison.OrdinalIgnoreCase))throw new BridgeException("native-hash-mismatch");
        }
        if(!SetDefaultDllDirectories(0x1000))throw new BridgeException("native-search-path");
        directoryCookie=AddDllDirectory(directory);if(directoryCookie==IntPtr.Zero)throw new BridgeException("native-search-path");
        try{
            var api=Load(Path.Combine(directory,"P2PAPI.dll"));var dev=Load(Path.Combine(directory,"DevDll_925.dll"));
            T Function<T>(IntPtr module,string name)where T:Delegate=>Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(module,name));
            initial=Function<NoArgs>(api,"P2PAPI_Initial");deinitial=Function<NoArgs>(api,"P2PAPI_DeInitial");
            create=Function<Create>(api,"P2PAPI_CreateInstance");close=Function<HandleCall>(api,"P2PAPI_Close");destroy=Function<HandleCall>(api,"P2PAPI_DestroyInstance");
            connect=Function<ConnectCall>(api,"P2PAPI_Connect");setMessage=Function<SetCallback>(api,"P2PAPI_SetMessageCallBack");
            startTalk=Function<HandleCall>(api,"P2PAPI_StartTalk");stopTalk=Function<HandleCall>(api,"P2PAPI_StopTalk");talkData=Function<TalkData>(api,"P2PAPI_TalkData");
            sendMessage=Function<SendMessage>(api,"P2PAPI_SendMessage");
            encode=Function<EncodeAudio>(dev,"dev_EncodeAudio");callback=OnMessage;
        }catch{Dispose();throw;}
    }
    IntPtr Load(string path){var module=NativeLibrary.Load(path);libraries.Add(module);return module;}
    void OnMessage(int id,int type,IntPtr payload,int size,IntPtr user){
        try{
            if(payload==IntPtr.Zero||id!=handle)return;
            if(type==0x41){
                if(size is <=0 or >16384){codec.TrySetException(new BridgeException("camera-codec-response-invalid"));return;}
                var raw=new byte[size];Marshal.Copy(payload,raw,0,size);var text=Encoding.ASCII.GetString(raw);Array.Clear(raw);
                var version=ReadAdpcmVersion(text);
                var selected=new byte[4];BinaryPrimitives.WriteInt32LittleEndian(selected,version);
                if(sendMessage(handle,0x42,selected,4)!=0)codec.TrySetException(new BridgeException("camera-codec-select-failed"));
                else{adpcmVersion=version;codec.TrySetResult(version);}return;
            }
            if(type!=0||size<4)return;
            var status=Marshal.ReadInt32(payload);
            if(status==2)connected.TrySetResult(true);
            else if(status>=7){connectionLost=true;connected.TrySetException(new BridgeException("camera-connect-rejected"));}
            else if(connected.Task.IsCompletedSuccessfully&&status is 0 or 3 or 4 or 6)connectionLost=true;
        }catch{connectionLost=true;connected.TrySetException(new BridgeException("native-callback-failed"));codec.TrySetException(new BridgeException("camera-codec-response-invalid"));}
    }
    public async Task Connect(TalkHandshake h,CancellationToken ct){
        BridgeProtocol.Validate(h);
        if(initial()!=0)throw new BridgeException("native-initial-failed");initialized=true;
        if(create(out handle)!=0||handle<0)throw new BridgeException("native-instance-failed");
        if(setMessage(handle,Marshal.GetFunctionPointerForDelegate(callback),IntPtr.Zero)!=0)throw new BridgeException("native-callback-failed");
        // This SDK identifies cameras by UID and may use vendor rendezvous/relay, even for a LAN camera.
        if(connect(handle,h.Uid,h.Username,h.Password,0)!=0)throw new BridgeException("camera-connect-rejected");
        try{await connected.Task.WaitAsync(TimeSpan.FromSeconds(20),ct);}catch(TimeoutException){throw new BridgeException("camera-connect-timeout");}
        // Same read-only capability exchange used by Eye4: get_factory_param -> message0x41,
        // then message0x42 selects the SDK's local ADPCM framing mode.
        var query=new byte[128];Encoding.ASCII.GetBytes("get_factory_param.cgi?").CopyTo(query,0);
        if(sendMessage(handle,0x40,query,query.Length)!=0)throw new BridgeException("camera-codec-query-failed");
        try{await codec.Task.WaitAsync(TimeSpan.FromSeconds(5),ct);}catch(TimeoutException){throw new BridgeException("camera-codec-query-timeout");}
        if(connectionLost||startTalk(handle)!=0)throw new BridgeException("camera-talk-rejected");talking=true;
    }
    internal static int ReadAdpcmVersion(string response){
        response=response.TrimEnd('\0');
        if(response.Length is 0 or >16384||response.Contains('<')||response.Contains('>')||response.Any(c=>c<' '&&c is not '\r' and not '\n' and not '\t')||
            Regex.IsMatch(response,@"(?:^|[;\r\n])\s*(?:var\s+)?error\s*=",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase))throw new BridgeException("camera-codec-response-invalid");
        var result=Regex.Match(response,@"(?:^|[;\r\n])\s*(?:var\s+)?result\s*=\s*['"" ]?(?<value>[^;'""\r\n]*)",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
        if(result.Success&&result.Groups["value"].Value.Trim() is not ("ok" or "success" or "0"))throw new BridgeException("camera-codec-response-invalid");
        const string value=@"(?:""(?<value>\d+)""|'(?<value>\d+)'|(?<value>\d+))\s*(?=;|\r?\n|$)";
        var declarations=Regex.Matches(response,@"\bsupport_adpcm_version\b",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
        if(declarations.Count>0){
            var match=Regex.Match(response,@"(?:^|[;\r\n])\s*(?:var\s+)?support_adpcm_version\s*=\s*"+value,RegexOptions.CultureInvariant);
            if(declarations.Count!=1||!match.Success||!int.TryParse(match.Groups["value"].Value,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out var version))throw new BridgeException("camera-codec-response-invalid");
            return version is >=0 and <=3?version:throw new BridgeException("camera-codec-unsupported");
        }
        // Missing version is legacy0 only for a recognizable valid factory reply. An
        // arbitrary error, empty reply or HTML page must never enable the legacy codec.
        var factory=Regex.Match(response,@"(?:^|[;\r\n])\s*(?:var\s+)?support_(?:pigeon_push|cloud_storage|alarmcenter|doorbell_push|alarm_audio)\s*=\s*"+value,RegexOptions.CultureInvariant);
        if(!factory.Success||!int.TryParse(factory.Groups["value"].Value,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out _))throw new BridgeException("camera-codec-response-invalid");
        return 0;
    }
    public (byte[] Data,int Predictor,int Index) EncodePcm(byte[] pcm,bool reset){
        if(pcm.Length!=BridgeProtocol.PcmBlockBytes)throw new BridgeException("invalid-pcm-block");
        var output=new byte[264];
        if(encode(IntPtr.Zero,pcm,pcm.Length,reset?1:0,output,out var length,out var predictor,out var index)!=0||length!=256||predictor is <-32768 or >32767||index is <0 or >88)throw new BridgeException("native-encode-failed");
        // The SDK optionally reads these trailing states for adpcm_ver3; length remains256.
        BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(256),predictor);BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(260),index);
        return(output,predictor,index);
    }
    public void SendPcmBlock(byte[] pcm){
        if(!talking||connectionLost)throw new BridgeException("camera-talk-disconnected");
        var block=EncodePcm(pcm,firstBlock||adpcmVersion==0);firstBlock=false;
        try{if(talkData(handle,block.Data,256)!=0)throw new BridgeException("camera-talk-send-failed");}
        finally{Array.Clear(block.Data);}
    }
    public void Dispose(){
        if(disposed)return;disposed=true;
        if(handle>=0){try{if(talking)stopTalk(handle);}catch{}try{setMessage?.Invoke(handle,IntPtr.Zero,IntPtr.Zero);}catch{}try{close?.Invoke(handle);}catch{}try{destroy?.Invoke(handle);}catch{}handle=-1;}
        if(initialized)try{deinitial?.Invoke();}catch{}
        // Native close joins workers; callbacks remain rooted until shutdown completes.
        GC.KeepAlive(callback);
        for(var i=libraries.Count-1;i>=0;i--)NativeLibrary.Free(libraries[i]);libraries.Clear();
        if(directoryCookie!=IntPtr.Zero)RemoveDllDirectory(directoryCookie);
    }
}
