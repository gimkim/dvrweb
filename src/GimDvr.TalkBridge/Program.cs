using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text.Json;
using GimDvr.TalkBridge;

if(args.Contains("--self-test"))return await BridgeChecks.Run();
string? Option(string name){var i=Array.IndexOf(args,name);return i>=0&&i+1<args.Length?args[i+1]:null;}
var nativeDirectory=Option("--native-dir");
if(args.Contains("--probe-native-codec"))return BridgeChecks.ProbeNative(nativeDirectory);
var pipeName=Option("--pipe");
if(pipeName is null||nativeDirectory is null||!BridgeProtocol.ValidPipeName(pipeName))return 2;
using var lifetime=new CancellationTokenSource(TimeSpan.FromSeconds(120));
using var pipe=new NamedPipeClientStream(".",pipeName,PipeDirection.InOut,PipeOptions.Asynchronous);
string? nonce=null;
try{
    await pipe.ConnectAsync(5000,lifetime.Token);
    var input=await BridgeProtocol.ReadHandshake(pipe,lifetime.Token);nonce=input.Nonce;
    using var native=new Eye4Native(nativeDirectory);
    await native.Connect(input,lifetime.Token);
    await BridgeProtocol.WriteMessage(pipe,new{ready=true,nonce,sampleRate=8000},lifetime.Token);
    await BridgeProtocol.CopyPcmBlocks(pipe,native.SendPcmBlock,lifetime.Token);
    return 0;
}
catch(Exception ex){
    var error=ex switch{
        BridgeException b=>b.Code,
        OperationCanceledException=>"talk-timeout",
        BadImageFormatException=>"native-architecture",
        DllNotFoundException=>"native-missing",
        IOException=>"talk-pipe-closed",
        _=>"talk-bridge-failed"};
    try{if(pipe.IsConnected){using var timeout=new CancellationTokenSource(1000);await BridgeProtocol.WriteMessage(pipe,new{error,nonce},timeout.Token);}}catch{}
    return 1;
}
