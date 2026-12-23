using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Eleven;

internal sealed class ChatPreferences
{
    public List<string> Directories {get;set;}=[];
    public bool Planning {get;set;}
    public string? Model {get;set;}
    public string? ModelLabel {get;set;}
    public string? Effort {get;set;}
    public string? Style {get;set;}
    public bool? Fast {get;set;}
    public string Mode {get;set;}="review";
    public string? Name {get;set;}
    public string? Color {get;set;}
    public bool Focus {get;set;}
}
internal sealed record ModelOption(string Value,string Id,string Label,string Description,string[] Efforts,bool Fast);
internal sealed record Catalog(List<CommandEntry> Commands,List<ModelOption> Models,List<string> Styles);
internal sealed record SettingItem(string Key,string Label,string Summary,string Badge="")
{
    public string Detail=>Label+"\n"+Summary;
}
public partial class MainWindow
{
    static readonly Dictionary<string,string> settingNames=new()
    {
        ["model"]="选择模型",["effort"]="推理强度",["output-style"]="输出风格",["permissions"]="工具权限",
        ["config"]="会话设置",["fast"]="快速模式",["color"]="会话颜色",["focus"]="专注模式"
    };
    static readonly Dictionary<string,string> colors=new()
    {
        ["red"]="#F8DCD9",["blue"]="#DDEBF9",["green"]="#D4EDDE",["yellow"]="#F7EDC1",["purple"]="#E9DDFC",
        ["orange"]="#FCE5D1",["pink"]="#FADDEC",["cyan"]="#D7F3F6"
    };
    string? setting;
    string pendingArg="";
    List<ModelOption> models=[];
    List<string> styles=[];
    string mode {get=>current.Prefs.Mode;set=>current.Prefs.Mode=value;}
    ChatPreferences Prefs=>current.Prefs;
    ModelOption? SelectedModel=>models.FirstOrDefault(m=>m.Value!="default" && m.Id==Prefs.Model);
    static string ModeLabel(string m)=>m switch{"chat"=>"仅聊天","read"=>"只读工具",_=>"逐次审批"};

