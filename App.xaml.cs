using System.Windows;

namespace Eleven;

public partial class App : Application
{
    System.Threading.Mutex? mutex;
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if(e.Args.Length==1 && e.Args[0] is "--test" or "--test-remote" or "--test-usage" or "--test-commands" or "--test-panels" or "--test-directories" or "--test-parallel" or "--test-desktop" or "--test-startup")
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            if(e.Args[0]=="--test-startup")Links.ConfigureTestDirectory();
            RunChecks(e.Args[0]);
            return;
        }
        mutex=new System.Threading.Mutex(true,@"Local\ElevenRemoteDesktop",out bool first);
        if(!first){MessageBox.Show("Eleven 已在运行，请切换到已有窗口。","Eleven");Shutdown();return;}
        ShutdownMode=ShutdownMode.OnExplicitShutdown;
        try
        {
            await ConnectionProfile.Load();
            ShutdownMode=ShutdownMode.OnMainWindowClose;
            new MainWindow().Show();
        }
        catch(Exception ex)
        {
            MessageBox.Show("无法初始化远程连接。请检查 SSH 别名及本地配置。\n"+ConnectionProfile.FilePath+"\n"+ex.Message,"Eleven");
            Shutdown(1);
        }
    }
    async void RunChecks(string test)
    {
        bool desktop=test is "--test-panels" or "--test-directories" or "--test-parallel" or "--test-desktop" or "--test-startup";
        try {
            if(test is "--test" or "--test-remote" or "--test-desktop")ConnectionProfile.UseFixture();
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
