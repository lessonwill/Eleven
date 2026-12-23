using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Eleven;

internal static partial class Remote
{
    internal static Task<Guid[]> FindHistory(string term,CancellationToken token)=>
        Request<Guid[]>(new{action="search",term},token,50);
}
public partial class MainWindow
{
    sealed class RunState
    {
        public CancellationTokenSource Cancel=new();
        public string Progress="正在连接 11…";
        public Review? Review;
        public TaskCompletionSource<bool>? Decision;
        public bool Showing;
        public (RichTextBox area,TextBlock status,Format fmt)? View;
        public string? Last;
    }
    readonly Dictionary<Guid,RunState> running=new();
    CancellationTokenSource? active=>running.GetValueOrDefault(current.Id)?.Cancel;
    readonly HashSet<Guid> unread=[];
    readonly HashSet<Guid> matches=[];
    CancellationTokenSource? findHistory;
    bool searching;
    string historyError="";
    bool inPanel=>Interaction.Visibility==Visibility.Visible;
    static long Now=>DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    void Remember(Chat chat)
    {
        chat.Modified=Now;
        chats.RemoveAll(c=>c.Id==chat.Id);
        chats.Insert(0,chat);
    }
    void RefreshList()
    {
        History.Children.Clear();
        LocalTab.Background=serverView?Brushes.Transparent:Surface;
        RemoteTab.Background=serverView?Surface:Brushes.Transparent;
        SearchHint.Text=serverView?"搜索 11 标题、目录或正文":"搜索标题、目录或正文";
        string q=Search.Text.Trim();
        var remote=(sessions??[]).DistinctBy(x=>x.Id).ToDictionary(s=>s.Id);
        var local=chats.DistinctBy(c=>c.Id).ToDictionary(c=>c.Id);
        var ids=serverView?remote.Keys.AsEnumerable():local.Keys.Union(remote.Keys);
        var hint=searching?"正在搜索 11 正文…":historyError!=""?historyError:indexInfo;
        void Label(string value)=>History.Children.Add(new TextBlock{Text=value,TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(8,4,8,7),Foreground=(Brush)FindResource("Muted")});
        if(hint!="")Label(hint);
        var rows=new List<(Session item,bool pinned,int rank)>();
        foreach(Guid id in ids)
        {
            var c=local.GetValueOrDefault(id);
            var r=remote.GetValueOrDefault(id);
            var title=c?.Prefs.Name??(serverView||r?.Modified>c?.Modified+2?r?.Title:null)??c?.Title??r!.Title;
            var folder=c?.Folder??r!.Folder;
            if(q!="" && !matches.Contains(id) && !(title+"\n"+r?.Title+"\n"+folder+"\n"+id).Contains(q,StringComparison.OrdinalIgnoreCase)
               && c?.Messages.Any(t=>t.Question.Contains(q,StringComparison.OrdinalIgnoreCase)||t.Answer.Contains(q,StringComparison.OrdinalIgnoreCase))!=true)continue;
            long date=Math.Max(c?.Modified??0,r?.Modified??0);
            rows.Add((new(id,folder,title,date),c?.Pinned==true,running.ContainsKey(id)?2:unread.Contains(id)?1:0));
        }
        if(rows.Count==0 && hint=="") Label(q==""?"还没有对话":"没有匹配的对话");
        foreach(var row in rows.OrderByDescending(x=>x.pinned).ThenByDescending(x=>x.rank).ThenByDescending(x=>x.item.Modified))
        {
            var item=row.item;
            var saved=local.GetValueOrDefault(item.Id);
            var run=running.GetValueOrDefault(item.Id);
            string info=run?.Review!=null?"待审批":run!=null?"运行中":saved?.Messages.LastOrDefault()?.Job!=null?"待重连":unread.Contains(item.Id)?"新回复":
                (remote.ContainsKey(item.Id)?"11":"本机")+(item.Modified>0?" · "+DateTimeOffset.FromUnixTimeSeconds(item.Modified).ToLocalTime().ToString("MM/dd HH:mm"):"");
            var stack=new StackPanel{Width=148};
            stack.Children.Add(new TextBlock{Text=item.Title,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=13,FontWeight=FontWeights.Medium});
            stack.Children.Add(new TextBlock{Text=info+"  "+Path.GetFileName(item.Folder.TrimEnd('/')),FontSize=11,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,3,0,0),Foreground=(Brush)FindResource(run!=null||unread.Contains(item.Id)?"Teal":"Muted")});
            var open=new Button{Content=stack,Padding=new Thickness(8,6,1,6),HorizontalContentAlignment=HorizontalAlignment.Left,ToolTip=item.Title+"\n"+item.Folder+"\n"+item.Id,IsEnabled=!loadingSession,Tag=item.Id};
            if(item.Id==current.Id)open.Background=SelectedBrush;
            open.Click+=(_,_)=>{
                if(saved!=null && (!remote.ContainsKey(item.Id)||(!serverView && remote[item.Id].Modified<=saved.Modified+2)||run!=null||saved.Messages.LastOrDefault()?.Job!=null))
                    SelectChat(saved);
                else ReadSession(item);
            };
            var pin=new Button{Content=row.pinned?"★":"☆",FontSize=15,Padding=new Thickness(4),ToolTip=row.pinned?"取消置顶":"置顶",Foreground=(Brush)FindResource(row.pinned?"Teal":"Muted"),IsEnabled=!loadingSession};
            pin.Click+=(_,_)=>TogglePin(item);
            var line=new DockPanel{Margin=new Thickness(0,1,0,1)};
            DockPanel.SetDock(pin,Dock.Right);line.Children.Add(pin);line.Children.Add(open);History.Children.Add(line);
        }
    }
    async void TogglePin(Session item)
    {
        var chat=chats.Find(c=>c.Id==item.Id);
        if(chat==null)
        {
            await ReadSessionCore(item);
            if(current.Id!=item.Id)return;
            chat=current;Remember(chat);
        }
        chat.Pinned=!chat.Pinned;
        if(current.Id==chat.Id)current.Pinned=chat.Pinned;
        Save();RefreshList();
    }
    async void SearchHistory()
    {
        string term=Search.Text.Trim();
        findHistory?.Cancel();
        matches.Clear();searching=false;historyError="";
        RefreshList();
        if(term.Length==0||!IsLoaded)return;
        using var source=findHistory=new();
        try
        {
            await Task.Delay(550,source.Token);
            searching=true;RefreshList();
            var result=await Remote.FindHistory(term,source.Token);
            if(!source.IsCancellationRequested)matches.UnionWith(result);
        }
        catch(Exception ex){if(!source.IsCancellationRequested)historyError="11 正文搜索失败 · "+ex.Message;}
        finally{if(source==findHistory){findHistory=null;searching=false;RefreshList();}}
    }
    async Task ReloadSessions()
    {
        int version=++listVersion;
        indexInfo="正在读取 11 上的会话…";RefreshList();
        try
        {
            var result=await Remote.Sessions();
            if(version!=listVersion)return;
            sessions=result;indexInfo="";
        }
        catch(Exception ex){if(version==listVersion)indexInfo="读取失败。请点刷新重试。\n"+ex.Message;}
        RefreshList();
    }
    async void ReadSession(Session item)=>await ReadSessionCore(item);
    async Task ReadSessionCore(Session item)
    {
        if(loadingSession||inPanel)return;
        var saved=chats.Find(c=>c.Id==item.Id);
        if(saved!=null && (running.ContainsKey(item.Id)||saved.Messages.LastOrDefault()?.Job!=null))
        { SelectChat(saved);return; }
        loadingSession=true;Refresh();Notice.Text="正在读取 11 上的会话…";
        try
        {
            var chat=await Remote.History(item.Id);
            if(saved!=null)
            {
                chat.Prefs=saved.Prefs;chat.Pinned=saved.Pinned;
                chat.WorkingFolder=saved.WorkingFolder;
                if(saved.WorkingFolder!=null)chat.Folder=saved.WorkingFolder;
            }
            chat.Modified=item.Modified;
            chat.Caption=chat.Prefs.Name??item.Title;
            SelectChat(chat);
            if(!chat.Folder.StartsWith('/'))Notice.Text="该会话缺少有效工作目录，只能查看。";
        }
        catch(Exception ex){Notice.Text="无法读取会话。"+ex.Message;}
        finally{loadingSession=false;Refresh();}
    }
    void BindRun(Chat chat,RunState run,(RichTextBox area,TextBlock status,Format fmt) view)
    {
        run.View=view;run.Last=null;view.status.Text=run.Progress;
        if(run.Review!=null)
        {
            var btn=new Button{Content="查看待审批的文件修改",HorizontalAlignment=HorizontalAlignment.Left,Background=SelectedBrush};
            btn.Click+=(_,_)=>ShowReview(chat,run);
            Messages.Children.Add(btn);
        }
    }
    async Task<bool> WaitForReview(Chat chat,RunState run,Review review)
    {
        var decision=run.Decision=new(TaskCreationOptions.RunContinuationsAsynchronously);
        run.Review=review;RefreshList();
        if(current==chat&&!inPanel&&IsLoaded&&IsActive)ShowReview(chat,run);
        else
        {
            if(current==chat)ShowHistory();
            Notify(chat,"等待审批 · "+Path.GetFileName(review.Path));
        }
        try{return await decision.Task.WaitAsync(TimeSpan.FromMinutes(15),run.Cancel.Token);}
        catch(TimeoutException){return false;}
        finally{run.Review=null;run.Decision=null;RefreshList();if(chat==current)ShowHistory();}
    }
    void ShowReview(Chat chat,RunState run)
    {
        if(chat!=current||run.Showing||run.Review==null||run.Decision==null)return;
        run.Showing=true;
        try{run.Decision.TrySetResult(Approve(run.Review));}
        finally{run.Showing=false;}
    }
    async void RunTurn(Turn turn,Attachment[] files,bool recover)
    {
        var chat=current;
        if(running.ContainsKey(chat.Id))return;
        var run=new RunState();
        measureContext?.Cancel();
        running.Add(chat.Id,run);
        var token=run.Cancel.Token;
        turn.Folder??=chat.Folder;
        run.Progress=turn.IsReport?"正在读取 11 的面板…":files.Length>0?"正在上传附件…":"正在连接 11…";
        Remember(chat);Refresh();
        if(saving)Notice.Text="";
        BindRun(chat,run,ShowTurn(turn));Scroller.ScrollToEnd();Save();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(115)};
        timer.Tick+=(_,_)=>{
            if(chat!=current||run.View is not {} v||turn.Answer==run.Last)return;
            bool follow=Scroller.ScrollableHeight-Scroller.VerticalOffset<90;
            run.Last=turn.Answer;RefreshFooter();
            v.fmt.Render(v.area,turn.Answer,true);
            if(follow)Scroller.ScrollToEnd();
        };
        timer.Start();
        try
        {
            if(turn.Panel!=null&&!recover)await Interact(turn,token);
            else await Remote.Ask(chat,turn,turn.Plan?"plan":chat.Prefs.Mode,s=>{
                run.Progress=s;
                if(chat!=current)return;
                if(run.View is {} view)view.status.Text=s;
                if(s.Contains("连接断开")){Dot.Fill=Brushes.DarkGoldenrod;Connection.Text="正在重连";}
                if(s.Contains("已重连")){Dot.Fill=Brushes.SeaGreen;Connection.Text="已连接 · 11";}
            },token,files,checkpoint:Save,recover:recover,asyncReview:r=>WaitForReview(chat,run,r));
            if(current==chat){checkNumber++;Dot.Fill=Brushes.SeaGreen;Connection.Text="已连接 · 11";}
        }
        catch(OperationCanceledException){turn.Error=token.IsCancellationRequested?"已请求停止。":"11 响应超时，请重新查询。";}
        catch(TimeoutException){turn.Error="11 响应超时，请重新查询。";}
        catch(Exception ex){turn.Error="请求失败。"+ex.Message;}
        finally
        {
            timer.Stop();running.Remove(chat.Id);run.Cancel.Dispose();
            chat.Modified=Now;
            if(chat!=current)unread.Add(chat.Id);
            if(turn.Panel==null && !token.IsCancellationRequested && (chat!=current||!IsActive||WindowState==WindowState.Minimized))
                Notify(chat,turn.Error!=null?"任务失败":turn.Plan?"计划待确认":"回复已完成");
            Save();
            if(current==chat)
            {
                bool follow=Scroller.ScrollableHeight-Scroller.VerticalOffset<100;
                Notice.Text="";
                ShowHistory();Refresh();
                if(!Search.IsKeyboardFocusWithin)Prompt.Focus();
                if(follow && turn.IsReport)ScrollToUsage();
                else if(follow)Scroller.ScrollToEnd();
                AfterTurn(chat,turn);
            }
            else RefreshList();
        }
    }
}
