using System.IO;
using System.Text.RegularExpressions;
using System.Diagnostics;

namespace Eleven;

internal static class Links
{
    public static string DataDir {get;private set;}=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Eleven");
    internal static void ConfigureTestDirectory()=>DataDir=Path.Combine(Environment.CurrentDirectory,"bin","isolated-"+Guid.NewGuid().ToString("N"));
    static IEnumerable<KeyValuePair<string,string>> Shares=>ConnectionProfile.Current.Shares.OrderByDescending(p=>p.Key.Length);
    static readonly HashSet<string> Documents=new(
        ".txt .pdf .png .jpg .jpeg .gif .bmp .webp .tiff .docx .xlsx .pptx .csv .mp3 .wav .mp4 .mov .md .log .json .xml .yaml .yml .toml .ini .rst .tsv .cs .cpp .c .java .py .js .ts .css .sql .go .rs .sh .h .html .htm".Split(' '),
        StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> TextFiles=new(
        ".md .log .json .xml .yaml .yml .toml .ini .rst .tsv .cs .cpp .c .java .py .js .ts .css .sql .go .rs .sh .h .html .htm".Split(' '),
        StringComparer.OrdinalIgnoreCase);
    public static string? Web(string value)
    {
        if(!Regex.IsMatch(value,@"^https?://",RegexOptions.IgnoreCase) || value.Any(char.IsControl) || value.Contains('\\')) return null;
        return Uri.TryCreate(value,UriKind.Absolute,out var url) && url.Host.Length>0 && url.UserInfo=="" ? url.AbsoluteUri : null;
    }

    public static string? Resolve(string value,string folder)
    {
        if(value.StartsWith("file:///",StringComparison.OrdinalIgnoreCase)) value=value[7..];
        if(value.StartsWith("sandbox:/",StringComparison.OrdinalIgnoreCase)) value=value[8..];
        value=Regex.Replace(value,@"(#L\d+(?:-L?\d+)?|:\d+(?::\d+)?)$","");
        value=Uri.UnescapeDataString(value);
        if(value=="~" || value.StartsWith("~/")) value=Remote.Home+value[1..];
        if(value.Length==0 || value.StartsWith("//") || value.StartsWith("#") || value.Any(char.IsControl) ||
            value.IndexOfAny(['\\',':','*','?','"','<','>','|'])>=0) return null;
        if(!value.StartsWith('/')) value=folder.TrimEnd('/')+"/"+value;
        List<string> parts=[];
        foreach(string part in value.Split('/',StringSplitOptions.RemoveEmptyEntries))
        {
            if (part==".") continue;
            if (part=="..") { if(parts.Count==0) return null; parts.RemoveAt(parts.Count-1); continue; }
            if(part.EndsWith('.') || part.EndsWith(' ') || Regex.IsMatch(part,@"^(CON|AUX|NUL|PRN|COM[0-9]|LPT[0-9])(\.|$)",RegexOptions.IgnoreCase)) return null;
            parts.Add(part);
        }
        return "/"+string.Join('/',parts);
    }
    [System.Runtime.InteropServices.DllImport("mpr.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int WNetGetConnection(string drive,System.Text.StringBuilder remote,ref int length);
    public static string? ToLinux(string input)
    {
        string path=input.Trim().Trim('"').Replace('/','\\');
        if(path.StartsWith("file://",StringComparison.OrdinalIgnoreCase))return null;
        if(Regex.IsMatch(path,@"^[A-Za-z]:\\"))
        {
            int size=2048;
            var remote=new System.Text.StringBuilder(size);
            if(WNetGetConnection(path[..2],remote,ref size)!=0)return null;
            path=remote.ToString()+path[2..];
        }
        foreach(var (root,share) in Shares.OrderByDescending(p=>p.Value.Length))
        {
            if(path.Equals(share,StringComparison.OrdinalIgnoreCase))return root;
            if(!path.StartsWith(share+"\\",StringComparison.OrdinalIgnoreCase))continue;
            string suffix=path[share.Length..].Replace('\\','/');
            if(suffix.Split('/').Any(p=>p=="..")||suffix.Any(char.IsControl))return null;
            return root+suffix;
        }
        return null;
    }
    public static string ConvertShares(string text)
    {
        if(!text.Contains('\\'))return text;
        return Regex.Replace(text,@"(?<![\w\\])(?:\\\\|[a-zA-Z]:\\)[^\r\n""<>|，。；！？）\x60]+",m=>{
            string raw=m.Value.TrimEnd(' ',')',',',';');
            return ToLinux(raw) is string mapped?mapped+m.Value[raw.Length..]:m.Value;
        });
    }
    public static string? Map(string path)
    {
        foreach(var (root,share) in Shares)
            if (path==root || path.StartsWith(root+"/",StringComparison.Ordinal))
                return share+path[root.Length..].Replace('/','\\');
        return null;
    }
    public static void Browse(string url)
    {
        var web=Web(url) ?? throw new IOException(L("仅支持 HTTP 和 HTTPS 网页。", "Only HTTP and HTTPS links are supported."));
        Process.Start(new ProcessStartInfo(web){UseShellExecute=true});
    }
    public static void OpenDocument(string path,bool directory=false)
    {
        if(directory) {
            var info=new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")){UseShellExecute=false};
            info.ArgumentList.Add(path);
            Process.Start(info);
            return;
        }
        string ext=Path.GetExtension(path);
        if(!Documents.Contains(ext) || TextFiles.Contains(ext))
        {
            var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"notepad.exe")){UseShellExecute=false};
            info.ArgumentList.Add(path);
            Process.Start(info);
        }
        else Process.Start(new ProcessStartInfo(path){ UseShellExecute=true,Verb="open" });
    }

    public static async Task<string> Cache(string path)
    {
        byte[] bytes=await Remote.ReadFile(path);
        string dir=Path.Combine(DataDir,"Copies",Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file=Path.Combine(dir,Path.GetFileName(path));
        await File.WriteAllBytesAsync(file,bytes);
        File.SetAttributes(file,FileAttributes.ReadOnly);
        return file;
    }
}
