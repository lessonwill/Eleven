using System.IO;
using System.Windows;
using System.Windows.Controls;
using static Eleven.CodexClient;
using static Eleven.Remote;

namespace Eleven;

public partial class MainWindow
{
    internal async Task TestCodex(bool send)
    {
        webTest=true;
        Width=1120;Height=760;Opacity=0;ShowActivated=false;ShowInTaskbar=false;
        WindowStartupLocation=WindowStartupLocation.Manual;
        Left=-12000;Top=-12000;
        Show();
        try
        {
            Prompt.Text="Claude draft";
            CodexTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            AssertDesktop(CodexSurface.IsVisible && !CodeSurface.IsVisible && !webMode,"Codex is separate");
            CxInput.Text="/mo";
            AssertDesktop(CxCommands.Items.Count==1,"Codex command filter");
            CxPick(false);
            AssertDesktop(CxInput.Text=="/model","Codex command completion");
            CxInput.Text="Codex draft";
            ShowCode();
            AssertDesktop(Prompt.Text=="Claude draft" && CodeSurface.IsVisible,"Claude draft intact");
            ToCodex(CodexTab,new RoutedEventArgs());
            AssertDesktop(CxInput.Text=="Codex draft" && AppTabs.Children.Count==4,"Four modes and independent drafts");
            await Until(()=>!cxConnecting,"Codex initialize",135);
            AssertDesktop(cxReady && cx!=null,"Codex initialized over SSH");
            await Until(()=>cxModels.Count>0 && cxThreads.Count>0,"Codex model and thread lists",95);
            AssertDesktop(CxHistory.Children.Count>0 && cxModels.Count>0,"Codex model picker and server history");
            CxInput.Clear();
            CxRead(cxThreads[Math.Min(4,cxThreads.Count-1)]);
            await Until(()=>!cxLoading,"Codex thread read",155);
            AssertDesktop(cxId!="" && CxMessages.Children.Count>0,"Remote conversation rendered");
            CxNewChat(this,new RoutedEventArgs());
            AssertDesktop(cxId=="" && CxMessages.Children.Count==0,"New conversation");
            if(!send)return;
            var data=await cx!.Call("thread/start",new{ephemeral=true,cwd=Remote.Home,sandbox="read-only",approvalPolicy="on-request"},140);
            cxId=cxLoaded=Field(Get(data,"thread"),"id");
            AssertDesktop(cxId!="","Temporary read-only thread");
            CxInput.Text="Reply only with OK. Do not read files or run any tools.";
            CxSubmit(this,new RoutedEventArgs());
            await Until(()=>!cxWorking || cxQueue.Count!=0,"Codex reply",120);
            if(cxQueue.Count!=0)throw new IOException("Unexpected tool request");
            if(cxOutput.Count==0)throw new IOException("No answer. "+CxNotice.Text);
            AssertDesktop(cxOutput.Values.Any(output=>output.Text.Contains("OK")),"Codex streaming turn completed");
        }
        finally{Close();}
    }
}
