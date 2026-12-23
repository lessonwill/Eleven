using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Eleven;

// A profile is local to the Windows user. Never load SSH destinations from an untrusted checkout.
internal sealed class ConnectionProfile
{
    public string HostAlias {get;set;}="11";
    public string Home {get;set;}="";
    public Dictionary<string,string> Shares {get;set;}=new();
    internal static ConnectionProfile Current {get;private set;}=new();
    internal static string FilePath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Eleven","connection.json");

    internal static async Task Load()
    {
        var config=File.Exists(FilePath)
            ?JsonSerializer.Deserialize<ConnectionProfile>(await File.ReadAllTextAsync(FilePath))??throw new InvalidDataException("配置内容为空。")
            :new();
        if(!Regex.IsMatch(config.HostAlias,@"^[a-zA-Z0-9][a-zA-Z0-9_.-]*\z"))
            throw new InvalidDataException("HostAlias 必须是 OpenSSH 主机别名。");
        Current=config;
        if(string.IsNullOrWhiteSpace(config.Home))
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(18));
            await Remote.Run("printf 'ELEVEN_HOME=%s\\n' \"$HOME\"","",line=>{
                if(line.StartsWith("ELEVEN_HOME=/"))config.Home=line["ELEVEN_HOME=".Length..];
            },timeout.Token);
        }
        config.Home=config.Home.TrimEnd('/');
        if(!ValidPath(config.Home))throw new InvalidDataException("请指定 Linux 用户主目录的绝对路径。");
        foreach(var pair in config.Shares)
        {
            if(!ValidPath(pair.Key)||!Regex.IsMatch(pair.Value,@"^\\\\[^\\/:*?""<>|\s]+\\[^\\/:*?""<>|]+(?:\\[^\\/:*?""<>|]+)*\z")||
               pair.Value.Split('\\').Any(p=>p is "." or "..")||pair.Value.Any(char.IsControl))
                throw new InvalidDataException("请检查 Shares 的 Linux 绝对路径与 Windows UNC 路径。");
        }
    }
    static bool ValidPath(string path)=>path.StartsWith('/') && path.Length>1 && !path.EndsWith('/') &&
        !path.Contains("//") && !path.Any(char.IsControl) && !path.Split('/').Any(p=>p is "." or "..");

    internal static void UseFixture()=>Current=new(){
        Home="/home/demo",
        Shares=new(){["/home/demo"]=@"\\files.example.org\demo",["/srv/shared"]=@"\\files.example.org\shared"}
    };
}
