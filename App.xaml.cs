using System.Windows;

namespace Eleven;

public partial class App : Application
{
    System.Threading.Mutex? mutex;
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if(e.Args.Length==1 && e.Args[0] is "--test-codex" or "--test-codex-turn")
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            Links.ConfigureTestDirectory();
            ApplyLanguage(SystemLanguage);
            try
            {
                await ConnectionProfile.Load();
                await new MainWindow().TestCodex(e.Args[0]=="--test-codex-turn");
                Shutdown(0);
            }
            catch(Exception ex){System.IO.File.AppendAllText("desktop-checks.log",ex.ToString());Shutdown(1);}
            return;
        }
        if(e.Args.Length==1 && e.Args[0] is "--test-web" or "--test-web-live")
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            var live=WebEndpoint.Read(WebEndpoint.Config);
            Links.ConfigureTestDirectory();
            ConnectionProfile.UseFixture();
            ApplyLanguage(SystemLanguage);
            try
            {
                await new MainWindow().TestWeb(live,e.Args[0]=="--test-web-live");
                Shutdown(0);
            }
            catch(Exception ex){System.IO.File.AppendAllText("desktop-checks.log",ex.ToString());Shutdown(1);}
            return;
        }
        if(e.Args is ["--test-download"])
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            Shutdown(await TestReleaseDownload());
            return;
        }
        if(e.Args is ["--apply-update"])
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            Shutdown(await UpdateRunner.RunHelper());
            return;
        }
        if(e.Args.Length==1 && e.Args[0] is "--test" or "--test-remote" or "--test-usage" or "--test-commands" or "--test-panels" or "--test-directories" or "--test-parallel" or "--test-desktop" or "--test-startup" or "--test-updates")
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            Links.ConfigureTestDirectory();
            ApplyLanguage(SystemLanguage);
            RunChecks(e.Args[0]);
            return;
        }
        DesktopOptions prefs;
        bool reset=false;
        try{prefs=DesktopOptions.Load();}
        catch{prefs=new();reset=true;}
        ApplyLanguage(prefs.Language);
        var restart=UpdateRunner.RestartFrom(e.Args);
        if(restart==null && Mutex.TryOpenExisting(UpdateRunner.Gate,out var gate))
        {
            gate.Dispose();
            MessageBox.Show(L("正在更新 Eleven，请稍候。","Eleven is updating. Please wait."),"Eleven");
            Shutdown();return;
        }
        mutex=new System.Threading.Mutex(true,@"Local\ElevenRemoteDesktop",out bool first);
        if(!first){MessageBox.Show(L("Eleven 已在运行，请切换到已有窗口。", "Eleven is already running. Switch to the open window."),"Eleven");Shutdown();return;}
        ShutdownMode=ShutdownMode.OnExplicitShutdown;
        try
        {
            ShutdownMode=ShutdownMode.OnMainWindowClose;
            var window=new MainWindow{needsProfile=true,options=prefs,resumeAfterUpdate=restart?.Chat};
            window.Show();
            restart?.WindowReady();
            _=window.CheckForUpdatesAsync();
            if(reset)window.Notice.Text=L("已使用默认偏好。","Using default preferences.");
            if(restart!=null)
                window.Notice.Text=restart.RolledBack
                    ? L("更新失败，已恢复之前的版本。","Update failed. The previous version was restored.")
                    : L("已更新至 ","Updated to ")+"Eleven v"+ElevenRelease.Installed;
        }
        catch(Exception ex)
        {
            if(restart==null)MessageBox.Show(L("无法初始化远程连接。请检查 SSH 别名及本地配置。\n", "Could not connect. Check your SSH alias and local configuration.\n")+ConnectionProfile.FilePath+"\n"+ex.Message,"Eleven");
            Shutdown(1);
        }
    }
    async void RunChecks(string test)
    {
        bool desktop=test is "--test-panels" or "--test-directories" or "--test-parallel" or "--test-desktop" or "--test-startup" or "--test-updates";
        try {
            if(test is "--test" or "--test-remote" or "--test-desktop" or "--test-updates")ConnectionProfile.UseFixture();
            else await ConnectionProfile.Load();
            if(desktop)await new MainWindow().TestDesktop(test);
            else if(test=="--test-usage")await Checks.Usage();
            else if(test=="--test-commands")await Checks.Commands();
            else await Checks.Run(test=="--test-remote");
            Shutdown(0);
        }
        catch(Exception ex) { System.IO.File.AppendAllText(desktop?"desktop-checks.log":"checks.log",ex.ToString()); Shutdown(1); }
    }
}
