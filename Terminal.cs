using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Eleven;

internal static class TerminalOutput
{
    static readonly string[] palette=["#161B21","#FF929B","#85D29C","#F4C581","#80BAFC","#C3A0F5","#84D9DF","#DCE4E7",
        "#A2ADB4","#FF9F99","#A7EB9A","#F8DB93","#97BDFF","#E2B4FF","#95EAE5","#FFFFFF"];
    static Brush Hex(string s)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(s));
    static Brush ColorAt(int n)
    {
        if(n<16)return Hex(palette[Math.Max(0,n)]);
        if(n>=232){byte g=(byte)Math.Clamp(8+(n-232)*10,0,255);return new SolidColorBrush(Color.FromRgb(g,g,g));}
        byte Channel(int c)=>(byte)(c==0?0:55+40*c);
        n-=16;return new SolidColorBrush(Color.FromRgb(Channel(n/36),Channel(n/6%6),Channel(n%6)));
    }
    static readonly Regex Sgr=new(@"\x1B\[([0-9;:]*)m",RegexOptions.Compiled);
    public static string Strip(string s)=>Sgr.Replace(s,"");
    public static RichTextBox Screen(string raw,Format? format=null)
    {
        var area=Format.Area();
        area.FontSize=13.5;area.FontFamily=new FontFamily("Consolas, Segoe UI Symbol, Microsoft YaHei UI");
        area.Background=Hex("#192127");area.Foreground=Hex("#E3E9E9");
        area.HorizontalScrollBarVisibility=ScrollBarVisibility.Auto;
        area.AcceptsTab=false;
        area.Padding=new Thickness(12,11,12,11);
        var doc=new FlowDocument{PagePadding=new Thickness(0),TextAlignment=TextAlignment.Left,PageWidth=675};
        var p=new Paragraph{Margin=new Thickness(0),LineHeight=19,LineStackingStrategy=LineStackingStrategy.BlockLineHeight};
        doc.Blocks.Add(p);
        Brush? fg=null,bg=null;
        bool bold=false,dim=false,underline=false,inverse=false;
        void Write(string text)
        {
            if(text=="")return;
            var span=new Span{FontWeight=bold?FontWeights.Bold:FontWeights.Normal,Foreground=inverse?bg??area.Background:dim?Hex("#A8B6BB"):fg??area.Foreground,
                Background=inverse?fg??area.Foreground:bg};
            if(underline)span.TextDecorations=TextDecorations.Underline;
            if(format==null)span.Inlines.Add(new Run(text));else format.TerminalText(span.Inlines,text);
            p.Inlines.Add(span);
        }
        int start=0;
        foreach(Match m in Sgr.Matches(raw))
        {
            Write(raw[start..m.Index]);start=m.Index+m.Length;
            var a=m.Groups[1].Value.Split(';',':').Select(s=>int.TryParse(s,out var i)?i:0).ToArray();
            for(int i=0;i<a.Length;i++)
            {
                int n=a[i];
                if(n==0){fg=bg=null;bold=dim=underline=inverse=false;}
                else if(n==1)bold=true;
                else if(n==2)dim=true;
                else if(n==4)underline=true;
                else if(n==7)inverse=true;
                else if(n==22)bold=dim=false;
                else if(n==24)underline=false;
                else if(n==27)inverse=false;
                else if(n==39)fg=null;
                else if(n==49)bg=null;
                else if(n is >=30 and <=37 or >=90 and <=97)fg=ColorAt(n>=90?n-82:n-30);
                else if(n is >=40 and <=47 or >=100 and <=107)bg=ColorAt(n>=100?n-92:n-40);
                else if(n is 38 or 48 && i+2<a.Length)
                {
                    Brush? b=null;
                    if(a[i+1]==5){b=ColorAt(Math.Clamp(a[i+2],0,255));i+=2;}
                    else if(a[i+1]==2 && i+4<a.Length){b=new SolidColorBrush(Color.FromRgb((byte)a[i+2],(byte)a[i+3],(byte)a[i+4]));i+=4;}
                    if(n==38)fg=b;else bg=b;
                }
            }
        }
        Write(raw[start..]);area.Document=doc;
        return area;
    }

    public static FrameworkElement Context(JsonElement report,string raw)
    {
        static long Num(JsonElement e,string key)=>e.TryGetProperty(key,out var n)&&n.TryGetInt64(out long r)?r:0;
        static string Count(long n)=>n>=1000000?$"{n/1000000d:0.##}m":n>=1000?$"{n/1000d:0.#}k":n.ToString();
        var max=Math.Max(1,Num(report,"raw_max_tokens"));
        var total=Num(report,"total_tokens");
        var rows=report.GetProperty("categories").EnumerateArray().ToList();
        var lines=new List<string>{"\x1b[1mContext usage\x1b[0m",Remote.Field(report,"model"),
            $"{Count(total)}/{Count(max)} tokens ({Num(report,"percentage")}%)","","\x1b[1mEstimated tokens by category\x1b[0m"};
        List<string> cells=[];
        double allocated=0;
        int[] shades=[94,93,95,96,92,91];
        int idx=0;
        foreach(var category in rows.OrderBy(x=>Remote.Field(x,"kind") switch {"free"=>1,"buffer"=>2,_=>0}))
        {
            string kind=Remote.Field(category,"kind");
            string symbol=kind=="free"?"□":kind=="buffer"?"▧":"■";
            long tokens=Num(category,"tokens");
            double percent=100d*tokens/max;
            int color=kind=="free"?90:kind=="buffer"?37:shades[idx++%shades.Length];
            string icon=$"\x1b[{color}m{symbol}\x1b[0m";
            allocated+=percent;
            while(cells.Count<Math.Round(allocated) && cells.Count<100)cells.Add(icon);
            lines.Add($"{icon} {Remote.Field(category,"name")}: {Count(tokens)} ({percent:0.#}%)");
        }
        while(cells.Count<100)cells.Add(" ");
        string GridRow(int n)=>n<10?string.Join(" ",cells.Skip(n*10).Take(10)):new string(' ',19);
        var block=new StackPanel();
        block.Children.Add(Screen(string.Join("\n",Enumerable.Range(0,Math.Max(10,lines.Count)).Select(i=>GridRow(i)+"    "+(i<lines.Count?lines[i]:"")))));
        block.Children.Add(new Expander{Header=L("查看 CLI 原始明细", "View raw CLI details"),Content=Screen(raw),Margin=new Thickness(0,8,0,0)});
        return block;
    }
}

