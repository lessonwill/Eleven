using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using static Eleven.CodexClient;
using static Eleven.Remote;

namespace Eleven;

public partial class MainWindow
{
    readonly string[] cxCommands=["/new","/resume","/model","/status","/help"];
    void CxInputChanged(object sender,TextChangedEventArgs e)
    {
        var input=CxInput.Text;
        CxPlaceholder.Visibility=input.Length==0?Visibility.Visible:Visibility.Collapsed;
        if(CxCommands==null)return;
        CxCommands.Items.Clear();
        if(!cxWorking && input.StartsWith('/') && input.Length<=8)
        {
            foreach(var command in cxCommands.Where(x=>x.StartsWith(input,StringComparison.OrdinalIgnoreCase)))
            {
                var description=command switch{
                    "/new"=>L("新对话","New conversation"),"/resume"=>L("查找历史","Find a conversation"),
                    "/model"=>L("选择模型","Select a model"),"/status"=>L("当前会话","Current session"),
                    _=>L("命令帮助","Command help")};
                CxCommands.Items.Add(new ListBoxItem{Content=command+"     "+description,Tag=command,Padding=new Thickness(8,4,8,4)});
            }
        }
        CxCommands.Visibility=CxCommands.Items.Count==0?Visibility.Collapsed:Visibility.Visible;
        CxCommands.SelectedIndex=CxCommands.Items.Count==0?-1:0;
    }
    void CxPick(bool run)
    {
        if(CxCommands.SelectedItem is not ListBoxItem {Tag:string cmd})return;
        CxInput.Text=cmd;CxInput.CaretIndex=cmd.Length;
        CxCommands.Visibility=Visibility.Collapsed;
        CxInput.Focus();
        if(run)CxSubmit(CxInput,new RoutedEventArgs());
    }
    void CxClickCommand(object sender,MouseButtonEventArgs e)=>CxPick(true);
    void CxKeys(object sender,KeyEventArgs e)
    {
        if(CxCommands.Visibility==Visibility.Visible && Keyboard.Modifiers==ModifierKeys.None)
        {
            int n=CxCommands.Items.Count;
            if(e.Key is Key.Up or Key.Down)
            {
                CxCommands.SelectedIndex=(CxCommands.SelectedIndex+n+(e.Key==Key.Up?-1:1))%n;
                CxCommands.ScrollIntoView(CxCommands.SelectedItem);e.Handled=true;return;
            }
            if(e.Key is Key.Tab or Key.Enter){e.Handled=true;CxPick(e.Key==Key.Enter);return;}
            if(e.Key==Key.Escape){e.Handled=true;CxCommands.Visibility=Visibility.Collapsed;return;}
        }
        if(e.Key==Key.Enter && Keyboard.Modifiers==ModifierKeys.None)
        {
            e.Handled=true;
            if(!cxWorking)CxSubmit(sender,e);
        }
        if(e.Key==Key.Escape && cxWorking){e.Handled=true;CxSubmit(sender,e);}
        if(e.Key!=Key.V || Keyboard.Modifiers!=ModifierKeys.Control || cxWorking)return;
        try
        {
            if(Clipboard.ContainsImage() && Clipboard.GetImage() is {} bmp)
            {
                e.Handled=true;CxAttachFile(FromBitmap(bmp));
            }
            else if(Clipboard.ContainsFileDropList())
            {
                e.Handled=true;CxLoadFiles(Clipboard.GetFileDropList().Cast<string>());
            }
        }
        catch(Exception ex){CxNotice.Text=ex.Message;}
    }
    void CxFiles(object sender,RoutedEventArgs e)
    {
        var picker=new OpenFileDialog{Multiselect=true,CheckFileExists=true};
        if(picker.ShowDialog(this)==true)CxLoadFiles(picker.FileNames);
    }
    void CxLoadFiles(IEnumerable<string> files)
    {
        try
        {
            foreach(var path in files)
            {
                string mime=Path.GetExtension(path).ToLowerInvariant() switch{
                    ".png"=>"image/png",".jpg" or ".jpeg"=>"image/jpeg",".gif"=>"image/gif",".webp"=>"image/webp",_=>""};
                if(new FileInfo(path).Length>5*1024*1024)throw new IOException(L("文件超过 5 MiB。","File exceeds 5 MiB."));
                CxAttachFile(new(Path.GetFileName(path),File.ReadAllBytes(path),mime));
            }
        }
        catch(Exception ex){CxNotice.Text=ex.Message;}
    }
    void CxAttachFile(Attachment file)
    {
        if(file.Data.Length>5*1024*1024 || cxFiles.Count>=8 || cxFiles.Sum(f=>f.Data.Length)+file.Data.Length>16*1024*1024)
            throw new IOException(L("最多 8 个文件，单个 5 MiB，合计 16 MiB。","Up to 8 files, 5 MiB each and 16 MiB in total."));
        cxFiles.Add(file);CxChipsRefresh();
    }
    void CxChipsRefresh()
    {
        CxChips.Children.Clear();
        foreach(var f in cxFiles)
            CxChips.Children.Add(ActionButton(f.Name+"  ×",()=>{cxFiles.Remove(f);CxChipsRefresh();}));
    }
    async Task<List<object>> CxBuildInput(string text,Attachment[] files)
    {
        var inputs=new List<object>();
        foreach(var f in files.Where(f=>f.Mime!=""))
            inputs.Add(new{type="image",url="data:"+f.Mime+";base64,"+Convert.ToBase64String(f.Data)});
        var docs=files.Where(f=>f.Mime=="").ToArray();
        if(docs.Length!=0)
        {
            // Only the fixed Python program travels in the command line.
            // File contents and names travel as JSON over the SSH input pipe.
            const string upload="""
import base64,json,os,sys,tempfile
folder=tempfile.mkdtemp(prefix="eleven-",dir=os.path.expanduser("~"))
paths=[]
for index,f in enumerate(json.load(sys.stdin)):
    name=os.path.basename(f["Name"])
    path=os.path.join(folder,str(index)+"-"+name)
    with open(path,"xb") as out:
        out.write(base64.b64decode(f["Data"],validate=True))
    paths.append(path)
print(json.dumps(paths))
""";
            string[]? paths=null;
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(desktopLife.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(90));
            await Remote.Run("exec python3 -I -c "+Quote(upload),JsonSerializer.Serialize(docs),
                line=>{if(line.StartsWith('['))paths=JsonSerializer.Deserialize<string[]>(line);},timeout.Token);
            if(paths?.Length!=docs.Length)throw new IOException(L("未确认上传。","Upload not confirmed."));
            text+="\n\n"+L("附件路径","Attached files")+"\n"+string.Join("\n",paths);
        }
        inputs.Insert(0,new{type="text",text,text_elements=Array.Empty<object>()});
        return inputs;
    }

