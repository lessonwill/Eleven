using System.IO;
using System.Net.Http;
using System.Windows;

namespace Eleven;

public partial class MainWindow
{
    internal Guid? resumeAfterUpdate;
    bool updateHandoff, updateCommitted;
    CancellationTokenSource? installing;
    int downloaded;
    Func<string>? installError;
    bool CanInstall=>latestRelease is {IsNewer:true,Package:not null};
    bool InstallBusy=>installing!=null;

    Func<string>? RestartBlocker()
    {
        if(cxWorking || running.Count>0 || loadingSession || inPanel || (toolOpen && paintUpdateSettings==null))
            return ()=>L("请等任务完成并退出交互面板后再更新。","Finish active tasks and close interactive panels before updating.");
        if(cxDrafts.Count>0 || CxInput.Text!="" || cxFiles.Count>0 || Prompt.Text!="" || attachments.Count>0 || drafts.Any(d=>d.Key!=current && chats.Contains(d.Key)
            && (d.Value.Item1!="" || d.Value.Item2.Count>0)))
            return ()=>L("有未发送的草稿或附件，请先发送或清空。","Send or clear unsent drafts and attachments before restarting.");
        if(!saving)return ()=>L("历史记录无法保存，已暂停更新。","Update paused because chat history cannot be saved.");
        return null;
    }

    string InstallStatus()
    {
        if(updateHandoff)return L("正在校验文件，随后将自动重启…","Verifying files. Eleven will restart automatically…");
        if(InstallBusy)return L($"正在下载更新 · {downloaded}%",$"Downloading update · {downloaded}%");
        if(installError!=null)return installError();
        if(!CanInstall)return L("暂时无法校验此版本，请查看发布页。","Update verification unavailable. View the release page.");
        return "";
    }

    async void InstallUpdate(object sender,RoutedEventArgs e)
    {
        if(closing || InstallBusy || updateState==UpdateState.Checking || !CanInstall)return;
        var release=latestRelease!;
        updateDismissed=false;
        installError=RestartBlocker();
        if(installError!=null){PaintUpdates();return;}
        var files=new UpdateFiles(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory),Guid.NewGuid());
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(desktopLife.Token);
        cancel.CancelAfter(TimeSpan.FromMinutes(15));
        installing=cancel;
        downloaded=0;
        PaintUpdates();
        var progress=new Progress<int>(value=>{
            if(installing!=cancel || closing || updateHandoff)return;
            downloaded=value;
            PaintUpdates();
        });
        try
        {
            files.Create();
            await Task.Run(()=>release.DownloadAsync(files.Archive,progress,cancel.Token),cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            installError=RestartBlocker();
            if(installError!=null)return;
            updateHandoff=true;
            Frame.IsEnabled=false;
            PaintUpdates();
            await UpdateRunner.HandoffAsync(files,release,current.Id,()=>{
                installError=RestartBlocker();
                if(installError!=null)return false;
                if(TrySaveHistory())return true;
                installError=()=>L("无法保存会话，已取消更新。","Could not save chats. Update cancelled.");
                return false;
            },cancel.Token);
            updateCommitted=true;
            Close();
        }
        catch(OperationCanceledException)
        {
            installError=()=>L("下载已取消或超时，可重新尝试。","Download cancelled or timed out. Try again.");
        }
        catch(InvalidDataException)
        {
            installError=()=>L("更新包校验失败，未安装。请重新检查更新。","Verification failed. Nothing installed. Check for updates again.");
        }
        catch(HttpRequestException)
        {
            installError=()=>L("下载失败，请检查网络后重试。","Download failed. Check your connection and retry.");
        }
        catch(Exception)
        {
            installError??=()=>L("无法准备更新，请检查目录写入权限和可用空间。","Cannot prepare the update. Check folder permissions and free space.");
        }
        finally
        {
            installing=null;
            if(!updateCommitted)
            {
                updateHandoff=false;
                Frame.IsEnabled=true;
                if(!closing)PaintUpdates();
                await Task.Run(files.Cleanup);
            }
        }
    }
}
