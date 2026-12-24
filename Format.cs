using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Block=Markdig.Syntax.Block;
using Inline=System.Windows.Documents.Inline;
using Paragraph=System.Windows.Documents.Paragraph;

namespace Eleven;
internal sealed class Format(string folder, Action<string> open)
{
    static readonly Regex targets=new(@"「/[^」\r\n]+」|(?i:https?://)[^\s<>""'“”‘’。，；！？、）]+|(?<![\p{L}\p{N}_:/])(?:(?:file://|sandbox:|~|\.\.?)?/(?!/))[^\s<>""'“”‘’。，；！？、（）\[\]{}]+",RegexOptions.Compiled);
    public static RichTextBox Area()
    {
        var view=new RichTextBox{
            Background=Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(0),
            IsReadOnly=true,IsDocumentEnabled=true,FontSize=16,IsUndoEnabled=false,
            VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI")
        };
        view.SetResourceReference(Control.ForegroundProperty,"Ink");
        return view;
    }
    public Action<string>? PickCommand {get;set;}
    Inline Link(string label,string raw)
    {
        string? web=Links.Web(raw);
        string? path=web==null ? Links.Resolve(raw,folder):null;
        if(web==null && path==null) return new Run(label);
        var link=new Hyperlink(new Run(label)) {ToolTip=web ?? Links.Map(path!) ?? ("SSH · 11  "+path)};
        link.SetResourceReference(TextElement.ForegroundProperty,"MessageLink");
        if(path!=null)
        {
            var menu=new ContextMenu();
            void CopyItem(string title,string target)
            {
                var item=new MenuItem{Header=title,ToolTip=target};
                item.Click+=(_,_)=>{try{Clipboard.SetText(target);}catch(Exception e){MessageBox.Show(e.Message,"Eleven");}};
                menu.Items.Add(item);
            }
            CopyItem(L("复制 Linux 路径", "Copy Linux path"),path);
            if(Links.Map(path) is string share)CopyItem(L("复制 Windows 路径", "Copy Windows path"),share);
            link.ContextMenu=menu;
        }
        link.Click+=(_,_)=>open(raw);
        return link;
    }
    public void TerminalText(InlineCollection dest,string s)=>Text(dest,s,false,true);
    void Text(InlineCollection dest,string s,bool code=false,bool terminal=false)
    {
        if(code && (s.StartsWith('/') || s.StartsWith("~/") || s.StartsWith("./") || s.StartsWith("file:///")) && !s.Contains('\n') && !s.Contains(" --"))
        {
            dest.Add(Link(s,s)); return;
        }
        int start=0;
        foreach(Match m in targets.Matches(s))
        {
            if(m.Index>start) dest.Add(new Run(s[start..m.Index]));
            if(m.Value.StartsWith("「/")){dest.Add(Link(m.Value,m.Value[1..^1]));start=m.Index+m.Length;continue;}
            string value=m.Value.TrimEnd('.',',',';',':','!','?',']','\u0060','*');
            while(value.EndsWith(')') && value.Count(c=>c==')')>value.Count(c=>c=='(')) value=value[..^1];
            if(terminal && PickCommand!=null && Regex.IsMatch(value,@"^/[a-zA-Z0-9][a-zA-Z0-9_:-]*$"))
            {
                var command=new Hyperlink(new Run(value)){Foreground=Brushes.Aquamarine,ToolTip=L("填入输入框", "Insert into message")};
                command.Click+=(_,_)=>PickCommand(value);
                dest.Add(command);
            }
            else if(value is "/-" or "/→" or "/↓" || Regex.IsMatch(value,@"^/[a-zA-Z0-9][a-zA-Z0-9_:-]*$") && value is not ("/tmp" or "/home" or "/mnt" or "/etc" or "/opt" or "/usr" or "/var"))
                dest.Add(new Run(value));
            else {
                var link=Link(value,value);
                if(terminal && link is Hyperlink)link.Foreground=Brushes.Aquamarine;
                dest.Add(link);
            }
            start=m.Index+value.Length;
        }
        if(start<s.Length) dest.Add(new Run(s[start..]));
    }
    void Inlines(InlineCollection dest,ContainerInline parent)
    {
        foreach(var item in parent)
            switch(item)
            {
                case HtmlInline html: dest.Add(new Run(html.Tag));break;
                case LiteralInline lit: Text(dest,lit.Content.ToString()); break;
                case LineBreakInline: dest.Add(new LineBreak());break;
                case LinkInline l:
                    var label=string.Concat(l.Select(i=>i is CodeInline c?c.Content:i.ToString()));
                    dest.Add(Link(string.IsNullOrEmpty(label)?l.Url??"":label,l.Url??"")); break;
                case AutolinkInline a: dest.Add(Link(a.Url,a.Url));break;
                case CodeInline c:
                    var span=new Span{FontFamily=new FontFamily("Consolas, Microsoft YaHei UI"),FontSize=15};
                    span.SetResourceReference(TextElement.BackgroundProperty,"Soft");
                    Text(span.Inlines,c.Content,true); dest.Add(span);break;
                case EmphasisInline e:
                    Span em=e.DelimiterCount==2?new Bold():new Italic();
                    Inlines(em.Inlines,e);dest.Add(em);break;
                case ContainerInline nested: Inlines(dest,nested);break;
                default: dest.Add(new Run(item.ToString()));break;
            }
    }
    void Append(FlowDocument doc,Block b,string prefix="",int indent=0)
    {
        var p=new Paragraph{Margin=new Thickness(indent,3,0,6),LineHeight=26};
        if(prefix!="") p.Inlines.Add(new Bold(new Run(prefix)));
        switch(b)
        {
            case ListBlock list:
                int i=int.TryParse(list.OrderedStart,out int first)?first:1;
                foreach(var child in list) Append(doc,child,list.IsOrdered ? (i++)+".  " : "•  ",indent+10);
                return;
            case ContainerBlock group:
                foreach(var child in group) {Append(doc,child,group is QuoteBlock?"│  ":prefix,indent);prefix="";}
                return;
            case CodeBlock code:
                p.SetResourceReference(TextElement.BackgroundProperty,"Soft");p.Padding=new Thickness(12,8,12,8);p.FontFamily=new FontFamily("Consolas, Microsoft YaHei UI");
                p.FontSize=14;p.LineHeight=22;Text(p.Inlines,code.Lines.ToString());break;
            case LeafBlock leaf:
                if(leaf is HeadingBlock h) {p.FontWeight=FontWeights.SemiBold;p.FontSize=h.Level<=2?21:18;p.LineHeight=31;}
                if(leaf.Inline!=null) Inlines(p.Inlines,leaf.Inline);
                else Text(p.Inlines,leaf.Lines.ToString());
                break;
        }
        doc.Blocks.Add(p);
    }
    public void Render(RichTextBox area,string s,bool plain=false)
    {
        var doc=new FlowDocument{PagePadding=new Thickness(0),TextAlignment=TextAlignment.Left};
        if(plain)
        {
            var p=new Paragraph{Margin=new Thickness(0),LineHeight=25};Text(p.Inlines,s);doc.Blocks.Add(p);
        }
        else foreach(var b in Markdown.Parse(s)) Append(doc,b);
        area.Document=doc;
    }
}
