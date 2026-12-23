using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Eleven;

internal sealed record CommandEntry(string Name,string Description,string Hint,bool Terminal)
{
    internal static readonly HashSet<string> Panels=new("stats cost usage status help model config permissions skills agents mcp hooks memory output-style theme effort tasks diff sandbox plugin changelog".Split(' '));
    internal static readonly HashSet<string> Local=new("clear new reset copy resume usage settings stats cost cd add-dir rename name export plan diff".Split(' '));
    internal static readonly HashSet<string> Interactive=new("doctor color focus reload-plugins".Split(' '));
    internal static readonly Dictionary<string,string> Chinese=new()
    {
        ["stats"]="查看使用统计",["cost"]="查看费用与额度",["cd"]="切换会话目录",["add-dir"]="管理附加目录",
        ["name"]="重命名当前会话",["export"]="另存为 Markdown、HTML 或 PDF",["plan"]="只读规划，确认后执行",
        ["usage"]="查看用量与限额，← → 切换设置标签",["context"]="查看当前上下文占用和分类",["help"]="帮助与键盘快捷键",
        ["status"]="查看版本、账号和当前配置",["model"]="查看或选择模型",["clear"]="新建对话，保留原会话",
        ["resume"]="浏览并恢复 11 的历史会话",["compact"]="压缩当前对话上下文",["copy"]="复制最近一条回复",
        ["skills"]="查看可用技能",["permissions"]="查看工具权限规则",["config"]="打开 11 的 Config 标签页",["settings"]="Eleven 当前会话设置",["agents"]="查看智能体",
        ["mcp"]="查看 MCP 服务器",["memory"]="查看记忆设置",["diff"]="查看代码差异",["effort"]="查看推理强度",
        ["tasks"]="查看任务",["hooks"]="查看钩子配置",["theme"]="查看终端主题",["rename"]="重命名当前会话"
    };
    public string Display=>Label+"   "+Summary;
    public string Label=>"/"+Name;
    public string Badge=>Panels.Contains(Name)?"会话":Local.Contains(Name)?"Eleven":NeedsConsole?"交互":"";
    public bool NeedsConsole=>Terminal || Interactive.Contains(Name);
    public string Summary=>(Chinese.GetValueOrDefault(Name)??Description)+(Hint.Length>0?"   "+Hint:"");
    public string Detail=>Label+" "+Hint+"\n"+Description;
    internal static List<CommandEntry> Initial()=>Chinese.Select(p=>new CommandEntry(p.Key,p.Value,"",false)).ToList();
}
internal static partial class Remote
{
    public static Task<Catalog> Commands(string folder,string mode,CancellationToken ct) =>
        Request<Catalog>(new {action="commands",folder,mode},ct,34);
}

