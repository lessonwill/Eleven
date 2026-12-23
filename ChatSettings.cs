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
    static readonly Dictionary<string,Func<string>> SettingNames=new()
    {
        ["model"]=()=>L("选择模型","Choose model"),
        ["effort"]=()=>L("推理强度","Reasoning effort"),
        ["output-style"]=()=>L("输出风格","Output style"),
        ["permissions"]=()=>L("工具权限","Tool permissions"),
        ["config"]=()=>L("设置","Settings"),
        ["fast"]=()=>L("快速模式","Fast mode"),
        ["color"]=()=>L("会话颜色","Chat color"),
        ["focus"]=()=>L("专注模式","Focus mode")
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
    static string ModeLabel(string m)=>m switch{"chat"=>L("仅聊天", "Chat only"),"read"=>L("只读工具", "Read only"),_=>L("逐次审批", "Ask before edits")};

    void RefreshSettings()
    {
        string? actual=current.Messages.LastOrDefault(t=>!string.IsNullOrEmpty(t.Model))?.Model;
        ModelButton.Content=new TextBlock{Text=(Prefs.ModelLabel??L("跟随 11", "Server default"))+(Prefs.Effort==null?"":" · "+Prefs.Effort)+"  ⌄",TextTrimming=TextTrimming.CharacterEllipsis};
        ModelButton.ToolTip=L("当前会话 · ", "Current chat · ")+(Prefs.Model??L("使用 11 的配置", "Use server settings"))+L("\n上次回复 · ", "\nLast reply · ")+(actual??L("暂无", "None yet"))+
            L("\n输出风格 · ", "\nOutput style · ")+(Prefs.Style??L("默认", "Default"))+L("\n点击选择模型", "\nClick to choose a model");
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
        ChoiceTitle.Text=L("Claude Code  /  命令", "Claude Code  /  Commands");
        ChoiceFooter.Text=L("↑ ↓ 选择     Tab 补全     Enter 确认     Esc 关闭", "↑ ↓ Select     Tab Complete     Enter Confirm     Esc Close");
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
        void Add(string key,string label,string detail,bool selected=false)=>options.Add(new(key,label,detail,selected?L("✓ 当前", "✓ Current"):""));
        var selected=SelectedModel;
        bool needsCatalog=name is "model" or "effort" or "output-style" or "fast";
        ChoiceTitle.Text=SettingNames[name]()+(name=="config"?"":L("   /   当前会话","   /   This chat"));
        ChoiceFooter.Text=L("↑ ↓ 选择     Enter 或点击应用     Esc 取消", "↑ ↓ Select     Enter or click to apply     Esc Cancel");
        CatalogStatus.ToolTip=null;
        CatalogStatus.Text=name is "config" or "permissions"?"Eleven":L("只影响此对话", "This chat only");
        Suggestions.Visibility=Visibility.Visible;
        if(needsCatalog && models.Count==0 && !(name=="output-style" && styles.Count>0))
        {
            Choices.ItemsSource=null;
            CatalogStatus.Text=loadingCommands?L("正在读取 11…", "Loading from 11…"):L("没有可用模型", "No models available");
            ChoiceFooter.Text=loadingCommands?L("正在查询 11 上的 Claude CLI。按 Esc 取消。", "Checking Claude CLI on 11. Press Esc to cancel."):L("未取得模型列表。按 Esc 关闭后点击左下角刷新重试。", "No models returned. Press Esc, then refresh at the bottom left.");
            return;
        }
        switch(name)
        {
            case "model":
                Add("default",L("跟随 11 配置", "Server default"),L("不指定模型，使用服务器当前配置", "Use the model configured on 11"),Prefs.Model==null);
                foreach(var m in models.Where(m=>m.Value!="default").DistinctBy(m=>m.Id))
                    Add(m.Id,m.Label,m.Description,m.Id==Prefs.Model);
                break;
            case "effort":
                Add("auto",L("自动", "Auto"),L("由当前模型决定", "Let the current model decide"),Prefs.Effort==null);
                foreach(var level in selected?.Efforts??models.SelectMany(m=>m.Efforts).Distinct().ToArray())
                    Add(level,level,level switch{"low"=>L("低", "Low"),"medium"=>L("中等", "Medium"),"high"=>L("高", "High"),"xhigh"=>L("更高", "Extra high"),"max"=>L("最高", "Maximum"),_=>level},Prefs.Effort==level);
                break;
            case "output-style":
                Add("default",L("默认", "Default"),L("跟随 11 的默认输出风格", "Use the default output style on 11"),Prefs.Style==null);
                foreach(var style in styles.Where(s=>s!="default"))
                    Add(style,style,style switch{"Concise"=>L("简洁回答", "Keep answers brief"),"Explanatory"=>L("解释思路与背景", "Explain the reasoning and context"),"Learning"=>L("协作学习", "Learn together"),"Proactive"=>L("主动推进任务", "Take the initiative"),_=>L("自定义输出风格", "Custom output style")},Prefs.Style==style);
                break;
            case "permissions":
                Add("review",L("逐次审批", "Ask before edits"),L("编辑或写入前确认差异", "Review the diff before each edit or write"),mode=="review");
                Add("read",L("只读工具", "Read only"),L("读取、查找和搜索", "Read, find and search files"),mode=="read");
                Add("chat",L("仅聊天", "Chat only"),L("关闭内置工具", "Disable built-in tools"),mode=="chat");
                Add("rules",L("CLI 权限规则…", "CLI permission rules…"),L("更改 CLI 规则可能影响其他会话", "Changes may affect other chats"));
                break;
            case "fast":
                Add("auto",L("跟随 11 配置", "Server default"),L("使用 CLI 默认值", "Use the CLI default"),Prefs.Fast==null);
                Add("off",L("关闭", "Off"),L("禁用快速模式", "Disable fast mode"),Prefs.Fast==false);
                if(selected?.Fast==true)Add("on",L("开启", "On"),L("可能消耗额外用量额度", "May consume extra quota"),Prefs.Fast==true);
                else Add("model",L("选择支持的模型…", "Choose a compatible model…"),L("请先选择支持快速模式的模型", "Choose a model that supports fast mode first"));
                break;
            case "focus":
                Add("on",L("开启", "On"),L("收起侧栏", "Hide the sidebar"),Prefs.Focus);
                Add("off",L("关闭", "Off"),L("展开侧栏", "Show the sidebar"),!Prefs.Focus);
                break;
            case "color":
                Add("default",L("默认", "Default"),L("恢复默认颜色", "Restore the default color"),Prefs.Color==null);
                foreach(string key in colors.Keys)Add(key,key,L("调整此会话的模型按钮颜色", "Change the model button color for this chat"),Prefs.Color==key);
                break;
            case "config":
                Add("language",L("界面语言","Interface language"),L("打开桌面设置，应用到所有会话","Desktop settings for all chats"));
                foreach(var pair in SettingNames.Where(p=>p.Key!="config"))
                    Add(pair.Key,pair.Value(),pair.Key switch{
                        "model"=>Prefs.ModelLabel??L("跟随 11 配置", "Server default"),"permissions"=>ModeLabel(mode),"effort"=>Prefs.Effort??L("自动", "Auto"),
                        "output-style"=>Prefs.Style??L("默认", "Default"),"color"=>Prefs.Color??L("默认", "Default"),"focus"=>Prefs.Focus?L("开启", "On"):L("关闭", "Off"),
                        "fast"=>Prefs.Fast==null?L("跟随 11 配置", "Server default"):Prefs.Fast==true?L("开启", "On"):L("关闭", "Off"),_=>""});
                Add("rules",L("更多 CLI 设置…", "More CLI settings…"),L("部分 CLI 设置会影响其他会话", "Some settings affect other chats"));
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
            else ChoiceFooter.Text=L("未识别该选项，请从列表中选择。", "Unknown option. Select one from the list.");
        }
    }
    internal void ApplySetting(SettingItem option)
    {
        if(setting is not string name || active!=null || loadingSession)return;
        var key=option.Key;
        if(name=="config"&&key=="language"){Preferences(this,new RoutedEventArgs());return;}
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
        Notice.Text=L("当前会话已选择 ", "Selected for this chat · ")+option.Label+(name is "model" or "effort" or "fast" or "output-style"?L("，从下一条请求生效。", ". Applies to your next message."):L("。", "."));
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
            if(mapped==""){Notice.Text=L("请在 /config 的 Config 标签中确认此项。", "Check this option on the Config tab in /config.");return true;}
            name=mapped;arg=kv[1].Trim();
        }
        if(!SettingNames.ContainsKey(name))return false;
        Prompt.Clear();OpenSettings(name,arg);return true;
    }
}
