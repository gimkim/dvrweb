using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text.Json;

namespace GimDvr;

// The proprietary x86 runtime is isolated from IIS. Credentials use a private pipe,
// never command-line arguments, URLs, browser responses or application logs.
public sealed class VstarcamTalkTransportFactory(Store store,Paths paths,IConfiguration config):ICameraTalkTransportFactory
{
    string DirectoryPath=>Path.GetFullPath(config["Dvr:TalkRuntime"]??Path.Combine(Path.GetDirectoryName(Path.GetFullPath(paths.Ffmpeg))!,"vstarcam-talk"));
    string Executable=>Path.Combine(DirectoryPath,"GimDvr.TalkBridge.exe");
    static readonly string[] NativeFiles=["P2PAPI.dll","DevDll_925.dll","PPCS_API.dll","XqP2P_API.dll","libfaad2.dll","avcodec-58.dll","avutil-56.dll","swscale-5.dll","swresample-3.dll"];
    public bool Available=>OperatingSystem.IsWindows()&&File.Exists(Executable)&&NativeFiles.All(name=>File.Exists(Path.Combine(DirectoryPath,"native",name)));
    public async Task<ICameraTalkTransport> Open(Camera camera,CancellationToken ct)
    {
        if(!Available)throw new IOException("Talk bridge unavailable");
        var pipeName="gimdvr-talk-"+Guid.NewGuid().ToString("N");
        var pipe=new NamedPipeServerStream(pipeName,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly,4096,4096);
        var process=new Process{StartInfo=new(Executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=DirectoryPath}};
        process.StartInfo.ArgumentList.Add("--pipe");process.StartInfo.ArgumentList.Add(pipeName);
        process.StartInfo.ArgumentList.Add("--native-dir");process.StartInfo.ArgumentList.Add(Path.Combine(DirectoryPath,"native"));
        IDisposable? job=null;Task output=Task.CompletedTask,errors=Task.CompletedTask;
        try
        {
            if(!process.Start())throw new IOException("Cannot start talk bridge");
            job=ProcessJob.Attach(process);
            output=process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);errors=process.StandardError.BaseStream.CopyToAsync(Stream.Null);
            using var startup=CancellationTokenSource.CreateLinkedTokenSource(ct);startup.CancelAfter(TimeSpan.FromSeconds(35));
            await pipe.WaitForConnectionAsync(startup.Token);
            var nonce=Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            var hello=JsonSerializer.SerializeToUtf8Bytes(new{host=camera.Host,httpPort=camera.HttpPort,rtspPort=camera.RtspPort,uid=camera.Uid,username=camera.Username,password=store.Password(camera),nonce});
            try{await WriteMessage(pipe,hello,startup.Token);}finally{CryptographicOperations.ZeroMemory(hello);}
            var response=await ReadMessage(pipe,startup.Token);
            using var json=JsonDocument.Parse(response);
            if(!json.RootElement.TryGetProperty("nonce",out var token)||token.GetString()!=nonce||!json.RootElement.TryGetProperty("ready",out var ready)||ready.ValueKind!=JsonValueKind.True||!json.RootElement.TryGetProperty("sampleRate",out var rate)||rate.GetInt32()!=8000)
                throw new IOException("Talk bridge did not acknowledge readiness");
            return new Transport(process,pipe,job,output,errors);
        }
        catch(Exception ex)
        {
            pipe.Dispose();try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}
            job?.Dispose();process.Dispose();
            if(ex is OperationCanceledException)throw;
            throw new IOException("Talk bridge startup failed",ex);
        }
    }
    public static async Task WriteMessage(Stream stream,ReadOnlyMemory<byte> body,CancellationToken ct)
    {
        if(body.Length is <=0 or >16384)throw new InvalidDataException("Invalid talk IPC message");
        var header=new byte[4];BinaryPrimitives.WriteInt32LittleEndian(header,body.Length);
        await stream.WriteAsync(header,ct);await stream.WriteAsync(body,ct);await stream.FlushAsync(ct);
    }
    public static async Task<byte[]> ReadMessage(Stream stream,CancellationToken ct)
    {
        var header=new byte[4];await stream.ReadExactlyAsync(header,ct);var length=BinaryPrimitives.ReadInt32LittleEndian(header);
        if(length is <=0 or >16384)throw new InvalidDataException("Invalid talk IPC message");
        var body=new byte[length];await stream.ReadExactlyAsync(body,ct);return body;
    }
    sealed class Transport(Process process,NamedPipeServerStream pipe,IDisposable? job,Task output,Task errors):ICameraTalkTransport
    {
        public async ValueTask Write(ReadOnlyMemory<byte> pcm,CancellationToken ct)
        {
            if(process.HasExited)throw new IOException("Talk bridge stopped");
            await pipe.WriteAsync(pcm,ct);await pipe.FlushAsync(ct);
        }
        public async ValueTask DisposeAsync()
        {
            // EOF lets the native side send StopTalk before its process is reclaimed.
            pipe.Dispose();
            try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));}
            catch(TimeoutException){try{process.Kill(true);await process.WaitForExitAsync();}catch(InvalidOperationException){}}
            finally{job?.Dispose();process.Dispose();}
            try{await Task.WhenAll(output,errors).WaitAsync(TimeSpan.FromSeconds(1));}catch(Exception ex)when(ex is TimeoutException or IOException or InvalidOperationException){}
        }
    }
}