public partial class MainWindow
{
    List<CommandEntry> commands=CommandEntry.Initial();
    string? catalogFor;
    CancellationTokenSource? catalogCancel;
    bool catalogReady,loadingCommands,choiceDismissed;
    string? catalogError;
    static readonly string[] favorites=["usage","context","model","status","stats","cost","help","compact","clear","resume","skills","config","permissions","copy"];
    internal void SetCatalog(Catalog catalog)
    {
        models=catalog.Models;styles=catalog.Styles;
        var entries=catalog.Commands;
        foreach(var entry in CommandEntry.Initial().Where(c=>CommandEntry.Local.Contains(c.Name) || c.Name is "config" or "status"))
            if(!entries.Any(x=>x.Name==entry.Name))entries.Add(entry);
        commands=entries;
        catalogReady=true;catalogError=null;loadingCommands=false;
        UpdateChoices(true);
    }
    async void FetchCommands(bool force=false)
    {
        if(!IsLoaded || !current.Folder.StartsWith('/')) return;
        string folder=current.Folder, selectedMode=mode;
        var key=folder+"\n"+selectedMode;
        if(!force && key==catalogFor && (catalogReady||loadingCommands))return;
        catalogCancel?.Cancel();
        using var cancel=new CancellationTokenSource();
        catalogCancel=cancel;
        catalogFor=key;catalogReady=false;loadingCommands=true;catalogError=null;
        commands=CommandEntry.Initial();models=[];styles=[];UpdateChoices(false);
        try
        {
            var list=await Task.Run(()=>Remote.Commands(folder,selectedMode,cancel.Token),cancel.Token);
            if(!cancel.IsCancellationRequested)SetCatalog(list);
        }
        catch(Exception ex)
        {
            if(cancel.IsCancellationRequested)return;
            loadingCommands=false;catalogError=ex.Message;UpdateChoices(false);
        }
        finally{if(catalogCancel==cancel)catalogCancel=null;}
    }
    internal void UpdateChoices(bool preserve)
    {
        if(setting!=null){PopulateSettings();return;}
        if(mentionActive)return;
        var text=Prompt.Text.TrimStart();
        if(choiceDismissed || !Regex.IsMatch(text,@"^/[\p{L}\p{N}_.:-]*\z") || active!=null || loadingSession)
        {Suggestions.Visibility=Visibility.Collapsed;return;}
        string query=text[1..];
        var old=preserve?(Choices.SelectedItem as CommandEntry)?.Name:null;
        int Rank(CommandEntry c)
        {
            if(query.Length==0)return 0;
            if(c.Name.Equals(query,StringComparison.OrdinalIgnoreCase))return 0;
            if(c.Name.StartsWith(query,StringComparison.OrdinalIgnoreCase))return 1;
            if(c.Name.Contains(query,StringComparison.OrdinalIgnoreCase))return 2;
            return c.Summary.Contains(query,StringComparison.OrdinalIgnoreCase)?3:4;
        }
        var matches=commands.Where(c=>Rank(c)<4).OrderBy(Rank)
            .ThenBy(c=>Array.IndexOf(favorites,c.Name) switch { -1=>999,var n=>n }).ThenBy(c=>c.Name).ToList();
        Choices.ItemsSource=matches;
        Choices.SelectedItem=matches.FirstOrDefault(c=>c.Name==old)??matches.FirstOrDefault();
        if(Choices.SelectedItem!=null)Choices.ScrollIntoView(Choices.SelectedItem);
        CatalogStatus.Text=loadingCommands?"正在读取 11…":catalogError!=null?"常用命令 · 刷新重试":matches.Count==0?"无匹配命令":$"11   ·   {matches.Count} 项";
        CatalogStatus.ToolTip=catalogError??"按名称、中文说明或参数搜索";
        Suggestions.Visibility=matches.Count>0 || loadingCommands?Visibility.Visible:Visibility.Collapsed;
    }
    void Complete(CommandEntry choice)
    {
        Prompt.Text=choice.Label+" ";
        Prompt.CaretIndex=Prompt.Text.Length;Prompt.Focus();
        Suggestions.Visibility=Visibility.Collapsed;
    }
    void ClickChoice(object sender,MouseButtonEventArgs e)
    {
        if(e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(Choices,source) is ListBoxItem row)
        {
            e.Handled=true;
            if(row.Content is FileChoice file)UseMention(file);
            else if(row.Content is SettingItem pref)ApplySetting(pref);
            else if(row.Content is CommandEntry choice)Complete(choice);
        }
    }
    internal bool ChoiceKey(Key key)
    {
        if(Suggestions.Visibility!=Visibility.Visible)return false;
        if(mentionActive)return MentionKey(key);
        if(key==Key.Escape){choiceDismissed=true;HideSettings();return true;}
        int count=Choices.Items.Count;
        if(count==0)return key is Key.Tab or Key.Enter;
        if(key is Key.Up or Key.Down or Key.PageUp or Key.PageDown)
        {
            int delta=key switch {Key.Up=>-1,Key.Down=>1,Key.PageDown=>7,_=>-7};
            Choices.SelectedIndex=((Choices.SelectedIndex+delta)%count+count)%count;
            Choices.ScrollIntoView(Choices.SelectedItem);return true;
        }
        if(Choices.SelectedItem is SettingItem option && key is Key.Enter or Key.Tab){ApplySetting(option);return true;}
        if(Choices.SelectedItem is CommandEntry selected && (key==Key.Tab || key==Key.Enter && Prompt.Text.Trim()!=selected.Label))
        { Complete(selected);return true; }
        return false;
    }
    static bool IsCommandText(string input)=>Regex.IsMatch(input,@"^/[a-zA-Z0-9][\w.:-]*(?:\s|$)");
    bool TryCommand(string input,Turn turn)
    {
        if(!IsCommandText(input))return false;
        string[] parts=input[1..].Split((char[]?)null,2,StringSplitOptions.RemoveEmptyEntries);
        string name=parts[0].ToLowerInvariant();
        var arg=parts.Length>1?parts[1].Trim():"";
        if(DesktopCommand(name,arg)||IsSessionSetting(name,arg))return true;
        var entry=commands.FirstOrDefault(c=>c.Name.Equals(name,StringComparison.OrdinalIgnoreCase));
        if(entry==null && !catalogReady && !name.Contains('.'))
        {
            if(loadingCommands)Notice.Text="正在读取 11 的命令列表，请稍后发送。";
            else {Notice.Text="正在重新读取可用命令。";FetchCommands(true);}
            return true;
        }
        if(entry==null)return false;
        bool inline=arg.Length==0 && CommandEntry.Panels.Contains(name);
        if(attachments.Count>0 && (inline || CommandEntry.Local.Contains(name)||entry.NeedsConsole))
        {Notice.Text="此命令不接收附件，请先移除附件。";return true;}
        if(name is "clear" or "reset" or "new")
        {
            Prompt.Clear();
            SelectChat(new Chat{Folder=current.Folder,Caption=arg==""?null:arg});return true;
        }
        if(name=="resume")
        {
            Prompt.Clear();LoadSessions(RefreshRemote,new RoutedEventArgs());
            if(Guid.TryParse(arg,out var id))ReadSession(new(id,"",id.ToString(),0));
            else { Search.Text=arg;Search.Focus(); }
            return true;
        }
        if(name=="copy")
        {
            int n=arg==""?1:int.TryParse(arg,out var num)?num:0;
            var answer=n<1?null:current.Messages.AsEnumerable().Reverse().Where(m=>m.Answer!="").Skip(n-1).FirstOrDefault();
            if(answer==null){Notice.Text="没有可复制的回复。";return true;}
            try{Clipboard.SetText(answer.Answer);Prompt.Clear();Notice.Text="已复制回复。";}catch(Exception ex){Notice.Text=ex.Message;}
            return true;
        }
        if(inline){turn.Panel=name;turn.Question="/"+name;}
        else if(entry.NeedsConsole && name!="usage")
        {
            if(input.Contains('\n')||input.Contains('\r')){Notice.Text="交互命令请使用单行输入。";return true;}
            turn.Panel=name;
        }
        else if(entry.Name!=parts[0])turn.Question=entry.Label+(arg.Length==0?"":" "+arg);
        return false;
    }
}
