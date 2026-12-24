using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace Eleven;

public partial class MainWindow
{
    bool webTest;
    internal async Task TestWeb(WebEndpoint? live,bool useNetwork)
    {
        webTest=true;
        Width=1120;Height=760;
        Opacity=0;ShowActivated=false;ShowInTaskbar=false;
        WindowStartupLocation=WindowStartupLocation.Manual;
        Left=-12000;Top=-12000;
        Show();
        try
        {
            Rail.Width=new GridLength(326);
            CxRail.Width=new GridLength(375);
            RememberRail(ClaudeGrip);RememberRail(CodexGrip);
            var saved=DesktopOptions.Load();
            AssertDesktop(saved.ClaudeSidebar==326 && saved.CodexSidebar==375,"Sidebar widths saved in isolated desktop settings");
            var chat=current;
            Prompt.Text="draft";Prompt.CaretIndex=5;
            AssertDesktop(WebEndpoint.Valid("proxy.example.org",3128) && !WebEndpoint.Valid("proxy --no-proxy-server",3128)
                && !WebEndpoint.Valid("proxy,direct://",80) && !WebEndpoint.Valid("http://localhost",80)
                && !WebEndpoint.Valid("localhost",0) && !WebEndpoint.Valid("localhost",65536)
                && !claudeSite.Accepts("https://claude.ai.example.org/")
                && gptSite.Accepts("https://chatgpt.com/") && gptSite.Accepts("https://auth.openai.com/")
                && !gptSite.Accepts("https://chatgpt.com.evil.example/") && !gptSite.Accepts("https://claude.ai/") && !claudeSite.Accepts("http://claude.ai/")
                && !claudeSite.Accepts("file:///etc/passwd") && claudeSite.Accepts("https://claude.ai/login"),"Proxy and navigation boundaries");
            using var rejected=new TcpListener(IPAddress.Loopback,0);
            rejected.Start();
            endpoint=new("127.0.0.1",((IPEndPoint)rejected.LocalEndpoint).Port);
            endpoint.Save();
            AssertDesktop(WebEndpoint.Read(WebEndpoint.Config)==endpoint,"Proxy settings persisted");
            foreach(var tab in new[]{ClaudeTab,GptTab})
            {
                tab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
                using var peer=await rejected.AcceptTcpClientAsync(timeout.Token);
                var socket=peer.GetStream();
                using var input=new StreamReader(socket,Encoding.ASCII,leaveOpen:true);
                var target=tab==GptTab?"chatgpt.com":"claude.ai";
                AssertDesktop(await input.ReadLineAsync(timeout.Token)=="CONNECT "+target+":443 HTTP/1.1" && WebHost.Children.Count==0,
                    "CONNECT precedes WebView creation for "+target);
                await socket.WriteAsync("HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\n\r\n"u8.ToArray());
                await Until(()=>webAttempt==null,"Proxy rejection",15);
                AssertDesktop(selectedSite?.Failed==true && WebHost.Children.Count==0 && WebMessage.IsVisible,"Blocked "+target);
            }
            rejected.Stop();
            await Until(()=>webAttempt==null,"Proxy rejection",15);
            AssertDesktop(selectedSite?.Failed==true && WebHost.Children.Count==0 && webMode && WebMessage.IsVisible,"Rejected CONNECT blocks navigation");
            ReloadWeb(this,new RoutedEventArgs());
            await Until(()=>webAttempt==null,"Closed port",15);
            AssertDesktop(selectedSite?.Failed==true && WebHost.Children.Count==0,"Unavailable proxy blocks navigation");
            CodeTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            AssertDesktop(!webMode && current==chat && Prompt.Text=="draft" && CodeSurface.IsVisible,"Switch back preserves draft");
            if(!useNetwork)return;
            endpoint=live??throw new InvalidDataException("Invalid configured proxy");
            foreach(var tab in new[]{GptTab,ClaudeTab})
            {
                ToWeb(tab,new RoutedEventArgs());
                var site=selectedSite!;
                await Until(()=>webAttempt==null && (site.Failed || site.Status!=0),"Proxied web view",65);
                if(site.Failed || site.View?.CoreWebView2==null)throw new IOException(WebHeading.Text+" "+WebDetail.Text);
                await Task.Delay(4000);
                File.AppendAllText("desktop-checks.log",$"{site.Name} HTTP {site.Status}, host {WebDomain.Text}\n");
                ShowCode();
            }
            var previous=gptSite.View;
            ToWeb(GptTab,new RoutedEventArgs());
            await Until(()=>webAttempt==null,"Return to web",20);
            AssertDesktop(gptSite.View==previous && !gptSite.Failed && previous!.IsVisible && !claudeSite.View!.IsVisible,
                "Separate web views and rechecked proxy");
        }
        finally{Close();}
    }
}
