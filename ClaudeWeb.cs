using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Eleven;

public partial class MainWindow
{
    sealed class Site(string name,string host,string profile)
    {
        internal readonly string Name=name,Host=host,Profile=profile;
        internal string Url=>"https://"+Host+"/";
        internal WebView2? View;
        internal Task Exited=Task.CompletedTask;
        internal TaskCompletionSource? Lifetime;
        internal bool Failed,Loading;
        internal int Status;
        internal bool Accepts(string address)
        {
            if(!Uri.TryCreate(address,UriKind.Absolute,out var uri) || uri.Scheme!="https" ||
                !uri.IsDefaultPort || uri.UserInfo.Length!=0)return false;
            var domain=uri.IdnHost;
            if(domain is "accounts.google.com" or "login.microsoftonline.com" or "appleid.apple.com")return true;
            bool Matches(string suffix)=>domain==suffix || domain.EndsWith("."+suffix,StringComparison.Ordinal);
            return Matches(Host) || (Host=="claude.ai"?Matches("anthropic.com"):Matches("openai.com") || domain=="auth0.openai.com");
        }
    }

    readonly Site claudeSite=new("Claude","claude.ai","ClaudeWeb");
    readonly Site gptSite=new("ChatGPT","chatgpt.com","ChatGPTWeb");
    Site? selectedSite;
    internal bool needsProfile;
    bool webMode=>selectedSite!=null;
    bool codeMode=>!webMode && CodexSurface.Visibility!=Visibility.Visible;
    CancellationTokenSource? webAttempt;

    async Task<bool> PrepareCode()
    {
        CodeSurface.Visibility=Visibility.Collapsed;
        CodeBoot.Visibility=Visibility.Visible;
        BootRetry.Visibility=Visibility.Collapsed;
        BootMessage.Text=L("正在连接 11…","Connecting to 11…");
        try
        {
            await ConnectionProfile.Load();
            if(closing)return false;
            needsProfile=false;
            CodeBoot.Visibility=Visibility.Collapsed;
            if(codeMode)CodeSurface.Visibility=Visibility.Visible;
            if(!codeMode && !webMode)StartCodex();
            return true;
        }
        catch(Exception ex)
        {
            if(!webMode && !codeMode)CxNotice.Text=L("11 连接失败，请重试。","SSH unavailable. Retry.");
            BootRetry.Visibility=Visibility.Visible;
            BootMessage.Text=L("无法初始化 11。可以重试或切换到网页版。\n","Could not initialize 11. Retry or switch to Claude Web.\n")+ex.Message;
            return false;
        }
    }
    void BootAgain(object sender,RoutedEventArgs e)=>StartCode();