internal static partial class Remote
{
    internal static async Task InlinePipe(Chat chat,string command,Action<string,string[],string> render,
        Action<StreamWriter?> connect,CancellationToken ct)
    {
        using var p=Process.Start(StartInfo(Command))??throw new IOException(L("无法启动 OpenSSH", "Could not start OpenSSH."));
        using var cancel=ct.Register(()=>Kill(p));
        var error=p.StandardError.ReadToEndAsync();
        try
        {
            await p.StandardInput.WriteLineAsync(Code.Value+JsonSerializer.Serialize(new {action="interact",folder=chat.Folder,mode=chat.Prefs.Mode,session=chat.Id,resume=chat.Resume,prefs=chat.Prefs,command}));
            await p.StandardInput.FlushAsync(ct);
            while(await p.StandardOutput.ReadLineAsync(ct) is string line)
            {
                if(!line.StartsWith('{'))continue;
                using var doc=JsonDocument.Parse(line);
                CheckError(doc.RootElement);
                if(!Guid.TryParse(Field(doc.RootElement,"Session"),out var sid) || sid!=chat.Id)throw new ServerError(L("会话 ID 不一致", "Session ID mismatch"));
                string frame=Field(doc.RootElement,"Screen");
                connect(p.StandardInput);
                var tabs=doc.RootElement.TryGetProperty("Tabs",out var labels)?labels.Deserialize<string[]>():null;
                render(frame,tabs??[],Field(doc.RootElement,"Selected"));
            }
            await p.WaitForExitAsync(ct);
            if(p.ExitCode!=0)throw new IOException((await error).Trim());
        }
        finally{connect(null);Kill(p);}
    }
}
