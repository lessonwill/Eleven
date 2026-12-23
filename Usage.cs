using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Eleven;

// Legacy /usage replies saved before the interactive Settings panel.
internal static class UsagePanel
{
    static readonly Brush Ink=ColorOf("#26312E"), Subtle=ColorOf("#58655F");
    static readonly FontFamily Mono=new("Consolas, Microsoft YaHei UI");
    static Brush ColorOf(string color)=> (Brush)new BrushConverter().ConvertFromString(color)!;
    static TextBlock Label(string value,bool bold=false,bool muted=false)=>new()
    {
        Text=value, FontFamily=Mono, FontSize=bold?15:14, Foreground=muted?Subtle:Ink,
        FontWeight=bold?FontWeights.Bold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap,
        Margin=new Thickness(0,2,0,2)
    };
    static readonly Regex InlineLimit=new(@"^(?<name>Current (?:session|week[^:]*|day[^:]*)):\s*(?<value>\d+(?:\.\d+)?)%\s*used(?<details>.*)$",RegexOptions.IgnoreCase);
    static readonly Regex BarLine=new(@"^(?<bar>[\s\u2500-\u259F]+)(?<value>\d+(?:\.\d+)?)%\s*used(?<details>.*)$",RegexOptions.IgnoreCase);
    static readonly Regex UsageShare=new(@"^\s*(\d+%)\s{2,}(.+)$");
    static UIElement Meter(string number,string bar)
    {
        var row=new DockPanel{Margin=new Thickness(0,4,0,4),LastChildFill=true};
        var percent=Label(number+"% used");
        percent.Width=94;percent.Margin=new Thickness(14,0,0,0);
        DockPanel.SetDock(percent,Dock.Right);row.Children.Add(percent);
        double used=double.TryParse(number,CultureInfo.InvariantCulture,out double parsed)?Math.Clamp(parsed,0,100):0;
        var track=new Grid{Height=14,VerticalAlignment=VerticalAlignment.Center,ClipToBounds=true,Background=ColorOf("#E0E6E2")};
        track.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(used,GridUnitType.Star)});
        track.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(100-used,GridUnitType.Star)});
        track.Children.Add(new Border{Background=ColorOf(used>=90?"#BD552E":"#497BBA")});
        int marker=bar.IndexOf('┃');
        if(marker>=0)
        {
            var markers=new Grid();
            Grid.SetColumnSpan(markers,2);
            double position=(marker+.5)/Math.Max(1,bar.Length-1);
            markers.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(position,GridUnitType.Star)});
            markers.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1-position,GridUnitType.Star)});
            markers.Children.Add(new Border{Background=ColorOf("#495E72"),Width=2,HorizontalAlignment=HorizontalAlignment.Right});
            track.Children.Add(markers);
        }
        row.Children.Add(track);
        return row;
    }
    public static FrameworkElement Build(Turn t)
    {
        var canvas=new StackPanel();
        var header=new DockPanel{Margin=new Thickness(0,0,0,10)};
        var meta=Label(t.TerminalUsage?L("11 · 用量快照", "11 · Usage snapshot"):L("11 · CLI 摘要", "11 · CLI summary"),false,true);
        meta.FontSize=12;DockPanel.SetDock(meta,Dock.Right);
        header.Children.Add(meta);
        var name=Label("Usage",true);name.Foreground=ColorOf("#95603F");
        header.Children.Add(name);canvas.Children.Add(header);
        var lines=t.Answer.ReplaceLineEndings("\n").Split('\n');
        foreach(var raw in lines)
        {
            string trimmed=raw.Trim();
            if(trimmed==""){canvas.Children.Add(new Border{Height=9});continue;}
            var legacy=InlineLimit.Match(trimmed);
            var bar=BarLine.Match(raw);
            if(legacy.Success || bar.Success)
            {
                var match=legacy.Success?legacy:bar;
                if(legacy.Success)canvas.Children.Add(Label(match.Groups["name"].Value,true));
                canvas.Children.Add(Meter(match.Groups["value"].Value,bar.Groups["bar"].Value));
                var details=match.Groups["details"].Value.Trim(' ','·');
                if(details!="")
                {
                    var parts=details.Split(" · ").OrderByDescending(s=>s.StartsWith("resets",StringComparison.OrdinalIgnoreCase));
                    canvas.Children.Add(Label(string.Join(" · ",parts).Replace("resets ","Resets "),false,true));
                }
                if(legacy.Success)canvas.Children.Add(new Border{Height=8});
                continue;
            }
            var share=UsageShare.Match(raw);
            if(share.Success)
            {
                var row=new DockPanel();
                var ratio=Label(share.Groups[1].Value,true);
                ratio.Width=52;ratio.Foreground=ColorOf("#246858");
                row.Children.Add(ratio);row.Children.Add(Label(share.Groups[2].Value));
                canvas.Children.Add(row);continue;
            }
            bool bold=trimmed.StartsWith("Current ") || trimmed.StartsWith("What's contributing") ||
                trimmed.StartsWith("Last ") || trimmed.StartsWith("Skills,") || trimmed=="Session" || trimmed.StartsWith("Plugin skill");
            bool muted=trimmed.StartsWith("Resets") || trimmed.StartsWith("Approximate") || trimmed.StartsWith("Up to ") || trimmed.StartsWith("Attribution");
            canvas.Children.Add(Label(raw,bold,muted));
        }
        var original=new TextBox{Text=t.Answer,FontFamily=Mono,FontSize=13,IsReadOnly=true,AcceptsReturn=true,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            MaxHeight=480,Padding=new Thickness(10),Margin=new Thickness(0,8,0,0)};
        canvas.Children.Add(new Expander{Header=L("查看原始文本", "View original text"),Content=original,Margin=new Thickness(0,14,0,0),FontSize=13});
        return new Border{Child=canvas,BorderThickness=new Thickness(1),BorderBrush=ColorOf("#DDE3DD"),CornerRadius=new CornerRadius(12),
            Background=ColorOf("#F8FAF7"),Padding=new Thickness(18,14,18,14)};
    }
}
