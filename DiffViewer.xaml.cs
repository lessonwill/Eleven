using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Eleven;
internal record ChangedFile(string Path,string State);
internal record ChangeRow(string Kind,int Left,int Right,string Old,string New)
{
    public string L=>Left>0?Left.ToString():"";
    public string R=>Right>0?Right.ToString():"";
    public bool Inserted=>Right>0 && Kind is "insert" or "replace";
    public bool Deleted=>Left>0 && Kind is "delete" or "replace";
}
internal record ChangeSet(string Root,ChangedFile[] Files,ChangeRow[] Rows,string Before,string After);
internal static partial class Remote
{
    internal static Task<ChangeSet> GitChanges(string folder,string? path,CancellationToken ct)=>
        Request<ChangeSet>(new{action="changes",folder,path},ct,55);
}
public partial class DiffViewer:UserControl
{
    readonly string folder;
    CancellationTokenSource? source;
    ChangeSet? displayed;
    string? selected;
    internal DiffViewer(string path)
    {
        folder=path;
        InitializeComponent();
    }
    internal void Stop()=>source?.Cancel();
    internal async Task LoadFiles(string initial="")
    {
        Stop();using var cancel=source=new();
        FileTree.Items.Clear();Changes.ItemsSource=null;Compare(null,null);displayed=null;
        Summary.Text=L("正在读取 11 工作区…", "Reading the working tree on 11…");Hint.Text=folder;
        try
        {
            var data=await Remote.GitChanges(folder,null,cancel.Token);
            if(cancel.IsCancellationRequested)return;
            Summary.Text=L($"{data.Files.Length} 个文件 · {data.Root}", $"Files · {data.Files.Length}   {data.Root}");
            if(data.Files.Length==0){Hint.Text=L("工作区没有变化。", "No working tree changes.");return;}
            var nodes=new Dictionary<string,TreeViewItem>();
            TreeViewItem? first=null,match=null;
            foreach(var file in data.Files)
            {
                var parts=file.Path.Split('/');
                ItemsControl parent=FileTree;
                string prefix="";
                foreach(string part in parts.SkipLast(1))
                {
                    prefix+="/"+part;
                    if(!nodes.TryGetValue(prefix,out var branch))
                    {
                        nodes[prefix]=branch=new TreeViewItem{Header=part,IsExpanded=true};
                        parent.Items.Add(branch);
                    }
                    parent=branch;
                }
                var item=new TreeViewItem{Header=file.State.Trim()+"  "+parts[^1],Tag=file.Path,ToolTip=file.Path};
                parent.Items.Add(item);first??=item;
                if(initial!="" && (file.Path.Contains(initial,StringComparison.OrdinalIgnoreCase)||data.Root+"/"+file.Path==initial))match??=item;
            }
            var chosen=match??first!;
            chosen.IsSelected=true;chosen.BringIntoView();
            if(selected!=(string)chosen.Tag||displayed==null && source==cancel)await LoadFile((string)chosen.Tag);
        }
        catch(OperationCanceledException){if(!cancel.IsCancellationRequested)Hint.Text=L("Git 请求超时。", "Git request timed out.");}
        catch(Exception ex){if(!cancel.IsCancellationRequested){Summary.Text=L("未能读取工作区", "Could not read the working tree");Hint.Text=ex.Message;}}
        finally{if(source==cancel)source=null;}
    }
    async void PickFile(object sender,RoutedPropertyChangedEventArgs<object> e)
    {
        if(e.NewValue is TreeViewItem{Tag:string path})await LoadFile(path);
    }
    internal async Task LoadFile(string path)
    {
        Stop();using var cancel=source=new();
        Compare(null,null);displayed=null;Changes.ItemsSource=null;selected=path;
        Hint.Text=L("正在对比 ", "Comparing ")+path;
        try
        {
            var data=await Remote.GitChanges(folder,path,cancel.Token);
            if(cancel.IsCancellationRequested)return;
            displayed=data;Changes.ItemsSource=data.Rows;
            Summary.Text=$"{path}      +{data.Rows.Count(r=>r.Inserted)}    −{data.Rows.Count(r=>r.Deleted)}";
            Summary.ToolTip=data.Root+"/"+path;
            Hint.Text=data.Rows.Length==0?L("HEAD 与当前文本相同，可能仅更改了权限、暂存状态或空文件。", "Same text as HEAD. Permissions, staging or an empty file may have changed."):L("双击左右任一行查看对应版本全文并定位。↵ 表示 CRLF，⟂ 表示文件末尾无换行。", "Double-click a line to open that revision. ↵ marks CRLF and ⟂ a missing final newline.");
        }
        catch(OperationCanceledException){if(!cancel.IsCancellationRequested)Hint.Text=L("读取差异超时。", "Diff request timed out.");}
        catch(Exception e){if(!cancel.IsCancellationRequested)Hint.Text=e.Message;}
        finally{if(source==cancel)source=null;}
    }
    void KeyLine(object s,KeyEventArgs e){if(e.Key==Key.Enter){e.Handled=true;OpenLine(s,null);}}
    void OpenLine(object sender,MouseButtonEventArgs? e)
    {
        if(Changes.CurrentCell.Item is ChangeRow r && Changes.CurrentCell.Column is {} col)Locate(r,col.DisplayIndex>=2);
    }
    internal void Locate(ChangeRow r,bool after)
    {
        if(displayed==null)return;
        int line=after?r.Right:r.Left;
        if(line==0)return;
        Full.Text=after?displayed.After:displayed.Before;
        Changes.Visibility=Visibility.Collapsed;Full.Visibility=Back.Visibility=Visibility.Visible;
        Full.UpdateLayout();Full.Focus();
        if(line<=Full.LineCount)
        {
            Full.Select(Full.GetCharacterIndexFromLineIndex(line-1),Full.GetLineLength(line-1));
            Full.ScrollToLine(line-1);
        }
        Hint.Text=$"{selected}   ·   {(after?L("工作区","Working tree"):"HEAD")} "+L($"第 {line} 行", $"Line {line}");
    }
    void Compare(object? sender,RoutedEventArgs? e)
    {
        Full.Visibility=Back.Visibility=Visibility.Collapsed;Changes.Visibility=Visibility.Visible;
        Hint.Text=L("双击一行查看该版本全文。", "Double-click a line to view the full revision.");
    }
    async void Reload(object sender,RoutedEventArgs e)=>await LoadFiles(selected??"");
}
public partial class MainWindow
{
    void ShowChanges(string path)
    {
        var view=new DiffViewer(current.Folder);
        ShowTool(L("文件变更 · HEAD 与当前工作区", "File changes · HEAD vs. working tree"),view,view.Stop);
        _=view.LoadFiles(path);
    }
}
