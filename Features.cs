using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Eleven;

public partial class MainWindow
{
    readonly List<Attachment> attachments=[];
    List<Session>? sessions;
    bool serverView,loadingSession;
    int listVersion;
    string indexInfo="";
    int visible=16;
    readonly Dictionary<Chat,(string,List<Attachment>)> drafts=new();

    void LocalHistory(object sender,RoutedEventArgs e)
    {
        serverView=false;
        Search.Clear();
        HistoryScroll.ScrollToTop();
        RefreshList();
    }
    async void LoadSessions(object sender,RoutedEventArgs e)
    {
        serverView=true;
        Search.Clear();HistoryScroll.ScrollToTop();
        if(sender==RemoteTab && sessions!=null){RefreshList();return;}
        await ReloadSessions();
    }
    void ShowHistory()
    {
        Messages.Children.Clear();
        int start=Math.Max(0,current.Messages.Count-visible);
        if(start>0)
        {
            var more=new Button{Content=L($"查看更早的消息（还有 {start} 轮）", $"Show earlier messages ({start} turns left)"),Foreground=(Brush)FindResource("Teal"),HorizontalAlignment=HorizontalAlignment.Center};
            more.Click+=(_,_)=>{
                if(active!=null)return;
                var oldHeight=Scroller.ExtentHeight;
                visible+=16;ShowHistory();Scroller.UpdateLayout();
                Scroller.ScrollToVerticalOffset(Math.Max(0,Scroller.ExtentHeight-oldHeight));
            };
            Messages.Children.Add(more);
        }
        var run=running.GetValueOrDefault(current.Id);
        foreach(var t in current.Messages.Skip(start))
        {
            var view=ShowTurn(t);
            if(run!=null&&t==current.Messages[^1])BindRun(current,run,view);
        }
        if(run==null && current.Messages.LastOrDefault()?.Job!=null)
        {
            var resume=new Button{Content=L("重新接入 11 上的任务", "Reconnect to the task on 11"),Background=Primary,Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center};
            resume.Click+=(_,_)=>ResumeJob();
            Messages.Children.Add(resume);
        }
    }
    void PickFiles(object sender,RoutedEventArgs e)
    {
        var picker=new OpenFileDialog{Title=L("选择要发送给 11 的附件", "Choose attachments to send to 11"),Multiselect=true,CheckFileExists=true};
        if(picker.ShowDialog(this)==true) AddFiles(picker.FileNames);
    }
    void DragFiles(object sender,DragEventArgs e)
    {
        if(!codeMode || !e.Data.GetDataPresent(DataFormats.FileDrop))return;
        e.Effects=Upload.IsEnabled?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;
    }
    void DropFiles(object sender,DragEventArgs e)
    {
        if(!codeMode || e.Data.GetData(DataFormats.FileDrop) is not string[] paths)return;
        e.Handled=true;
        if(Upload.IsEnabled)AddFiles(paths);
    }
    void AddFiles(IEnumerable<string> paths)
    {
        try
        {
            foreach(string path in paths)
            {
                var file=new FileInfo(path);
                if(!file.Exists)throw new IOException(L("请选择文件，暂不支持目录。", "Select files only. Folders are unsupported."));
                CheckSize(file.Length);
                string mime=file.Extension.ToLowerInvariant() switch{
                    ".jpg" or ".jpeg"=>"image/jpeg",".png"=>"image/png",".gif"=>"image/gif",".webp"=>"image/webp",_=>""};
                AddAttachment(new(file.Name,File.ReadAllBytes(path),mime));
            }
        }
        catch(Exception ex){Notice.Text=L("添加失败。", "Could not attach file. ")+ex.Message;}
    }
    void CheckSize(long size)
    {
        if(attachments.Count>=10 || size+attachments.Sum(a=>(long)a.Data.Length)>32*1024*1024)
            throw new IOException(L("每次最多 10 个附件，合计不超过 32 MiB。", "Attach up to 10 files totaling 32 MiB per message."));
    }
    internal void AddAttachment(Attachment a)
    {
        CheckSize(a.Data.Length);
        if(a.Mime!="" && a.Data.Length>5*1024*1024)
            throw new IOException(L("单张图片不超过 5 MiB。", "Each image must be 5 MiB or smaller."));
        attachments.Add(a);
        ShowAttachments();Prompt.Focus();
    }
    static BitmapImage Thumbnail(byte[] data)
    {
        using var buffer=new MemoryStream(data);
        var bitmap=new BitmapImage();
        bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.DecodePixelWidth=72;
        bitmap.StreamSource=buffer;bitmap.EndInit();bitmap.Freeze();
        return bitmap;
    }
    void ShowAttachments()
    {
        Chips.Children.Clear();
        AttachmentScroll.Visibility=attachments.Count==0?Visibility.Collapsed:Visibility.Visible;
        foreach(var file in attachments)
        {
            var row=new StackPanel{Orientation=Orientation.Horizontal};
            if(file.Mime!="")
            {
                try{row.Children.Add(new Image{Source=Thumbnail(file.Data),Width=28,Height=28,Margin=new Thickness(0,0,7,0)});}
                catch(Exception){ /* The Windows image codec may not support WebP. */ }
            }
            row.Children.Add(new TextBlock{Text=file.Name,MaxWidth=140,FontSize=13,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center});
            row.Children.Add(new TextBlock{Text="   ×",FontSize=16,VerticalAlignment=VerticalAlignment.Center});
            var chip=new Button{Content=row,ToolTip=file.Name+" · "+Math.Ceiling(file.Data.Length/1024d)+L(" KiB\n点击移除 · 发送时上传到 11", " KiB\nClick to remove. Files upload to 11 when you send."),Padding=new Thickness(9,4,9,4),
                Background=Soft,Margin=new Thickness(2)};
            chip.Click+=(_,_)=>{attachments.Remove(file);ShowAttachments();};
            Chips.Children.Add(chip);
        }
    }
    internal static Attachment FromBitmap(BitmapSource bitmap)
    {
        using var data=new MemoryStream();
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));encoder.Save(data);
        return new Attachment(L("截图-", "Screenshot-")+DateTime.Now.ToString("yyyyMMdd-HHmmssfff")+".png",data.ToArray(),"image/png");
    }
    void PasteAttachment(KeyEventArgs e)
    {
        if(!Upload.IsEnabled || !Prompt.IsKeyboardFocusWithin)return;
        try
        {
            if(Clipboard.ContainsFileDropList())
            {
                e.Handled=true;AddFiles(Clipboard.GetFileDropList().Cast<string>());
            }
            else if(Clipboard.ContainsImage() && Clipboard.GetImage() is BitmapSource bitmap)
            {
                e.Handled=true;AddAttachment(FromBitmap(bitmap));
            }
        }
        catch(Exception ex){e.Handled=true;Notice.Text=L("粘贴失败。", "Paste failed. ")+ex.Message;}
    }
    internal Window ApprovalDialog(Review review)
    {
        var win=new Window{Title=L("Eleven · 代码修改审批", "Eleven · Review file changes"),Width=830,Height=620,MinWidth=550,MinHeight=360,WindowStartupLocation=WindowStartupLocation.CenterOwner,FontFamily=FontFamily,FontSize=14,Background=Background,Foreground=InkBrush};
        var box=new DockPanel{Margin=new Thickness(22),Background=Background};
        var header=new StackPanel{Margin=new Thickness(0,0,0,15)};
        header.Children.Add(new TextBlock{Text=review.Tool=="Write"?L("创建或覆盖文件", "Create or overwrite file"):L("修改文件", "Edit file"),FontSize=22,FontWeight=FontWeights.SemiBold});
        header.Children.Add(new TextBox{Text=review.Path,IsReadOnly=true,Background=Brushes.Transparent,BorderThickness=new Thickness(0),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,7,0,3),Foreground=(Brush)FindResource("Teal")});
        header.Children.Add(new TextBlock{TextWrapping=TextWrapping.Wrap,Text=L("只有同意后，Claude 才能在 11 写入这次修改。关闭窗口视为拒绝。", "Claude needs your approval to write this change on 11. Closing this window rejects it."),Foreground=(Brush)FindResource("Muted")});
        DockPanel.SetDock(header,Dock.Top);box.Children.Add(header);
        var buttons=new DockPanel{Margin=new Thickness(0,18,0,0)};
        var yes=new Button{Content=L("同意本次修改", "Approve once"),Foreground=Brushes.White,Background=Primary,Padding=new Thickness(18,9,18,9)};
        var no=new Button{Content=L("拒绝", "Reject"),IsCancel=true,Margin=new Thickness(0,0,12,0),Padding=new Thickness(18,9,18,9)};
        yes.Click+=(_,_)=>win.DialogResult=true;
        no.Click+=(_,_)=>win.DialogResult=false;
        DockPanel.SetDock(yes,Dock.Right);DockPanel.SetDock(no,Dock.Right);
        buttons.Children.Add(yes);buttons.Children.Add(no);
        buttons.Children.Add(new TextBlock{Text=L("−  删除行      +  新增行", "−  Removed      +  Added"),VerticalAlignment=VerticalAlignment.Center,Foreground=(Brush)FindResource("Muted")});
        DockPanel.SetDock(buttons,Dock.Bottom);box.Children.Add(buttons);
        var diff=new ListBox{BorderThickness=new Thickness(1),BorderBrush=Brushes.LightGray,FontFamily=new FontFamily("Consolas, Microsoft YaHei UI"),FontSize=14,
            HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var style=new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(PaddingProperty,new Thickness(8,2,8,2)));
        foreach(var (prefix,bg,ink) in new[]{("+","#E1F4E7","#165F3F"),("-","#FCE5E4","#9D3432"),("@","#E8F0F8","#446989")})
        {
            var trigger=new DataTrigger{Binding=new System.Windows.Data.Binding("Prefix"),Value=prefix};
            trigger.Setters.Add(new Setter(BackgroundProperty,(Brush)new BrushConverter().ConvertFromString(bg)!));
            trigger.Setters.Add(new Setter(ForegroundProperty,(Brush)new BrushConverter().ConvertFromString(ink)!));
            style.Triggers.Add(trigger);
        }
        diff.ItemContainerStyle=style;
        diff.DisplayMemberPath="Line";
        diff.ItemsSource=review.Diff.Split('\n').Select(s=>new {Line=s.TrimEnd('\r'),Prefix=s.Length==0?"":s[..1]}).ToArray();
        box.Children.Add(diff);win.Content=box;
        return win;
    }
    bool Approve(Review review)
    {
        var dialog=ApprovalDialog(review);
        dialog.Owner=this;dialog.Title+=" · "+current.Title;
        var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMinutes(15)};
        timer.Tick+=(_,_)=>dialog.Close();timer.Start();
        try{return dialog.ShowDialog()==true;}
        finally{timer.Stop();}
    }
}
