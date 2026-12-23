using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Eleven;

internal sealed class Chat
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Folder { get; set; } = Remote.Home;
    public bool Resume { get; set; }
    public ChatPreferences Prefs { get; set; } = new();
    public bool Pinned {get;set;}
    public long Modified {get;set;}
    public string? WorkingFolder {get;set;}
    public string? Caption { get; set; }
    public List<Turn> Messages { get; set; } = new();
    public string Title => Caption ?? Messages.FirstOrDefault()?.Question.ReplaceLineEndings(" ") ?? L("新对话", "New chat");
}

internal sealed class Turn
{
    public string Question { get; set; } = "";
    public string Answer { get; set; } = "";
    public string? Error { get; set; }
    public Guid? Job { get; set; }
    public bool TerminalUsage { get; set; }
    public bool Plan {get;set;}
    public string? ApprovedPlan {get;set;}
    public bool Executed {get;set;}
    public string? Folder {get;set;}
    public string? Permission {get;set;}
    public long Used {get;set;}
    public long Limit {get;set;}
    public string? Panel { get; set; }
    public string? Model { get; set; }
    public string? ActualStyle { get; set; }
    public string? FastState { get; set; }
    public string? Screen { get; set; }
    public bool CommandOutput { get; set; }
    public JsonElement? ContextReport { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsReport => IsUsage || Panel!=null || ContextReport!=null || CommandOutput;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsUsage => Question.Trim().Equals("/usage",StringComparison.OrdinalIgnoreCase);
    public string[] Files { get; set; } = [];
    public List<string> Decisions { get; set; } = [];
}

internal static partial class Remote
{
    public static string Home=>ConnectionProfile.Current.Home;
    const string Cli = "/usr/local/bin/claude";
    static readonly UTF8Encoding Utf8 = new(false);
    public static string Quote(string s) => "'" + s.Replace("'", "'\"'\"'") + "'";
    public static ProcessStartInfo StartInfo(string command)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe"))
        {
            UseShellExecute=false, CreateNoWindow=true, RedirectStandardInput=true,
            RedirectStandardOutput=true, RedirectStandardError=true,
            StandardInputEncoding=Utf8, StandardOutputEncoding=Utf8, StandardErrorEncoding=Utf8
        };
        foreach(var arg in new[]{"-T", "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=yes",
                "-o", "ConnectTimeout=10", "-o", "ServerAliveInterval=15", "-o","ServerAliveCountMax=3",ConnectionProfile.Current.HostAlias,command})
            info.ArgumentList.Add(arg);
        return info;
    }
    static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(true); } catch (Exception) { }
    }
    internal static Task Run(string command, string input, Action<string> parse, CancellationToken token) =>
        Pipe(command,input,s=>{parse(s);return Task.CompletedTask;},token);
    static async Task Pipe(string command, string input, Func<string,Task> parse, CancellationToken token)
    {
        using var p = Process.Start(StartInfo(command)) ?? throw new IOException(L("无法启动 Windows OpenSSH", "Could not start Windows OpenSSH."));
        using var cancel = token.Register(() => Kill(p));
        var stderr = p.StandardError.ReadToEndAsync();
        try
        {
            if (input.Length>0) await p.StandardInput.WriteLineAsync(input.AsMemory(),token);
            p.StandardInput.Close();
            while (await p.StandardOutput.ReadLineAsync(token) is string line) await parse(line);
            await p.WaitForExitAsync(token);
            token.ThrowIfCancellationRequested();
            string error = (await stderr).Trim();
            if(p.ExitCode!=0) throw new IOException(error.Length>0 ? error[..Math.Min(error.Length,900)] : L($"远程命令结束，退出码 {p.ExitCode}", $"Remote command exited with code {p.ExitCode}"));
        }
        finally { Kill(p); }
    }
    public static async Task<string> Check(string folder)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        string version = "";
        var token=timeout.Token;
        await Task.Run(()=>Run($"cd -- {Quote(folder)} && timeout 9 {Cli} --version", "", s => { if(s.Contains("Claude Code")) version=s; }, token),token)
            .WaitAsync(TimeSpan.FromSeconds(16));
        return version!="" ? version : throw new IOException(L("无法确认 11 上的 Claude Code 版本。", "Could not verify the Claude Code version on 11."));
    }

    internal static string Field(JsonElement obj,string key) =>
        obj.ValueKind==JsonValueKind.Object && obj.TryGetProperty(key,out var prop) && prop.ValueKind==JsonValueKind.String ? prop.GetString()! : "";

    internal sealed class Reply(Chat chat,Turn turn,Action<string> progress)
    {
        string completed = "", partial = "";
        public bool Done { get; private set; }
        public string Failure { get; private set; } = "";
        public void Parse(string line)
        {
            if(!line.StartsWith('{')) return;
            JsonDocument doc;
            try { doc=JsonDocument.Parse(line); } catch(JsonException) { return; }
            using(doc)
            {
                var msg=doc.RootElement;
                switch(Field(msg,"type"))
                {
                    case "token_meter":
                        turn.Used=msg.GetProperty("used").GetInt64();
                        turn.Limit=msg.GetProperty("limit").GetInt64();
                        break;
                    case "session_info":
                        turn.Permission=Field(msg,"permission");
                        turn.Folder=Field(msg,"cwd") is {Length:>0} folder?folder:turn.Folder;
                        turn.Model=Field(msg,"model");
                        turn.ActualStyle=Field(msg,"style");
                        turn.FastState=Field(msg,"fast");
                        break;
                    case "stream_event" when msg.TryGetProperty("event",out var ev):
                        if(Field(ev,"type")=="content_block_delta" && ev.TryGetProperty("delta",out var delta) && Field(delta,"type")=="text_delta")
                        {
                            partial+=Field(delta,"text");
                            turn.Answer=completed+partial;
                            progress(L("正在回复", "Responding"));
                        }
                        break;
                    case "assistant" when msg.TryGetProperty("message",out var message) &&
                        message.TryGetProperty("content",out var content) && content.ValueKind==JsonValueKind.Array:
                        var actual=Field(message,"model");
                        if(actual!="" && actual!="<synthetic>")turn.Model=actual;
                        var body=new List<string>();
                        if(msg.TryGetProperty("local_command",out var command) && command.ValueKind==JsonValueKind.True)
                            turn.CommandOutput=true;
                        if(msg.TryGetProperty("context_usage",out var usage) && usage.ValueKind==JsonValueKind.Object &&
                           usage.TryGetProperty("categories",out var list) && list.ValueKind==JsonValueKind.Array)
                            turn.ContextReport=usage.Clone();
                        string status=L("正在回复", "Responding");
                        foreach (var item in content.EnumerateArray())
                        {
                            if(Field(item,"type")=="text") body.Add(Field(item,"text"));
                            if(Field(item,"type")=="tool_use") status=L("正在使用 ", "Using ")+Field(item,"name");
                        }
                        string text=body.Count==0 ? partial : string.Join("\n\n",body);
                        if(text.Length>0) completed+=text+"\n\n";
                        partial="";
                        turn.Answer=completed.TrimEnd();
                        chat.Resume=true;
                        progress(status);
                        break;
                    case "result":
                        Done=true;
                        if(Guid.TryParse(Field(msg,"session_id"),out var id)) { chat.Id=id; chat.Resume=true; }
                        string result=Field(msg,"result");
                        if(msg.TryGetProperty("is_error",out var err) && err.ValueKind==JsonValueKind.True)
                            Failure=result.Length>0?result:msg.TryGetProperty("errors",out var errors)?errors.ToString():Field(msg,"subtype");
                        else if (string.IsNullOrWhiteSpace(turn.Answer)) turn.Answer=result;
                        if(msg.TryGetProperty("permission_denials",out var denied) && denied.ValueKind==JsonValueKind.Array && denied.GetArrayLength()>0)
                            turn.Error=L("远端未授权部分操作。需要交互确认的请求已拒绝。", "The server denied some actions. Requests requiring confirmation were declined.");
                        break;
                }
            }
        }
    }
    public static async Task<bool> IsFolder(string path)
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        bool folder=false;
        string q=Quote(path);
        await Run($"if test -d {q}; then echo directory; elif ! test -f {q}; then echo '{L("路径不存在或无权访问", "Path not found or access denied")}' >&2; exit 1; fi", "", s=>folder=s=="directory",timeout.Token);
        return folder;
    }
    public static async Task<byte[]> ReadFile(string path)
    {
        const int limit=32*1024*1024;
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var data=new StringBuilder();
        string q=Quote(path);
        await Run($"set -o pipefail; test -f {q} && head -c {limit+1} -- {q} | base64 -w 65536","",
            s=>{if(s.Length>0) data.Append(s);},timeout.Token).ConfigureAwait(false);
        byte[] bytes=Convert.FromBase64String(data.ToString());
        if(bytes.Length>limit) throw new IOException(L("文件大于 32 MB，请通过共享目录访问。", "This file exceeds 32 MiB. Open it through a network share."));
        return bytes;
    }
    public static async Task<List<string>> List(string path)
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var result=new List<string>();
        const string script="import os,sys,json; p=sys.argv[1]; print(json.dumps(sorted([x.name+('/' if x.is_dir() else '') for x in os.scandir(p) if not x.name.startswith('.')],key=str.casefold)[:1500]))";
        await Run($"python3 -c {Quote(script)} {Quote(path)}","",line=>{if(line.StartsWith('['))result=JsonSerializer.Deserialize<List<string>>(line)!;},timeout.Token);
        return result;
    }
}