    void SwitchApp(Button tab)
    {
        webAttempt?.Cancel();
        foreach(Button item in AppTabs.Children)item.Tag=item==tab?"active":null;
        selectedSite=tab==GptTab?gptSite:tab==ClaudeTab?claudeSite:null;
        CodeSurface.Visibility=tab==CodeTab && !needsProfile?Visibility.Visible:Visibility.Collapsed;
        CodeBoot.Visibility=tab==CodeTab && needsProfile?Visibility.Visible:Visibility.Collapsed;
        CodexSurface.Visibility=tab==CodexTab?Visibility.Visible:Visibility.Collapsed;
        WebSurface.Visibility=webMode?Visibility.Visible:Visibility.Collapsed;
        foreach(UIElement view in WebHost.Children)view.Visibility=Visibility.Collapsed;
        Title="Eleven  ·  "+tab.Content;
    }
    void ToWeb(object sender,RoutedEventArgs e)
    {
        if(updateHandoff || sender is not Button tab)return;
        SwitchApp(tab);
        OpenWeb();
    }
    void ToCode(object sender,RoutedEventArgs e)=>ShowCode();
    void ShowCode()
    {
        SwitchApp(CodeTab);
        if(!needsProfile && !toolOpen && !inPanel)Prompt.Focus();
    }
    void StopWeb()
    {
        webAttempt?.Cancel();
        DisposeView(claudeSite);
        DisposeView(gptSite);
    }
    void DisposeView(Site site)
    {
        var view=site.View;
        site.View=null;
        if(view!=null){WebHost.Children.Remove(view);view.Dispose();}
        if(site.Lifetime!=null)site.Exited=site.Lifetime.Task;
        site.Lifetime=null;
        site.Loading=false;
        site.Status=0;
    }
    void WebNotice(string heading,string detail,bool failed)
    {
        if(failed && selectedSite!=null)selectedSite.Failed=true;
        WebHeading.Text=heading;
        WebDetail.Text=detail;
        WebHost.Visibility=Visibility.Hidden;
        WebMessage.Visibility=Visibility.Visible;
        WebActions.Visibility=failed?Visibility.Visible:Visibility.Collapsed;
        WebProgress.Visibility=failed?Visibility.Collapsed:Visibility.Visible;
        WebBack.IsEnabled=WebForward.IsEnabled=false;
    }
    void ShowSite(Site site)
    {
        site.Failed=false;
        var view=site.View!;
        WebHost.Visibility=Visibility.Visible;
        view.Visibility=Visibility.Visible;
        WebMessage.Visibility=Visibility.Collapsed;
        WebBack.IsEnabled=view.CanGoBack;
        WebForward.IsEnabled=view.CanGoForward;
        WebProgress.Visibility=site.Loading?Visibility.Visible:Visibility.Collapsed;
        if(view.Source is {Scheme:"https"} source)WebDomain.Text=source.IdnHost;
    }
    async void OpenWeb(bool refresh=false,bool home=false)
    {
        if(selectedSite is not Site site || closing)return;
        webAttempt?.Cancel();
        using var operation=CancellationTokenSource.CreateLinkedTokenSource(desktopLife.Token);
        webAttempt=operation;
        var ct=operation.Token;
        var proxy=endpoint;
        WebProxy.Content=new TextBlock{Text=proxy==null?ProxyCaption:L("代理 · ","Proxy · ")+proxy,MaxWidth=260,TextTrimming=TextTrimming.CharacterEllipsis};
        WebProxy.ToolTip=ProxyCaption;
        HomeButton.ToolTip=WebDomain.Text=site.Host;
        try
        {
            if(proxy==null)
            {
                WebNotice(L("请设置代理","Set up a proxy"),L("代理配置无效，尚未连接。","Invalid proxy configuration. No connection was made."),true);
                return;
            }
            WebNotice(L("正在检查代理","Checking proxy"),proxy+" → "+site.Host,false);
            try{await proxy.Probe(site.Host,ct);}
            catch(Exception)
            {
                if(ct.IsCancellationRequested)return;
                DisposeView(site);
                WebNotice(L("代理连接未通过","Proxy check failed"),
                    L($"无法通过 {proxy} 安全连接 {site.Host}。请检查代理设置。已停止连接，没有尝试直连。",
                      $"Could not reach {site.Host} securely through {proxy}. Check the proxy settings. No direct connection was attempted."),true);
                return;
            }
            if(ct.IsCancellationRequested)return;
            if(!site.Failed && site.View?.CoreWebView2 is { } existing)
            {
                ShowSite(site);
                if(home)existing.Navigate(site.Url);
                else if(refresh)existing.Reload();
                return;
            }
            DisposeView(site);
            WebNotice(L("正在打开 ","Opening ")+site.Name,site.Host,false);
            await site.Exited.WaitAsync(TimeSpan.FromSeconds(12),ct);
            if(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS")))
                throw new InvalidOperationException();
            var config=new CoreWebView2EnvironmentOptions(proxy.BrowserArguments());
            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Links.DataDir,site.Profile),config);
            if(ct.IsCancellationRequested)return;
            var view=site.View=new WebView2();
            WebHost.Children.Add(view);
            var exited=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            env.BrowserProcessExited+=(_,_)=>exited.TrySetResult();
            await view.EnsureCoreWebView2Async(env);
            if(view!=site.View)return;
            site.Lifetime=exited;
            if(ct.IsCancellationRequested){DisposeView(site);return;}
            WireWebView(view,site);
            ShowSite(site);
            view.CoreWebView2.Navigate(site.Url);
        }
        catch(Exception ex)
        {
            if(ct.IsCancellationRequested)return;
            DisposeView(site);
            bool missing=ex is WebView2RuntimeNotFoundException or DllNotFoundException;
            WebNotice(L("无法启动网页版","Could not start web view"),
                missing?L("请先安装 Microsoft Edge WebView2 运行时。","Install the Microsoft Edge WebView2 Runtime first."):
                L("请检查 WebView2 的运行环境及代理配置，再重试。","Check the WebView2 environment and proxy settings, then retry."),true);
        }
        finally{if(webAttempt==operation)webAttempt=null;}
    }

    void WireWebView(WebView2 view,Site site)
    {
        bool Visible()=>view==site.View && site==selectedSite && WebHost.IsVisible;
        var core=view.CoreWebView2;
        core.Settings.AreHostObjectsAllowed=false;
        core.Settings.IsWebMessageEnabled=false;
        core.Settings.AreDevToolsEnabled=false;
        core.Settings.AreDefaultContextMenusEnabled=false;
        core.Settings.IsBuiltInErrorPageEnabled=false;
        core.LaunchingExternalUriScheme+=(_,args)=>args.Cancel=true;
        core.NewWindowRequested+=(_,args)=>{
            args.Handled=true;
            if(Visible() && args.IsUserInitiated && site.Accepts(args.Uri))core.Navigate(args.Uri);
        };
        core.NavigationStarting+=(_,args)=>{
            if(view!=site.View || !site.Accepts(args.Uri)){args.Cancel=true;return;}
            site.Loading=true;
            if(!Visible())return;
            WebProgress.Visibility=Visibility.Visible;
            WebDomain.Text=new Uri(args.Uri).IdnHost;
        };
        core.HistoryChanged+=(_,_)=>{
            if(!Visible() || site.Failed)return;
            WebBack.IsEnabled=core.CanGoBack;
            WebForward.IsEnabled=core.CanGoForward;
        };
        core.NavigationCompleted+=(_,args)=>{
            if(view!=site.View)return;
            site.Loading=false;
            site.Status=args.HttpStatusCode;
            if(Visible())WebProgress.Visibility=Visibility.Collapsed;
            // A server can return an interactive sign-in or verification page
            // with HTTP 401/403. Keep that HTTPS response visible.
            if(args.IsSuccess || args.HttpStatusCode is 401 or 403 || args.WebErrorStatus==CoreWebView2WebErrorStatus.OperationCanceled)return;
            site.Failed=true;
            if(Visible())WebNotice(L("网页加载失败","Page failed to load"),
                L("请检查代理或网络后重试。不会改用直连。","Check the proxy or network and try again. No direct fallback.")+
                "  "+args.WebErrorStatus+" ("+args.HttpStatusCode+")",true);
        };
        core.ProcessFailed+=(_,args)=>{
            if(view!=site.View || args.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited))return;
            site.Failed=true;
            if(Visible())WebNotice(L("网页进程已退出","Web process stopped"),L("请重新打开网页版。","Retry to open Claude Web."),true);
        };
    }
    void WebBackClick(object s,RoutedEventArgs e){if(selectedSite?.View is {CanGoBack:true} v)v.GoBack();}
    void WebForwardClick(object s,RoutedEventArgs e){if(selectedSite?.View is {CanGoForward:true} v)v.GoForward();}
    void ReloadWeb(object s,RoutedEventArgs e)=>OpenWeb(refresh:true);
    void WebHome(object s,RoutedEventArgs e)=>OpenWeb(home:true);
}
