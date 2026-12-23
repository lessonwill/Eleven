using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Eleven;
internal static partial class Remote
{
    internal static Task<string[]> Files(Chat chat,string term,CancellationToken ct)=>
        Request<string[]>(new{action="files",folder=chat.Folder,prefs=chat.Prefs,term},ct,16);
    internal static Task<string> DirectoryPath(string folder)=>Request<string>(new{action="directory",folder});
    internal static Task<string> Rename(Chat chat,string name)=>Request<string>(new{action="rename",folder=chat.Folder,session=chat.Id,name});
}

internal sealed record FileChoice(string Path)
{
    public string Label=>System.IO.Path.GetFileName(Path.TrimEnd('/'))+(Path.EndsWith('/')?"/":"");
    public string Summary=>Path;
    public string Detail=>Path;
    public string Badge=>Path.EndsWith('/')?"目录":"文件";
}

public partial class MainWindow
{
    bool toolOpen=>ToolPane.Visibility==Visibility.Visible;
    Action? exitTool;
    void ShowTool(string title,UIElement body,Action? close=null)
    {
        HideSettings();ToolHeading.Text=title;ToolContent.Child=body;
        ToolPane.Visibility=Visibility.Visible;Side.IsEnabled=false;ModelButton.IsEnabled=Trash.IsEnabled=false;Composer.Visibility=Visibility.Collapsed;
        exitTool=close;
    }
    void ExitTool(object? sender=null,RoutedEventArgs? e=null)
    {
        var done=exitTool;exitTool=null;
        ToolContent.Child=null;ToolPane.Visibility=Visibility.Collapsed;Side.IsEnabled=true;
        Composer.Visibility=Visibility.Visible;Refresh();Prompt.Focus();done?.Invoke();
    }
    static Button ActionButton(string title,Action action,bool primary=false)
    {
        var b=new Button{Content=title,Margin=new Thickness(3,2,3,2),Padding=new Thickness(11,6,11,6)};
        if(primary){b.Background=Primary;b.Foreground=Brushes.White;}
        else b.Background=Soft;
        b.Click+=(_,_)=>action();
        return b;
    }
    bool DesktopCommand(string name,string arg)
    {
        switch(name)
        {
            case "rename":case "name":
                Prompt.Clear();
                if(arg!="")RenameChat(current,arg);
                else
                {
                    var row=new StackPanel{MaxWidth=500,VerticalAlignment=VerticalAlignment.Center};
                    var input=new TextBox{Text=current.Title,Padding=new Thickness(12),MaxLength=120,Margin=new Thickness(0,12,0,15)};
                    var owner=current;
                    void Commit(){var title=input.Text.Trim();if(title=="")return;ExitTool();RenameChat(owner,title);}
                    input.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Commit();}};
                    row.Children.Add(new TextBlock{Text="新名称将同步到 11 的 Claude CLI 历史。"});
                    row.Children.Add(input);row.Children.Add(ActionButton("保存名称",Commit,true));
                    ShowTool("重命名会话",row);input.Focus();input.SelectAll();
                }
                return true;
            case "cd":case "add-dir":
                Prompt.Clear();FolderCommand(current,arg,name=="add-dir");return true;
            case "plan":
                Prompt.Clear();
                if(arg is "off" or "exit"){SetPlanning(false);return true;}
                SetPlanning(arg!=""||!Prefs.Planning);
                if(arg!="" && arg!="on"){Prompt.Text=arg;SendPlan(arg);}
                return true;
            case "diff":Prompt.Clear();ShowChanges(arg);return true;
            case "export":Prompt.Clear();ExportChat(arg);return true;
            default:return false;
        }
    }
    async void RenameChat(Chat owner,string name)
    {
        if(active!=null||loadingSession)return;
        if(name.Length>120 || name.Any(char.IsControl)){Notice.Text="标题限单行，最多 120 个字符。";return;}
        loadingSession=true;Refresh();Notice.Text="正在同步标题…";
        try
        {
            var title=await Remote.Rename(owner,name);
            owner.Caption=owner.Prefs.Name=title;
            if(sessions!=null){sessions.RemoveAll(s=>s.Id==owner.Id);sessions.Insert(0,new(owner.Id,owner.Folder,title,Now));}
            Remember(owner);Save();Notice.Text="已同步到 11。";
        }
        catch(Exception ex){Notice.Text="未更改标题。"+ex.Message;}
        finally{loadingSession=false;Refresh();Prompt.Focus();}
    }
    string FolderTip()=>current.Folder+"\n点击切换目录。/add-dir 管理额外读取范围。"+
        (Prefs.Directories.Count==0?"":"\n"+string.Join("\n",Prefs.Directories));
    async void FolderCommand(Chat owner,string arg,bool add)
    {
        try{await ChangeFolder(owner,arg,add);}
        catch(Exception ex){Notice.Text="无法使用目录。"+ex.Message;}
    }
    async Task ChangeFolder(Chat owner,string arg,bool add)
    {
        if(arg==""){DirectoryTool(owner,add);return;}
        var raw=arg.Trim().Trim('"');
        var path=Links.ToLinux(raw)??Links.Resolve(raw,owner.Folder)??throw new IOException("目录路径无效");
        loadingSession=true;Refresh();Notice.Text="正在校验 11 的目录…";
        try
        {
            string folder=await Remote.DirectoryPath(path);
            if(owner!=current)return;
            if(add)
            {
                if(folder!=owner.Folder && !owner.Prefs.Directories.Contains(folder))owner.Prefs.Directories.Add(folder);
                Notice.Text="已添加可读取目录 · "+folder;
            }
            else
            {
                owner.Folder=owner.WorkingFolder=folder;owner.Prefs.Directories.Remove(folder);
                Notice.Text="已切换目录 · "+folder;
                FetchCommands(true);
            }
            if(owner.Messages.Count>0||chats.Contains(owner)){Remember(owner);Save();}
        }
        finally{loadingSession=false;Refresh();Prompt.Focus();}
    }
    void DirectoryTool(Chat owner,bool add)
    {
        var panel=new DockPanel();
        var top=new StackPanel();
        var path=new TextBox{Text=owner.Folder,Padding=new Thickness(8),Margin=new Thickness(0,8,0,8)};
        var info=new TextBlock{Text="只选择可信目录。写入审批范围仍限当前工作目录。",TextWrapping=TextWrapping.Wrap,Foreground=MutedBrush};
        var entries=new ListBox{Padding=new Thickness(6),BorderThickness=new Thickness(0)};
        var dirs=new StackPanel();
        void ListDirs()
        {
            dirs.Children.Clear();
            foreach(string item in owner.Prefs.Directories.ToArray())
            {
                var strip=new DockPanel();
                var remove=ActionButton("移除",()=>{owner.Prefs.Directories.Remove(item);Save();ListDirs();Refresh();});
                DockPanel.SetDock(remove,Dock.Right);strip.Children.Add(remove);
                strip.Children.Add(new TextBlock{Text=item,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center});
                dirs.Children.Add(strip);
            }
        }
        ListDirs();int version=0;string lastPath=owner.Folder;
        async void Load(string raw)
        {
            var n=++version;
            try
            {
                string requested=Links.ToLinux(raw)??Links.Resolve(raw,lastPath)??throw new IOException("无效目录");
                path.Text=requested;entries.ItemsSource=null;
                var files=await Remote.List(requested);
                if(n!=version)return;
                lastPath=requested;
                entries.ItemsSource=new[]{"../"}.Concat(files.Where(f=>f.EndsWith('/'))).ToArray();
                info.Text="双击进入目录。只选择可信目录，附加目录不扩大写入审批范围。";
            }
            catch(Exception e){if(n==version)info.Text=e.Message;}
        }
        entries.MouseDoubleClick+=(_,_)=>{
            if(entries.SelectedItem is string name)Load(name=="../"?lastPath[..Math.Max(1,lastPath.LastIndexOf('/'))]:lastPath.TrimEnd('/')+"/"+name);
        };
        path.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Load(path.Text);}};
        var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        buttons.Children.Add(ActionButton("浏览",()=>Load(path.Text)));
        buttons.Children.Add(ActionButton(add?"添加此目录":"切换到此目录",()=>{var value=path.Text;ExitTool();FolderCommand(owner,value,add);},true));
        top.Children.Add(new ScrollViewer{Content=dirs,MaxHeight=110,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        top.Children.Add(path);top.Children.Add(info);DockPanel.SetDock(top,Dock.Top);
        DockPanel.SetDock(buttons,Dock.Bottom);panel.Children.Add(top);panel.Children.Add(buttons);panel.Children.Add(entries);
        ShowTool(add?"管理附加目录":"切换工作目录",panel);path.Focus();Load(owner.Folder);
    }

    void ConvertPaste(object sender,DataObjectPastingEventArgs e)
    {
        if(e.SourceDataObject.GetData(DataFormats.UnicodeText) is not string text)return;
        var mapped=Links.ConvertShares(text);
        if(mapped==text)return;
        e.CancelCommand();int pos=Prompt.SelectionStart;Prompt.SelectedText=mapped;Prompt.CaretIndex=pos+mapped.Length;
        Notice.Text="已转换为 11 上的路径。";
    }
    CancellationTokenSource? mention;
    bool mentionActive;
    int mentionAt,mentionEnd;
    void CancelMention()
    {
        mention?.Cancel();mention=null;
        if(mentionActive)
        {
            Suggestions.Visibility=Visibility.Collapsed;
            ChoiceTitle.Text="Claude Code  /  命令";
            ChoiceFooter.Text="↑ ↓ 选择     Tab 补全     Enter 确认     Esc 关闭";
        }
        mentionActive=false;
    }
    void QueueMention()
    {
        CancelMention();
        if(!Prompt.Text.Contains('@')||active!=null||loadingSession)return;
        Dispatcher.InvokeAsync(()=>{if(Prompt.IsKeyboardFocusWithin)SearchMention();},System.Windows.Threading.DispatcherPriority.Input);
    }
    internal async void SearchMention()
    {
        CancelMention();
        if(inPanel||toolOpen||setting!=null||active!=null)return;
        var caret=Prompt.CaretIndex;
        var match=Regex.Match(Prompt.Text[..caret],@"(?<![\p{L}\p{N}_])@([^\s@]{0,160})$");
        if(!match.Success)return;
        mentionAt=match.Index;mentionEnd=caret;mentionActive=true;
        var q=match.Groups[1].Value;
        using var source=mention=new();
        try
        {
            Choices.ItemsSource=null;ChoiceTitle.Text="@   引用服务器文件";CatalogStatus.Text="正在搜索 11…";
            ChoiceFooter.Text="↑ ↓ 选择     Tab 或 Enter 引用     Esc 关闭";Suggestions.Visibility=Visibility.Visible;
            await Task.Delay(280,source.Token);
            var results=await Remote.Files(current,q,source.Token);
            if(source.IsCancellationRequested)return;
            Choices.ItemsSource=results.Select(p=>new FileChoice(p)).ToArray();
            Choices.SelectedIndex=results.Length==0?-1:0;
            CatalogStatus.Text=results.Length==0?"无匹配项":$"11 · {results.Length} 项";
            if(results.Length>0)Choices.ScrollIntoView(Choices.SelectedItem);
        }
        catch(Exception e){if(!source.IsCancellationRequested){CatalogStatus.Text="搜索失败";ChoiceFooter.Text=e.Message;}}
        finally{if(mention==source)mention=null;}
    }
    bool MentionKey(Key key)
    {
        if(key==Key.Escape){HideSettings();return true;}
        if(key is Key.Tab or Key.Enter)
        {
            if(Choices.SelectedItem is FileChoice file)UseMention(file);
            return true;
        }
        if(key is not (Key.Down or Key.Up or Key.PageUp or Key.PageDown))return false;
        var n=Choices.Items.Count;
        if(n>0)
        {
            int delta=key switch{Key.Up=>-1,Key.PageDown=>7,Key.PageUp=>-7,_=>1};
            Choices.SelectedIndex=((Choices.SelectedIndex+delta)%n+n)%n;
            Choices.ScrollIntoView(Choices.SelectedItem);
        }
        return true;
    }
    void UseMention(FileChoice item)
    {
        if(!mentionActive||mentionEnd>Prompt.Text.Length)return;
        HideSettings();
        string insert="「"+item.Path+"」 ";
        Prompt.Select(mentionAt,mentionEnd-mentionAt);Prompt.SelectedText=insert;Prompt.CaretIndex=mentionAt+insert.Length;
        Prompt.Focus();
    }
}
