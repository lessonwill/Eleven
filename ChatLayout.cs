using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Eleven;

public partial class MainWindow
{
    const double MinimumRail=224,MaximumRail=620;
    static double ValidWidth(double value)=>Math.Clamp(value,MinimumRail,MaximumRail);

    void SetRailVisible(bool show)
    {
        Rail.MinWidth=show?MinimumRail:0;
        Rail.Width=new GridLength(show?ValidWidth(options.ClaudeSidebar):0);
        Side.Visibility=ClaudeGrip.Visibility=show?Visibility.Visible:Visibility.Collapsed;
    }

    void InitSidebars()
    {
        SetRailVisible(!Prefs.Focus);
        CxRail.Width=new GridLength(ValidWidth(options.CodexSidebar));
    }

    void FitSidebars(object sender,SizeChangedEventArgs args)
    {
        // Set a temporary cap only. Widening the window brings the preferred width back.
        double cap=Math.Clamp(args.NewSize.Width-525,MinimumRail,MaximumRail);
        Rail.MaxWidth=CxRail.MaxWidth=cap;
    }

    void RememberRail(GridSplitter grip)
    {
        var column=grip==ClaudeGrip?Rail:CxRail;
        double width=ValidWidth(column.Width.Value);
        if(grip==ClaudeGrip)options.ClaudeSidebar=width;
        else options.CodexSidebar=width;
        SaveOptions();
    }
    void RailDragged(object sender,DragCompletedEventArgs e)
    {
        if(!e.Canceled)RememberRail((GridSplitter)sender);
    }
    void RailKey(object sender,KeyEventArgs e)
    {
        if(e.Key is Key.Left or Key.Right)RememberRail((GridSplitter)sender);
    }
    void ResetRail(object sender,MouseButtonEventArgs e)
    {
        if(e.ChangedButton!=MouseButton.Left)return;
        var column=sender==ClaudeGrip?Rail:CxRail;
        column.Width=new GridLength(DesktopOptions.InitialSidebar);
        RememberRail((GridSplitter)sender);
        e.Handled=true;
    }
    static ToolTip SessionTip(string title,string folder,string? id=null)
    {
        var lines=new StackPanel{MaxWidth=480,Margin=new Thickness(3)};
        lines.Children.Add(new TextBlock{Text=title,TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold});
        lines.Children.Add(new TextBlock{Text=folder+(id==null?"":"\n"+id),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,0)});
        return new ToolTip{Content=lines};
    }

    // Both clients use the same layout, including while a reply is streaming.
    Border QuestionBubble(RichTextBox text,string message)
    {
        var measure=new FormattedText(message,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
            new Typeface(text.FontFamily,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal),
            text.FontSize,Brushes.Black,VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var bubble=new Border{CornerRadius=new CornerRadius(18),Padding=new Thickness(16,10,16,10),
            MaxWidth=Math.Clamp(Math.Ceiling(measure.Width)+44,58,574),Child=text};
        bubble.SetResourceReference(Border.BackgroundProperty,"UserBubble");
        var name=new TextBlock{FontSize=12,FontWeight=FontWeights.SemiBold,
            HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,0,6,5)};
        name.SetResourceReference(TextBlock.TextProperty,"Ui.SpeakerYou");
        name.SetResourceReference(TextBlock.ForegroundProperty,"UserLabel");
        var stack=new StackPanel{HorizontalAlignment=HorizontalAlignment.Right,Children={name,bubble}};
        return new Border{Child=stack,Margin=new Thickness(62,18,0,20)};
    }

    WrapPanel AssistantHeader(bool codex)
    {
        var bar=new WrapPanel{Margin=new Thickness(0,1,0,7)};
        var icon=new Border{Width=26,Height=26,CornerRadius=new CornerRadius(8),VerticalAlignment=VerticalAlignment.Center,
            Background=new SolidColorBrush(codex?Color.FromRgb(26,112,93):Color.FromRgb(177,78,47)),
            Child=new TextBlock{Text=codex?">_":"✳",Foreground=Brushes.White,
                FontFamily=new FontFamily(codex?"Consolas":"Segoe UI Symbol"),FontSize=codex?14:18,
                FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center}};
        bar.Children.Add(icon);
        bar.Children.Add(new TextBlock{Text=codex?"Codex":"Claude Code",FontSize=15,FontWeight=FontWeights.SemiBold,
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,9,0)});
        return bar;
    }
}
