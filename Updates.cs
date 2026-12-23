using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Eleven;

internal sealed partial record ElevenRelease(Version Version, string Tag)
{
    const string Endpoint = "https://api.github.com/repos/lessonwill/Eleven/releases/latest";
    internal static readonly Version Installed = new(typeof(App).Assembly.GetName().Version!.ToString(3));
    internal bool IsNewer => Version > Installed;
    internal string Page => "https://github.com/lessonwill/Eleven/releases/tag/" + Uri.EscapeDataString(Tag);

    static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(15),
        MaxResponseContentBufferSize = 1024 * 1024
    };

    internal static async Task<ElevenRelease> LatestAsync(CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Endpoint);
        request.Headers.UserAgent.ParseAdd("Eleven/" + Installed);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.CacheControl = new() { NoCache = true };
        using var response = await Client.SendAsync(request, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
    }

    internal static ElevenRelease Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False ||
            !root.TryGetProperty("prerelease", out var preview) || preview.ValueKind != JsonValueKind.False ||
            !root.TryGetProperty("tag_name", out var tagValue) || tagValue.ValueKind != JsonValueKind.String)
            throw new InvalidDataException();

        // Only open this project's page for a stable version. Never launch URLs from response fields.
        string tag = tagValue.GetString()!;
        var match = Regex.Match(tag, @"\A[vV]?([0-9]{1,9}\.[0-9]{1,9}\.[0-9]{1,9})(?:\+[a-zA-Z0-9.-]{1,64})?\z");
        if (!match.Success || !Version.TryParse(match.Groups[1].Value, out var version))
            throw new InvalidDataException();
        return new(version, tag) { Package=ReadPackage(root) };
    }
}

public partial class MainWindow
{
    enum UpdateState { Idle, Checking, Checked, NetworkError, TimedOut, RateLimited, InvalidResponse }
    UpdateState updateState;
    ElevenRelease? latestRelease;
    bool updateDismissed;
    Action? paintUpdateSettings;
    Func<CancellationToken, Task<ElevenRelease>> fetchRelease = ElevenRelease.LatestAsync;

    internal async Task CheckForUpdatesAsync()
    {
        if (closing || InstallBusy || updateState == UpdateState.Checking) return;
        installError=null;
        updateState = UpdateState.Checking;
        PaintUpdates();
        var token = desktopLife.Token;
        try
        {
            // Keep network and system proxy discovery off the WPF dispatcher.
            var release = await Task.Run(() => fetchRelease(token), token);
            if (closing) return;
            latestRelease = release;
            updateDismissed = false;
            updateState = UpdateState.Checked;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (OperationCanceledException) { updateState = UpdateState.TimedOut; }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden)
        {
            updateState = UpdateState.RateLimited;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            updateState = UpdateState.InvalidResponse;
        }
        catch (Exception) { updateState = UpdateState.NetworkError; }
        if (!closing) PaintUpdates();
    }

    void PaintUpdates()
    {
        bool available = latestRelease?.IsNewer == true;
        UpdateBanner.Visibility = available && !updateDismissed ? Visibility.Visible : Visibility.Collapsed;
        if (available)
        {
            UpdateMessage.Text = L($"发现新版本 v{latestRelease!.Version}，当前为 v{ElevenRelease.Installed}",
                                   $"Eleven v{latestRelease!.Version} is available. You have v{ElevenRelease.Installed}.");
            UpdateLink.Content = L("查看新版", "View release");
            UpdateLink.ToolTip = latestRelease.Page;
            UpdateLink.Visibility=InstallBusy?Visibility.Collapsed:Visibility.Visible;
            InstallNow.Content=L("立即更新","Update now");
            InstallNow.Visibility=CanInstall && !InstallBusy?Visibility.Visible:Visibility.Collapsed;
            InstallNow.IsEnabled=updateState!=UpdateState.Checking;
            InstallNow.ToolTip=L("自动下载、校验并安装，然后重启 Eleven","Download, verify, install and restart Eleven");
            UpdateLater.Content = InstallBusy?L("取消下载","Cancel download"):L("稍后", "Later");
            UpdateLater.Visibility=updateHandoff?Visibility.Collapsed:Visibility.Visible;
            if(InstallBusy || installError!=null)UpdateMessage.Text=InstallStatus();
        }
        paintUpdateSettings?.Invoke();
    }

