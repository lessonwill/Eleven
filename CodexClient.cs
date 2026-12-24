using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Eleven;

// The only local process is the Windows SSH client. stdio belongs to this SSH
// channel, so no daemon, API key or listening port is needed on Windows.
internal sealed class CodexClient : IDisposable
{
    readonly Process ssh;
    readonly SemaphoreSlim writeLock=new(1);
    readonly CancellationTokenSource lifetime=new();
    readonly Dictionary<int,TaskCompletionSource<JsonElement>> pending=[];
    int sequence;
    internal event Action<string,JsonElement,JsonElement>? Received;
    internal event Action? Disconnected;
    internal bool Closed=>lifetime.IsCancellationRequested;
    internal static JsonElement Get(JsonElement value,string key)=>
        value.ValueKind==JsonValueKind.Object && value.TryGetProperty(key,out var prop)?prop:default;
    internal static IEnumerable<JsonElement> Rows(JsonElement value,string key)=>
        Get(value,key) is {ValueKind:JsonValueKind.Array} list?list.EnumerateArray():Enumerable.Empty<JsonElement>();

    internal CodexClient()
    {
        ssh=Process.Start(Remote.StartInfo("exec codex app-server --listen stdio://"))
            ??throw new IOException(L("无法启动 SSH。","Could not start SSH."));
        ssh.BeginErrorReadLine();
        _=Listen();
    }
    internal async Task Initialize()
    {
        await Call("initialize",new{clientInfo=new{name="eleven",title="Eleven",version=ElevenRelease.Installed.ToString()}},120);
        await Write(new{method="initialized",@params=new{}});
    }
    async Task Listen()
    {
        try
        {
            while(!Closed && await ssh.StandardOutput.ReadLineAsync(lifetime.Token) is string line)
            {
                if(!line.StartsWith('{'))continue;
                var msg=JsonSerializer.Deserialize<JsonElement>(line);
                var id=Get(msg,"id");
                string method=Remote.Field(msg,"method");
                if(method!="")
                {
                    Received?.Invoke(method,Get(msg,"params"),id);
                    continue;
                }
                if(id.ValueKind!=JsonValueKind.Number || !id.TryGetInt32(out int key) || !pending.Remove(key,out var call))continue;
                if(Get(msg,"error") is {ValueKind:JsonValueKind.Object} err)
                    call.TrySetException(new IOException(Remote.Field(err,"message")));
                else call.TrySetResult(Get(msg,"result"));
            }
        }
        catch(Exception ex) when(ex is OperationCanceledException or IOException or ObjectDisposedException or JsonException) { }
        finally
        {
            if(!Closed){Dispose();Disconnected?.Invoke();}
        }
    }
    async Task Write(object message)
    {
        await writeLock.WaitAsync(lifetime.Token);
        try
        {
            string line=await Task.Run(()=>JsonSerializer.Serialize(message),lifetime.Token);
            await ssh.StandardInput.WriteLineAsync(line.AsMemory(),lifetime.Token);
            await ssh.StandardInput.FlushAsync(lifetime.Token);
        }
        finally{writeLock.Release();}
    }
    internal async Task<JsonElement> Call(string method,object parameters,int timeout=70)
    {
        lifetime.Token.ThrowIfCancellationRequested();
        int id=++sequence;
        var reply=new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id]=reply;
        try
        {
            await Write(new{id,method,@params=parameters});
            return await reply.Task.WaitAsync(TimeSpan.FromSeconds(timeout),lifetime.Token);
        }
        finally{pending.Remove(id);}
    }
    internal Task Reply(JsonElement id,object result)=>Write(new{id,result});
    internal Task Unsupported(JsonElement id)=>Write(new{id,error=new{code=-32601,message="Unsupported client request"}});
    public void Dispose()
    {
        if(Closed)return;
        lifetime.Cancel();
        foreach(var call in pending.Values)call.TrySetCanceled();
        pending.Clear();
        try{ssh.StandardInput.Close();if(!ssh.HasExited)ssh.Kill();}catch(Exception){}
        ssh.Dispose();
    }
}
