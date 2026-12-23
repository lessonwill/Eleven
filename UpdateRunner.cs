using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32.SafeHandles;

namespace Eleven;

// A temporary copy of this version waits for the main process to release Eleven.exe.
// There is no resident updater, command interpreter or user-supplied target directory.
internal static class UpdateRunner
{
    internal const string Gate=@"Local\ElevenUpdateInProgress";
    const string Prefix=".eleven-update-";
    static string PipeName(Guid id)=>"Eleven.Update."+id.ToString("N");
    static string ReadyName(Guid id)=>@"Local\Eleven.Ready."+id.ToString("N");
    sealed record Request(Version Version,string Digest,Guid Chat,string Language);

    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out int pid);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out int pid);

    static bool SamePath(string? a,string b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    static Process Start(string exe,params string[] args)
    {
        var info=new ProcessStartInfo(exe){WorkingDirectory=Path.GetDirectoryName(exe)!,UseShellExecute=false};
        foreach(var arg in args)info.ArgumentList.Add(arg);
        return Process.Start(info)??throw new IOException();
    }

    internal static async Task HandoffAsync(UpdateFiles files,ElevenRelease release,Guid chat,
        Func<bool> save,CancellationToken token)
    {
        if(!SamePath(Environment.ProcessPath,files.AppPath) || !release.IsNewer || release.Package==null)
            throw new InvalidDataException();
        await Task.Run(()=>File.Copy(files.AppPath,files.Helper),token);
        using var server=new NamedPipeServerStream(PipeName(files.Id),PipeDirection.InOut,1,
            PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        using var process=Start(files.Helper,"--apply-update");
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        var cancel=deadline.Token;
        await server.WaitForConnectionAsync(cancel);
        if(!GetNamedPipeClientProcessId(server.SafePipeHandle,out int pid) || pid!=process.Id)
            throw new InvalidDataException();
        using var writer=new StreamWriter(server,Encoding.ASCII,1024,true){AutoFlush=true};
        using var reader=new StreamReader(server,Encoding.ASCII,false,1024,true);
        var request=new Request(release.Version,release.Package.Zip.Hash,chat,L(SimplifiedChinese,English));
        await writer.WriteLineAsync(JsonSerializer.Serialize(request));
        if(await reader.ReadLineAsync(cancel)!="ready")throw new InvalidDataException();
        // No work is committed until the original window has saved successfully.
        if(!save())throw new IOException();
        writer.WriteLine("commit");
    }

    internal static async Task<int> RunHelper()
    {
        var dir=new DirectoryInfo(AppContext.BaseDirectory);
        if(dir.Parent==null || !dir.Name.StartsWith(Prefix,StringComparison.Ordinal) ||
           !Guid.TryParseExact(dir.Name[Prefix.Length..],"N",out var id))return 1;
        var files=new UpdateFiles(dir.Parent.FullName,id);
        if(!SamePath(Environment.ProcessPath,files.Helper))return 1;
        using var gate=new Mutex(false,Gate,out bool first);
        if(!first)return 1;
        Request request;
        try
        {
            using var pipe=new NamedPipeClientStream(".",PipeName(id),PipeDirection.InOut,PipeOptions.Asynchronous);
            await pipe.ConnectAsync(15000);
            if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out int pid))return 1;
            using var parent=Process.GetProcessById(pid);
            if(!SamePath(parent.MainModule?.FileName,files.AppPath))return 1;
            using var reader=new StreamReader(pipe,Encoding.ASCII,false,1024,true);
            using var writer=new StreamWriter(pipe,Encoding.ASCII,1024,true){AutoFlush=true};
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));
            var input=await reader.ReadLineAsync(deadline.Token);
            request=JsonSerializer.Deserialize<Request>(input??"")??throw new InvalidDataException();
            if(request.Version<=ElevenRelease.Installed)return 1;
            ApplyLanguage(request.Language);
            files.Prepare(request.Version,request.Digest);
            writer.WriteLine("ready");
            if(await reader.ReadLineAsync(deadline.Token)!="commit")return 1;
            if(!parent.WaitForExit(30000))return 1;
        }
        catch(Exception){return 1;}

        try
        {
            files.Apply(request.Version);
            if(Restart(files,request.Chat,false))return 0;
        }
        catch(Exception) { /* Restore every file already swapped before restarting the old version. */ }
        try
        {
            files.Restore();
            if(Restart(files,request.Chat,true))return 2;
        }
        catch(Exception) { /* Keep backups on disk for manual recovery. */ }
        MessageBox.Show(L("更新未完成，请检查程序目录。备份位置：","The update could not finish. Check the program directory. Backup folder: ")
            +files.Work,"Eleven",MessageBoxButton.OK,MessageBoxImage.Error);
        return 3;
    }

    static bool Restart(UpdateFiles files,Guid chat,bool rollback)
    {
        using var ready=new EventWaitHandle(false,EventResetMode.ManualReset,ReadyName(files.Id));
        using var app=Start(files.AppPath,rollback?"--rollback":"--updated",files.Id.ToString("N"),
            Environment.ProcessId.ToString(),chat.ToString("N"));
        // Wait for the window to load, not just a successful Process.Start.
        var elapsed=Stopwatch.StartNew();
        while(!ready.WaitOne(150))
        {
            if(app.HasExited)return ready.WaitOne(0);
            if(elapsed.Elapsed<TimeSpan.FromSeconds(120))continue;
            // Never replace files underneath a running window. Only stop our
            // own startup process if it has failed to open a window in time.
            app.Refresh();
            if(app.MainWindowHandle!=IntPtr.Zero || ready.WaitOne(0))return true;
            if(!app.HasExited)app.Kill();
            if(!app.WaitForExit(10000))throw new IOException();
            return false;
        }
        return true;
    }

    internal sealed record RestartInfo(UpdateFiles Files,int HelperPid,Guid Chat,bool RolledBack)
    {
        internal void WindowReady()
        {
            using var ready=EventWaitHandle.OpenExisting(ReadyName(Files.Id));
            ready.Set();
            _=Task.Run(async ()=>{
                try
                {
                    using var helper=Process.GetProcessById(HelperPid);
                    if(!SamePath(helper.MainModule?.FileName,Files.Helper))return;
                    await helper.WaitForExitAsync();
                }
                catch(ArgumentException) { }
                catch(InvalidOperationException) { }
                catch(System.ComponentModel.Win32Exception) { return; }
                Files.Cleanup();
            });
        }
    }

    internal static RestartInfo? RestartFrom(string[] args)
    {
        if(args.Length!=4 || args[0] is not ("--updated" or "--rollback") ||
           !Guid.TryParseExact(args[1],"N",out var id) || !int.TryParse(args[2],out int pid) ||
           !Guid.TryParseExact(args[3],"N",out var chat))return null;
        try
        {
            var files=new UpdateFiles(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory),id);
            using var process=Process.GetProcessById(pid);
            if(!SamePath(process.MainModule?.FileName,files.Helper) || !SamePath(Environment.ProcessPath,files.AppPath))return null;
            return new(files,pid,chat,args[0]=="--rollback");
        }
        catch(Exception){return null;}
    }
}
