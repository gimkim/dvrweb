using GimDvr;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

static class RoutingFixture
{
    // Stand in for detect.py on both hosts, keeping the real process, HTTP and SQLite boundaries.
    public static async Task Detector(bool remote)
    {
        var allStarted=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int started=0;
        async Task Reply(JsonElement message)
        {
            var request=remote?message.GetProperty("request"):message;
            object result;
            if(request.TryGetProperty("kind",out _))result=new{ready=true,device="fixture"};
            else
            {
                var bytes=File.ReadAllBytes(request.GetProperty("path").GetString()!);
                if(remote && bytes[0]>=2)
                {
                    if(Interlocked.Increment(ref started)==6)allStarted.TrySetResult();
                    await allStarted.Task.WaitAsync(TimeSpan.FromSeconds(30));
                    await Task.Delay((8-bytes[0])*80);
                }
                var state=remote && bytes[0]==0?"partial":"complete";
                result=new DetectionResult(state,true,false,12,2,Confidence:bytes[0]/10.0,
                    Device:(remote?"remote":"nas")+Environment.ProcessId);
            }
            object reply=remote?new{id=message.GetProperty("id"),result}:result;
            Console.WriteLine(JsonSerializer.Serialize(reply,JsonSerializerOptions.Web));
        }
        while(Console.ReadLine() is string line)
        {
            var message=JsonSerializer.Deserialize<JsonElement>(line);
            if(!message.TryGetProperty("cancel",out _))_ = Reply(message);
        }
    }

    public static async Task Run(string dll,X509Certificate2 cert,string pin,string key)
    {
        var root=Path.GetFullPath("artifacts/routing-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root,"models"));
        File.WriteAllText(Path.Combine(root,"models","person.xml"),"");
        foreach(var file in Directory.GetFiles(AppContext.BaseDirectory))
            File.Copy(file,Path.Combine(root,Path.GetFileName(file)));
        File.Copy(Path.Combine(root,"GimDvr.RemoteChecks.exe"),Path.Combine(root,"python.exe"));
        var pfx=Path.Combine(root,"test.pfx");
        File.WriteAllBytes(pfx,cert.Export(X509ContentType.Pfx));
        File.WriteAllText(Path.Combine(root,"service.json"),JsonSerializer.Serialize(new{Motion=new{ApiKey=key,RuntimeRoot=root}}));
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        var url="https://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var host=Process.Start(new ProcessStartInfo("dotnet"){UseShellExecute=false,CreateNoWindow=true,
            ArgumentList={Path.GetFullPath(dll),"--Motion:DataRoot="+root,"--urls="+url,"--Kestrel:Certificates:Default:Path="+pfx}})!;
        try
        {
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(120));
            using var remote=new RemoteDetection(url,key,pin,(_,_)=>{});
            do{await Task.Delay(200,deadline.Token);await remote.Probe(deadline.Token);}while(!remote.Available);
            var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
                ["Dvr:DataRoot"]=root,["Dvr:DetectionRuntime"]=root,["Dvr:DetectionRemoteCertificateSha256"]=pin}).Build();
            var paths=new Paths(config,new Env(root));
            var store=new Store(paths,DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(root,"keys"))));
            if(remote.Capacity!=16 || remote.AnalysisRevision!=2)throw new Exception("Missing service capabilities");
            var settings=new DetectionSettings(1,0,url,6,12);
            store.SaveDetectionSettings(settings,key);
            store.SaveDetectionSettings(settings);
            Recording Add(string id,byte content)
            {
                var path=Path.Combine(root,id+".mkv");
                File.WriteAllBytes(path,[content]);
                var recording=new Recording(id,"camera","fixture",path,DateTimeOffset.UtcNow,6,1);
                store.AddRecording(recording);
                return recording;
            }
            async Task<string> Device(Recording recording)
            {
                while(true)
                {
                    var result=store.WithDetection([recording]).Single().Detection;
                    if(result?.State=="complete")return result.Device!;
                    await Task.Delay(50,deadline.Token);
                }
            }
            var batch=Enumerable.Range(0,6).Select(i=>Add("job"+i,(byte)(i+2))).ToArray();
            for(int i=0;i<3;i++)store.SaveDetection(batch[0].Id,new("processing"));
            store.SaveDetection(batch[0].Id,new("partial"));
            if(store.RetryLegacyDetections()!=1 || store.RetryLegacyDetections()!=0)
                throw new Exception("Upgrade retry must be idempotent");
            store.SaveDetection(batch[0].Id,new("pending"));
            using var service=new DetectionService(store,paths,config,NullLogger<DetectionService>.Instance);
            await service.StartAsync(deadline.Token);
            try
            {
                var devices=await Task.WhenAll(batch.Select(Device));
                if(devices.Any(name=>!name.StartsWith("remote"))||devices.Distinct().Count()!=1)
                    throw new Exception("Expected one shared detector");
                for(int i=0;i<batch.Length;i++)
                    if(store.WithDetection([batch[i]]).Single().Detection?.Confidence!=(i+2)/10.0)
                        throw new Exception("Detector reply was assigned to the wrong clip");
                Console.WriteLine("PASS six out-of-order remote jobs with one shared process and one-time legacy retry");
                if(!(await Device(Add("partial",0))).StartsWith("nas"))throw new Exception("Missing fallback");
                if(!(await Device(Add("cooldown",1))).StartsWith("nas"))throw new Exception("Retried too soon");
                await Task.Delay(13000,deadline.Token);
                if(!(await Device(Add("retry",1))).StartsWith("remote"))throw new Exception("No recovery");
                store.SaveDetectionSettings(settings with {PauseWhenOffline=true});
                async Task WaitForRoute(string route)
                {
                    while(DetectionStatus.Read(paths,store,config)?.Route!=route)
                        await Task.Delay(100,deadline.Token);
                }
                await WaitForRoute("remote");
                host.Kill(true);
                await host.WaitForExitAsync(deadline.Token);
                var offline=Add("offline",1);
                await WaitForRoute("paused");
                if(store.WithDetection([offline]).Single().Detection?.State is "complete" or "processing")
                    throw new Exception("Offline clip should remain queued");
                store.SaveDetectionSettings(settings);
                await WaitForRoute("local");
                if(!(await Device(offline)).StartsWith("nas"))throw new Exception("Offline fallback");
                Console.WriteLine("PASS paused jobs remain queued and resume on NAS after policy change");
                Console.WriteLine("PASS same-clip fallback, cooldown, remote recovery and disconnected service");
            }
            finally{await service.StopAsync(CancellationToken.None);}
        }
        finally
        {
            if(!host.HasExited)host.Kill(true);
            await host.WaitForExitAsync();
            File.Delete(pfx);
            File.Delete(Path.Combine(root,"service.json"));
        }
    }
    sealed class Env(string root):IWebHostEnvironment
    {
        public string EnvironmentName{get;set;}="Test";
        public string ApplicationName{get;set;}="RemoteChecks";
        public string WebRootPath{get;set;}=root;
        public string ContentRootPath{get;set;}=root;
        public IFileProvider WebRootFileProvider{get;set;}=new NullFileProvider();
        public IFileProvider ContentRootFileProvider{get;set;}=new NullFileProvider();
    }
}
