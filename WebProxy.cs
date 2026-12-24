using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Eleven;

internal sealed record WebEndpoint(string Host,int Port)
{
    internal static readonly WebEndpoint Default=new("127.0.0.1",3128);
    internal static string Config=>Path.Combine(Links.DataDir,"web-proxy.json");
    internal static bool Valid(string? host,int port)=>port is >=1 and <=65535 && host is {Length:>0 and <=253}
        && Regex.IsMatch(host,@"\A[A-Za-z0-9.-]+\z") && host.Split('.').All(part=>part.Length is >0 and <=63
            && !part.StartsWith('-') && !part.EndsWith('-'))
        && Uri.CheckHostName(host) is UriHostNameType.Dns or UriHostNameType.IPv4;
    public override string ToString()=>$"{Host}:{Port}";

    internal static WebEndpoint? Read(string file)
    {
        try
        {
            var endpoint=JsonSerializer.Deserialize<WebEndpoint>(File.ReadAllText(file));
            return endpoint!=null && Valid(endpoint.Host,endpoint.Port)?endpoint:null;
        }
        catch(FileNotFoundException){return Default;}
        catch(DirectoryNotFoundException){return Default;}
        catch(Exception){return null;}
    }

    internal void Save()
    {
        if(!Valid(Host,Port))throw new InvalidDataException();
        Directory.CreateDirectory(Links.DataDir);
        var temp=Config+"."+Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temp,JsonSerializer.Serialize(this));
            File.Move(temp,Config,true);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }

    // Open exactly one TCP connection to the configured proxy. No system
    // proxy lookup, redirects, credentials or alternate/direct route.
    internal async Task Probe(string site,CancellationToken token)
    {
        if(site is not ("claude.ai" or "chatgpt.com"))throw new InvalidDataException();
        if(!Valid(Host,Port))throw new InvalidDataException();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        var ct=timeout.Token;
        using var client=new TcpClient();
        await client.ConnectAsync(Host,Port,ct).ConfigureAwait(false);
        using var stream=client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"CONNECT {site}:443 HTTP/1.1\r\nHost: {site}:443\r\n\r\n"),ct).ConfigureAwait(false);
        var header=new byte[16384];
        for(int count=0;count<header.Length;)
        {
            int n=await stream.ReadAsync(header.AsMemory(count),ct).ConfigureAwait(false);
            if(n==0)break;
            count+=n;
            if(!header.AsSpan(0,count).EndsWith("\r\n\r\n"u8))continue;
            string status=Encoding.ASCII.GetString(header,0,count).Split("\r\n")[0];
            if(!Regex.IsMatch(status,@"^HTTP/1\.[01] 200(?: |$)"))throw new InvalidDataException();
            using var tls=new SslStream(stream);
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{TargetHost=site},ct).ConfigureAwait(false);
            return;
        }
        throw new InvalidDataException();
    }

    internal string BrowserArguments()
    {
        if(!Valid(Host,Port))throw new InvalidDataException();
        return $"--proxy-server=http://{this} --proxy-bypass-list=<-loopback> "+
            $"--host-resolver-rules=\"MAP * ~NOTFOUND, EXCLUDE {Host}\" "+
            "--disable-quic --disable-background-networking --disable-dns-prefetch "+
            "--force-webrtc-ip-handling-policy=disable_non_proxied_udp";
    }
}

public partial class MainWindow
{
    WebEndpoint? endpoint=WebEndpoint.Read(WebEndpoint.Config);
    string ProxyCaption=>L("网页版代理   ·   ","Web proxy   ·   ")+(endpoint?.ToString()??L("请设置","Configure"));

    void EditProxy(object sender,RoutedEventArgs e)
    {
        var dlg=new Window{Owner=this,Title=L("网页版代理","Web proxy"),
            Width=470,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,
            Background=Surface,Foreground=InkBrush,FontFamily=FontFamily,FontSize=14};
        var box=new StackPanel{Margin=new Thickness(24)};
        var form=new DockPanel{Margin=new Thickness(0,14,0,10)};
        var host=new TextBox{Text=endpoint?.Host??"",MaxLength=253,Padding=new Thickness(9,7,9,7)};
        var port=new TextBox{Text=endpoint?.Port.ToString()??"3128",MaxLength=5,Width=82,Padding=host.Padding,Margin=new Thickness(8,0,0,0)};
        DockPanel.SetDock(port,Dock.Right);
        form.Children.Add(port);form.Children.Add(host);
        box.Children.Add(new TextBlock{Text=L("HTTP 代理主机和端口","HTTP proxy host and port"),FontWeight=FontWeights.SemiBold});
        box.Children.Add(form);
        box.Children.Add(new TextBlock{Text=L("用于 ChatGPT 和 Claude 网页版。每次打开前检查代理，失败时不直连。更改代理会重新加载网页，请先保存网页草稿。",
            "For ChatGPT and Claude Web. Eleven checks the proxy before opening and never falls back to a direct connection. Save any web drafts before changing the proxy."),
            Foreground=MutedBrush,TextWrapping=TextWrapping.Wrap,LineHeight=21});
        var error=new TextBlock{Foreground=Brushes.IndianRed,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,8)};
        box.Children.Add(error);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var cancel=ActionButton(L("取消","Cancel"),()=>dlg.DialogResult=false);cancel.IsCancel=true;
        var save=ActionButton(L("保存","Save"),()=>{
            string value=host.Text.Trim();
            if(!int.TryParse(port.Text,out int number) || !WebEndpoint.Valid(value,number))
            {
                error.Text=L("请输入主机名或 IPv4 地址，端口范围为 1–65535。","Enter a hostname or IPv4 address and a port from 1 to 65535.");
                return;
            }
            var change=new WebEndpoint(value,number);
            try{change.Save();}
            catch(Exception){error.Text=L("无法保存代理设置。","Could not save the proxy settings.");return;}
            if(change!=endpoint){StopWeb();endpoint=change;}
            dlg.DialogResult=true;
        },true);
        save.IsDefault=true;
        buttons.Children.Add(cancel);buttons.Children.Add(save);box.Children.Add(buttons);
        dlg.Content=box;
        if(dlg.ShowDialog()==true && webMode)OpenWeb();
    }
}