    void RefreshSettings()
    {
        string? actual=current.Messages.LastOrDefault(t=>!string.IsNullOrEmpty(t.Model))?.Model;
        ModelButton.Content=new TextBlock{Text=(Prefs.ModelLabel??"跟随 11")+(Prefs.Effort==null?"":" · "+Prefs.Effort)+"  ⌄",TextTrimming=TextTrimming.CharacterEllipsis};
        ModelButton.ToolTip="当前会话 · "+(Prefs.Model??"使用 11 的配置")+"\n上次回复 · "+(actual??"暂无")+
            "\n输出风格 · "+(Prefs.Style??"默认")+"\n点击选择模型";
        ModelButton.Background=Prefs.Color!=null&&colors.TryGetValue(Prefs.Color,out var tint)?(Brush)new BrushConverter().ConvertFromString(tint)!:Soft;
        ModelButton.Foreground=Prefs.Color!=null?Primary:(Brush)FindResource("Teal");
        ModelButton.IsEnabled=ModeButton.IsEnabled=active==null&&!loadingSession&&current.Messages.LastOrDefault()?.Job==null;
        ModeButton.Content=ModeLabel(mode)+"  ⌄";
    }
    void ModelClick(object sender,RoutedEventArgs e)=>OpenSettings("model");
    void HideSettings()
    {
        CancelMention();setting=null;pendingArg="";
        Suggestions.Visibility=Visibility.Collapsed;
        ChoiceTitle.Text="Claude Code  /  命令";
        ChoiceFooter.Text="↑ ↓ 选择     Tab 补全     Enter 确认     Esc 关闭";
    }
    internal void OpenSettings(string name,string argument="")
    {
        if(toolOpen || active!=null || loadingSession || current.Messages.LastOrDefault()?.Job!=null)return;
        CancelMention();setting=name;
        pendingArg=argument;
        choiceDismissed=false;
        Prompt.Focus();
        if(!loadingCommands && models.Count==0 && IsLoaded && name is "model" or "effort" or "output-style" or "fast")
            FetchCommands(true);
        PopulateSettings();
    }
    void PopulateSettings()
    {
        if(setting is not string name)return;
        var options=new List<SettingItem>();
        void Add(string key,string label,string detail,bool selected=false)=>options.Add(new(key,label,detail,selected?"✓ 当前":""));
        var selected=SelectedModel;
        bool needsCatalog=name is "model" or "effort" or "output-style" or "fast";
        ChoiceTitle.Text=settingNames[name]+"   /   当前会话";
        ChoiceFooter.Text="↑ ↓ 选择     Enter 或点击应用     Esc 取消";
        CatalogStatus.ToolTip=null;
        CatalogStatus.Text=name is "config" or "permissions"?"Eleven":"只影响此对话";
        Suggestions.Visibility=Visibility.Visible;
        if(needsCatalog && models.Count==0 && !(name=="output-style" && styles.Count>0))
        {
            Choices.ItemsSource=null;
            CatalogStatus.Text=loadingCommands?"正在读取 11…":"没有可用模型";
            ChoiceFooter.Text=loadingCommands?"正在查询 11 上的 Claude CLI。按 Esc 取消。":"未取得模型列表。按 Esc 关闭后点击左下角刷新重试。";
            return;
        }
        switch(name)
        {
            case "model":
                Add("default","跟随 11 配置","不指定模型，使用服务器当前配置",Prefs.Model==null);
                foreach(var m in models.Where(m=>m.Value!="default").DistinctBy(m=>m.Id))
                    Add(m.Id,m.Label,m.Description,m.Id==Prefs.Model);
                break;
            case "effort":
                Add("auto","自动","由当前模型决定",Prefs.Effort==null);
                foreach(var level in selected?.Efforts??models.SelectMany(m=>m.Efforts).Distinct().ToArray())
                    Add(level,level,level switch{"low"=>"低","medium"=>"中等","high"=>"高","xhigh"=>"更高","max"=>"最高",_=>level},Prefs.Effort==level);
                break;
            case "output-style":
                Add("default","默认","跟随 11 的默认输出风格",Prefs.Style==null);
                foreach(var style in styles.Where(s=>s!="default"))
                    Add(style,style,style switch{"Concise"=>"简洁回答","Explanatory"=>"解释思路与背景","Learning"=>"协作学习","Proactive"=>"主动推进任务",_=>"自定义输出风格"},Prefs.Style==style);
                break;
            case "permissions":
                Add("review","逐次审批","编辑或写入前确认差异",mode=="review");
                Add("read","只读工具","读取、查找和搜索",mode=="read");
                Add("chat","仅聊天","关闭内置工具",mode=="chat");
                Add("rules","CLI 权限规则…","更改 CLI 规则可能影响其他会话");
                break;
            case "fast":
                Add("auto","跟随 11 配置","使用 CLI 默认值",Prefs.Fast==null);
                Add("off","关闭","禁用快速模式",Prefs.Fast==false);
                if(selected?.Fast==true)Add("on","开启","可能消耗额外用量额度",Prefs.Fast==true);
                else Add("model","选择支持的模型…","请先选择支持快速模式的模型");
                break;
            case "focus":
                Add("on","开启","收起侧栏",Prefs.Focus);
                Add("off","关闭","展开侧栏",!Prefs.Focus);
                break;
            case "color":
                Add("default","默认","恢复默认颜色",Prefs.Color==null);
                foreach(string key in colors.Keys)Add(key,key,"调整此会话的模型按钮颜色",Prefs.Color==key);
                break;
            case "config":
                foreach(var pair in settingNames.Where(p=>p.Key!="config"))
                    Add(pair.Key,pair.Value,pair.Key switch{
                        "model"=>Prefs.ModelLabel??"跟随 11 配置","permissions"=>ModeLabel(mode),"effort"=>Prefs.Effort??"自动",
                        "output-style"=>Prefs.Style??"默认","color"=>Prefs.Color??"默认","focus"=>Prefs.Focus?"开启":"关闭",
                        "fast"=>Prefs.Fast==null?"跟随 11 配置":Prefs.Fast==true?"开启":"关闭",_=>""});
                Add("rules","更多 CLI 设置…","部分 CLI 设置会影响其他会话");
                break;
        }
        Choices.ItemsSource=options;
        Choices.SelectedItem=options.FirstOrDefault(x=>x.Badge!="")??options.FirstOrDefault();
        if(Choices.SelectedItem!=null)Choices.ScrollIntoView(Choices.SelectedItem);
        if(pendingArg!="")
        {
            var arg=pendingArg;pendingArg="";
            if(name=="model")
            {
                var m=models.FirstOrDefault(m=>m.Value!="default"&&(m.Value.Equals(arg,StringComparison.OrdinalIgnoreCase)
                    ||m.Id.Equals(arg,StringComparison.OrdinalIgnoreCase)||m.Label.Equals(arg,StringComparison.OrdinalIgnoreCase)
                    ||m.Id.StartsWith("claude-"+arg+"-",StringComparison.OrdinalIgnoreCase)));
                if(m!=null)arg=m.Id;
            }
            var match=options.FirstOrDefault(o=>o.Key.Equals(arg,StringComparison.OrdinalIgnoreCase));
            if(match!=null)ApplySetting(match);
            else ChoiceFooter.Text="未识别该选项，请从列表中选择。";
        }
    }
    internal void ApplySetting(SettingItem option)
    {
        if(setting is not string name || active!=null || loadingSession)return;
        var key=option.Key;
        if(key=="rules"){HideSettings();BeginInteraction("/"+name);return;}
        if(name=="config"||name=="fast"&&key=="model"){OpenSettings(key);return;}
        switch(name)
        {
            case "model":
                Prefs.Model=key=="default"?null:key;Prefs.ModelLabel=Prefs.Model==null?null:option.Label;
                if(SelectedModel?.Fast!=true && Prefs.Fast==true)Prefs.Fast=null;
                if(Prefs.Effort!=null && SelectedModel?.Efforts.Contains(Prefs.Effort)!=true)Prefs.Effort=null;
                break;
            case "output-style":Prefs.Style=key=="default"?null:key;break;
            case "effort":Prefs.Effort=key=="auto"?null:key;break;
            case "fast":Prefs.Fast=key=="auto"?null:key=="on";break;
            case "permissions":mode=key;break;
            case "color":Prefs.Color=key=="default"?null:key;break;
            case "focus":Prefs.Focus=key=="on";ApplyFocus();break;
        }
        HideSettings();
        if(IsLoaded && current.Messages.Count>0)
        {
            var saved=chats.Find(c=>c.Id==current.Id);
            if(saved!=null)saved.Prefs=Prefs;else chats.Insert(0,current);
            Save();
        }
        RefreshSettings();
        if(name=="permissions")FetchCommands();
        RefreshFooter();ScheduleContext();
        Notice.Text="当前会话已选择 "+option.Label+(name is "model" or "effort" or "fast" or "output-style"?"，从下一条请求生效。":"。");
        Prompt.Focus();
    }
    void ApplyFocus()
    {
        Rail.Width=new GridLength(Prefs.Focus?0:244);
        Side.Visibility=Prefs.Focus?Visibility.Collapsed:Visibility.Visible;
    }
    bool IsSessionSetting(string name,string arg)
    {
        if(name=="config" && arg=="")return false;
        if(name=="settings")name="config";
        if(name=="config" && arg.Contains('='))
        {
            string[] kv=arg.Split('=',2);
            var mapped=kv[0].Trim().ToLowerInvariant() switch{
                "model"=>"model","effort" or "effortlevel"=>"effort","outputstyle" or "output-style"=>"output-style",
                "fast" or "fastmode"=>"fast",_=>""};
            if(mapped==""){Notice.Text="请在 /config 的 Config 标签中确认此项。";return true;}
            name=mapped;arg=kv[1].Trim();
        }
        if(!settingNames.ContainsKey(name))return false;
        Prompt.Clear();OpenSettings(name,arg);return true;
    }
}