    void DismissUpdate(object sender, RoutedEventArgs e)
    {
        if(InstallBusy){if(!updateHandoff)installing!.Cancel();return;}
        updateDismissed = true;
        PaintUpdates();
    }

    void OpenUpdate(object sender, RoutedEventArgs e)
    {
        if (latestRelease is not { IsNewer: true } release) return;
        try { Links.Browse(release.Page); }
        catch (Exception)
        {
            MessageBox.Show(this, L("无法打开浏览器，请访问以下地址。", "Could not open the browser. Visit this address.") +
                "\n\n" + release.Page, "Eleven", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    string UpdateStatus() => updateState switch
    {
        UpdateState.Checking => L("正在检查 GitHub Releases…", "Checking GitHub Releases…"),
        UpdateState.Checked when latestRelease?.IsNewer == true =>
            L($"有新版本 v{latestRelease.Version} 可用。", $"Version {latestRelease.Version} is available."),
        UpdateState.Checked => L("已是最新版本。", "You're up to date."),
        UpdateState.TimedOut => L("检查超时，请重试。", "Update check timed out. Try again."),
        UpdateState.RateLimited => L("GitHub 限制了请求，请稍后再试。", "GitHub limited this request. Try again later."),
        UpdateState.InvalidResponse => L("无法识别正式版本，请稍后再试。", "Could not verify the release version. Try again later."),
        UpdateState.NetworkError => L("无法连接 GitHub，请检查网络后重试。", "Cannot reach GitHub. Check your connection and retry."),
        _ => L("启动时自动检查 GitHub 上的正式版本。", "Checks GitHub for stable releases at startup.")
    };

    Border CreateUpdateSettings()
    {
        var panel = new DockPanel();
        var check = new Button { Name="CheckUpdates", Padding=new Thickness(12,7,12,7), VerticalAlignment=VerticalAlignment.Center };
        check.Click += async (_,_) => await CheckForUpdatesAsync();
        var view = new Button { Name="ViewRelease", Margin=new Thickness(0,0,5,0), VerticalAlignment=VerticalAlignment.Center };
        view.Click += (s,e)=>{if(CanInstall)InstallUpdate(s,e);else OpenUpdate(s,e);};
        var label = new TextBlock { Text=$"Eleven v{ElevenRelease.Installed}", FontWeight=FontWeights.SemiBold };
        var status = new TextBlock { Name="UpdateStatusText", Margin=new Thickness(0,3,0,0), FontSize=13, TextWrapping=TextWrapping.Wrap };
        var info = new StackPanel { Margin=new Thickness(0,0,8,0), Children={label,status} };
        DockPanel.SetDock(check,Dock.Right);
        DockPanel.SetDock(view,Dock.Right);
        panel.Children.Add(check);
        panel.Children.Add(view);
        panel.Children.Add(info);
        var section = new Border { Margin=new Thickness(4,18,4,0), BorderThickness=new Thickness(0,1,0,0),
            Padding=new Thickness(0,14,0,0), Child=panel };
        paintUpdateSettings = () =>
        {
            section.BorderBrush = Resource("Edge");
            status.Foreground = latestRelease?.IsNewer == true ? Resource("Teal") : MutedBrush;
            status.Text = (InstallBusy || installError!=null)?InstallStatus():UpdateStatus();
            check.Background = Soft;
            check.IsEnabled = !InstallBusy && updateState != UpdateState.Checking;
            check.Content = L("检查更新", "Check for updates");
            view.Visibility = !InstallBusy && latestRelease?.IsNewer == true ? Visibility.Visible : Visibility.Collapsed;
            view.IsEnabled=updateState!=UpdateState.Checking;
            view.Content = CanInstall?L("立即更新","Update now"):L("查看新版", "View release");
            view.ToolTip = CanInstall?InstallNow.ToolTip:latestRelease?.Page;
            view.Foreground = Resource("Teal");
        };
        return section;
    }
}
