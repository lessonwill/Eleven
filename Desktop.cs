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
    public string Language {get;set;}=SystemLanguage;
    internal static string FilePath=>Path.Combine(Links.DataDir,"desktop.json");
    internal static DesktopOptions Load()
    {
        if(!File.Exists(FilePath))return new();
        var saved=JsonSerializer.Deserialize<DesktopOptions>(File.ReadAllText(FilePath))??new();
        saved.Language=Normalize(saved.Language);
        return saved;
    }
    internal const double InitialSidebar=268;
    public double ClaudeSidebar {get;set;}=InitialSidebar;
    public double CodexSidebar {get;set;}=InitialSidebar;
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
    static string OptionsPath=>DesktopOptions.FilePath;
    internal DesktopOptions options=new();
    readonly DispatcherTimer meterTimer=new(){Interval=TimeSpan.FromMinutes(4)};
    readonly CancellationTokenSource desktopLife=new();
    CancellationTokenSource? measureContext;
    readonly Dictionary<Guid,Meter> contexts=[];
    string usageText="—",ctxError="";
    Func<string> usageTip=()=>L("点击查看 11 的用量", "Click to view usage on 11");
    bool checkingUsage;
    DateTime lastUsage;
    bool closing;
    void StartDesktop()
    {
        ApplyTheme();
        PreviewMouseWheel+=(_,e)=>{if(!webMode && Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;Zoom(e.Delta>0?.1:-.1);}};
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
        catch(Exception e){Notice.Text=L("偏好未保存 · ", "Preferences not saved · ")+e.Message;}
    }
    internal void ApplyTheme()
    {
        var palette=new (string key,string day,string night)[]{
            ("CanvasBrush","#FFFFFF","#202124"),
            ("RailBrush","#F6F7F9","#191A1D"),
            ("Surface","#FFFFFF","#2F3035"),
            ("Ink","#1E2229","#F3F4F6"),
            ("Muted","#606975","#B2B6C1"),
            ("Teal","#126957","#78D7BD"),
            ("Soft","#EFF1F5","#323339"),
            ("Edge","#DDE1E8","#41434B"),
            ("Selected","#DFEEE9","#314B45"),
            ("UserBubble","#E7EEFC","#343F56"),
            ("UserLabel","#35558B","#B2CAFF"),
            ("MessageLink","#2357AB","#ADC8FF")
        };
        foreach(var (key,day,night) in palette)Application.Current.Resources[key]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(options.Dark?night:day));
        ApplyZoom();Refresh();ShowHistory();ShowAttachments();CxShowHistory();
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
    void SwitchLanguage(string choice)
    {
        options.Language=Normalize(choice);
        ApplyLanguage(options.Language);
        SaveOptions();
        // Rebuild only the presentation. Keep the composer, history objects and SSH jobs intact.
        Connection.Text=connectionCaption();
        HideSettings();
        Refresh();
        ShowHistory();
        ShowAttachments();
        if(toolOpen)ModelButton.IsEnabled=Trash.IsEnabled=false;
    }

    void Preferences(object sender,RoutedEventArgs e)
    {
        if(inPanel||toolOpen)return;
        var box=new StackPanel{MaxWidth=460,VerticalAlignment=VerticalAlignment.Center};
        var language=new TextBlock{Margin=new Thickness(5,0,5,5),FontWeight=FontWeights.SemiBold};
        var choices=new System.Windows.Controls.Primitives.UniformGrid{Columns=3,Margin=new Thickness(0,0,0,14)};
        var theme=ActionButton("",()=>{});
        var alerts=ActionButton("",()=>{});
        var scale=new TextBlock{VerticalAlignment=VerticalAlignment.Center,Width=60,TextAlignment=TextAlignment.Center};
        var reset=ActionButton("",()=>{});
        var hint=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(10)};
        var test=ActionButton("",()=>Notify(current,L("桌面通知已就绪","Desktop notifications are ready"),true));
        var updates=CreateUpdateSettings();
        var proxy=ActionButton("",()=>{});
        var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,12,0,4)};
        foreach(string id in new[]{SystemLanguage,SimplifiedChinese,English})
        {
            var button=ActionButton("",()=>{SwitchLanguage(id);Paint();});
            button.Tag=id;
            button.Padding=new Thickness(4,8,4,8);
            choices.Children.Add(button);
        }
        void Paint()
        {
            ToolHeading.Text=L("桌面设置","Desktop settings");
            language.Text=L("界面语言","Interface language");
            foreach(Button button in choices.Children)
            {
                var id=(string)button.Tag;
                bool selected=id==options.Language;
                var name=id switch{SimplifiedChinese=>"简体中文",English=>"English",_=>L("跟随系统","Follow system")};
                button.Content=(selected?"✓  ":"")+name;
                button.Background=selected?SelectedBrush:Soft;
                button.Foreground=selected?Resource("Teal"):InkBrush;
                button.FontWeight=selected?FontWeights.SemiBold:FontWeights.Normal;
                button.ToolTip=id==SystemLanguage?L("使用 Windows 显示语言","Follow the Windows display language"):name;
            }
            theme.Content=options.Dark?L("外观   ·   深色     切换至浅色","Dark theme   ·   Switch to light"):L("外观   ·   浅色     切换至深色","Light theme   ·   Switch to dark");
            alerts.Content=options.Notifications?L("桌面通知   ·   已开启","Desktop notifications   ·   On"):L("桌面通知   ·   已关闭","Desktop notifications   ·   Off");
            reset.Content=L("恢复默认","Reset zoom");
            scale.Text=options.Zoom.ToString("P0");
            hint.Text=L("Ctrl + 滚轮缩放，Ctrl + 0 重置。\n后台任务完成、失败或等待审批时，会在桌面右下角提示。",
                "Ctrl + mouse wheel to zoom. Ctrl + 0 to reset.\nReceive a notification when a background task finishes, fails or needs approval.");
            hint.Foreground=MutedBrush;
            test.Content=L("发送测试通知","Send test notification");
            proxy.Content=ProxyCaption;
            proxy.Background=Soft;
            PaintUpdates();
            foreach(Button b in row.Children.OfType<Button>().Append(theme).Append(alerts).Append(test))b.Background=Soft;
        }
        proxy.Click+=(s,args)=>{EditProxy(s,args);Paint();};
        theme.Click+=(_,_)=>{options.Dark=!options.Dark;ApplyTheme();Paint();SaveOptions();};
        alerts.Click+=(_,_)=>{options.Notifications=!options.Notifications;Paint();SaveOptions();};
        reset.Click+=(_,_)=>{Zoom(0);Paint();};
        row.Children.Add(ActionButton("−",()=>{Zoom(-.1);Paint();}));
        row.Children.Add(scale);
        row.Children.Add(ActionButton("＋",()=>{Zoom(.1);Paint();}));
        row.Children.Add(reset);
        foreach(UIElement item in new UIElement[]{language,choices,theme,alerts,row,hint,test,proxy,updates})box.Children.Add(item);
        ShowTool("",new ScrollViewer{Content=box,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},()=>paintUpdateSettings=null);
        Paint();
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
            if(!codeMode)ShowCode();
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
        foreach(var (label,key) in new[]{(L("重命名", "Rename"),"rename"),(L("切换工作目录", "Change working directory"),"cd"),(L("附加目录", "Extra directories"),"add-dir"),(L("导出对话", "Export conversation"),"export"),(L("查看文件变更", "View file changes"),"diff"),(L("会话设置", "Chat settings"),"settings"),(L("桌面设置", "Desktop settings"),"appearance")})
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
            var timestamp=DateTime.Now.ToString("HH:mm:ss");
            usageTip=()=>data.Text+L("\n更新于 ", "\nUpdated at ")+timestamp;
        }
        catch(Exception e){var message=e.Message;usageTip=()=>L("刷新失败 · ", "Refresh failed · ")+message;usageText="—";}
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
        else if(turn.Limit>0)contexts[chat.Id]=new(L("临时估算", "Estimate"),turn.Used,turn.Limit);
        RefreshFooter();ScheduleContext();
        if(IsLoaded && (turn.Panel is "usage" or "cost" or "stats" || DateTime.UtcNow-lastUsage>TimeSpan.FromSeconds(60)))RefreshUsage();
    }
    void RefreshFooter()
    {
        bool enabled=active==null && !loadingSession && current.Messages.LastOrDefault()?.Job==null;
        ContextChip.IsEnabled=UsageChip.IsEnabled=PlanChip.IsEnabled=DiffChip.IsEnabled=enabled;
        var data=contexts.GetValueOrDefault(current.Id);
        if(active!=null && current.Messages.LastOrDefault() is {Used:>0} live && (live.Limit>0 || data?.Limit>0))
            data=new(L("正在生成 · 估算", "Generating · Estimated"),live.Used,live.Limit>0?live.Limit:data!.Limit);
        string context=data is {Limit:>0}?((double)data.Used/data.Limit).ToString("P1"):"—";
        ContextChip.Content=L("上下文 ","Context ")+context;
        ContextChip.ToolTip=ctxError!=""?L("刷新失败 · ", "Refresh failed · ")+ctxError:data==null?L("上下文详情", "Context details"):$"{data.Text}  {data.Used:N0} / {data.Limit:N0} tokens";
        UsageChip.Content=L("用量 ","Usage ")+usageText;UsageChip.ToolTip=usageTip();
        PlanChip.Content=Prefs.Planning?L("✓ 计划中", "✓ Planning"):L("计划", "Plan");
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
        Notice.Text=enabled?L("请描述任务或补充对计划的意见。", "Describe your task or suggest changes to the plan."):L("已退出计划模式。", "Plan mode off.");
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
        bar.Children.Add(new TextBlock{Text=t.Executed?L("已批准", "Approved"):L("只读计划", "Read-only plan"),Margin=new Thickness(9,0,5,0),VerticalAlignment=VerticalAlignment.Center,Foreground=Resource("Teal")});
        if(active!=null||t.Executed||t.Answer==""||t.Error!=null||t.Job!=null||current.Messages.LastOrDefault()?.Job!=null)return;
        bar.Children.Add(ActionButton(L("补充意见", "Suggest changes"),()=>{SetPlanning(true);Prompt.Text=L("请调整上面的计划，", "Please revise the plan above to ");Prompt.CaretIndex=Prompt.Text.Length;Prompt.Focus();}));
        bar.Children.Add(ActionButton(L("批准并执行", "Approve and run"),()=>{
            if(active!=null||loadingSession||t.Executed)return;
            if(t.Folder!=null&&t.Folder!=current.Folder){Notice.Text=L("请先切回计划生成时的目录。", "Switch back to the directory where this plan was created.");return;}
            string permission=mode=="review"?L("每次写入仍会单独请求审批。", "Each write still requires your approval."):L("当前是", "Current mode · ")+ModeLabel(mode)+L("模式，无法写入。如需修改文件，请先切换到逐次审批。", ". To allow changes, switch to Ask before edits.");
            if(MessageBox.Show(this,L("按此计划在 ", "Run this plan in ")+current.Folder+L(" 执行？", "? ")+permission,L("批准计划", "Approve plan"),MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            ExecutePlan(t);
        },true));
    }
    internal void ExecutePlan(Turn t)
    {
        if(!current.Messages.Contains(t)||!t.Plan||t.Executed||t.Error!=null||t.Answer==""||active!=null)return;
        t.Executed=true;Prefs.Planning=false;
        var next=new Turn{Job=Guid.NewGuid(),Question=L("执行已批准的计划。", "Execute the approved plan."),ApprovedPlan=t.Answer};
        current.Messages.Add(next);RunTurn(next,[],false);
    }
    string? helpFill;
    void StartHelp()
    {
        helpFill=null;HelpSearchPanel.Visibility=Visibility.Visible;HelpSearch.Text="";
        HelpSearch.ToolTip=L("搜索命令后点击或按 Enter 填入对话", "Search commands, then click or press Enter to insert");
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
        var found=commands.Where(c=>c.Label.Contains(q,StringComparison.OrdinalIgnoreCase)||c.Matches(q)).OrderByDescending(c=>c.Name.StartsWith(q,StringComparison.OrdinalIgnoreCase)).Take(40).ToArray();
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
