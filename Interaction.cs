using System.IO;
using System.Text.Json;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Eleven;

public partial class MainWindow
{
    Channel<string>? panelKeys;
    bool returning,ready;
    void BeginInteraction(string command)
    {
        if(active!=null || loadingSession || current.Messages.LastOrDefault()?.Job!=null)return;
        var turn=new Turn{Question=command,Panel=command[1..]};
        current.Messages.Add(turn);
        chats.RemoveAll(c=>c.Id==current.Id);chats.Insert(0,current);
        RunTurn(turn,[],false);
    }
    internal async Task Interact(Turn turn,CancellationToken token)
    {
        returning=ready=false;
        PanelBody.Child=null;
        TabBar.Visibility=Visibility.Collapsed;
        PanelTabs.Children.Clear();
        PanelScroll.ScrollToHome();
        string[] tabs=[];
        string selected="";
        Composer.Visibility=Visibility.Collapsed;
        Side.IsEnabled=false;
        Interaction.Visibility=Visibility.Visible;
        InteractionTitle.Text=turn.Question+L("   ·   正在接入当前会话…", "   ·   Connecting to this chat…");
        Keyboard.Focus(Interaction);
        var keys=panelKeys=Channel.CreateUnbounded<string>();
        bool rendered=false;
        var format=new Format(current.Folder,Open);
        if(turn.Panel=="help")format.PickCommand=label=>{
            var entry=commands.FirstOrDefault(c=>c.Label==label);
            if(entry!=null)FillHelp(entry);
            else {HelpSearch.Text=label;HelpSearch.Focus();}
        };
        TabTitle.Text=turn.Panel=="help"?"Help":"Settings";
        bool menu=CommandEntry.Panels.Contains(turn.Panel!);
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(40));
        async Task Write(StreamWriter output)
        {
            try
            {
                await foreach(var line in keys.Reader.ReadAllAsync(limit.Token))
                {
                    await output.WriteLineAsync(line);
                    await output.FlushAsync(limit.Token);
                }
            }
            catch(OperationCanceledException){}
            catch(IOException){if(!token.IsCancellationRequested)limit.Cancel();}
            catch(ObjectDisposedException){}
        }
        try
        {
            if(turn.Panel=="help")StartHelp();
            await Remote.InlinePipe(current,turn.Question,(frame,labels,activeTab)=>{
                if(!ready)return;
                limit.CancelAfter(Timeout.InfiniteTimeSpan);
                if(!tabs.SequenceEqual(labels))
                {
                    tabs=labels;
                    PanelTabs.Children.Clear();
                    foreach(var label in tabs)
                    {
                        var tab=new Button{Content=label};
                        tab.Click+=(_,_)=>{
                            if(ready)keys.Writer.TryWrite(JsonSerializer.Serialize(new{tab=label}));
                            Keyboard.Focus(Interaction);
                        };
                        PanelTabs.Children.Add(tab);
                    }
                    TabBar.Visibility=tabs.Length==0?Visibility.Collapsed:Visibility.Visible;
                    selected="";
                }
                if(selected!=activeTab)
                {
                    selected=activeTab;
                    foreach(Button tab in PanelTabs.Children)
                        tab.Tag=(string)tab.Content==selected?"selected":null;
                    PanelScroll.ScrollToHome();
                }
                if(tabs.Length==0)
                {
                    var lines=frame.Split('\n');
                    int anchor=Array.FindLastIndex(lines,s=>TerminalOutput.Strip(s).Trim().Replace('\u00a0',' ').EndsWith(" "+turn.Question,StringComparison.Ordinal));
                    if(anchor>=0 && anchor<lines.Length-1)frame=string.Join("\n",lines.Skip(anchor));
                }
                InteractionTitle.Text="/"+turn.Panel+L("   ·   当前会话   ·   ", "   ·   Current chat   ·   ")+
                    (tabs.Length>0?L("点击或 ← → 切换标签，Esc 返回聊天", "Click a tab or press ← → to switch. Esc to return"):menu?L("用方向键选择，Enter 确认", "Use the arrow keys to choose and Enter to confirm"):L("按 Enter 提交，按 Esc 返回上一级", "Enter to submit, Esc to go back"));
                rendered=true;
                var screen=TerminalOutput.Screen(frame,format);
                screen.Focusable=false;
                PanelBody.Child=screen;
            },writer=>{
                if(writer!=null && !ready){ready=true;_=Write(writer);}
                if(writer==null)ready=false;
            },limit.Token);
        }
        catch(Exception) when(returning){}
        catch(OperationCanceledException) when(!token.IsCancellationRequested){throw new TimeoutException();}
        finally
        {
            keys.Writer.TryComplete();limit.Cancel();panelKeys=null;ready=false;
            Interaction.Visibility=Visibility.Collapsed;
            Composer.Visibility=Visibility.Visible;
            CloseHelp();
            Side.IsEnabled=true;
            PanelBody.Child=null;
            TabBar.Visibility=Visibility.Collapsed;
            PanelTabs.Children.Clear();
        }
        // Do not duplicate output, configuration screens or credential prompts in local history.
        turn.Answer=!rendered?L("已关闭交互。", "Panel closed."):L("已返回当前会话。", "Returned to the current chat.");
    }
    void CloseInteraction(object sender,RoutedEventArgs e)
    {
        returning=true;
        active?.Cancel();
    }
    internal void PostKey(string key)
    {
        if(!ready && key=="Escape"){returning=true;active?.Cancel();return;}
        if(ready)panelKeys?.Writer.TryWrite(JsonSerializer.Serialize(new{key}));
    }
    void PanelKey(object sender,RoutedEventArgs e)
    {
        PostKey((string)((Button)sender).Tag);
        Keyboard.Focus(Interaction);
    }
    void InteractionText(object sender,TextCompositionEventArgs e)
    {
        if(!codeMode || HelpSearch.IsKeyboardFocusWithin)return;
        if(!ready||Interaction.Visibility!=Visibility.Visible)return;
        if(e.Text.Length>0&&!e.Text.Any(char.IsControl))panelKeys?.Writer.TryWrite(JsonSerializer.Serialize(new{text=e.Text}));
        e.Handled=true;
    }
    void InteractionKey(KeyEventArgs e)
    {
        if(Keyboard.Modifiers==ModifierKeys.Control && e.Key==Key.V)
        {
            e.Handled=true;
            try
            {
                var text=Clipboard.GetText();
                if(ready&&text.Length<=2048&&!text.Any(char.IsControl))panelKeys?.Writer.TryWrite(JsonSerializer.Serialize(new{text}));
                else InteractionTitle.Text=L("仅支持粘贴最多 2048 个字符的单行文本。", "Paste a single line of up to 2,048 characters.");
            }
            catch(Exception ex){InteractionTitle.Text=ex.Message;}
            return;
        }
        string? key=e.Key switch{
            Key.Enter=>"Enter",Key.Back=>"BSpace",Key.Tab=>Keyboard.Modifiers==ModifierKeys.Shift?"BTab":"Tab",
            Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.Delete or Key.Escape or Key.PageUp or Key.PageDown=>e.Key.ToString(),
            Key.C when Keyboard.Modifiers==ModifierKeys.Control=>"C-c",
            Key.U when Keyboard.Modifiers==ModifierKeys.Control=>"C-u",_=>null};
        if(key!=null){e.Handled=true;PostKey(key);}
    }
}
