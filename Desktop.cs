using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Eleven;
internal record Meter(string Text,long Used,long Limit);
internal static partial class Remote
{
    internal static Task<Meter> Measure(Chat chat,bool usage,CancellationToken token=default)=>
        Request<Meter>(new{action="meter",usage,session=chat.Id,resume=chat.Resume,folder=chat.Folder,prefs=chat.Prefs,mode=chat.Prefs.Planning?"plan":chat.Prefs.Mode},token,46);
}
internal sealed class DesktopOptions
{
    public bool Dark {get;set;}
    public double Zoom {get;set;}=1;
    public bool Notifications {get;set;}=true;
}
public partial class MainWindow
{
    static Brush Resource(string key)=>(Brush)Application.Current.FindResource(key);
    static Brush Primary=>Resource("Primary");
    static Brush Soft=>Resource("Soft");
    static Brush Surface=>Resource("Surface");
    static Brush MutedBrush=>Resource("Muted");
    static Brush SelectedBrush=>Resource("Selected");
    static Brush InkBrush=>Resource("Ink");
    static string OptionsPath=>Path.Combine(Links.DataDir,"desktop.json");
    internal DesktopOptions options=new();
    readonly DispatcherTimer meterTimer=new(){Interval=TimeSpan.FromMinutes(4)};
    readonly CancellationTokenSource desktopLife=new();
    CancellationTokenSource? measureContext;
    readonly Dictionary<Guid,Meter> contexts=[];
    string usageText="—",usageTip="点击查看 11 的用量",ctxError="";
    bool checkingUsage;
    DateTime lastUsage;
    bool closing;
    void StartDesktop()
    {
        try{if(File.Exists(OptionsPath))options=JsonSerializer.Deserialize<DesktopOptions>(File.ReadAllText(OptionsPath))??new();}
        catch{Notice.Text="已使用默认外观。";}
        ApplyTheme();
        PreviewMouseWheel+=(_,e)=>{if(Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;Zoom(e.Delta>0?.1:-.1);}};
        _=ReloadSessions();RefreshUsage();ScheduleContext();
        meterTimer.Tick+=(_,_)=>{if(IsActive){RefreshUsage();ScheduleContext();}};
        meterTimer.Start();
        Activated+=(_,_)=>{if(DateTime.UtcNow-lastUsage>meterTimer.Interval)RefreshUsage();};
    }
    void StopDesktop()
    {
        closing=true;desktopLife.Cancel();meterTimer.Stop();findHistory?.Cancel();measureContext?.Cancel();CancelMention();
        foreach(var pop in toasts.ToArray())pop.Close();
    }
    void SaveOptions()
    {
        if(!IsLoaded)return;
        try{Directory.CreateDirectory(Links.DataDir);File.WriteAllText(OptionsPath,JsonSerializer.Serialize(options));}
        catch(Exception e){Notice.Text="偏好未保存 · "+e.Message;}
    }
    internal void ApplyTheme()
    {
        var palette=new (string key,string day,string night)[]{
            ("CanvasBrush","#FCFCFA","#191E22"),("RailBrush","#F1F3EF","#14191D"),("Surface","#FFFFFF","#242B31"),
            ("Ink","#252B29","#E8EEEC"),("Muted","#69736E","#AFBCBB"),("Teal","#146955","#7CDAC1"),
            ("Soft","#E8EFEB","#2B383C"),("Edge","#D6E0DA","#39464B"),("Selected","#DDEEE6","#324C48")
        };
        foreach(var (key,day,night) in palette)Application.Current.Resources[key]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(options.Dark?night:day));
        ApplyZoom();Refresh();ShowHistory();ShowAttachments();
    }
    void ApplyZoom()
    {
        options.Zoom=Math.Clamp(options.Zoom,.8,1.5);
        Frame.LayoutTransform=new ScaleTransform(options.Zoom,options.Zoom);
        MinWidth=Math.Min(840*options.Zoom,SystemParameters.WorkArea.Width);
        MinHeight=Math.Min(590*options.Zoom,SystemParameters.WorkArea.Height);
    }
    internal void Zoom(double delta)
    {
        options.Zoom=delta==0?1:Math.Round(options.Zoom+delta,1);
        ApplyZoom();SaveOptions();
    }
    void Preferences(object sender,RoutedEventArgs e)
    {
        if(inPanel||toolOpen)return;
        var box=new StackPanel{MaxWidth=460,VerticalAlignment=VerticalAlignment.Center};
        var theme=ActionButton("",()=>{});
        var alerts=ActionButton("",()=>{});
        var scale=new TextBlock{VerticalAlignment=VerticalAlignment.Center,Width=60,TextAlignment=TextAlignment.Center};
        void Paint()
        {
            theme.Content=options.Dark?"外观   ·   深色     切换至浅色":"外观   ·   浅色     切换至深色";
            alerts.Content=options.Notifications?"桌面通知   ·   已开启":"桌面通知   ·   已关闭";
            scale.Text=options.Zoom.ToString("P0");
            theme.Background=alerts.Background=Soft;
        }
        theme.Click+=(_,_)=>{options.Dark=!options.Dark;ApplyTheme();Paint();SaveOptions();};
        alerts.Click+=(_,_)=>{options.Notifications=!options.Notifications;Paint();SaveOptions();};
        box.Children.Add(theme);box.Children.Add(alerts);
        var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,16,0,16)};
        row.Children.Add(ActionButton("−",()=>{Zoom(-.1);Paint();}));row.Children.Add(scale);
        row.Children.Add(ActionButton("＋",()=>{Zoom(.1);Paint();}));row.Children.Add(ActionButton("恢复默认",()=>{Zoom(0);Paint();}));
        box.Children.Add(row);
        box.Children.Add(new TextBlock{Text="Ctrl + 滚轮缩放，Ctrl + 0 重置。\n后台任务完成、失败或等待审批时，会在桌面右下角提示。",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(10),Foreground=MutedBrush});
        box.Children.Add(ActionButton("发送测试通知",()=>Notify(current,"桌面通知已就绪",true)));
        Paint();ShowTool("外观与通知",box);
    }
    readonly List<Window> toasts=[];
    internal Window Toast(Chat chat,string summary)
    {
        var pop=new Window{Width=326,Height=102,WindowStyle=WindowStyle.None,ShowActivated=false,ShowInTaskbar=false,Topmost=true,
            ResizeMode=ResizeMode.NoResize,Background=Surface,Foreground=InkBrush,FontFamily=FontFamily,WindowStartupLocation=WindowStartupLocation.Manual};
        var box=new StackPanel{Margin=new Thickness(11,4,11,4),Width=274};
        box.Children.Add(new TextBlock{Text="Eleven  ·  "+summary,TextTrimming=TextTrimming.CharacterEllipsis,FontWeight=FontWeights.SemiBold,Foreground=Resource("Teal"),FontSize=14});
        box.Children.Add(new TextBlock{Text=chat.Title,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,6,0,0),Foreground=InkBrush});
        var btn=new Button{Content=box,Background=Surface,BorderBrush=Resource("Edge")};
        btn.Click+=(_,_)=>{
            pop.Close();
            if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
            Activate();
            if(!inPanel&&!toolOpen&&!loadingSession && chats.Contains(chat))SelectChat(chat);
        };
        pop.Content=btn;return pop;
    }
    void Notify(Chat chat,string summary,bool test=false)
    {
        if(closing||!IsLoaded||(!options.Notifications&&!test))return;
        try
        {
            var pop=Toast(chat,summary);
            if(toasts.Count>=4)toasts[0].Close();
            var area=SystemParameters.WorkArea;
            pop.Left=Opacity==0?-12000:area.Right-pop.Width-16;
            pop.Top=area.Bottom-16-pop.Height;
            foreach(var item in toasts)item.Top-=110;
            var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(7)};
            timer.Tick+=(_,_)=>pop.Close();pop.Closed+=(_,_)=>{timer.Stop();toasts.Remove(pop);};
            toasts.Add(pop);pop.Show();timer.Start();
        }
        catch{Notice.Text=summary;}
    }
    void MoreMenu(object sender,RoutedEventArgs e)
    {
        if(toolOpen||inPanel)return;
        var menu=new ContextMenu{PlacementTarget=(Button)sender,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
        foreach(var (label,key) in new[]{("重命名","rename"),("切换工作目录","cd"),("附加目录","add-dir"),("导出对话","export"),("查看文件变更","diff"),("会话设置","settings"),("外观与通知","appearance")})
        {
            var item=new MenuItem{Header=label,IsEnabled=active==null&&!loadingSession&&current.Messages.LastOrDefault()?.Job==null};
            item.Click+=(_,_)=>{if(key=="appearance")Preferences(sender,e);else if(key=="settings")OpenSettings("config");else DesktopCommand(key,"");};
            menu.Items.Add(item);
        }
        menu.IsOpen=true;
    }
    void OnSelection()
    {
        ctxError="";
        if(!IsLoaded)return;
        ScheduleContext();
    }
    internal static string UsageValue(string text)
    {
        var m=Regex.Match(text,@"Current session[^\r\n]*?(\d+(?:\.\d+)?)%\s*used",RegexOptions.IgnoreCase);
        return m.Success?m.Groups[1].Value+"%":"—";
    }
    async void RefreshUsage()
    {
        if(checkingUsage||closing)return;
        checkingUsage=true;
        try
        {
            var data=await Remote.Measure(new Chat(),true,desktopLife.Token);
            usageText=UsageValue(data.Text);lastUsage=DateTime.UtcNow;
            usageTip=data.Text+"\n更新于 "+DateTime.Now.ToString("HH:mm:ss");
        }
        catch(Exception e){usageTip="刷新失败 · "+e.Message;usageText="—";}
        finally{checkingUsage=false;RefreshFooter();}
    }
    async void ScheduleContext()
    {
        measureContext?.Cancel();
        if(!IsLoaded||closing||active!=null||current.Messages.LastOrDefault()?.Job!=null||!current.Folder.StartsWith('/'))return;
        var owner=current;
        using var cancel=measureContext=CancellationTokenSource.CreateLinkedTokenSource(desktopLife.Token);
        try
        {
            await Task.Delay(650,cancel.Token);
            var result=await Remote.Measure(owner,false,cancel.Token);
            if(cancel.IsCancellationRequested)return;
            contexts[owner.Id]=result;ctxError="";
        }
        catch(Exception ex){if(!cancel.IsCancellationRequested)ctxError=ex.Message;}
        finally{if(measureContext==cancel){measureContext=null;RefreshFooter();}}
    }
    void AfterTurn(Chat chat,Turn turn)
    {
        if(turn.ContextReport is JsonElement report && report.TryGetProperty("raw_max_tokens",out _) && report.TryGetProperty("total_tokens",out _))
            contexts[chat.Id]=new(turn.Model??"",report.GetProperty("total_tokens").GetInt64(),report.GetProperty("raw_max_tokens").GetInt64());
        else if(turn.Limit>0)contexts[chat.Id]=new("临时估算",turn.Used,turn.Limit);
        RefreshFooter();ScheduleContext();
        if(IsLoaded && (turn.Panel is "usage" or "cost" or "stats" || DateTime.UtcNow-lastUsage>TimeSpan.FromSeconds(60)))RefreshUsage();
    }
    void RefreshFooter()
    {
        bool enabled=active==null && !loadingSession && current.Messages.LastOrDefault()?.Job==null;
        ContextChip.IsEnabled=UsageChip.IsEnabled=PlanChip.IsEnabled=DiffChip.IsEnabled=enabled;
        var data=contexts.GetValueOrDefault(current.Id);
        if(active!=null && current.Messages.LastOrDefault() is {Used:>0} live && (live.Limit>0 || data?.Limit>0))
            data=new("正在生成 · 估算",live.Used,live.Limit>0?live.Limit:data!.Limit);
        string context=data is {Limit:>0}?((double)data.Used/data.Limit).ToString("P1"):"—";
        ContextChip.Content="Context "+context;
        ContextChip.ToolTip=ctxError!=""?"刷新失败 · "+ctxError:data==null?"上下文详情":$"{data.Text}  {data.Used:N0} / {data.Limit:N0} tokens";
        UsageChip.Content="Usage "+usageText;UsageChip.ToolTip=usageTip;
        PlanChip.Content=Prefs.Planning?"✓ 计划中":"计划";
        PlanChip.Background=Prefs.Planning?SelectedBrush:Brushes.Transparent;
        PlanHint.Visibility=Prefs.Planning?Visibility.Visible:Visibility.Collapsed;
    }
    void MeterClick(object s,RoutedEventArgs e){RefreshUsage();ScheduleContext();}
    void FooterClick(object s,RoutedEventArgs e)
    {
        if(active!=null||loadingSession||toolOpen||inPanel)return;
        var cmd=(string)((Button)s).Tag;
        if(cmd=="plan"){SetPlanning(!Prefs.Planning);return;}
        if(cmd=="diff"){ShowChanges("");return;}
        if(cmd=="context")
        {
            var t=new Turn{Question="/context",Job=Guid.NewGuid()};
            current.Messages.Add(t);RunTurn(t,[],false);return;
        }
        BeginInteraction("/"+cmd);
    }
    internal void SetPlanning(bool enabled)
    {
        Prefs.Planning=enabled;
        if(current.Messages.Count>0){Remember(current);Save();}
        Notice.Text=enabled?"请描述任务或补充对计划的意见。":"已退出计划模式。";
        RefreshFooter();ScheduleContext();Prompt.Focus();
    }
    void SendPlan(string text)
    {
        if(active!=null||text=="")return;
        var plan=new Turn{Question=text,Plan=true,Job=Guid.NewGuid()};
        var files=attachments.ToArray();attachments.Clear();ShowAttachments();
        current.Messages.Add(plan);Prompt.Clear();RunTurn(plan,files,false);
    }
    void PlanActions(Panel bar,Turn t)
    {
        bar.Children.Add(new TextBlock{Text=t.Executed?"已批准":"只读计划",Margin=new Thickness(9,0,5,0),VerticalAlignment=VerticalAlignment.Center,Foreground=Resource("Teal")});
        if(active!=null||t.Executed||t.Answer==""||t.Error!=null||t.Job!=null||current.Messages.LastOrDefault()?.Job!=null)return;
        bar.Children.Add(ActionButton("补充意见",()=>{SetPlanning(true);Prompt.Text="请调整上面的计划，";Prompt.CaretIndex=Prompt.Text.Length;Prompt.Focus();}));
        bar.Children.Add(ActionButton("批准并执行",()=>{
            if(active!=null||loadingSession||t.Executed)return;
            if(t.Folder!=null&&t.Folder!=current.Folder){Notice.Text="请先切回计划生成时的目录。";return;}
            string permission=mode=="review"?"每次写入仍会单独请求审批。":"当前是"+ModeLabel(mode)+"模式，无法写入。如需修改文件，请先切换到逐次审批。";
            if(MessageBox.Show(this,"按此计划在 "+current.Folder+" 执行？"+permission,"批准计划",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            ExecutePlan(t);
        },true));
    }
    internal void ExecutePlan(Turn t)
    {
        if(!current.Messages.Contains(t)||!t.Plan||t.Executed||t.Error!=null||t.Answer==""||active!=null)return;
        t.Executed=true;Prefs.Planning=false;
        var next=new Turn{Job=Guid.NewGuid(),Question="执行已批准的计划。",ApprovedPlan=t.Answer};
        current.Messages.Add(next);RunTurn(next,[],false);
    }
    string? helpFill;
    void StartHelp()
    {
        helpFill=null;HelpSearchPanel.Visibility=Visibility.Visible;HelpSearch.Text="";
        HelpSearch.ToolTip="搜索命令后点击或按 Enter 填入对话";
    }
    void CloseHelp()
    {
        HelpSearchPanel.Visibility=Visibility.Collapsed;
        if(helpFill!=null){Prompt.Text=helpFill+" ";Prompt.CaretIndex=Prompt.Text.Length;helpFill=null;}
    }
    void FilterHelp(object sender,TextChangedEventArgs e)
    {
        HelpHint.Visibility=HelpSearch.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        var q=HelpSearch.Text.Trim().TrimStart('/');
        var found=commands.Where(c=>c.Display.Contains(q,StringComparison.OrdinalIgnoreCase)).OrderByDescending(c=>c.Name.StartsWith(q,StringComparison.OrdinalIgnoreCase)).Take(40).ToArray();
        HelpMatches.ItemsSource=found;HelpMatches.SelectedIndex=found.Length>0?0:-1;
        HelpMatches.Visibility=HelpSearch.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
    }
    void UseHelpClick(object s,MouseButtonEventArgs e)
    {
        if(e.OriginalSource is DependencyObject obj && ItemsControl.ContainerFromElement(HelpMatches,obj) is ListBoxItem row && row.Content is CommandEntry entry)FillHelp(entry);
    }
    void FillHelp(CommandEntry entry)
    {
        helpFill=entry.Label;CloseInteraction(this,new RoutedEventArgs());
    }
    bool ToolKey(KeyEventArgs e)
    {
        if(Keyboard.Modifiers==ModifierKeys.Control && e.Key is Key.Add or Key.OemPlus or Key.Subtract or Key.OemMinus or Key.D0)
        {Zoom(e.Key==Key.D0?0:e.Key is Key.Add or Key.OemPlus?.1:-.1);return e.Handled=true;}
        if(toolOpen){if(e.Key==Key.Escape){ExitTool();e.Handled=true;}return true;}
        if(inPanel && HelpSearchPanel.Visibility==Visibility.Visible)
        {
            if(Keyboard.Modifiers==ModifierKeys.Control&&e.Key==Key.F){HelpSearch.Focus();return e.Handled=true;}
            if(HelpSearch.IsKeyboardFocusWithin||HelpMatches.IsKeyboardFocusWithin)
            {
                if(e.Key==Key.Escape){CloseInteraction(this,new RoutedEventArgs());e.Handled=true;}
                if(e.Key==Key.Enter&&HelpMatches.SelectedItem is CommandEntry entry){FillHelp(entry);e.Handled=true;}
                if(e.Key is Key.Down or Key.Up && HelpMatches.Items.Count>0)
                {
                    HelpMatches.SelectedIndex=Math.Clamp(HelpMatches.SelectedIndex+(e.Key==Key.Down?1:-1),0,HelpMatches.Items.Count-1);
                    HelpMatches.ScrollIntoView(HelpMatches.SelectedItem);e.Handled=true;
                }
                return true;
            }
        }
        return false;
    }
}
