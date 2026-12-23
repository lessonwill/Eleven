using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Eleven;

internal static class ChatExport
{
    static IEnumerable<(string speaker,string text)> Entries(Chat chat)
    {
        foreach(var t in chat.Messages)
        {
            yield return (L("你", "You"),t.Question+string.Concat(t.Files.Select(p=>L("\n附件  ", "\nAttachment  ")+p)));
            var answer=t.ContextReport!=null&&string.IsNullOrEmpty(t.Answer)?t.ContextReport.Value.ToString():t.Answer;
            yield return ("Claude"+(t.Model==null?"":" · "+t.Model),answer+
                string.Concat(t.Decisions.Select(s=>"\n"+s))+(t.Error==null?"":"\n"+t.Error));
        }
    }
    internal static byte[] Build(Chat chat,string type)
    {
        if(type=="pdf")return Pdf(chat);
        if(type=="md")
        {
            var text=new StringBuilder("# "+chat.Title+"\n\n");
            foreach(var (speaker,body) in Entries(chat))text.Append("## ").Append(speaker).Append("\n\n").Append(body).Append("\n\n");
            return Encoding.UTF8.GetBytes(text.ToString());
        }
        if(type!="html")throw new InvalidOperationException(L("请选择 md、html 或 pdf 格式。", "Choose md, html or pdf."));
        string E(string value)=>WebUtility.HtmlEncode(value);
        var page=new StringBuilder("<!doctype html><html lang='"+L("zh-CN","en")+"'><meta charset='utf-8'><meta name='viewport' content='width=device-width'><title>"+E(chat.Title)+"</title>"+
            "<style>body{max-width:820px;margin:5vh auto;padding:24px;font:16px/1.7 system-ui;color:#182e29}h1{font-size:27px}h2{font-size:15px;color:#146955}article{border-top:1px solid #dae4df;padding:14px 0;overflow-wrap:anywhere}div{white-space:pre-wrap}</style><body><h1>"+E(chat.Title)+"</h1>");
        foreach(var (speaker,body) in Entries(chat))page.Append("<article><h2>"+E(speaker)+"</h2><div>"+E(body)+"</div></article>");
        return Encoding.UTF8.GetBytes(page.Append("</body></html>").ToString());
    }

    // Render paginated WPF text so Chinese, symbols and code use the same fallback fonts as Eleven.
    static byte[] Pdf(Chat chat)
    {
        const int width=794,height=1123;
        var doc=new FlowDocument{FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI"),FontSize=15,
            PagePadding=new Thickness(56),PageWidth=width,PageHeight=height,ColumnWidth=width,TextAlignment=TextAlignment.Left};
        doc.Blocks.Add(new Paragraph(new Run(chat.Title)){FontSize=25,FontWeight=FontWeights.SemiBold});
        foreach(var (speaker,body) in Entries(chat))
        {
            doc.Blocks.Add(new Paragraph(new Run(speaker)){Foreground=Brushes.SeaGreen,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,15,0,6),KeepWithNext=true});
            doc.Blocks.Add(new Paragraph(new Run(body)){LineHeight=23,Margin=new Thickness(0)});
        }
        var pages=((IDocumentPaginatorSource)doc).DocumentPaginator;
        pages.PageSize=new Size(width,height);pages.ComputePageCount();
        using var data=new MemoryStream();
        var offsets=new List<long>();
        void Put(string str)=>data.Write(Encoding.ASCII.GetBytes(str));
        void Obj(string text){offsets.Add(data.Position);Put(offsets.Count+" 0 obj\n"+text+"\n");}
        Put("%PDF-1.4\n");
        Obj("<< /Type /Catalog /Pages 2 0 R >>\nendobj");
        Obj("<< /Type /Pages /Count "+pages.PageCount+" /Kids ["+string.Join(" ",Enumerable.Range(0,pages.PageCount).Select(i=>(3+i*3)+" 0 R"))+"] >>\nendobj");
        for(int i=0;i<pages.PageCount;i++)
        {
            using var page=pages.GetPage(i);
            var bitmap=new RenderTargetBitmap(width*2,height*2,192,192,PixelFormats.Pbgra32);
            var visual=new DrawingVisual();
            using(var dc=visual.RenderOpen())
            {
                var bounds=new Rect(0,0,width,height);
                dc.DrawRectangle(Brushes.White,null,bounds);
                dc.DrawRectangle(new VisualBrush(page.Visual){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=bounds,Stretch=Stretch.Fill},null,bounds);
            }
            bitmap.Render(visual);
            var codec=new JpegBitmapEncoder{QualityLevel=91};
            codec.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(bitmap,PixelFormats.Bgr24,null,0)));
            using var image=new MemoryStream();codec.Save(image);
            int num=3+i*3;
            Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /XObject << /Img {num+2} 0 R >> >> /Contents {num+1} 0 R >>\nendobj");
            const string draw="q 595 0 0 842 0 0 cm /Img Do Q\n";
            Obj("<< /Length "+draw.Length+" >>\nstream\n"+draw+"endstream\nendobj");
            Obj($"<< /Type /XObject /Subtype /Image /Width {width*2} /Height {height*2} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {image.Length} >>\nstream");
            image.WriteTo(data);Put("\nendstream\nendobj\n");
        }
        long xref=data.Position;
        Put($"xref\n0 {offsets.Count+1}\n0000000000 65535 f \n");
        foreach(var pos in offsets)Put(pos.ToString("D10",CultureInfo.InvariantCulture)+" 00000 n \n");
        Put($"trailer\n<< /Size {offsets.Count+1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return data.ToArray();
    }
}
public partial class MainWindow
{
    async void ExportChat(string arg)
    {
        if(current.Messages.Count==0){Notice.Text=L("当前没有可导出的对话。", "There is no conversation to export.");return;}
        string title=string.Concat(current.Title.Take(65).Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c)).TrimEnd(' ','.');
        var chooser=new SaveFileDialog{Title=L("导出当前对话到 Windows", "Export conversation to Windows"),FileName=title==""?"Eleven":title,
            AddExtension=true,OverwritePrompt=true,Filter="Markdown|*.md|HTML|*.html|PDF|*.pdf",
            FilterIndex=arg.TrimStart('.').ToLowerInvariant() switch{"html"=>2,"pdf"=>3,_=>1}};
        if(chooser.ShowDialog(this)!=true)return;
        try
        {
            var data=ChatExport.Build(current,Path.GetExtension(chooser.FileName).TrimStart('.').ToLowerInvariant());
            await File.WriteAllBytesAsync(chooser.FileName,data);
            Notice.Text=L("对话已导出至 ", "Conversation exported to ")+chooser.FileName;
        }
        catch(Exception ex){Notice.Text=L("导出失败。", "Export failed. ")+ex.Message;}
    }
}
