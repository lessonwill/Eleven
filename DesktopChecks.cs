using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace Eleven;
public partial class MainWindow
{
    static void AssertDesktop(bool pass,string label)
    {
        if(!pass)throw new InvalidOperationException(label);
        File.AppendAllText("desktop-checks.log",label+" OK\n");
    }
    async Task Until(Func<bool> predicate,string label,int seconds=55)
    {
        var deadline=DateTime.UtcNow.AddSeconds(seconds);
        while(!predicate())
        {
            if(DateTime.UtcNow>deadline)throw new TimeoutException(label+" "+Notice.Text+" "+current.Messages.LastOrDefault()?.Error);
            await Task.Delay(100);
        }
    }
    void TestSend(string text)
    {
        Prompt.Text=text;Prompt.CaretIndex=text.Length;
        Send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    internal async Task TestDesktop(string test)
    {
        File.WriteAllText("desktop-checks.log","");
        SelectChat(new());
        if(test=="--test-updates")
        {
            await CheckForUpdatesAsync();
            AssertDesktop(updateState==UpdateState.Checked && latestRelease!=null,
                $"GitHub Releases · local {ElevenRelease.Installed} · latest {latestRelease?.Tag} · {updateState}");
            return;
        }
        if(test=="--test-startup"){await TestStartup();return;}
        if(test=="--test-panels"){await TestPanels();return;}
        if(test=="--test-directories"){await TestDirectories();return;}
        if(test=="--test-parallel"){await TestParallel();return;}
        var file=Remote.Home+"/Documents/工作 说明.md";
        var share=Links.Map(file)!;
        AssertDesktop(Links.ToLinux(share)==file && Links.ConvertShares("引用 "+share)=="引用 "+file
            && Links.ToLinux(@"\\files.example.org\shared\test.cs")=="/srv/shared/test.cs"
            && Links.ToLinux(@"\\files.example.org\demo2\a")==null && Links.ToLinux(@"\\files.example.org\demo\..\a")==null,"Bidirectional share boundaries");
        var clip=new DataObject(DataFormats.UnicodeText,share);
        ConvertPaste(Prompt,new DataObjectPastingEventArgs(clip,false,DataFormats.UnicodeText));
        AssertDesktop(Prompt.Text==file,"Windows paste event");Prompt.Clear();
        var example=new Chat{Caption="接口文档与测试",Messages=[new Turn{Question="列出项目接入步骤",Answer="第一步 **核对目录**。\n\n- 阅读说明\n- 运行检查\n\n文件 "+file+"\n\n示例 <script>alert(1)</script>",Model="claude-sonnet-5-6"}]};
        var b=new Chat{Caption="错误分析",Messages=[new(){Question="最近一次测试",Answer="Check-eleven-needle"}]};
        chats=[example,b];
        sessions=[new(example.Id,example.Folder,example.Title,Now),new(Guid.NewGuid(),Remote.Home,"服务器会话",Now)];
        SelectChat(example);
        CheckLanguages();
        await CheckUpdateControls();
        AssertDesktop(History.Children.Count==3,"Unified history de-duplicates session ID");
        TogglePin(new(b.Id,b.Folder,b.Title,Now));
        var top=(DockPanel)History.Children[0];
        AssertDesktop(b.Pinned&&((Button)top.Children[1]).Tag is Guid id&&id==b.Id,"Pin ordering");
        Search.Text="eleven-needle";AssertDesktop(History.Children.Count==1,"Body search");Search.Clear();
        options.Dark=true;ApplyTheme();Zoom(.1);
        AssertDesktop(options.Zoom==1.1 && ((SolidColorBrush)InkBrush).Color.R>200,"Dark palette and zoom");
        contexts[example.Id]=new("Sonnet",9100,100000);
        usageText=UsageValue("Current session: 12% used");RefreshFooter();
        AssertDesktop(ContextChip.Content.ToString()!.Contains("9.1")&&UsageChip.Content.ToString()!.Contains("12%"),"Visible meters");
        Checks.Render(Frame,"desktop-dark.png");
        var toast=Toast(b,"回复已完成");
        AssertDesktop(!toast.ShowActivated&&toast.Topmost&&toast.Content is Button,"Desktop notification ready");
        ((Button)toast.Content).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        AssertDesktop(current==b,"Notification opens correct chat");
        Zoom(0);options.Dark=false;ApplyTheme();SelectChat(example);
        SetPlanning(true);AssertDesktop(PlanHint.Visibility==Visibility.Visible && Prefs.Planning,"Plan mode visible");
        SetPlanning(false);
        var data=JsonSerializer.Deserialize<Chat>(JsonSerializer.Serialize(example))!;
        data.Messages.Add(new Turn{Question="长文本",Answer=string.Join("\n",Enumerable.Range(1,110).Select(i=>$"导出示例 {i} · PDF 分页验证"))});
        Directory.CreateDirectory("bin");
        foreach(string type in new[]{"md","html","pdf"})
        {
            var bytes=ChatExport.Build(data,type);
            File.WriteAllBytes("bin/eleven-sample."+type,bytes);
            var plain=Encoding.UTF8.GetString(bytes);
            AssertDesktop(type switch{"pdf"=>plain.StartsWith("%PDF-1.4")&&plain.Contains("/Type /Page ")&&plain.EndsWith("%%EOF\n"),
                "html"=>plain.Contains("&lt;script&gt;")&&!plain.Contains("<script>")&&plain.Contains("长文本"),_=>plain.Contains(L("## 你","## You"))&&plain.Contains("分页验证")},"Export "+type);
        }
        CheckConversationLayout();
    }
    void CheckConversationLayout()
    {
        ApplyLanguage(SimplifiedChinese);
        string title="下周产品评审会议的议程、负责人和待确认事项";
        const string question="请把下周的评审安排整理一下，标出每项的负责人。";
        const string answer="建议把评审分成两部分。\n\n- **周一**　产品组确认需求范围。\n- **周三**　设计组演示交互原型。";
        const string followup="周三改到下午。";
        const string reply="已将原型演示调整到 **周三下午 2 点**，周一的安排不变。";
        var sample=new Chat{Caption=title,Messages=[new(){Question=question,Answer=answer},new(){Question=followup,Answer=reply}]};
        chats.Insert(0,sample);
        SelectChat(sample);
        InitSidebars();
        CxPaint();
        Checks.Render(Frame,"speakers-claude-light.png");
        void Drag(GridSplitter grip,double dx)
        {
            grip.RaiseEvent(new System.Windows.Controls.Primitives.DragStartedEventArgs(0,0){RoutedEvent=System.Windows.Controls.Primitives.Thumb.DragStartedEvent});
            grip.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(dx,0){RoutedEvent=System.Windows.Controls.Primitives.Thumb.DragDeltaEvent});
            grip.RaiseEvent(new System.Windows.Controls.Primitives.DragCompletedEventArgs(dx,0,false){RoutedEvent=System.Windows.Controls.Primitives.Thumb.DragCompletedEvent});
            Frame.UpdateLayout();
        }
        Drag(ClaudeGrip,96);
        AssertDesktop(options.ClaudeSidebar>340 && options.CodexSidebar==DesktopOptions.InitialSidebar,"Claude sidebar drag");
        Toggle(this,new RoutedEventArgs());Toggle(this,new RoutedEventArgs());
        AssertDesktop(Rail.Width.Value==options.ClaudeSidebar,"Width retained after collapse");
        options.Dark=true;ApplyTheme();
        Checks.Render(Frame,"speakers-claude-dark.png");
        SwitchApp(CodexTab);
        cxDir=Remote.Home;
        cxThreads.Add(new("one",title,cxDir));
        cxThreads.Add(new("two","客户端布局与键盘导航",cxDir));
        CxSelect("one",title,cxDir);
        CxConnection.Text="已连接";
        CxBubble(question,true);CxBubble(answer,false);
        CxBubble(followup,true);CxBubble(reply,false);
        CxPaint();
        Checks.Render(Frame,"speakers-codex-dark.png");
        Drag(CodexGrip,56);
        var restored=JsonSerializer.Deserialize<DesktopOptions>(JsonSerializer.Serialize(options))!;
        AssertDesktop(restored.CodexSidebar>300 && restored.CodexSidebar<restored.ClaudeSidebar,"Independent sidebar preferences");
        options.Dark=false;ApplyTheme();
        Checks.Render(Frame,"speakers-codex-light.png");
        AssertDesktop(CxMessages.Children[0] is Border && CxMessages.Children[1] is WrapPanel && CxMessages.Children[2] is RichTextBox,"Codex speaker layout");
        ShowCode();
    }
    void CheckLanguages()
    {
        var zh=System.Globalization.CultureInfo.GetCultureInfo("zh-TW");
        var en=System.Globalization.CultureInfo.GetCultureInfo("en-GB");
        var other=System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
        AssertDesktop(UseChinese(SystemLanguage,zh)&&!UseChinese(SystemLanguage,en)&&!UseChinese(SystemLanguage,other)
            && UseChinese(SimplifiedChinese,en)&&!UseChinese(English,zh)
            && JsonSerializer.Deserialize<DesktopOptions>("{}")!.Language==SystemLanguage,"Windows language and manual overrides");
        var chat=current;
        var before=JsonSerializer.Serialize(chat);
        var usage=commands.Single(c=>c.Name=="usage");
        Prompt.Text="保留草稿 / draft";
        AddAttachment(new("note.txt","test"u8.ToArray(),""));
        Appearance.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var box=(StackPanel)((ScrollViewer)ToolContent.Child).Content;
        var languages=(System.Windows.Controls.Primitives.UniformGrid)box.Children[1];
        void Choose(string id)
        {
            var button=languages.Children.OfType<Button>().Single(b=>b.Tag as string==id);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            AssertDesktop(options.Language==id&&button.Content.ToString()!.StartsWith("✓"),"Language selection "+id);
        }
        Choose(English);
        AssertDesktop(LocalTab.Content as string=="All"&&ToolHeading.Text=="Desktop settings"&&PlanChip.Content as string=="Plan"
            &&ModeButton.Content.ToString()!.Contains("Ask before edits")&&PromptHint.Text.Contains("Message Claude")
            &&usage.Summary.Contains("usage")&&usage.Matches("用量"),"English controls and bilingual command search");
        Checks.Render(Frame,"settings-en.png");
        Choose(SimplifiedChinese);
        AssertDesktop(LocalTab.Content as string=="全部"&&ToolHeading.Text=="桌面设置"&&PlanChip.Content as string=="计划"
            &&PromptHint.Text.Contains("发消息")&&usage.Summary.Contains("用量")&&usage.Matches("usage"),"Chinese controls and bilingual command search");
        Checks.Render(Frame,"settings-zh.png");
        Choose(SystemLanguage);
        ExitTool();
        AssertDesktop(current==chat&&JsonSerializer.Serialize(current)==before&&Prompt.Text=="保留草稿 / draft"
            &&attachments.Single().Name=="note.txt","Language switch preserves chat, draft and attachment");
        attachments.Clear();ShowAttachments();Prompt.Clear();
        TestSend("/settings language");
        AssertDesktop(toolOpen&&ToolHeading.Text==L("桌面设置","Desktop settings"),"Language settings from /settings");
        ExitTool();
    }
    async Task TestStartup()
    {
        ShowActivated=false;ShowInTaskbar=false;Opacity=0;WindowStartupLocation=WindowStartupLocation.Manual;
        Left=-12000;Top=-12000;
        Show();
        try { await Until(()=>IsLoaded && catalogReady && sessions!=null && contexts.ContainsKey(current.Id) && usageText!="—","Loaded services",85); }
        catch(TimeoutException ex) {
            throw new TimeoutException($"Startup status: connected={Connection.Text}, commands={catalogReady}, history={sessions!=null}, context={contexts.ContainsKey(current.Id)}, usage={usageText!="—"}",ex);
        }
        AssertDesktop(Connection.Text.StartsWith(L("已连接","Connected")) && UsageChip.Content.ToString()!.Contains("%") && ContextChip.Content.ToString()!.Contains("%"),"Loaded client connects and shows live meters");
        SwitchLanguage(English);
        AssertDesktop(DesktopOptions.Load().Language==English&&Connection.Text.StartsWith("Connected"),"English preference persisted");
        SwitchLanguage(SimplifiedChinese);
        AssertDesktop(DesktopOptions.Load().Language==SimplifiedChinese&&Connection.Text.StartsWith("已连接"),"Chinese preference persisted");
        SwitchLanguage(SystemLanguage);
        AssertDesktop(DesktopOptions.Load().Language==SystemLanguage,"Follow system persisted");
        var sample=new Chat{Caption="Eleven 本机启动验收",Messages=[new Turn{Question="草稿",Answer="测试内容"}],Pinned=true};
        Remember(sample);SelectChat(sample);Save();
        options.Dark=true;Zoom(.1);ApplyTheme();
        var stored=JsonSerializer.Deserialize<List<Chat>>(File.ReadAllText(LogFile))!;
        AssertDesktop(stored.Single().Pinned && File.Exists(OptionsPath),"Isolated persistence");
        Notify(sample,"自动通知测试",true);
        AssertDesktop(toasts.Count==1 && toasts[0].IsVisible,"Notification actually shown");
        toasts[0].Close();
        Close();
    }
    async Task TestPanels()
    {
        async Task Tab(string name,string marker="")
        {
            await Until(()=>PanelTabs.Children.OfType<Button>().Any(b=>b.Tag as string=="selected"&&b.Content as string==name)
                && PanelBody.Child is RichTextBox area && new TextRange(area.Document.ContentStart,area.Document.ContentEnd).Text.Contains(marker),"Tab "+name);
            AssertDesktop(inPanel,"Inline "+name);
        }
        void ClickTab(string label)=>PanelTabs.Children.OfType<Button>().Single(b=>b.Content as string==label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        TestSend("/stats");await Tab("Stats");PostKey("Escape");await Until(()=>active==null,"Stats exit");
        TestSend("/cost");await Tab("Usage","% used");PostKey("Escape");await Until(()=>active==null,"Cost exit");
        TestSend("/help");await Tab("General");ClickTab("Commands");await Tab("Commands");
        ClickTab("Custom commands");await Tab("Custom commands");
        ClickTab("General");await Tab("General");
        HelpSearch.Text="model";
        AssertDesktop(HelpMatches.SelectedItem is CommandEntry {Name:"model"},"Help filters command");
        Checks.Render(Frame,"help-search.png");
        FillHelp((CommandEntry)HelpMatches.SelectedItem);
        await Until(()=>active==null,"Help finish");
        AssertDesktop(Prompt.Text=="/model " && !inPanel,"Fill command into chat");
    }
    static async Task<string> Fixture()
    {
        string path="";
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(40));
        await Remote.Run("python3 -I -","""
import pathlib,tempfile,subprocess
p=pathlib.Path(tempfile.mkdtemp(prefix="eleven-workspace-"))
def git(*args):
    subprocess.run(["git","-c","core.hooksPath=/dev/null","-c","commit.gpgsign=false","-c","user.email=check@example.invalid","-c","user.name=Eleven test",*args],cwd=p,check=True,stdout=subprocess.DEVNULL)
git("init","-q")
(p/"src").mkdir()
(p/"src"/"project.txt").write_text("first\nbefore\nlast\n")
git("add","src/project.txt")
git("commit","-qm","test fixture")
(p/"src"/"project.txt").write_text("first\nafter\nextra\nlast\n")
(p/"docs").mkdir()
(p/"docs"/"check report.txt").write_text("CLIENT11")
print(p)
""",s=>{if(s.StartsWith("/tmp/eleven-workspace-"))path=s;},timeout.Token);
        if(path=="")throw new Exception("Fixture missing");
        return path;
    }
    async Task TestDirectories()
    {
        var dir=await Fixture();
        var chat=new Chat{Folder=dir,Prefs=new(){Mode="read",Model="claude-haiku-5-5"}};
        var id=chat.Id;
        SelectChat(chat);
        TestSend("/context");await Until(()=>active==null,"Initial context");
        AssertDesktop(chat.Messages.Last().ContextReport!=null&&chat.Resume,"Original session");
        TestSend("记住本轮测试词 MAPLE412，回复 OK。");
        await Until(()=>active==null,"First prompt",100);
        AssertDesktop(chat.Messages.Last().Answer.Contains("OK"),"Stored test phrase before changing directory");
        TestSend("/rename Eleven 工程验收");
        await Until(()=>!loadingSession,"Rename");
        AssertDesktop(chat.Caption=="Eleven 工程验收"&&(await Remote.Sessions()).Any(x=>x.Id==id && x.Title==chat.Caption),"Rename visible in 11 index");
        TestSend("/cd src");await Until(()=>!loadingSession,"cd");
        TestSend("/add-dir ../docs");await Until(()=>!loadingSession,"extra directory");
        AssertDesktop(chat.Id==id && chat.Folder==dir+"/src" && chat.Prefs.Directories.SequenceEqual(new[]{dir+"/docs"}),"Change and add directories");
        Prompt.Text="阅读 @report";Prompt.CaretIndex=Prompt.Text.Length;SearchMention();
        await Until(()=>Choices.SelectedItem is FileChoice,"Mention results");
        Checks.Render(Frame,"mention.png");
        ChoiceKey(Key.Enter);
        AssertDesktop(Prompt.Text.Contains(dir+"/docs/check report.txt")&&!Prompt.Text.Contains('@'),"Search and insert @ file with spaces from added folder");
        Prompt.Clear();
        TestSend("/context");await Until(()=>active==null,"Resume in second directory");
        AssertDesktop(chat.Id==id&&chat.Messages.Last().Folder==dir+"/src"&&chat.Messages.Last().ContextReport!=null,"Resumed same ID in chosen directory");
        TestSend("请用 Read 读取 "+dir+"/docs/check report.txt，只回复文件内容和换目录之前的测试词。");
        await Until(()=>active==null,"Read file",100);
        var answer=chat.Messages.Last().Answer;
        AssertDesktop(answer.Contains("CLIENT11")&&answer.Contains("MAPLE412"),"Added directory is readable and prior context retained");
        var ctx=await Remote.Measure(chat,false);
        var usage=await Remote.Measure(chat,true);
        contexts[chat.Id]=ctx;usageText=UsageValue(usage.Text);RefreshFooter();
        AssertDesktop(ctx.Used>0&&ctx.Limit>0&&usageText!="—","Live Context and Usage via SSH");
        TestSend("/diff src/project.txt");
        var view=(DiffViewer)ToolContent.Child;
        Checks.Render(Frame,"diff-test.png");
        await Until(()=>view.Changes.Items.Count>0,"Git compare "+view.Hint.Text);
        var rows=view.Changes.Items.Cast<ChangeRow>().ToList();
        AssertDesktop(rows.Count(x=>x.Inserted)==2&&rows.Count(x=>x.Deleted)==1,"HEAD vs working tree counts");
        Checks.Render(Frame,"diff-test.png");
        var change=rows.Single(x=>x.Deleted);
        view.Locate(change,false);AssertDesktop(view.Full.SelectedText.Contains("before"),"Old line location");
        view.Locate(change,true);AssertDesktop(view.Full.SelectedText.Contains("after"),"New line location");
        await view.LoadFile("docs/check report.txt");
        AssertDesktop(view.Changes.Items.Cast<ChangeRow>().Any(x=>x.New=="CLIENT11 ⟂" && x.Inserted),"Untracked file");
        ExitTool();
    }
    async Task TestParallel()
    {
        Chat New()=>new(){Prefs=new(){Mode="review",Model="claude-haiku-5-5",ModelLabel="Haiku"}};
        var first=New();var other=New();
        SelectChat(first);TestSend("请记住测试词 BLUE721。只回复 BLUE721。");
        SelectChat(other);TestSend("请记住测试词 GREEN392。只回复 GREEN392。");
        AssertDesktop(running.Count==2&&first.Id!=other.Id,"Two concurrent SSH jobs");
        SelectChat(first);
        await Until(()=>running.Count==0,"Parallel turns",120);
        AssertDesktop(first.Messages.Single().Answer.Contains("BLUE721") && other.Messages.Single().Answer.Contains("GREEN392")
            && unread.Contains(other.Id) && first.Messages.Single().Job==null,"Isolated streams and unread state");
        var hits=await Remote.FindHistory("BLUE721",default);
        AssertDesktop(hits.Contains(first.Id)&&!hits.Contains(other.Id),"11 full conversation search");
        TestSend("/plan 请给出一个很短的只读计划，内容是复述刚才的测试词。不要使用工具。");
        await Until(()=>running.Count==0,"Read-only plan",100);
        var plan=first.Messages.Last();
        AssertDesktop(plan.Plan&&plan.Permission=="plan"&&plan.Answer.Length>0&&plan.Error==null&&first.Prefs.Planning,"Native read-only plan");
        Checks.Render(Frame,"plan-test.png");
        ExecutePlan(plan);await Until(()=>running.Count==0,"Approved plan",100);
        AssertDesktop(plan.Executed&&!first.Prefs.Planning&&first.Messages.Last().Permission!="plan"&&first.Messages.Last().Answer.Contains("BLUE721"),"Execute approved plan in original session");
    }
}
