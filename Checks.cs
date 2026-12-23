using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text.Json;

namespace Eleven;

internal static class Checks
{
    static void Check(bool ok,string detail)
    {
        if(!ok)throw new Exception(detail);
        File.AppendAllText("checks.log",detail+" OK\n");
    }
    internal static void Render(FrameworkElement frame,string file)
    {
        var size=new Size(1120,file=="usage-live.png"?1080:760);
        frame.Measure(size);frame.Arrange(new Rect(size));frame.UpdateLayout();
        var bmp=new RenderTargetBitmap((int)size.Width,(int)size.Height,96,96,PixelFormats.Pbgra32);
        bmp.Render(frame);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using var stream=File.Create(file);png.Save(stream);
    }
    public static async Task Usage()
    {
        File.WriteAllText("checks.log","");
        var window=new MainWindow();
        var chat=new Chat();
        var sid=chat.Id;
        window.SelectChat(chat);
        await window.CheckConnection();
        Check(window.Connection.Text.StartsWith(L("已连接","Connected")),"Windows client SSH status");
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(120));
        int turns=0;
        void Open(string command)
        {
            window.Prompt.Text="/"+command;
            window.Send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            turns++;
            Check(chat.Messages.Count==turns && chat.Messages[^1].Panel==command && chat.Messages[^1].Job==null
                && window.Interaction.Visibility==Visibility.Visible,"Submit opens inline /"+command);
        }
        async Task WaitForTab(string name)
        {
            string marker=name switch{"Status"=>"Version:","Config"=>"Show tips","Usage"=>"% used",_=>""};
            var start=DateTime.UtcNow;
            while(!timeout.IsCancellationRequested && window.Interaction.Visibility==Visibility.Visible
                && (DateTime.UtcNow-start).TotalSeconds<38)
            {
                if(window.TabBar.Visibility==Visibility.Visible && window.PanelBody.Child is RichTextBox body)
                {
                    var buttons=window.PanelTabs.Children.OfType<Button>().ToArray();
                    var selected=buttons.SingleOrDefault(b=>b.Tag as string=="selected");
                    var content=new TextRange(body.Document.ContentStart,body.Document.ContentEnd).Text;
                    if(selected?.Content as string==name && content.Contains(marker))
                    {
                        window.Frame.UpdateLayout();
                        Check(buttons.Take(3).Select(b=>b.Content as string).SequenceEqual(new[]{"Status","Config","Usage"})
                            && window.PanelScroll.VerticalOffset==0,"CLI and active tab agree on "+name);
                        return;
                    }
                }
                await Task.Delay(100);
            }
            throw new Exception("No "+name+" tab. "+chat.Messages[^1].Error);
        }
        async Task Click(string name)
        {
            var button=window.PanelTabs.Children.OfType<Button>().Single(b=>b.Content as string==name);
            Check(button.IsHitTestVisible && button.IsEnabled,"Clickable "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForTab(name);
        }
        async Task Back()
        {
            window.PostKey("Escape");
            while(window.Interaction.Visibility==Visibility.Visible)await Task.Delay(100,timeout.Token);
            var turn=chat.Messages[^1];
            Check(window.Composer.Visibility==Visibility.Visible && chat.Id==sid && chat.Messages.Count==turns &&
                turn.Error==null && turn.Answer==L("已返回当前会话。","Returned to the current chat.") && turn.Screen==null,
                "Escape from "+turn.Question+" returns to same chat without saving account or settings screens");
        }
        Open("usage");
        await WaitForTab("Usage");
        Render(window.Frame,"usage-live.png");
        window.PanelScroll.ScrollToEnd();
        window.PostKey("Left");
        await WaitForTab("Config");
        window.PostKey("Left");
        await WaitForTab("Status");
        await Click("Usage");
        await Back();
        Open("status");
        await WaitForTab("Status");
        window.PostKey("Right");
        await WaitForTab("Config");
        await Click("Status");
        await Back();
        Open("config");
        await WaitForTab("Config");
        window.PostKey("Right");
        await WaitForTab("Usage");
        await Click("Config");
        window.PostKey("Down");
        await Task.Delay(320);
        window.PostKey("Down");
        await Task.Delay(320);
        await Click("Status");
        await Click("Config");
        await Back();
        window.Prompt.Text="/settings";
        window.Send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(window.Choices.SelectedItem is SettingItem && chat.Messages.Count==turns,"Local /settings remains available");
    }
    static void Picker(MainWindow w)
    {
        w.Prompt.Text="/";
        Check(w.Suggestions.Visibility==Visibility.Visible && w.Choices.Items.Count>5,"Slash command list");
        Check(w.ChoiceKey(Key.Down)&&w.Choices.SelectedIndex==1&&w.ChoiceKey(Key.Up)&&w.Choices.SelectedIndex==0,"Keyboard navigation");
        Check(w.ChoiceKey(Key.Escape)&&w.Suggestions.Visibility==Visibility.Collapsed,"Dismiss");
        w.Prompt.Text="/con";
        Check(w.ChoiceKey(Key.Tab)&&w.Prompt.Text=="/context " &&w.Suggestions.Visibility==Visibility.Collapsed,"Tab completion");
        w.Prompt.Text="/用量";
        Check(w.ChoiceKey(Key.Enter)&&w.Prompt.Text=="/usage ","Chinese search and Enter");
        w.Prompt.Text="/usage";
        Check(!w.ChoiceKey(Key.Enter),"Exact command submits");
        w.Prompt.Text="/home/demo";
        Check(w.Suggestions.Visibility==Visibility.Collapsed,"Linux path ignored");
        w.Prompt.Text="open https://example.org/";
        Check(w.Suggestions.Visibility==Visibility.Collapsed,"URL ignored");
        w.Prompt.Text="/compact summarize";
        Check(w.Suggestions.Visibility==Visibility.Collapsed,"Arguments preserved");
        w.Prompt.Clear();
    }
    public static async Task Commands()
    {
        File.WriteAllText("checks.log","");
        var w=new MainWindow();
        var chat=new Chat();
        w.SelectChat(chat);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(130));
        await w.CheckConnection();
        var catalog=await Remote.Commands(Remote.Home,"review",timeout.Token);
        var list=catalog.Commands;
        Check(list.Count>30 && list.Any(c=>c.Name=="help") && list.Any(c=>c.Name=="context"),"11 catalog "+list.Count);
        w.SetCatalog(catalog);
        Picker(w);
        w.Prompt.Text="/";
        Render(w.Frame,"commands.png");
        w.Prompt.Clear();
        var sonnet=catalog.Models.First(m=>m.Value=="sonnet").Id;
        var haiku=catalog.Models.First(m=>m.Value=="haiku").Id;
        w.Prompt.Text="/model";
        w.Send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(w.Choices.Items.Count>2 && w.Choices.SelectedItem is SettingItem,"Inline /model picker");
        Render(w.Frame,"model.png");
        w.Choices.SelectedItem=w.Choices.Items.Cast<SettingItem>().First(i=>i.Key==sonnet);
        Check(w.ChoiceKey(Key.Enter)&&chat.Prefs.Model==sonnet,"Enter selects "+sonnet);
        w.OpenSettings("effort","low");
        w.OpenSettings("output-style","Concise");
        Check(chat.Prefs.Effort=="low" && chat.Prefs.Style=="Concise","Session preferences");
        var turn=new Turn{Question="/context"};
        await Remote.Ask(chat,turn,"review",_=>{},timeout.Token);
        Check(turn.ContextReport is not null && turn.CommandOutput,"Native context data");
        Check(turn.Model==sonnet && turn.ActualStyle=="Concise","CLI context "+turn.Model+" style "+turn.ActualStyle);
        chat.Messages.Add(turn);
        w.SelectChat(chat);
        Render(w.Frame,"context.png");
        var first=new Turn{Question="记住测试词 ELEVEN83。请只回复 OK。"};
        await Remote.Ask(chat,first,"chat",_=>{},timeout.Token);
        Check(first.Model==sonnet && first.Answer.Contains("OK"),"First answer "+first.Model);
        chat.Messages.Add(first);
        var other=new Chat();
        w.SelectChat(other);
        Check(other.Prefs.Model==null && other.Prefs.Style==null,"Other chat unaffected");
        var recovered=JsonSerializer.Deserialize<Chat>(JsonSerializer.Serialize(chat))!;
        w.SelectChat(recovered);
        Check(recovered.Prefs.Model==sonnet,"Restored model");
        w.Prompt.Text="/model haiku";
        w.Send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(recovered.Prefs.Model==haiku && recovered.Id==chat.Id,"Direct alias preserves session");
        using var dialog=CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        dialog.CancelAfter(TimeSpan.FromSeconds(36));
        bool opened=false,changed=false;
        var help=new Turn{Question="/help",Panel="help"};
        var live=w.Interact(help,dialog.Token);
        while(!live.IsCompleted && !dialog.IsCancellationRequested)
        {
            await Task.Delay(120);
            if(w.PanelBody.Child is not RichTextBox screen)continue;
            var clean=new TextRange(screen.Document.ContentStart,screen.Document.ContentEnd).Text;
            if(!opened && w.PanelTabs.Children.OfType<Button>().Any(b=>b.Content as string=="Commands"))
            {
                opened=true;
                Render(w.Frame,"help.png");
                w.PostKey("Right");
            }
            else if(opened && !changed && clean.Contains("type to search"))
            {
                changed=true;
                w.PostKey("Escape");
            }
        }
        Check(opened,"Inline help rendered");
        Check(changed,"Right arrow changed tab");
        await live;
        Check(w.Interaction.Visibility==Visibility.Collapsed && w.Composer.Visibility==Visibility.Visible,"Escape returns to chat");
        var second=new Turn{Question="上一条消息的测试词是什么？只输出测试词。"};
        await Remote.Ask(recovered,second,"chat",_=>{},timeout.Token);
        Check(second.Model==haiku && second.Answer.Contains("ELEVEN83") && recovered.Id==chat.Id,"Resumed with memory on "+second.Model);
    }
    public static async Task Run(bool remote)
    {
        File.WriteAllText("checks.log","");
        string home=Remote.Home;
        Check(Links.Map(Links.Resolve("file:///home/demo/%E7%9B%AE%E5%BD%95/report%201.pdf:34:5",home)!)==@"\\files.example.org\demo\目录\report 1.pdf","UNC");
        Check(Links.Map(Links.Resolve("~/.config/x#L8",home)!)==@"\\files.example.org\demo\.config\x","Home");
        Check(Links.Map(Links.Resolve("./foo/../x.md",home)!)==@"\\files.example.org\demo\x.md","Relative");
        Check(Links.Map("/home/demo1/xx")==null && Links.Map(Links.Resolve("~/../x",home)!)==null,"Boundary");
        Check(Links.Resolve("//evil/share",home)==null && Links.Resolve(@"C:\Windows",home)==null && Links.Resolve("file://other/path",home)==null && Links.Resolve(@"foo%5C..%5Cx",home)==null && Links.Resolve("javascript:alert(1)",home)==null,"Block unsupported links");
        Check(Links.Web("https://example.org/x?a=1&b=2#z")=="https://example.org/x?a=1&b=2#z" && Links.Web("ftp://a.net/")==null,"Website");
        Check(Remote.StartInfo("probe").ArgumentList[^2]=="11" && Remote.StartInfo("probe").FileName.EndsWith("ssh.exe"),"SSH only");
        var reply=new Turn();
        var chat=new Chat();
        var stream=new Remote.Reply(chat,reply,_=>{});
        stream.Parse("""{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"Hi"}}}""");
        Check(reply.Answer=="Hi","Stream");
        stream.Parse("""{"type":"assistant","message":{"content":[{"type":"text","text":"Hi!"}]}}""");
        stream.Parse("""{"type":"result","result":"Hi!","is_error":false}""");
        Check(reply.Answer=="Hi!" && stream.Done && chat.Resume,"Deduplication");
        string example="已整理好 **项目文件**，可以点击下面的链接打开。\n\n- [项目目录](/home/demo/Documents)\n- "+(char)96+"/home/demo/项目 文档/概览.pdf"+(char)96+"\n- 参考文档 https://example.org/docs。\n\n也可以打开 /srv/shared 。";
        var area=Format.Area();
        List<string> clicked=[];
        new Format(home,clicked.Add).Render(area,example);
        for(var p=area.Document.ContentStart;p!=null;p=p.GetNextContextPosition(LogicalDirection.Forward))
            if(p.GetPointerContext(LogicalDirection.Forward)==TextPointerContext.ElementStart && p.GetAdjacentElement(LogicalDirection.Forward) is Hyperlink link)
                link.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
        Check(clicked.SequenceEqual(new[]{home+"/Documents",home+"/项目 文档/概览.pdf","https://example.org/docs","/srv/shared"}),"Hyperlinks "+string.Join(", ",clicked));
        var window=new MainWindow();
        window.SelectChat(new());
        Render(window.Frame,"start.png");
        Picker(window);
        var test=new Chat();
        window.SelectChat(test);
        window.SetCatalog(new Catalog(CommandEntry.Initial(),[
            new("sonnet","demo-sonnet","Sonnet","",["low","high"],true),
            new("haiku","demo-haiku","Haiku","",[],false)],["Concise"]));
        window.Prompt.Text="/model";
        window.Send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(window.ChoiceKey(Key.Down) && window.ChoiceKey(Key.Escape) && test.Prefs.Model==null,"Cancel model picker");
        window.ModelButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(window.ChoiceKey(Key.Down) && window.ChoiceKey(Key.Enter) && test.Prefs.Model=="demo-sonnet","Model button");
        window.OpenSettings("config","effort");
        Check(window.ChoiceKey(Key.Down)&&window.ChoiceKey(Key.Enter)&&test.Prefs.Effort=="low","Nested session settings");
        window.OpenSettings("model","haiku");
        Check(test.Prefs.Model=="demo-haiku" && test.Prefs.Effort==null,"Reset unsupported effort");
        window.OpenSettings("permissions","chat");
        Check(test.Prefs.Mode=="chat" && test.Messages.Count==0,"Settings do not send prompts");
        window.SelectChat(new Chat());
        using var sourceBytes=new MemoryStream(File.ReadAllBytes("start.png"));
        var source=BitmapFrame.Create(sourceBytes,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
        var screenshot=MainWindow.FromBitmap(source);
        window.AddAttachment(screenshot);
        window.AddAttachment(new("项目说明.txt","sample"u8.ToArray(),""));
        Check(window.Chips.Children.Count==2 && screenshot.Data[0]==137 && screenshot.Mime=="image/png","Clipboard image encoding and attachment tray");
        Render(window.Frame,"upload.png");
        ((Button)window.Chips.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(window.Chips.Children.Count==1,"Remove attachment");
        var dialog=window.ApprovalDialog(new Review("/tmp/eleven-demo/main.py","Edit","--- 原文件\n+++ 修改后\n@@ -1,3 +1,3 @@\n def greet(name):\n-    return name\n+    return 'Hello ' + name\n"));
        Render((FrameworkElement)dialog.Content,"approval.png");
        chat.Messages.Add(new(){Question="项目文件和参考资料在哪里？",Answer=example});
        window.SelectChat(chat);
        Render(window.Frame,"conversation.png");
        var oldUsage=new Turn{Question="/usage",Answer="Current session: 15% used · 26m of 5h · resets 4:40pm (Asia/Shanghai)\nCurrent week (all models): 0% used · day 4 of 7 · resets Dec 27, 10am (Asia/Shanghai)"};
        var usageChat=new Chat{Messages=[oldUsage]};
        window.SelectChat(usageChat);
        Check(window.Messages.Children[2] is Border,"Legacy usage panel");
        var panel=new Turn{Question="/usage",TerminalUsage=true,Answer="Current session · 2x\n██████▌       ┃                                    13% used\nResets 4:40pm (Asia/Shanghai) · 1h 26m of 5h\n\nCurrent week (all models) · Up to 2x\n████████████████      ┃                            32% used\nResets Dec 27, 10am (Asia/Shanghai) · day 4 of 7\n\nWhat's contributing to your usage?\nApproximate · sessions on this computer only\n\nLast 24h · shares overlap\n\n37%  Trim ~/AGENTS.md · 4k tokens per request"};
        window.SelectChat(new Chat{Messages=[panel]});
        Render(window.Frame,"usage.png");
        Check(window.Messages.Children[2] is Border,"Terminal usage panel");
        new Format(home,clicked.Add).Render(area,"/usage",true);
        Check(!area.Document.Blocks.OfType<Paragraph>().First().Inlines.OfType<Hyperlink>().Any(),"Slash command is not a file link");
        var hints=new Paragraph();
        new Format(home,clicked.Add).TerminalText(hints.Inlines,"←/→ to switch · esc to close");
        Check(!hints.Inlines.OfType<Hyperlink>().Any(),"CLI navigation hint is not a file link");
        Check(JsonSerializer.Deserialize<Chat>(JsonSerializer.Serialize(chat))?.Id==chat.Id,"Restore");
        if(!remote)return;
        await ConnectionProfile.Load();home=Remote.Home;
        Check((await Remote.Check(home)).Contains("Claude Code"),"11 version");
        Check(await Remote.IsFolder(home) && ConnectionProfile.Current.Shares.Values.All(Directory.Exists),"Remote folders");
        await Remote.List(home);Check(true,"Directory listing");
        Check((await Remote.ReadFile("/etc/os-release")).Length>0,"SSH copy");
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(225));
        var listings=await Remote.Sessions();
        Check(listings.Count>0 && listings.All(s=>s.Id!=Guid.Empty),"Remote index");
        var live=new Chat();
        var first=new Turn{Question="记住测试词 ELEVEN74。请只回复 OK。",Job=Guid.NewGuid()};
        var replay=JsonSerializer.Deserialize<Turn>(JsonSerializer.Serialize(first))!;
        int disconnects=0;
        bool reconnected=false;
        await Remote.Ask(live,first,"read",s=>{if(s.Contains(L("已重连","Reconnected")))reconnected=true;},timeout.Token,
            testAfterFrame:_=>{if(disconnects++==0)throw new IOException("Test disconnect");});
        Check(reconnected && first.Answer.Trim()=="OK","Reconnected without repeating text");
        Check(live.Resume && first.Answer.Contains("OK"),"First message");
        await Remote.Ask(live,replay,"read",_=>{},timeout.Token,recover:true);
        Check(replay.Answer==first.Answer && replay.Job==null,"Restart and replay completed job");
        var second=new Turn{Question="上一条消息的测试词是什么？只输出测试词。"};
        await Remote.Ask(JsonSerializer.Deserialize<Chat>(JsonSerializer.Serialize(live))!,second,"read",_=>{},timeout.Token);
        Check(second.Answer.Trim()=="ELEVEN74","Resume");
        var history=await Remote.History(live.Id);
        Check(history.Messages.Count==2 && history.Messages[^1].Answer.Contains("ELEVEN74"),"Direct CLI history, no duplicate prompts");
        string temp="";
        await Remote.Run("mktemp -d /tmp/eleven-XXXXXXXXXX","",s=>temp=s,timeout.Token);
        if(!System.Text.RegularExpressions.Regex.IsMatch(temp,@"^/tmp/eleven-[A-Za-z0-9]{10}$"))throw new Exception("Test folder");
        var testChat=new Chat{Folder=temp};
        var upload=new Turn{Question="Read the attached text file with Read. Reply with just the text file's content and the number of white slashes in the image."};
        using var iconResource=typeof(Checks).Assembly.GetManifestResourceStream("Eleven.TestIcon")!;
        using var iconData=new MemoryStream();
        iconResource.CopyTo(iconData);
        var icon=iconData.ToArray()[22..];
        await Remote.Ask(testChat,upload,"review",_=>{},timeout.Token,
            [new Attachment("附件 1.txt","HELLO621"u8.ToArray(),""),new Attachment("icon.png",icon,"image/png")]);
        Check(upload.Files.Length==2 && (await Remote.ReadFile(upload.Files[1])).SequenceEqual(icon),"Upload bytes");
        Check(upload.Answer.Contains("HELLO621"),"Read attachment");
        Check(upload.Answer.Contains("2") || upload.Answer.Contains("two") || upload.Answer.Contains("两"),"Image content");
        string path=temp+"/sample.txt";
        var create=new Turn{Question="Use Write exactly once to create "+path+" containing only ALPHA with no newline. No other changes."};
        bool allowed=false;
        await Remote.Ask(testChat,create,"review",_=>{},timeout.Token,review:r=>allowed=r.Path==path && r.Tool=="Write" && r.Diff.Contains("+ALPHA") && !r.Diff.Contains("+BETA"));
        Check(allowed && System.Text.Encoding.UTF8.GetString(await Remote.ReadFile(path)).Trim()=="ALPHA","Approved Write");
        var change=new Turn{Question="Use Read then Edit to replace ALPHA with BETA in "+path+". If denied, stop immediately without retrying."};
        bool refused=false;
        await Remote.Ask(testChat,change,"review",_=>{},timeout.Token,review:r=>{refused=r.Path==path && r.Tool=="Edit" && r.Diff.Contains("-ALPHA") && r.Diff.Contains("+BETA");return false;});
        Check(refused && System.Text.Encoding.UTF8.GetString(await Remote.ReadFile(path)).Trim()=="ALPHA","Denied Edit");
    }
}