    async void CxSubmit(object sender,RoutedEventArgs e)
    {
        if(cx is not CodexClient client || !cxReady)return;
        if(cxWorking)
        {
            if(cxTurn==""){CxNotice.Text=L("任务启动中，请稍候。","Starting the turn. Please wait.");return;}
            try
            {
                CxNotice.Text=L("正在停止…","Stopping…");
                await client.Call("turn/interrupt",new{threadId=cxId,turnId=cxTurn});
            }
            catch(Exception ex){if(cx==client)CxNotice.Text=ex.Message;}
            return;
        }
        if(CxBusy)return;
        string draft=CxInput.Text;
        string prompt=Links.ConvertShares(draft.Trim());
        if(prompt is "/new" or "/resume" or "/model" or "/status" or "/help" or "/")
        {
            CxInput.Clear();
            switch(prompt)
            {
                case "/new":CxNewChat(sender,e);break;
                case "/resume":CxSearch.Focus();break;
                case "/model":CxModelMenu(sender,e);break;
                case "/status":CxNotice.Text="SSH · 11  "+cxDir+"  "+cxModel+"  "+cxId;break;
                default:CxNotice.Text="/new    /resume    /model    /status    /help";break;
            }
            return;
        }
        if(prompt=="" && cxFiles.Count==0)return;
        if(prompt=="")prompt=L("请分析附件。","Analyze the attachments.");
        var files=cxFiles.ToArray();
        cxWorking=true;cxOutput.Clear();cxQueue.Clear();
        CxInput.IsReadOnly=true;CxChips.IsEnabled=false;
        CxNotice.Text=L("正在准备会话…","Preparing conversation…");
        CxPaint();
        try
        {
            if(cxLoaded=="" || cxLoaded!=cxId)
            {
                bool start=cxId=="";
                var args=new Dictionary<string,object>{{"approvalPolicy","on-request"},{"sandbox","read-only"}};
                if(start)args["cwd"]=cxDir;
                else args["threadId"]=cxId;
                if(cxModel!="")args["model"]=cxModel;
                var data=await client.Call(start?"thread/start":"thread/resume",args,150);
                if(cx!=client)return;
                var thread=Get(data,"thread");
                string id=Field(thread,"id");
                if(id=="" || (!start && id!=cxId))throw new IOException("Unexpected Codex thread ID");
                cxLoaded=cxId=id;
                if(Field(data,"cwd") is {Length:>0} dir)cxDir=dir;
                if(start)CxTitle.Text=string.Concat(prompt.ReplaceLineEndings(" ").Take(65));
            }
            var input=await CxBuildInput(prompt,files);
            if(client!=cx)return;
            var request=new Dictionary<string,object>{{"threadId",cxId},{"input",input}};
            if(cxModel!="")request["model"]=cxModel;
            CxBubble(prompt+(files.Length==0?"":"\n"+string.Join(" · ",files.Select(f=>f.Name))),true);
            CxScroll.ScrollToEnd();
            CxNotice.Text=L("Codex 正在回复…","Codex is responding…");
            var result=await client.Call("turn/start",request);
            if(cx!=client)return;
            if(cxWorking)cxTurn=Field(Get(result,"turn"),"id");
            if(CxInput.Text==draft){CxInput.Clear();cxFiles.Clear();CxChipsRefresh();}
            CxPaint();
        }
        catch(Exception ex)
        {
            if(client!=cx)return;
            cxLoaded="";
            CxDone(ex.Message);
        }
        finally{if(cx==client){CxInput.IsReadOnly=false;CxChips.IsEnabled=true;}}
    }
    void CxDone(string message)
    {
        cxWorking=false;cxTurn="";cxQueue.Clear();CxNotice.Text=message;
        CxInput.IsReadOnly=false;CxChips.IsEnabled=true;CxPaint();
    }
    void CxEvent(CodexClient client,string method,JsonElement data,JsonElement id)
    {
        bool ours=Field(data,"threadId")==cxId && cxWorking;
        if(id.ValueKind is JsonValueKind.Number or JsonValueKind.String)
        {
            if(method is "item/commandExecution/requestApproval" or "item/fileChange/requestApproval")
            {
                if(!ours){_=CxReply(client,id,"decline");return;}
                string title=method.Contains("fileChange")?L("修改文件","File change"):L("执行命令","Run command");
                string details=string.Join("\n",new[]{Field(data,"command"),Field(data,"cwd"),Field(data,"reason"),Field(data,"grantRoot")}.Where(s=>s!=""));
                cxQueue.Enqueue((id,title+"\n"+details+"\n\n"+JsonSerializer.Serialize(data,new JsonSerializerOptions{WriteIndented=true})));
                CxPaint();
            }
            else _=CxReply(client,id,null);
            return;
        }
        if(!ours)return;
        var item=Get(data,"item");
        var turn=Get(data,"turn");
        switch(method)
        {
            case "turn/started":cxTurn=Field(turn,"id");break;
            case "item/agentMessage/delta":
                CxText(Field(data,"itemId"),Field(data,"delta"),false);break;
            case "item/completed" when Field(item,"type")=="agentMessage":
                CxText(Field(item,"id"),Field(item,"text"),true);break;
            case "item/started" when Field(item,"type")=="commandExecution":
                CxNotice.Text=Field(item,"command");break;
            case "item/started" when Field(item,"type")=="fileChange":
                CxNotice.Text=L("正在准备文件修改…","Preparing file changes…");break;
            case "turn/completed":
                if(cxTurn!="" && Field(turn,"id")!=cxTurn)return;
                CxDone(Field(turn,"status") switch{
                    "completed"=>"","interrupted"=>L("已停止","Stopped"),
                    _=>Field(Get(turn,"error"),"message") is {Length:>0} why?why:L("任务未完成","Turn did not complete")});
                _=CxList(client,false);
                break;
        }
    }
    void CxText(string key,string text,bool final)
    {
        bool follow=CxScroll.ScrollableHeight-CxScroll.VerticalOffset<65;
        if(!cxOutput.TryGetValue(key,out var block))block=("",CxBubble("",false));
        block.Text=final?text:block.Text+text;
        cxOutput[key]=block;
        if(final)CxRender(block.View,block.Text);
        else block.View.AppendText(text);
        if(follow)CxScroll.ScrollToEnd();
    }
    void CxResolve(object sender,RoutedEventArgs e)
    {
        if(cx==null || !cxQueue.TryDequeue(out var req))return;
        _=CxReply(cx,req.Id,(sender as Button)?.Tag as string=="allow"?"accept":"decline");
        CxPaint();
    }
    async Task CxReply(CodexClient client,JsonElement id,string? decision)
    {
        try
        {
            if(decision==null)await client.Unsupported(id);
            else await client.Reply(id,new{decision});
        }
        catch(Exception ex){if(cx==client)CxNotice.Text=ex.Message;}
    }
}
