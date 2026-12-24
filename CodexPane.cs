using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static Eleven.CodexClient;
using static Eleven.Remote;

namespace Eleven;

public partial class MainWindow
{
    sealed record CxThread(string Id,string Title,string Folder);
    readonly List<CxThread> cxThreads=[];
    readonly List<string> cxModels=[];
    readonly List<Attachment> cxFiles=[];
    readonly Dictionary<string,(string Text,Attachment[] Files)> cxDrafts=new();
    CodexClient? cx;
    bool cxConnecting,cxLoading,cxWorking,cxReady;
    string cxId="",cxDir="",cxModel="",cxTurn="",cxLoaded="",cxCursor="";
    readonly Dictionary<string,(string Text,RichTextBox View)> cxOutput=[];
    readonly Queue<(JsonElement Id,string Text)> cxQueue=[];
    bool CxBusy=>cxConnecting || cxLoading || cxWorking;

    void ToCodex(object sender,RoutedEventArgs e)
    {
        if(updateHandoff)return;
        SwitchApp(CodexTab);
        StartCodex();
        CxInput.Focus();
    }
    void CxPaint()
    {
        CxNew.IsEnabled=!CxBusy;
        CxRefresh.IsEnabled=!cxWorking && !cxLoading;
        CxModel.IsEnabled=!CxBusy && cxReady;
        CxDirectory.IsEnabled=!CxBusy && cxId=="";
        CxHistory.IsEnabled=!CxBusy;
        CxAttach.IsEnabled=!cxWorking && !cxLoading;
        CxSend.IsEnabled=cxWorking || (cxReady && !CxBusy);
        CxSend.Content=cxWorking?"\uE71A":"\uE74A";
        CxSend.ToolTip=cxWorking?L("停止","Stop"):L("发送","Send");
        CxModel.Content=cxModel==""?L("跟随 11  ⌄","Server default  ⌄"):cxModel+"  ⌄";
        CxPath.Text="SSH  ·  "+cxDir;
        CxPath.ToolTip=cxDir;
        CxWelcome.Visibility=CxMessages.Children.Count==0?Visibility.Visible:Visibility.Collapsed;
        CxReview.Visibility=cxQueue.Count==0?Visibility.Collapsed:Visibility.Visible;
        CxReviewText.Text=cxQueue.TryPeek(out var req)?req.Text:"";
        CodexTab.Content=cxQueue.Count>0?"Codex  ●":cxWorking?"Codex  …":"Codex";
    }
    void StopCodex()
    {
        var old=cx;
        cx=null;cxReady=cxConnecting=cxLoading=cxWorking=false;
        cxTurn=cxLoaded="";
        cxQueue.Clear();
        old?.Dispose();
    }
    void CxReconnect(object sender,RoutedEventArgs e)
    {
        if(cxWorking || cxLoading)return;
        StopCodex();
        if(needsProfile)
        {
            if(BootRetry.Visibility==Visibility.Visible)StartCode();
            return;
        }
        StartCodex();
    }
    async void StartCodex()
    {
        if(cx!=null || closing)return;
        if(cxDir=="")cxDir=Remote.Home;
        CxConnection.Text=L("正在连接 11…","Connecting to 11…");
        CxPaint();
        if(needsProfile)return;
        CodexClient? client=null;
        try
        {
            cxConnecting=true;
            CxNotice.Text="";
            CxPaint();
            cx=client=new CodexClient();
            client.Received+=(method,data,id)=>{if(cx==client)CxEvent(client,method,data,id);};
            client.Disconnected+=()=>{
                if(cx!=client || closing)return;
                StopCodex();
                CxConnection.Text=L("连接已断开","Disconnected");
                CxNotice.Text=L("点击刷新重新连接。不会自动重发消息。","Refresh to reconnect. Messages will not be resent.");
                CxPaint();
            };
            await client.Initialize();
            if(cx!=client)return;
            cxReady=true;cxConnecting=false;
            CxConnection.Text=L("已连接","Connected");
            CxPaint();
            _=CxFetchModels(client);
            await CxList(client,false);
        }
        catch(Exception ex)
        {
            if(cx!=client)return;
            StopCodex();
            CxConnection.Text=L("连接失败，请刷新","Unable to connect. Refresh to retry.");
            CxNotice.Text=ex.Message;
            CxPaint();
        }
    }
    async Task CxFetchModels(CodexClient client)
    {
        try
        {
            var result=await client.Call("model/list",new{limit=100});
            if(client!=cx)return;
            cxModels.Clear();
            foreach(var m in Rows(result,"data"))
                if(Get(m,"hidden").ValueKind!=JsonValueKind.True && Field(m,"model") is {Length:>0} model)cxModels.Add(model);
        }
        catch(Exception ex){if(cx==client)CxNotice.Text=ex.Message;}
    }
    async Task CxList(CodexClient client,bool more)
    {
        try
        {
            var data=await client.Call("thread/list",new{limit=50,archived=false,cursor=more?cxCursor:null});
            if(cx!=client)return;
            if(!more)cxThreads.Clear();
            cxCursor=Field(data,"nextCursor");
            foreach(var t in Rows(data,"data"))
            {
                string id=Field(t,"id"),label=Field(t,"name");
                if(id=="" || cxThreads.Any(x=>x.Id==id))continue;
                if(label=="")label=Field(t,"preview").ReplaceLineEndings(" ").Trim();
                cxThreads.Add(new(id,label==""?id:label,Field(t,"cwd")));
            }
            CxShowHistory();
        }
        catch(Exception ex){if(cx==client)CxNotice.Text=ex.Message;}
    }
    void CxFilter(object sender,TextChangedEventArgs e)=>CxShowHistory();
    void CxShowHistory()
    {
        if(CxHistory==null)return;
        string query=CxSearch.Text.Trim();
        CxHint.Visibility=query==""?Visibility.Visible:Visibility.Collapsed;
        CxHistory.Children.Clear();
        foreach(var item in cxThreads.Where(t=>(t.Title+" "+t.Folder).Contains(query,StringComparison.OrdinalIgnoreCase)))
        {
            var label=new TextBlock{Text=item.Title,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=13};
            var button=new Button{Content=label,HorizontalContentAlignment=HorizontalAlignment.Stretch,ToolTip=SessionTip(item.Title,item.Folder),
                Padding=new Thickness(9,9,9,9),Background=item.Id==cxId?SelectedBrush:Brushes.Transparent};
            button.Click+=(_,_)=>CxRead(item);
            CxHistory.Children.Add(button);
        }
        if(cxCursor!="")CxHistory.Children.Add(ActionButton(L("加载更多","Load more"),async ()=>{if(cx!=null)await CxList(cx,true);}));
    }
    void CxSelect(string id,string title,string folder)
    {
        if(CxInput.Text!="" || cxFiles.Count>0)cxDrafts[cxId]=(CxInput.Text,cxFiles.ToArray());
        else cxDrafts.Remove(cxId);
        cxId=id;cxDir=folder==""?Remote.Home:folder;
        CxTitle.Text=title;
        cxTurn=cxLoaded="";
        cxModel="";
        CxInput.Clear();cxFiles.Clear();
        if(cxDrafts.Remove(id,out var draft)){CxInput.Text=draft.Text;cxFiles.AddRange(draft.Files);}
        CxChipsRefresh();
        CxMessages.Children.Clear();cxOutput.Clear();CxNotice.Text="";
        CxShowHistory();CxPaint();
    }
    void CxNewChat(object sender,RoutedEventArgs e)
    {
        if(CxBusy)return;
        CxSelect("",L("新对话","New chat"),cxDir);
        CxInput.Focus();
    }
    async void CxRead(CxThread item)
    {
        if(CxBusy || cx is not CodexClient client)return;
        cxLoading=true;
        CxNotice.Text=L("正在读取 11 上的会话…","Reading this conversation from 11…");
        CxPaint();
        try
        {
            var result=await client.Call("thread/read",new{threadId=item.Id,includeTurns=true},150);
            if(cx!=client)return;
            var thread=Get(result,"thread");
            if(Field(thread,"id")!=item.Id)throw new IOException(L("会话标识不匹配。","Unexpected thread ID."));
            CxSelect(item.Id,item.Title,item.Folder);
            cxModel=Field(thread,"model");
            foreach(var msg in Rows(thread,"turns").TakeLast(60).SelectMany(t=>Rows(t,"items")))
            {
                if(Field(msg,"type")=="userMessage")
                    CxBubble(string.Join("\n",Rows(msg,"content").Select(p=>Field(p,"type")=="text"?Field(p,"text"):"[image]")),true);
                if(Field(msg,"type")=="agentMessage")CxBubble(Field(msg,"text"),false);
            }
            CxScroll.ScrollToEnd();
        }
        catch(Exception ex){if(cx==client)CxNotice.Text=ex.Message;}
        finally{if(cx==client){cxLoading=false;CxPaint();}}
    }
    RichTextBox CxBubble(string text,bool user)
    {
        var view=Format.Area();
        if(user)
        {
            var folder=cxDir;
            new Format(folder,raw=>Open(raw,folder)).Render(view,text,true);
            CxMessages.Children.Add(QuestionBubble(view,text));
        }
        else
        {
            CxMessages.Children.Add(AssistantHeader(true));
            CxMessages.Children.Add(view);
            CxRender(view,text);
        }
        CxWelcome.Visibility=Visibility.Collapsed;
        return view;
    }
    void CxRender(RichTextBox view,string text)
    {
        string folder=cxDir;
        new Format(folder,raw=>Open(raw,folder)).Render(view,text);
    }
    void CxModelMenu(object sender,RoutedEventArgs e)
    {
        var menu=new ContextMenu{PlacementTarget=CxModel};
        foreach(var model in cxModels.Prepend(""))
        {
            var item=new MenuItem{Header=model==""?L("跟随服务器","Server default"):model,IsChecked=cxModel==model};
            item.Click+=(_,_)=>{cxModel=model;CxPaint();};
            menu.Items.Add(item);
        }
        menu.IsOpen=true;
    }
    void CxFolder(object sender,RoutedEventArgs e)
    {
        if(CxBusy || cxId!="")return;
        var path=new TextBox{Text=cxDir,Padding=new Thickness(8),Margin=new Thickness(12)};
        var dlg=new Window{Title=L("11 上的工作目录","Working directory on 11"),Owner=this,Width=470,
            SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Surface};
        var ok=ActionButton(L("确定","OK"),()=>{if(path.Text.StartsWith('/') && !path.Text.Any(char.IsControl))dlg.DialogResult=true;},true);
        ok.IsDefault=true;ok.HorizontalAlignment=HorizontalAlignment.Right;
        dlg.Content=new StackPanel{Margin=new Thickness(8),Children={path,ok}};
        if(dlg.ShowDialog()==true){cxDir=path.Text;CxPaint();}
    }
}
