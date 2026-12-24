global using static Eleven.Ui;
using System.Globalization;
using System.Windows;

namespace Eleven;

internal static class Ui
{
    // Select only strings authored by Eleven. User content and CLI screens stay verbatim.
    internal const string SystemLanguage = "system";
    internal const string SimplifiedChinese = "zh-CN";
    internal const string English = "en";
    static volatile bool chinese;

    internal static string Normalize(string? choice) => choice is SimplifiedChinese or English ? choice : SystemLanguage;
    internal static bool UseChinese(string? choice, CultureInfo displayLanguage) =>
        Normalize(choice) switch {
            SimplifiedChinese => true,
            English => false,
            _ => displayLanguage.TwoLetterISOLanguageName == "zh"
        };
    internal static string L(string zh, string en) => chinese ? zh : en;

    internal static void ApplyLanguage(string choice)
    {
        chinese = UseChinese(choice, CultureInfo.CurrentUICulture);
        var r = Application.Current.Resources;
        r["Ui.CxApproval"]=L("Codex 请求授权","Codex requests approval");
        r["Ui.CxAllow"]=L("仅允许这一次","Allow once");
        r["Ui.CxDeny"]=L("拒绝","Decline");
        r["Ui.CxPrompt"]=L("向 Codex 提问，输入 / 查看命令","Ask Codex, or type / for commands");
        r["Ui.CxPolicy"]=L("只读沙箱 · 扩展权限需确认","Read-only sandbox · Ask before elevation");
        r["Ui.CxFiles"]=L("添加文件或图片","Attach files or images");
        r["Ui.CxWelcome"]=L("在 11 上新建任务，或从左侧继续已有会话。","Start a task on 11 or resume a conversation from the sidebar.");
        r["Ui.WebProxy"]=L("网页代理设置","Web proxy settings");
        r["Ui.Back"]=L("后退","Back");
        r["Ui.Forward"]=L("前进","Forward");
        r["Ui.Retry"]=L("重试","Retry");
        r["Ui.SpeakerYou"]=L("你","You");
        r["Ui.ResizeHistory"]=L("拖动调整侧栏宽度，双击恢复默认。","Drag to resize the sidebar. Double-click to reset.");
        r["Ui.NewChat"] = L("新对话", "New chat");
        r["Ui.Commands"] = L("Claude Code  /  命令", "Claude Code  /  Commands");
        r["Ui.CommandKeys"] = L("↑ ↓ 选择     Tab 补全     Enter 确认     Esc 关闭", "↑ ↓ Select     Tab Complete     Enter Confirm     Esc Close");
        r["Ui.Plan"] = L("计划", "Plan");
        r["Ui.Refresh"] = L("刷新", "Refresh");
        r["Ui.BackToDiff"] = L("返回差异", "Back to diff");
        r["Ui.Line"] = L("行", "Line");
        r["Ui.WorkingTree"] = L("工作区", "Working tree");
        r["Ui.Send"] = L("发送", "Send");
        r["Ui.Preferences"] = L("语言、外观、通知、网页代理与更新", "Language, appearance, notifications, web proxy and updates");
        r["Ui.Search"] = L("搜索对话", "Search chats");
        r["Ui.RefreshIndex"] = L("重新读取 11 的会话索引", "Refresh session list from 11");
        r["Ui.All"] = L("全部", "All");
        r["Ui.ServerHistory"] = L("11 历史", "On 11");
        r["Ui.ServerHistoryHint"] = L("查看服务器已有的 Claude CLI 会话", "Browse Claude CLI history on the server");
        r["Ui.CheckConnection"] = L("重新检查连接", "Check connection");
        r["Ui.Connecting"] = L("正在连接", "Connecting");
        r["Ui.ToggleSidebar"] = L("显示或隐藏侧栏", "Toggle sidebar");
        r["Ui.ChatActions"] = L("会话操作", "Chat actions");
        r["Ui.RemoveChat"] = L("移除本地对话", "Remove local chat");
        r["Ui.ModelDefault"] = L("跟随 11  ⌄", "Server default  ⌄");
        r["Ui.Welcome"] = L("今天想做些什么？", "What would you like to do?");
        r["Ui.WelcomeHint"] = L("在 11 上与 Claude 对话，文件可直接在 Windows 打开。", "Chat with Claude on 11 and open files in Windows.");
        r["Ui.ExplorePrompt"] = L("请概述当前目录的结构，列出重要文件和它们的用途。", "Describe this directory and explain what the key files do.");
        r["Ui.Explore"] = L("了解目录结构", "Explore folder");
        r["Ui.SummarizePrompt"] = L("请阅读下面的文件，总结要点并附上原文件链接。\n", "Read the following file, summarize the key points and link to the original.\n");
        r["Ui.Summarize"] = L("总结文档", "Summarize a file");
        r["Ui.ReviewPrompt"] = L("请检查这段代码，指出潜在问题并给出修改建议。\n", "Review the following code for potential issues and suggest improvements.\n");
        r["Ui.Review"] = L("审查代码", "Review code");
        r["Ui.BackToChat"] = L("返回聊天  ×", "Back to chat  ×");
        r["Ui.HelpSearch"] = L("搜索命令，按 Enter 填入对话", "Search commands and press Enter to insert");
        r["Ui.HelpHint"] = L("搜索命令或说明，点击结果填回输入框    Ctrl + F", "Find a command or description    Ctrl + F");
        r["Ui.PlanHint"] = L("计划模式  ·  仅读取和分析，批准计划后才执行。再次点击计划退出。", "Plan mode · Read and analyze only until you approve the plan. Click Plan again to exit.");
        r["Ui.PromptHint"] = L("发消息，/ 查看命令，@ 引用 11 上的文件…", "Message Claude, / for commands, @ for files on 11…");
        r["Ui.ReviewMode"] = L("逐次审批  ⌄", "Ask before edits  ⌄");
        r["Ui.Upload"] = L("添加附件 · 可拖入文件或按 Ctrl+V 粘贴图片", "Attach files, drop files here or press Ctrl+V to paste an image");
        r["Ui.Folder"] = L("新对话的服务器工作目录", "Remote working directory for this chat");
        r["Ui.Account"] = L("连接和账号", "Connection and account");
        r["Ui.DiffHint"] = L("查看 Git 工作区变更", "View Git working tree changes");
        r["Ui.Diff"] = L("差异", "Diff");
        r["Ui.RefreshUsage"] = L("刷新用量与上下文", "Refresh usage and context");
    }
}
