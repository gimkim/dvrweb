using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using GimDvr;

// One generation owns one Python process and its pending replies. Never reuse
// a pipe after an I/O failure, even if the next generation is already healthy.
sealed class SharedDetector(DetectionProcess owner):IAsyncDisposable
{
    readonly ConcurrentDictionary<long,TaskCompletionSource<JsonElement>> pending=new();
    readonly SemaphoreSlim writer=new(1,1);
    Process process=null!;
    Task reader=Task.CompletedTask;
    long serial;
    int failed;
    public bool Failed=>Volatile.Read(ref failed)!=0;

    public void Start()
    {
        process=owner.Start(Engine.Capacity);
        reader=ReadReplies();
    }

    async Task ReadReplies()
    {
        try
        {
            while(await process.StandardOutput.ReadLineAsync() is string line)
            {
                if(line.Length>65536)throw new IOException("Detector response too large");
                var reply=JsonSerializer.Deserialize<JsonElement>(line);
                var result=reply.GetProperty("result");
                if(!pending.TryRemove(reply.GetProperty("id").GetInt64(),out var completion))
                    throw new IOException("Unexpected detector reply");
                completion.TrySetResult(result);
            }
        }
        catch(Exception){ /* EOF and malformed output both invalidate this generation. */ }
        finally{Fail();}
    }

    public void Fail()
    {
        if(Interlocked.Exchange(ref failed,1)!=0)return;
        foreach(var entry in pending)
            entry.Value.TrySetException(new IOException("Shared detector disconnected"));
    }

    async Task Send(object message)
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await writer.WaitAsync(timeout.Token);
        try
        {
            if(Failed)throw new IOException("Shared detector unavailable");
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(),timeout.Token);
            await process.StandardInput.FlushAsync(timeout.Token);
        }
        finally{writer.Release();}
    }

    public async Task<JsonElement> Request(object request,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var id=Interlocked.Increment(ref serial);
        var completion=new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id]=completion;
        try
        {
            await Send(new{id,request});
            try{return await completion.Task.WaitAsync(ct);}
            catch(OperationCanceledException) when(ct.IsCancellationRequested)
            {
                // Stop only this clip's FFmpeg. Wait for the file handle to be released.
                await Send(new{id,cancel=true});
                await completion.Task.WaitAsync(TimeSpan.FromSeconds(5));
                throw;
            }
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested && completion.Task.IsCompletedSuccessfully){throw;}
        catch{Fail();throw;}
        finally{pending.TryRemove(id,out _);}
    }

    public async ValueTask DisposeAsync()
    {
        Fail();
        await owner.DisposeAsync();
        await reader;
    }
}
