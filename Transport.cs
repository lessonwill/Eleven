using System.IO;
using System.Text.Json;
using System.IO.Compression;

namespace Eleven;

internal record Attachment(string Name,byte[] Data,string Mime);
internal record Session(Guid Id,string Folder,string Title,long Modified);
internal record Review(string Path,string Tool,string Diff);
internal sealed class ServerError(string message) : Exception(message);

internal static partial class Remote
{
    static string Command => "exec /usr/bin/python3 -I -c 'import sys,base64,gzip;exec(gzip.decompress(base64.b64decode(sys.stdin.buffer.readline())))' " + L("zh","en");
    static readonly Lazy<string> Code = new(()=>{
        using var buffer=new MemoryStream();
        using(var gzip=new GZipStream(buffer,CompressionLevel.Fastest,true))
            foreach(string name in new[]{"commands","desktop","bridge"})
            {
                using var script=typeof(Remote).Assembly.GetManifestResourceStream($"Eleven.{name}.py")!;
                script.CopyTo(gzip);gzip.WriteByte(10);
            }
        return Convert.ToBase64String(buffer.ToArray())+"\n";
    });

    static void CheckError(JsonElement value)
    {
        if(Field(value,"type")=="fatal") throw new ServerError(Field(value,"message"));
    }

    static async Task<T> Request<T>(object req, CancellationToken ct=default,int seconds=55)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        string? response=null;
        await Run(Command,Code.Value+JsonSerializer.Serialize(req),s=>{
            if(s.StartsWith('{')||s.StartsWith('[')||s.StartsWith('"'))response=s;
        },timeout.Token).ConfigureAwait(false);
        if(response==null) throw new IOException(L("11 没有返回数据。", "No data returned from 11."));
        using var doc=JsonDocument.Parse(response);
        CheckError(doc.RootElement);
        return doc.RootElement.Deserialize<T>()??throw new IOException(L("无法解析服务器响应。", "Could not read the server response."));
    }
    public static Task<List<Session>> Sessions()=>Request<List<Session>>(new { action="index" });
    public static Task<Chat> History(Guid id)=>Request<Chat>(new {action="history",session=id},seconds:120);

    public static async Task Ask(Chat chat, Turn turn, string mode, Action<string> progress, CancellationToken ct,
        Attachment[]? files=null,Func<Review,bool>? review=null, Action? checkpoint=null, bool recover=false,
        Action<long>? testAfterFrame=null,Func<Review,Task<bool>>? asyncReview=null)
    {
        Guid job=turn.Job??=Guid.NewGuid();
        var stream=new Reply(chat,turn,progress);
        long offset=0;
        string problem="";
        bool connected=recover, ended=false;
        var answers=new Dictionary<string,bool>();
        if(recover) {turn.Answer="";turn.Decisions.Clear();turn.Error=null;}
        var request=new { folder=chat.Folder,session=chat.Id,resume=chat.Resume,prefs=chat.Prefs,prompt=turn.Question,mode,approvedPlan=turn.ApprovedPlan,files=files??[] };
        int retries=0;
        try
        {
            while(!ended && !stream.Done && problem=="")
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var data=await Task.Run(()=>Code.Value+JsonSerializer.Serialize(new {
                        action="follow",id=job,offset,request=connected?null:request
                    }),ct);
                    using var watchdog=CancellationTokenSource.CreateLinkedTokenSource(ct);
                    watchdog.CancelAfter(TimeSpan.FromSeconds(data.Length>1048576?150:25));
                    await Pipe(Command,data,async line=>{
                        if(!line.StartsWith('{')) return;
                        watchdog.CancelAfter(TimeSpan.FromSeconds(25));
                        using var doc=JsonDocument.Parse(line);
                        var root=doc.RootElement;
                        CheckError(root);
                        switch(Field(root,"type"))
                        {
                            case "connected":
                                progress(retries==0?L("正在等待 11 回复…", "Waiting for 11…"):L("已重连 · 正在恢复回复", "Reconnected · Restoring reply"));
                                if(!connected){connected=true;checkpoint?.Invoke();}
                                return;
                            case "end": ended=true;return;
                            case "frame":break;
                            default:return;
                        }
                        var ev=root.GetProperty("event");
                        switch(Field(ev,"type"))
                        {
                            case "review":
                                watchdog.CancelAfter(Timeout.InfiniteTimeSpan);
                                string key=Field(ev,"key");
                                if(!answers.TryGetValue(key,out bool accept))
                                {
                                    progress(L("等待你确认文件修改…", "Waiting for your approval…"));
                                    var item=new Review(Field(ev,"path"),Field(ev,"tool"),Field(ev,"diff"));
                                    accept=asyncReview!=null?await asyncReview(item):review?.Invoke(item)==true;
                                    answers.Add(key,accept);
                                }
                                ct.ThrowIfCancellationRequested();
                                await Request<JsonElement>(new { action="decision",id=job,key,accept },ct,25);
                                watchdog.CancelAfter(TimeSpan.FromSeconds(25));
                                progress(L("已发送审批结果", "Decision sent"));
                                break;
                            case "reviewed":
                                turn.Decisions.Add(Field(ev,"status"));
                                progress(turn.Decisions.Last());
                                break;
                            case "staged":
                                turn.Files=ev.GetProperty("paths").Deserialize<string[]>()??[];
                                checkpoint?.Invoke();
                                break;
                            case "failed": problem=Field(ev,"message");break;
                            default: stream.Parse(ev.GetRawText());break;
                        }
                        offset=root.GetProperty("offset").GetInt64();
                        retries=0;
                        testAfterFrame?.Invoke(offset);
                    },watchdog.Token);
                    if(!ended && !stream.Done && problem=="") throw new IOException(L("SSH 已断开", "SSH disconnected"));
                }
                catch(Exception ex) when(!ct.IsCancellationRequested && ex is IOException or OperationCanceledException or JsonException)
                {
                    if(stream.Done || problem!="") break;
                    retries++;
                    int delay= Math.Min(15,1<<Math.Min(4,retries-1));
                    var reason=ex is OperationCanceledException?L("服务器响应超时", "Server response timed out"):ex.Message.Split('\n')[0];
                    progress(L($"连接断开 · {delay} 秒后第 {retries} 次重连 · {reason}", $"Disconnected · Retry {retries} in {delay}s · {reason}"));
                    await Task.Delay(TimeSpan.FromSeconds(delay),ct);
                }
            }
        }
        catch(Exception) when(ct.IsCancellationRequested)
        {
            try
            {
                await Request<JsonElement>(new {action="cancel",id=job},seconds:14);
                turn.Job=null;
            }
            catch {throw new ServerError(L("暂时无法通知 11 停止。连接恢复后可重新接入，未批准的修改不会执行。", "Could not reach 11 to stop the task. Reconnect when online. Unapproved changes will not run."));}
            throw new OperationCanceledException(ct);
        }
        catch(ServerError){turn.Job=null;throw;}
        turn.Job=null;
        if(problem!="") throw new ServerError(problem);
        if(stream.Failure!="") throw new ServerError(stream.Failure);
        if(!stream.Done) throw new ServerError(L("任务已结束，未收到完整结果。", "The task ended without a complete result."));
    }
}
