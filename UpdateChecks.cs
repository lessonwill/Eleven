using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace Eleven;

public partial class MainWindow
{
    async Task CheckUpdateControls()
    {
        static ElevenRelease Sample(string tag, bool draft=false, bool prerelease=false) =>
            ElevenRelease.Parse(JsonSerializer.Serialize(new { tag_name=tag, draft, prerelease, html_url="https://example.org/ignored" }));
        static bool Invalid(Func<ElevenRelease> parse)
        {
            try { parse(); return false; }
            catch (Exception ex) when (ex is InvalidDataException or JsonException) { return true; }
        }
        var local = ElevenRelease.Installed;
        var next = Sample($"v{local.Major}.{local.Minor+10}.0");
        AssertDesktop(next.IsNewer && !Sample(local.ToString()).IsNewer && !Sample("v0.0.1").IsNewer
            && !Sample($"v{local}+build").IsNewer, "Numeric comparison, equal builds and older releases");
        AssertDesktop(Invalid(()=>Sample(next.Tag,true)) && Invalid(()=>Sample(next.Tag,false,true))
            && Invalid(()=>Sample(next.Tag+"-rc.1")) && Invalid(()=>Sample(next.Tag+"/download"))
            && Invalid(()=>ElevenRelease.Parse("{}")) && Invalid(()=>ElevenRelease.Parse("invalid")),
            "Ignore drafts, previews and invalid metadata");
        AssertDesktop(next.Page=="https://github.com/lessonwill/Eleven/releases/tag/"+next.Tag, "Fixed project link");

        var original = fetchRelease;
        var chat = current;
        Prompt.Text="draft";
        var response = new TaskCompletionSource<ElevenRelease>(TaskCreationOptions.RunContinuationsAsynchronously);
        int requests = 0;
        fetchRelease = token => { Interlocked.Increment(ref requests); return response.Task.WaitAsync(token); };
        var pending = CheckForUpdatesAsync();
        await CheckForUpdatesAsync();
        Appearance.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var box = (StackPanel)((ScrollViewer)ToolContent.Child).Content;
        var panel = (DockPanel)box.Children.OfType<Border>().Single().Child;
        var check = panel.Children.OfType<Button>().Single(b=>b.Name=="CheckUpdates");
        var view = panel.Children.OfType<Button>().Single(b=>b.Name=="ViewRelease");
        AssertDesktop(!check.IsEnabled && updateState==UpdateState.Checking, "Manual check disabled during startup request");
        response.SetResult(next);
        await pending;
        AssertDesktop(requests==1 && check.IsEnabled && view.Visibility==Visibility.Visible
            && UpdateBanner.Visibility==Visibility.Visible && UpdateMessage.Text.Contains(next.Version.ToString())
            && UpdateLink.ToolTip as string==next.Page, "One request and a non-modal release banner");
        var choices = box.Children.OfType<System.Windows.Controls.Primitives.UniformGrid>().Single();
        void SetLanguage(string language) => choices.Children.OfType<Button>()
            .Single(b=>b.Tag as string==language).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        SetLanguage(SimplifiedChinese);
        AssertDesktop(UpdateMessage.Text.Contains("发现新版本") && check.Content as string=="检查更新"
            && UpdateLater.Content as string=="稍后" && view.Content as string=="查看新版","Chinese update controls");
        Checks.Render(Frame,"update-settings-zh.png");
        SetLanguage(English);
        AssertDesktop(UpdateMessage.Text.Contains("is available") && check.Content as string=="Check for updates"
            && UpdateLater.Content as string=="Later" && view.Content as string=="View release","English update controls");
        Checks.Render(Frame,"update-settings.png");
        SetLanguage(SystemLanguage);
        UpdateLater.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        AssertDesktop(UpdateBanner.Visibility==Visibility.Collapsed && view.Visibility==Visibility.Visible,
            "Later leaves the release accessible in settings");

        fetchRelease = _ => Task.FromResult(Sample(local.ToString()));
        check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(()=>updateState!=UpdateState.Checking,"manual update",5);
        AssertDesktop(updateState==UpdateState.Checked && view.Visibility==Visibility.Collapsed
            && UpdateBanner.Visibility==Visibility.Collapsed && check.IsEnabled, "Manual check and current version");
        foreach(var (error,state) in new (Exception,UpdateState)[] {
            (new HttpRequestException(),UpdateState.NetworkError),
            (new TaskCanceledException(),UpdateState.TimedOut),
            (new HttpRequestException("limited",null,HttpStatusCode.TooManyRequests),UpdateState.RateLimited),
            (new InvalidDataException(),UpdateState.InvalidResponse)
        })
        {
            fetchRelease = _ => Task.FromException<ElevenRelease>(error);
            await CheckForUpdatesAsync();
            AssertDesktop(updateState==state && check.IsEnabled && UpdateBanner.Visibility==Visibility.Collapsed,
                "Non-blocking update failure "+state);
        }
        fetchRelease = _ => Task.FromResult(next);
        check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ExitTool();
        await Until(()=>updateState!=UpdateState.Checking,"retry",5);
        AssertDesktop(UpdateBanner.Visibility==Visibility.Visible && current==chat && Prompt.Text=="draft",
            "Retry after closing settings preserves chat and draft");
        Checks.Render(Frame,"update-banner.png");
        Prompt.Clear();
        fetchRelease=original;
        latestRelease=null;
        updateState=UpdateState.Idle;
        PaintUpdates();
    }
}
