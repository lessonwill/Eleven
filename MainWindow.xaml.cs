using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Eleven;

public partial class MainWindow : Window
{
    static string LogFile=>Path.Combine(Links.DataDir,"history.json");
    List<Chat> chats=[];
    Chat current=new();

    Func<string> connectionCaption=()=>L("正在连接","Connecting");
    void SetConnection(Func<string> caption)
    {
        connectionCaption=caption;
        Connection.Text=caption();
    }
    int checkNumber;
    bool saving=true;

    public MainWindow()
    {
        InitializeComponent();
        PreviewTextInput+=InteractionText;
        DataObject.AddPastingHandler(Prompt,ConvertPaste);
        StateChanged+=(_,_)=>{
            bool max=WindowState==WindowState.Maximized;
            Frame.Margin=new Thickness(max?8:0);
            MaxButton.Content=max?"\uE923":"\uE922";
        };
        Closing+=(_,e)=>{
            if(updateHandoff && !updateCommitted){e.Cancel=true;return;}
            catalogCancel?.Cancel();
            if(Interaction.Visibility==Visibility.Visible)active?.Cancel();
            StopCodex();
            StopWeb();
            StopDesktop();
            if(!updateCommitted && !needsProfile)Save();
        };
        PreviewMouseDown+=(_,e)=>{
            if(codeMode && !Suggestions.IsMouseOver && !Prompt.IsMouseOver)HideSettings();
        };
        Loaded+=(_,_)=>{if(!webTest)StartCode();};
    }
    async void StartCode()
    {
        if(needsProfile && !await PrepareCode())return;
        if(closing)return;
        try
        {
            if(File.Exists(LogFile)) chats=JsonSerializer.Deserialize<List<Chat>>(File.ReadAllText(LogFile))??[];
        }
        catch(Exception ex){saving=false;Notice.Text=L("无法读取历史，已暂停保存。", "Could not read history. Saving is paused. ")+ex.Message;}
        SelectChat(chats.FirstOrDefault(c=>c.Id==resumeAfterUpdate)??new());
        Check();StartDesktop();
    }
    void Save()
    {
        TrySaveHistory();
    }
    bool TrySaveHistory()
    {
        if(needsProfile || !saving || !IsLoaded)return false;
        try
        {
            Directory.CreateDirectory(Links.DataDir);
            string tmp=LogFile+".new";
            File.WriteAllText(tmp,JsonSerializer.Serialize(chats));
            File.Move(tmp,LogFile,true);
            return true;
        }
        catch(Exception ex) {Notice.Text=L("历史未保存。", "History not saved. ")+ex.Message;return false;}
    }
    internal void SelectChat(Chat target)
    {
        if(inPanel||toolOpen)return;
        if((current.Messages.Count>0 || chats.Contains(current)) && (attachments.Count>0 || Prompt.Text!=""))
            drafts[current]=(Prompt.Text,attachments.ToList());
        else drafts.Remove(current);
        bool preserve=current.Messages.Count==0 && target.Messages.Count==0;
        if(running.TryGetValue(current.Id,out var old))old.View=null;
        current=target;unread.Remove(target.Id);
        CancelMention();
        HideSettings();ApplyFocus();RefreshSettings();
        if(IsLoaded)FetchCommands();
        if(!preserve){
            Prompt.Clear();attachments.Clear();
            if(drafts.TryGetValue(current,out var saved)){Prompt.Text=saved.Item1;attachments.AddRange(saved.Item2);}
        }
        ShowAttachments();
        if(saving) Notice.Text="";
        visible=16;
        ShowHistory();
        Refresh();
        if(current.Messages.LastOrDefault()?.IsReport==true)
        {
            if(current.Messages.Count==1)Scroller.ScrollToTop();
            else Dispatcher.InvokeAsync(ScrollToUsage,DispatcherPriority.Loaded);
        }
        else Scroller.ScrollToEnd();
        Prompt.Focus();OnSelection();
    }
    void ScrollToUsage()
    {
        if(current.Messages.LastOrDefault()?.IsReport!=true || Messages.Children.Count<4)return;
        Scroller.UpdateLayout();
        var heading=Messages.Children[Messages.Children.Count-4];
        Scroller.ScrollToVerticalOffset(Math.Max(0,heading.TranslatePoint(new Point(0,0),Messages).Y-10));
    }
    void Refresh()
    {
        bool empty=current.Messages.Count==0,busy=active!=null || loadingSession;
        bool pending=current.Messages.LastOrDefault()?.Job!=null;
        Welcome.Visibility=empty?Visibility.Visible:Visibility.Collapsed;
        Scroller.Visibility=empty?Visibility.Collapsed:Visibility.Visible;
        Heading.Text=current.Title;FolderName.Text=current.Folder;
        FolderButton.IsEnabled=!busy&&!pending;FolderButton.ToolTip=FolderTip();
        Trash.Visibility=!chats.Contains(current)?Visibility.Collapsed:Visibility.Visible;
        Trash.IsEnabled=!busy;RefreshSettings();
        Upload.IsEnabled=!busy&&!pending;
        Send.IsEnabled=!loadingSession&&(active!=null || current.Folder.StartsWith('/'));
        Send.Content=active!=null?"\uE71A":pending?"\uE72C":"\uE74A";
        Send.ToolTip=active!=null?L("停止回复", "Stop reply"):pending?L("重新接入", "Reconnect"):L("发送", "Send");
        RefreshFooter();
        RefreshList();
    }
    async void Check()=>await CheckConnection();
    internal async Task CheckConnection()
    {
        int number=++checkNumber;
        SetConnection(()=>L("正在连接 · 11", "Connecting · 11"));Dot.Fill=Brushes.DarkGoldenrod;
        var tick=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        int elapsed=0;
        tick.Tick+=(_,_)=>{if(number!=checkNumber)return;elapsed++;SetConnection(()=>L($"连接 11 · {elapsed} 秒", $"Connecting · {elapsed}s"));};
        tick.Start();
        try
        {
            string version=await Remote.Check(current.Folder);
            if(number!=checkNumber)return;
            SetConnection(()=>L("已连接 · ", "Connected · ")+version.Split(' ')[0]);Dot.Fill=Brushes.SeaGreen;
            Connection.ToolTip=version;
        }
        catch(Exception ex)
        {
            if(number!=checkNumber)return;
            SetConnection(()=>L("连接失败 · 重试", "Offline · Retry")); Dot.Fill=Brushes.Firebrick;
            string reason=ex is TimeoutException or OperationCanceledException?L("连接 11 超时。", "Connection to 11 timed out."):ex.Message;
            Connection.ToolTip=reason;
            Notice.Text=reason+L(" 请检查公司网络或 VPN，点击左下角刷新重试。", " Check your network or VPN and refresh at the bottom left.");
        }
        finally{tick.Stop();}
    }
    (RichTextBox area, TextBlock status, Format fmt) ShowTurn(Turn t)
    {
        var folder=t.Folder??current.Folder;
        var fmt=new Format(folder,raw=>Open(raw,folder));
        var question=Format.Area();
        fmt.Render(question,t.Question,true);
        var measure=new FormattedText(t.Question,System.Globalization.CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
            new Typeface(question.FontFamily,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal),16,Brushes.Black,VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var bubble=new Border{Background=Soft,CornerRadius=new CornerRadius(16),
            Padding=new Thickness(14,9,14,9),Margin=new Thickness(38,15,0,20),HorizontalAlignment=HorizontalAlignment.Right,Child=question,MaxWidth=Math.Clamp(measure.Width+48,70,630)};
        Messages.Children.Add(bubble);
        foreach(var path in t.Files)
        {
            var file=new Button{Content=L("附件   ", "Attachment   ")+Path.GetFileName(path),HorizontalAlignment=HorizontalAlignment.Right,ToolTip=path,Foreground=(Brush)FindResource("Teal")};
            file.Click+=(_,_)=>Open(path);
            Messages.Children.Add(file);
        }
        var bar=new WrapPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,6)};
        bar.Children.Add(new ContentControl{ContentTemplate=(DataTemplate)FindResource("Mark"),Width=24,Height=24});
        bar.Children.Add(new TextBlock{Text="Claude",FontSize=15,FontWeight=FontWeights.SemiBold,Margin=new Thickness(8,0,12,0),VerticalAlignment=VerticalAlignment.Center});
        var copy=new Button{Content="\uE8C8",Style=(Style)FindResource("Icon"),ToolTip=L("复制回复", "Copy reply"),Width=28,Height=28,FontSize=13};
        copy.Click+=(_,_)=>{try{Clipboard.SetText(t.Answer); copy.Content="\uE73E";}catch(Exception ex){Notice.Text=ex.Message;}};
        bar.Children.Add(copy);
        if(!string.IsNullOrWhiteSpace(t.Model))
            bar.Children.Add(new TextBlock{Text=t.Model,ToolTip=L("11 实际返回的模型 · 输出风格 ", "Model used by 11 · Output style ")+(t.ActualStyle??L("默认", "Default")),FontSize=12,Margin=new Thickness(8,0,0,0),Foreground=(Brush)FindResource("Muted"),VerticalAlignment=VerticalAlignment.Center});
        if(t.Panel!=null && CommandEntry.Panels.Contains(t.Panel))
        {
            var openTerminal=new Button{Content=L("在当前会话操作", "Open in chat"),FontSize=12,Foreground=(Brush)FindResource("Teal"),Padding=new Thickness(8,3,8,3),ToolTip=L("在当前会话操作此面板", "Use this panel in the current chat")};
            openTerminal.Click+=(_,_)=>{if(active==null && !loadingSession && !IsSessionSetting(t.Panel,""))BeginInteraction("/"+t.Panel);};
            bar.Children.Add(openTerminal);
        }
        if(t.Plan)PlanActions(bar,t);
        Messages.Children.Add(bar);
        var answer=Format.Area();
        if(t.IsUsage && t.Panel==null && !string.IsNullOrWhiteSpace(t.Answer))
            Messages.Children.Add(UsagePanel.Build(t));
        else if(t.ContextReport is JsonElement report)
            Messages.Children.Add(TerminalOutput.Context(report,t.Answer));
        else if(!string.IsNullOrEmpty(t.Screen) || t.CommandOutput && t.Answer.Length>0)
            Messages.Children.Add(TerminalOutput.Screen(t.Screen??t.Answer,fmt));
        else { fmt.Render(answer,t.Answer);Messages.Children.Add(answer); }
        var status=new TextBlock{Text=string.Join("\n",t.Decisions.Append(t.Error).Where(x=>!string.IsNullOrEmpty(x))),TextWrapping=TextWrapping.Wrap,FontSize=13,Foreground=t.Error==null?(Brush)FindResource("Muted"):Brushes.Sienna,Margin=new Thickness(0,2,0,8)};
        Messages.Children.Add(status);
        return (answer,status,fmt);
    }
    void Submit(object? sender,RoutedEventArgs e)
    {
        if(toolOpen || inPanel || loadingSession || !current.Folder.StartsWith('/'))return;
        if(active!=null){active.Cancel();Notice.Text=L("正在通知 11 停止任务…", "Asking 11 to stop the task…");return;}
        if(current.Messages.LastOrDefault()?.Job!=null){ResumeJob();return;}
        if(setting!=null||mentionActive){ChoiceKey(Key.Enter);return;}
        string input=Links.ConvertShares(Prompt.Text.Trim());
        if(input.Length==0 && attachments.Count>0)input=L("请分析所附的文件。", "Please analyze the attached files.");
        if(input.Length==0)return;
        if(input=="/"){choiceDismissed=false;UpdateChoices(false);Prompt.Focus();return;}
        var turn=new Turn{Question=input};
        if(TryCommand(input,turn))return;
        if(!Prefs.Planning && mode=="chat" && attachments.Any(a=>a.Mime=="")){Notice.Text=L("读取普通附件需要选择只读工具或逐次审批。", "Choose Read only or Ask before edits to read non-image attachments.");return;}
        var files=attachments.ToArray();
        attachments.Clear();ShowAttachments();
        if(turn.Panel==null){turn.Job=Guid.NewGuid();turn.Plan=current.Prefs.Planning;}
        current.Messages.Add(turn);serverView=false;
        chats.RemoveAll(c=>c.Id==current.Id);chats.Insert(0,current);
        Search.Clear();Prompt.Clear();
        RunTurn(turn,files,false);
    }
    void ResumeJob()
    {
        if(active!=null||loadingSession||current.Messages.LastOrDefault()?.Job==null)return;
        var turn=current.Messages[^1];
        Messages.Children.Clear();
        foreach(var previous in current.Messages.SkipLast(1).TakeLast(visible))ShowTurn(previous);
        RunTurn(turn,[],true);
    }
    void Open(string raw)=>Open(raw,current.Folder);
    async void Open(string raw,string folder)
    {
        try
        {
            Notice.Text="";
            if(Links.Web(raw)!=null){ Links.Browse(raw); return; }
            string path=Links.Resolve(raw,folder)??throw new IOException(L("无法识别路径。", "Unrecognized path."));
            string? share=Links.Map(path);
            if(share!=null)
            {
                Notice.Text=L("正在访问 ", "Opening ")+share;
                int type;
                try { type=await Task.Run(()=>Directory.Exists(share)?1:File.Exists(share)?2:0).WaitAsync(TimeSpan.FromSeconds(7)); }
                catch(TimeoutException) { type=0; }
                Notice.Text="";
                if(type>0){Links.OpenDocument(share,type==1);return;}
            }
            Notice.Text=L("正在检查服务器路径…", "Checking the remote path…");
            bool directory=await Remote.IsFolder(path);
            Notice.Text="";
            if(directory){await BrowseDirectory(path);return;}
            if(MessageBox.Show(this,L("未找到可用的 Windows 共享。通过 SSH 打开只读副本？\n\n", "No Windows share is available. Open a read-only copy over SSH?\n\n")+path+L("\n\n副本保存在本机，不会同步回服务器。", "\n\nThe local copy will not sync back to the server."),"Eleven",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
            Notice.Text=L("正在读取文件…", "Reading file…");
            string copy=await Links.Cache(path);
            Notice.Text=L("已打开本地只读副本。", "Opened a local read-only copy.");
            Links.OpenDocument(copy);
        }
        catch(Exception ex){Notice.Text=L("打开失败。", "Could not open. ")+ex.Message;}
    }
    async Task BrowseDirectory(string start)
    {
        string path=start;
        while(true)
        {
            Notice.Text=L("正在读取 11 上的目录…", "Loading directory from 11…");
            var items=await Remote.List(path);
            Notice.Text="";
            var dialog=new Window{Owner=this,Title=L("11 上的文件", "Files on 11"),Width=560,Height=505,WindowStartupLocation=WindowStartupLocation.CenterOwner,FontFamily=FontFamily,FontSize=14,Background=Background};
            var panel=new DockPanel{Margin=new Thickness(18)};
            var field=new TextBox{Text=path,Padding=new Thickness(8),Margin=new Thickness(0,0,0,10),IsReadOnly=true};
            DockPanel.SetDock(field,Dock.Top);panel.Children.Add(field);
            var bottom=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
            DockPanel.SetDock(bottom,Dock.Bottom);panel.Children.Add(bottom);
            var files=new ListBox{BorderThickness=new Thickness(0),Padding=new Thickness(8),ItemsSource=new[]{"../"}.Concat(items).ToList()};
            panel.Children.Add(files);
            var go=new Button{Content=L("关闭", "Close"),Background=(Brush)FindResource("Teal"),Foreground=Brushes.White,IsDefault=true};
            bottom.Children.Add(go);
            string? next=null;
            files.MouseDoubleClick+=(_,_)=>{if(files.SelectedItem is string name){next=name;dialog.DialogResult=true;}};
            go.Click+=(_,_)=>dialog.DialogResult=false;
            dialog.Content=panel;
            if(dialog.ShowDialog()!=true)return;
            if(next==null)return;
            if(next=="../" && path=="/")continue;
            var entry=Links.Resolve(next,path)??throw new IOException(L("该名称无法映射到 Windows", "This name cannot be mapped to Windows"));
            if(!next.EndsWith('/')){Open(entry);return;}
            path=entry;
        }
    }
    async void ChooseFolder(object s,RoutedEventArgs e)
    {
        FolderButton.IsEnabled=false;
        try{await ChangeFolder(current,"",false);}
        catch(Exception ex){Notice.Text=L("无法打开目录。", "Could not open the directory. ")+ex.Message;}
        finally{Refresh();}
    }
    void ModeMenu(object s,RoutedEventArgs e)=>OpenSettings("permissions");
    void InputKey(object sender,KeyEventArgs e)
    {
        if(Keyboard.Modifiers==ModifierKeys.None && ChoiceKey(e.Key)){e.Handled=true;return;}
        if(e.Key==Key.Enter && Keyboard.Modifiers==ModifierKeys.None){e.Handled=true;if(active==null)Submit(sender,e);}
    }
    void WindowKey(object sender,KeyEventArgs e)
    {
        if(!codeMode || needsProfile)return;
        if(ToolKey(e))return;
        if(Interaction.Visibility==Visibility.Visible){InteractionKey(e);return;}
        if(e.Key==Key.Escape && ChoiceKey(e.Key)){e.Handled=true;return;}
        if(!Search.IsKeyboardFocusWithin && ((e.Key==Key.V && Keyboard.Modifiers==ModifierKeys.Control) || (e.Key==Key.Insert && Keyboard.Modifiers==ModifierKeys.Shift)))PasteAttachment(e);
        if(e.Key==Key.N && Keyboard.Modifiers==ModifierKeys.Control)NewChat(sender,e);
        if(e.Key==Key.Escape)active?.Cancel();
    }
    void NewChat(object sender,RoutedEventArgs e){if(!inPanel&&!toolOpen&&!loadingSession){serverView=false;Search.Clear();if(current.Messages.Count==0){attachments.Clear();Prompt.Clear();}SelectChat(new Chat{Folder=current.Folder.StartsWith('/')?current.Folder:Remote.Home});}}
    void DeleteChat(object sender,RoutedEventArgs e)
    {
        if(toolOpen||inPanel||active!=null)return;
        if(MessageBox.Show(this,L("从本机移除这段对话？11 上的 CLI 会话将保留。", "Remove this chat from this PC? Its CLI history will remain on 11."),"Eleven",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)
        {chats.Remove(current);Save();SelectChat(new());}
    }
    void Reconnect(object sender,RoutedEventArgs e){Notice.Text="";Check();FetchCommands(true);}
    void SearchChanged(object s,TextChangedEventArgs e){SearchHint.Visibility=Search.Text.Length==0?Visibility.Visible:Visibility.Collapsed;SearchHistory();}
    void PromptChanged(object s,TextChangedEventArgs e)
    {
        PromptHint.Visibility=Prompt.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        if(setting!=null)HideSettings();
        QueueMention();
        choiceDismissed=false;
        UpdateChoices(false);
    }
    void Suggest(object s,RoutedEventArgs e){Prompt.Text=(string)((Button)s).Tag;Prompt.CaretIndex=Prompt.Text.Length;Prompt.Focus();}
    void Toggle(object sender,RoutedEventArgs e){bool show=Rail.Width.Value==0;Rail.Width=new GridLength(show?244:0);Side.Visibility=show?Visibility.Visible:Visibility.Collapsed;}
    void Minimize(object sender,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    void Maximize(object sender,RoutedEventArgs e)=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
    void ExitApp(object sender,RoutedEventArgs e)=>Close();
}
