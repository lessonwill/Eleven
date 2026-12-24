# Eleven

**Eleven for Windows · Codex / ChatGPT / Claude Code / Claude**

[简体中文](#zh) · [English](#en) · [GitHub Releases](https://github.com/lessonwill/Eleven/releases/latest) · [MIT](LICENSE)

| Windows x64 | 下载与使用 / Download and use |
| --- | --- |
| [Eleven-Setup-x64.exe](https://github.com/lessonwill/Eleven/releases/latest/download/Eleven-Setup-x64.exe) | 安装到当前用户，从开始菜单启动。 / Install for the current user and launch from Start. |
| [Eleven-Portable-x64.zip](https://github.com/lessonwill/Eleven/releases/latest/download/Eleven-Portable-x64.zip) | 解压后运行 `Eleven.exe`。 / Extract the archive and run `Eleven.exe`. |
| [SHA256SUMS.txt](https://github.com/lessonwill/Eleven/releases/latest/download/SHA256SUMS.txt) | 校验同一版本的下载文件。 / Verify downloads from the same release. |

<a id="zh"></a>

## 简体中文

Windows 桌面客户端，通过 OpenSSH 使用 Linux 服务器上的 Claude Code。支持并行对话、会话历史、文件引用、代码修改审批、Git 差异对比和会话内 CLI 面板。Windows 端不运行 Claude CLI，服务器端无需常驻服务。独立项目，与 Anthropic 无隶属关系。

## 安装与连接

两个版本均自带 .NET 运行时，支持简体中文和英文界面。官方发布包暂未签名，Windows 可能提示发布者未知。请从本仓库的 Releases 下载，用 PowerShell 运行 `Get-FileHash .\Eleven-Setup-x64.exe -Algorithm SHA256`，与同一版本的 `SHA256SUMS.txt` 核对。便携版请替换为 ZIP 文件名。

安装版默认写入 `%LOCALAPPDATA%\Programs\Eleven`。升级或卸载前请退出 Eleven。可在 Windows 设置的“已安装的应用”中卸载，保留用户数据。便携版也使用下文所列的本机数据目录。

1. Windows x64 需要 OpenSSH 客户端。Linux 端需安装 Bash、Python 3.9+、Git、tmux 和 Claude Code。应用默认在服务器执行 `/usr/local/bin/claude`，使用服务器已有的账号和代理。
2. 在 Windows 的 `%USERPROFILE%\.ssh\config` 配置自己的别名。以下均为占位示例。

   ```sshconfig
   Host 11
       HostName dev.example.org
       User demo
       IdentityFile ~/.ssh/id_ed25519
   ```

3. 手动验证主机密钥并完成 SSH 登录，然后确认 `ssh -o BatchMode=yes 11 /usr/local/bin/claude --version` 能正常返回。
4. 在开始菜单打开 Eleven，或运行解压后的 `Eleven.exe`。如需自行编译，见下方“开发”章节。
5. 默认 SSH 别名为 `11`，未设置主目录时从服务器读取 `$HOME`。如需自定义别名、主目录或 UNC 映射，在 `%LOCALAPPDATA%\Eleven\connection.json` 保存修改后的 [示例配置](connection.example.json)。未配置网络共享时可通过 SSH 访问。配置中只放别名和路径，不要写入密码、令牌或私钥。

文中和界面中的“11”指所配置的服务器。切换服务器前请备份并分开保存本机历史，避免将对话和路径发送到其他主机。以下测试和界面说明基于已验证的 CLI 版本，实际菜单可能因版本而异。

## 四个入口

使用窗口顶部的 **Codex、ChatGPT、Claude Code、Claude** 切换。两个 CLI 只在 11 上运行，Windows 通过 OpenSSH 连接。网页使用 Microsoft Edge WebView2，分别登录，切换时保留当前页面。两个服务器入口的输入框和会话列表彼此独立。

在两个 CLI 入口中，你的消息靠右显示，助手回复在左侧标明名称。拖动会话侧栏右边缘可调宽度，双击分隔线恢复默认值。两边的宽度分别保存。悬停在会话标题上可查看完整标题和目录。

### Codex

在 11 上为 SSH 用户安装并登录 Codex CLI。确保非交互 SSH 命令能找到 `codex`，并支持 `codex app-server --listen stdio://`。首次选择 Codex 时连接，不需要在服务器开放端口。左侧可搜索已加载的会话标题和目录、加载更多、继续已有会话。打开历史会话时显示最近 60 轮，继续发送时使用原线程。

新会话可在底部更换 Linux 工作目录。右上角选择模型。输入 `/` 筛选命令，方向键选择，Tab 补全，Enter 执行。支持 `/new`、`/resume`、`/model`、`/status` 和 `/help`。Enter 发送，Shift+Enter 换行。可粘贴图片或选择文件，每次最多 8 个，每个不超过 5 MiB，合计 16 MiB。图片作为图像输入发送，其他附件上传到服务器用户主目录下独立的 `eleven-*` 文件夹，按需自行清理。

Codex 以只读沙箱、按需授权启动。收到文件或命令审批时请检查内容后再决定是否单次允许。点击停止可中断当前轮次。断线后点击刷新重连，从历史继续；不会自动重发消息。Codex 与 Claude Code 的命令和权限设置各自独立。

### ChatGPT 和 Claude 网页版

在 **Claude Code → ⚙ → 网页版代理** 或任一网页右上角设置可信 HTTP 代理主机名或 IPv4 地址和端口。默认值为 `127.0.0.1:3128`。代理配置保存在 `%LOCALAPPDATA%\Eleven\web-proxy.json`，网页资料分别在同目录下的 `ChatGPTWeb` 和 `ClaudeWeb`。修改代理会重新加载网页，请先保存网页草稿。

打开、切回或刷新网页前，Eleven 会通过代理请求到 `chatgpt.com:443` 或 `claude.ai:443` 的 CONNECT 隧道并验证 TLS。失败即停止，不设置直连后备线路。限制外部导航和弹窗，部分登录方式可能受网站限制。网页代理不改变 11 上的 CLI 网络设置、Code 会话外部链接、GitHub 更新检查或 Windows 系统代理。

## 界面语言

Eleven 默认跟随 Windows 显示语言。中文系统使用简体中文，其他系统使用英文。点击左上角 **⚙ → 界面语言**，或在聊天框输入 `/settings language`，选择 **跟随系统**、**简体中文** 或 **English**。切换立即生效，按 Esc 返回聊天。偏好保存在本机 `%LOCALAPPDATA%\Eleven\desktop.json`，适用于所有会话。切换语言会保留草稿、附件和聊天原文。Claude CLI 原生面板沿用服务器输出。

## 一键更新

**v1.2.0 及更早版本需要先手动升级一次。** 退出 Eleven，运行新版安装程序，或将便携包解压到可写的文件夹。

从 v1.3.0 起，安装版和便携版都能在原目录更新。启动后，Eleven 会在后台检查 [GitHub Releases](https://github.com/lessonwill/Eleven/releases/latest) 上的正式版。发现新版本时，点击 **立即更新** 即可下载、校验、安装并重启。下载期间可取消。也可以点击 **稍后**，再从 **⚙ → 桌面设置 → 检查更新** 重试或查看发布页。

更新前请结束所有任务和交互面板，并发送或清空各会话中的草稿和附件。Eleven 会先保存会话，保存失败时停止更新。重启后回到原会话，保留连接配置、偏好和历史记录。新版启动失败时会尝试恢复旧版。

两个版本使用同一份 ZIP 程序文件，保留安装版的快捷方式和卸载程序。程序通过 Windows 匿名访问 GitHub，核对发布文件大小、GitHub 提供的 SHA-256、`SHA256SUMS.txt` 和程序版本。校验失败时不会安装。发布文件尚未进行数字签名。检查和下载均不经过 SSH 服务器，也不会上传会话或 SSH 配置。

## 日常使用

- 左下角的刷新按钮检查 SSH 和远程 CLI 版本。若连接失败，请先检查网络、VPN 和现有 SSH 登录配置。程序不会自动接受陌生主机密钥。
- 输入框的目录按钮可浏览服务器，也可手动输入绝对路径。只选择可信目录，非交互 CLI 会跳过项目的信任询问。浏览器显示按名称排序的前 1500 个非隐藏条目。
- Enter 发送，Shift + Enter 换行，Ctrl + N 开新对话，Esc 或停止键通知 11 终止当前任务。离线时可能无法送达停止请求。

## 会话与后台任务

左侧“全部”将本机对话和 11 历史按会话 ID 合并。“11 历史”可直接重新读取服务器正文。点星号置顶，搜索框同时查找标题、目录、ID 和正文。服务器正文搜索在停止输入约半秒后执行，只取回匹配 ID。历史记录较多时，先显示本机和标题匹配项。

发送普通消息后，可切换到其他会话或按 Ctrl + N，新旧请求各自运行。侧栏显示运行中、新回复、待审批和待重连。切回原对话可继续看流式回复、处理审批或停止该任务。每个会话同时只运行一轮。CLI 交互页打开期间按 Esc 返回聊天再切换会话。

右上角 ••• 可重命名、管理目录、导出和查看差异。左上角齿轮可切换深浅主题、设置缩放与桌面通知。Ctrl + 滚轮、Ctrl + 加减号缩放，Ctrl + 0 还原。比例范围为 80% 到 150%。后台会话完成、失败或待审批时显示桌面右下角提示，点击可定位会话。提示中包含会话标题，桌面共享时可关闭。

输入框下方的 Context 显示当前会话上下文用量，Usage 显示服务器账号当前时段额度。点击查看详细面板，悬停查看数据，↻ 手动刷新。切换会话及回复完成后重新读取上下文，生成中有用量事件时显示估计值。前台每四分钟刷新，回复后超过一分钟也会更新额度。CLI 查询不到数据时显示横线。

## 快速操作

| 操作 | 用法 |
| --- | --- |
| 帮助与统计 | `/stats` 打开 Stats，`/cost` 打开 Usage 费用区。`/help` 支持点击标签及命令，Ctrl + F 搜索，点击候选或按 Enter 填入聊天框，确认后再发送。 |
| 改名 | `/rename` 或 `/name 新名称` 同步本机和 11 的标题。 |
| 目录 | `/cd` 浏览和切换，`/cd ../project` 直接切换。`/add-dir` 管理附加读取目录，`/add-dir /路径` 直接添加。请仅选择可信目录。 |
| 引用文件 | 输入 @ 加文件名或相对路径的一部分，按方向键选择，Enter、Tab 或点击插入。搜索工作目录和附加目录，忽略隐藏项、符号链接和常见依赖目录。为限制服务器开销，每次搜索限制时间和返回数量。引用只插入路径，模型读取仍取决于工具权限。 |
| 路径 | 输入框粘贴已映射的 UNC 路径或对应网络盘路径，会转换为 Linux 路径。聊天中的文件链接可右键复制两端路径。 |
| 计划 | `/plan 任务说明` 直接生成计划，单独输入 `/plan` 或点“计划”开关，可连续补充意见。计划请求限制为 Read、Glob、Grep。点“批准并执行”后在当前会话按已选权限运行，逐次审批模式仍需确认每个文件写入。`/plan off` 仅退出计划模式。 |
| 查看差异 | `/diff` 显示 11 当前 Git 仓库 HEAD 对比工作区的变更，含未跟踪文件。`/diff 路径` 可选中文件。双击左右行查看对应版本全文并定位，点刷新重新读取。支持 2 MiB 以内的 UTF-8 文本，不执行外部 diff 或修改文件。 |
| 导出 | `/export` 在 Windows 选择位置，也可用 `/export md`、`/export html`、`/export pdf` 指定默认格式。包含当前已加载对话的全部轮次、附件路径及审批结论。HTML 转义原文，PDF 为可打印的图像分页，复制文字建议使用 Markdown 或 HTML。 |

## 斜杠命令

在输入框开头键入 `/`，继续输入命令名、说明关键词或常用命令的中文名称。上下键移动，Page Up 和 Page Down 翻页。点击候选或按 Tab 写入命令并留出参数位置。Enter 在未完整输入时先补全，命令完整时提交，Esc 收起列表。普通消息中的网址和多级文件路径不会触发菜单。

候选来自 11 上 Claude CLI 的初始化接口与交互菜单，包含可用别名。刚启动时先提供常用命令。切换工作目录或工具模式会刷新，左下角刷新按钮也可手动更新。实际项目技能受目录、CLI 版本和权限模式影响。逐次审批模式使用受限 CLI，仅聊天和只读模式可能列出更多已安装技能。

- `/context` 依据当前 CLI 回复绘制上下文矩阵和分类，能展开原始明细。
- 输入 `/model` 后按 Enter，或点击右上角的模型按钮。选项来自 11。按 ↑ ↓ 后按 Enter，或直接点击模型。也可以输入 `/model sonnet` 或 `/model haiku`。选择“跟随 11 配置”可恢复默认。新模型从下一条消息起生效，沿用原会话 ID 和上下文。每条新回复旁显示 CLI 报告的模型。
- `/effort`、`/output-style`、`/permissions`、`/fast` 等在同一位置选择。也可以从 `/settings` 进入 Eleven 会话设置。Eleven 按会话在本机记住选择，首次发送消息后随历史保存。快速模式取决于模型和账号，可能消耗额外额度。`/color` 调整模型按钮颜色，`/focus` 收起或展开侧栏。
- `/help`、`/skills` 等 CLI 交互页面在当前聊天区打开。使用方向键、Tab、Esc、Enter 或下方按钮操作，点击“返回聊天”关闭。部分命令先预填，需要按 Enter 确认。可粘贴最多 2048 字符的单行文本。页面内容不写入本机聊天记录。
- CLI 专有页面由 11 上短时运行的 tmux 读取，使用当前目录、会话 ID 和模型参数，最长 30 分钟。页面内只开放读取与搜索工具，仅聊天模式关闭工具。仅进程有效的临时状态在关闭面板时结束。通过 `/config`、“更多 CLI 设置”或“CLI 权限规则”改动服务器配置可能影响其他会话。
- `/clear` 新建对话并保留历史，`/resume` 进入 11 历史列表，`/copy` 复制最近的回复到 Windows 剪贴板。其他可直接调用的命令交给 11 上的 CLI。终端文字采用等宽布局，技能产生的普通模型回复继续显示 Markdown。

## Status、Config 和 Usage

在聊天框输入 `/status`、`/config` 或 `/usage` 并按 Enter，直接打开 11 上 Claude CLI 对应的标签页。点击顶部标签或按 ← → 切换。CLI 提供的 Stats 等其他标签也会保留。滚动查看下方明细，按 Esc 或点击“返回聊天”回到当前会话。

`/config` 直接进入服务器的 Config 标签。按 ↓ 进入列表，按界面提示操作。仅需修改 Eleven 当前对话的模型、权限等选项时，请使用 `/settings`。

账号额度按 CLI 实时返回显示，Session 里的费用和时长仅计入当前 CLI 进程。修改 Config 可能影响服务器上的其他会话。面板内容不会写入本机历史，旧版保存的用量记录仍可查看。

## 11 历史和续聊

点击左栏“11 历史”直接读取 11 的 Claude 配置目录（通常是 `~/.claude/projects`）中的主会话。可搜索标题、工作目录和会话 ID，点击旁边的刷新按钮可重新加载索引。打开会话后按需加载正文，先显示最近 16 轮，可向上查看更早消息。保留用户和助手文字、图片和文档占位符，跳过内部思考、工具日志和子代理记录。

浏览不会改动服务器记录。发送下一条消息会使用原目录和原会话 ID 续聊，并将对话加入“本机”。避免在其他终端同时写入同一会话。目录已移除、会话被清理、服务端限制或权限不足时可能只能查看。移除本机记录不会删除 CLI 历史。

## 附件和图片

点击回形针、拖入文件或用 Ctrl + V 粘贴截图和已复制的文件。点击附件可移除。发送时才通过 SSH 上传。每次最多 10 个文件、合计 32 MiB，单张 PNG、JPEG、GIF 或 WebP 图片最多 5 MiB，剪贴板截图转换为 PNG。图片作为图像内容发送给 Claude。其他附件以 11 上的路径供 Read 工具读取，可读性取决于 CLI 支持的格式。仅聊天模式不读取普通文件。

## 修改审批

默认“逐次审批”使用服务器 Claude Code 的受限模式和原生权限请求。提供 Read、Glob、Grep、Write、Edit，禁用 Shell。确认前请检查完整路径和红绿差异，每次仅批准单个请求。拒绝、关闭窗口或等待超过 15 分钟均不批准。审批期间文件改变会拒绝本次写入。支持工作目录内最大 2 MiB 的 UTF-8 文本，不能通过符号链接写入。CLI 和组织权限规则仍然有效。受限模式可能忽略用户和项目级的自定义配置。

可切换“只读工具”或“仅聊天”。原先的“服务器权限”选项已移除，避免沿用预授权而跳过逐次审核。

## 断线恢复

11 上的 Python 进程在本轮对话期间托管 CLI，无监听端口。断线后按任务编号和已读位置自动重连，最长重试间隔 15 秒。关闭 Windows 窗口不会自动停止远端任务。重新打开客户端后，到“本机”打开未完成的会话，点击“重新接入 11 上的任务”。不会重新提交提示词。任务执行最长两小时，服务器重启或任务被清理后无法恢复运行。

传输使用 SSH。11 上的 `~/.eleven/jobs` 以仅当前账号可访问的权限保存任务事件、审批差异和附件。已完成超过七天的任务缓存会在启动新任务时清理，此后旧的附件链接可能失效。Claude CLI 自己的会话记录按服务器原有策略保留。

## 链接

| 11 上的路径 | Windows 访问方式 |
| --- | --- |
| `/home/demo` 或 `~/` | `\\files.example.org\demo` |
| `/srv/shared` | `\\files.example.org\shared` |
| 其他路径、共享不可用 | 目录通过 SSH 浏览。文件确认后用 SSH 读取只读副本，单个不超过 32 MiB，修改不会回传 |
| HTTP 和 HTTPS | 交给 Windows 默认浏览器 |

共享目录由资源管理器打开，PDF、Office 常见非宏格式和图片等使用 Windows 文件关联。源代码、脚本、未知类型和本地 HTML 用记事本查看。仅打开可信来源的内容。支持 Markdown 链接、绝对路径、相对 Markdown 链接、file:/// 路径及常见行号后缀。路径有空格时请使用行内代码或形如 `[查看文件](</home/demo/my report.pdf>)` 的链接。行号仅用于定位文件，不在编辑器中跳行。

## 本地数据和限制

- 历史以明文存放在 `%LOCALAPPDATA%\Eleven\history.json`，副本存放在 `%LOCALAPPDATA%\Eleven\Copies`，可自行清理。客户端不保存 SSH 密码、Claude 密钥或代理配置。在普通 SSH 登录外，消息和上下文依照 11 上现有 Claude 配置发送。
- 为 11 上已测试的 Claude Code 2.1.356、Bash、Python 3 和 GNU 工具编写。SSH 别名及映射可在本机配置文件中修改。自编译客户端默认不带代码签名。

## 开发

使用 .NET 8 SDK 运行 `./Build.ps1`。发布版自测 `Eleven.exe --test` 在当前目录写入 checks.log 和示例图。可选的 `--test-remote` 读取服务器目录和 /etc/os-release，测试会话索引、两轮续聊、重连、上传、图片识别和临时目录中的写入与拒绝，创建测试会话并消耗少量模型额度。

使用 `--test-usage` 验证三个命令的初始标签、左右键、鼠标点击和 Esc 返回。使用 `--test-commands` 验证 11 命令列表、模型菜单、切换模型后续聊和交互帮助，会创建测试会话并消耗少量模型额度。

另外提供 `--test-desktop`（外观、路径、历史、导出）、`--test-startup`（隔离偏好、实际加载与通知）、`--test-panels`（统计与帮助）、`--test-directories`（临时 Git 项目、改名、目录、@、差异）和 `--test-parallel`（真实并行回复与计划审批）。除第一个外需连接 11，部分测试创建测试会话或消耗模型额度，结果见 desktop-checks.log。

生成安装包需要 NSIS 3 Unicode 版。将 `makensis.exe` 加入 PATH 后执行 `./Package.ps1`，或使用 `./Package.ps1 -MakeNSIS 'C:\Tools\NSIS\makensis.exe'`。安装版、便携版和校验文件输出到 `bin/dist/<版本号>/`。

## 许可与致谢

Eleven 按 [MIT 许可证](LICENSE) 发布，第三方组件保留各自许可证。

使用 [Markdig](https://github.com/xoofx/markdig) 解析 Markdown。随附 Markdig 和 .NET 的许可文本。开源方案调研参考了 [CloudCLI](https://github.com/devbravo-ai/cloudcli) 和 [Claude Code Web](https://github.com/fafawlf/claude-code-web)。客户端独立实现，未引入这两个项目的服务端。

<a id="en"></a>

## English

Eleven connects a Windows desktop to Claude Code running on a Linux server over OpenSSH. It uses the server’s existing account, proxy, project files and session history. Claude Code runs only on the server. Eleven does not require a permanent server daemon. The desktop interface supports English and Simplified Chinese. This project is independent of Anthropic.

### Install and connect

1. Download the installer or portable ZIP above. Both include the .NET runtime and require Windows x64 with the OpenSSH client. The binaries are unsigned, so Windows may show an unknown publisher. Download from this repository’s Releases and compare `Get-FileHash .\Eleven-Setup-x64.exe -Algorithm SHA256` with `SHA256SUMS.txt` from the same release. Substitute the ZIP filename for the portable edition.
2. Install Bash, Python 3.9+, Git, tmux and Claude Code on the Linux server. Set up Claude Code authentication and any proxy on that server. Eleven expects `/usr/local/bin/claude`. It was tested with Claude Code 2.1.356 and GNU tools. Menus and supported commands can vary by version.
3. Add an SSH alias to `%USERPROFILE%\.ssh\config`. Replace the example host, username and key path with your own.

   ```sshconfig
   Host 11
       HostName dev.example.org
       User demo
       IdentityFile ~/.ssh/id_ed25519
   ```

4. Run `ssh 11`, verify the server’s host key, sign in, then exit. From Windows, confirm that `ssh -o BatchMode=yes 11 /usr/local/bin/claude --version` succeeds without prompting. If the connection fails, check the network, VPN and SSH configuration. The refresh button at the bottom left rechecks SSH and the remote CLI.
5. By default, Eleven uses alias `11` and reads the remote `$HOME`. To change the alias, home directory or network shares, edit a copy of [connection.example.json](connection.example.json) and save it at `%LOCALAPPDATA%\Eleven\connection.json`. Keep passwords, tokens and private keys out of this file. File access over SSH works without network shares.
6. Start Eleven from the Start menu or run the extracted `Eleven.exe`. Setup installs to `%LOCALAPPDATA%\Programs\Eleven`. Close the app before upgrading or uninstalling. Uninstall through Windows Settings → Installed apps. Both editions use the same local data directory, which remains after uninstall.

“11” in the interface refers to the configured server. Back up and separate local history before switching servers to avoid sending a conversation or path to a different host.

### Four modes

Use the title bar to switch between **Codex**, **ChatGPT**, **Claude Code** and **Claude**. The two CLIs run on the SSH server with separate conversation lists and drafts. The two websites have independent Microsoft Edge WebView2 profiles and retain their pages when switching.

In both CLI views, your messages appear on the right and assistant replies are labeled on the left. Drag the right edge of the conversation sidebar to resize it. Double-click the divider to reset. Each CLI remembers its own width. Hover over a conversation to see the full title and directory.

#### Codex on the SSH server

Install and sign in to Codex CLI on the server. The non-interactive SSH environment must support `codex app-server --listen stdio://`. Eleven opens the SSH channel on the first visit without exposing a server port. Search loaded threads by title or directory, load more or resume a thread. The view displays the latest 60 turns and sends follow-ups to the original thread.

Choose a Linux working directory for a new thread and select a model from the header. Type `/` for commands, use the arrow keys to select, Tab to complete and Enter to run. Available commands are `/new`, `/resume`, `/model`, `/status` and `/help`. Enter sends a message and Shift+Enter inserts a line break. Paste images or attach up to eight files of 5 MiB each, 16 MiB total. Images use image input. Other files remain in a private `eleven-*` folder under your remote home until you remove them.

Codex uses a read-only sandbox with on-request approval. Review commands and file requests before granting one-time access. Stop interrupts the current turn. After a disconnect, refresh and resume from history. Messages are not automatically resent.

#### ChatGPT and Claude Web

Configure a trusted HTTP proxy hostname or IPv4 address and port under **Claude Code → ⚙ → Web proxy** or at the top right of either website. The default is `127.0.0.1:3128`. Eleven stores this setting in `%LOCALAPPDATA%\Eleven\web-proxy.json` beside the `ChatGPTWeb` and `ClaudeWeb` profiles. Save web drafts before changing the proxy.

Before opening, returning to or refreshing a site, Eleven checks a CONNECT tunnel and TLS to `chatgpt.com:443` or `claude.ai:443` through the proxy. Failed checks block navigation. No direct fallback is configured. External navigation and popups are restricted, so some sign-in flows may be unavailable. The web proxy does not change server-side CLI networking, external Code chat links, GitHub update checks or Windows proxy settings.

### Interface language

By default, Eleven follows the Windows display language. Chinese locales use Simplified Chinese and all other locales use English. Open **⚙ → Interface language** or type `/settings language` in the chat. Select **Follow system**, **简体中文** or **English**. Changes take effect immediately. Press Esc to return to the chat. Eleven remembers this choice for all chats in `%LOCALAPPDATA%\Eleven\desktop.json`. Drafts, attachments, message text and native CLI output stay intact.

### One-click updates

**If you use v1.2.0 or earlier, upgrade manually once.** Close Eleven, then run the new installer or extract the portable ZIP to a writable folder.

Starting with v1.3.0, both editions can update in place. Eleven checks [GitHub Releases](https://github.com/lessonwill/Eleven/releases/latest) for stable versions at startup. Select **Update now** to download, verify, install and restart. You can cancel during download or select **Later**. Open **⚙ → Desktop settings → Check for updates** to retry or view the release.

Finish active tasks, close interactive panels and send or clear drafts and attachments in every chat first. Eleven saves your chats before restarting and stops the update if saving fails. It reopens the current chat and preserves connection settings, preferences and history. If the new version fails to start, Eleven attempts to restore the previous version.

Both editions use the same ZIP payload. The installed edition keeps its shortcut and uninstaller. Eleven checks file sizes, GitHub's SHA-256 digests, `SHA256SUMS.txt` and the executable version before installation. A failed check blocks installation. Releases are currently unsigned. Windows contacts GitHub anonymously, independently of SSH, without sending chat content or SSH settings.

### Chat and history

Choose a trusted working directory with the folder button or enter an absolute path. The non-interactive CLI can skip project trust prompts. The browser shows up to 1,500 non-hidden entries sorted by name.

Press **Enter** to send, **Shift+Enter** for a new line and **Ctrl+N** for a new conversation. **Esc** or Stop requests cancellation. An offline client may be unable to deliver the request.

The **All** (全部) view combines local and remote conversations by session ID. Pin a chat with the star. Search covers titles, paths, IDs and message text. Remote body searches start after a short pause and return matching IDs. Local matches and titles may appear first.

**On 11** (11 历史) reads main sessions from the server’s Claude configuration, usually `~/.claude/projects`. Refresh the index or open a session to load its most recent 16 turns. Scroll up to load older messages. The viewer includes user and assistant text and attachment placeholders, skipping internal reasoning, tool logs and subagent records.

Browsing leaves remote history unchanged. Sending a new message resumes the original session in its working directory and adds it to local history. Avoid writing to that session from another client at the same time. Missing directories, expired sessions or permissions can prevent resuming. Removing a local entry keeps the remote record.

Switch chats while a response streams. Each chat runs one turn at a time. The sidebar highlights running jobs, unread replies, approvals and reconnects. Return to a chat to review or stop a job. Close an interactive CLI panel with Esc before switching.

### Shortcuts and files

| Action | How it works |
| --- | --- |
| Rename | `/rename` or `/name New title` updates the local and remote title. |
| Change directories | Use `/cd` or `/cd ../project`. Manage extra read directories with `/add-dir` or add one with `/add-dir /path`. |
| Reference a file | Type `@` and part of a name or path. Select with arrows and Enter, Tab or a click. Search skips hidden items, symlinks and common dependency folders. Time and result limits apply. Inserting a path still requires tool permission to read it. |
| Upload | Attach, drag files or paste files and screenshots with Ctrl+V. Click an attachment to remove it. Uploads start on send. |
| Plan | Use `/plan task` or toggle plan mode to refine a plan using Read, Glob and Grep. Approve and execute in the current chat with its selected permissions. `/plan off` exits plan mode. |
| Review changes | `/diff` compares the remote Git working tree with HEAD, including untracked files. `/diff path` selects a file. Double-click a line to open that revision at the selected line. Supports UTF-8 text up to 2 MiB. |
| Export | `/export`, `/export md`, `/export html` or `/export pdf` saves loaded turns, attachment paths and approval decisions on Windows. HTML escapes the source text. PDF pages are images. Choose Markdown or HTML for selectable text. |

Each message accepts up to 10 files totaling 32 MiB. PNG, JPEG, GIF and WebP images are limited to 5 MiB each. Clipboard screenshots become PNGs. Images go to Claude as image content. Other files are remote paths for the Read tool, subject to format and permission support. Chat-only mode cannot read those files.

### Slash commands and inline panels

Type `/` at the start of a message to search commands by name or description. Use arrows or Page Up/Down, then Tab or click to insert. Enter completes a partial command or submits a complete one. Esc closes the suggestions. The menu starts with common commands and then loads available commands and aliases from the remote CLI. It refreshes when directories or tool modes change. Available skills depend on the project, permissions and CLI version.

- `/status`, `/config` and `/usage` open the selected tab in the current chat. Click a tab or press ← or → to switch. Press ↓ to enter Config options. Esc returns to the chat. Config changes can affect other server sessions. Use `/settings` for choices specific to this conversation.
- `/stats` shows Stats, `/cost` opens cost details in Usage and `/context` displays the context breakdown. Account quotas come from the CLI. Session cost and duration cover the current CLI process.
- `/model` opens the server’s model menu. Choose with arrows and Enter or click. You can also use `/model sonnet` or `/model haiku`. Changes apply to the next message while preserving session ID and context. Select the server default to reset.
- `/effort`, `/output-style`, `/permissions` and `/fast` are saved per conversation with its history. Fast mode depends on the account and model and may incur additional usage. `/color` changes the model button color. `/focus` toggles the sidebar.
- `/help` and `/skills` open inline. Navigate with arrows, Tab, Enter, Esc or on-screen buttons. In Help, Ctrl+F searches, and selecting a command fills the composer for confirmation. Panels support a single pasted line up to 2,048 characters.
- CLI panels use short-lived remote tmux sessions for up to 30 minutes with the current directory, session ID and model. They allow read and search tools, or no tools in chat-only mode. Panel contents stay out of local chat history. Process-local changes expire when the panel closes.
- `/clear` starts a new conversation and retains history. `/resume` opens server history. `/copy` copies the last reply. Other supported commands run on the server. Terminal output uses a fixed-width layout and normal model replies use Markdown.

### Approvals and reconnects

The default **Ask before edits** (逐次审批) mode allows Read, Glob, Grep, Write and Edit with shell access disabled. Review the full path and diff before approving one request at a time. Rejecting, closing the window, a 15-minute timeout or a file change during review prevents that write. Edits are limited to UTF-8 text up to 2 MiB inside the working directory. Writes through symlinks are disallowed. CLI and organization rules still apply. Restricted mode may ignore custom user or project settings. Read-only and chat-only modes are also available.

A remote Python process hosts the CLI for each turn without opening a listening port. Eleven reconnects by job ID and read offset with a maximum retry interval of 15 seconds. Closing the desktop window can leave work running. Reopen the unfinished local chat and select **Reconnect to the task on 11** to reconnect without resending the prompt. Jobs run for up to two hours. Restarting the server or removing a job prevents recovery.

### Links, local data and privacy

| Remote link or path | Windows behavior with the example configuration |
| --- | --- |
| `/home/demo` or `~/` | `\\files.example.org\demo` |
| `/srv/shared` | `\\files.example.org\shared` |
| Unmapped or unavailable share | Browse folders over SSH. Confirm to fetch a read-only copy up to 32 MiB. Changes are never uploaded automatically. |
| HTTP or HTTPS | Open in the default Windows browser. |

Paste a mapped UNC or network drive path to convert it to a Linux path. Right-click a file link to copy either path. Explorer opens shared folders. Windows file associations open common documents and images. Source, scripts, local HTML and unknown types open in Notepad. Open only trusted files. Markdown links, absolute paths, relative Markdown links and file URLs are supported. Wrap paths with spaces in inline code or use `[report](</home/demo/my report.pdf>)`. Line suffixes identify the file without jumping to a specific editor line.

Local history is plaintext in `%LOCALAPPDATA%\Eleven\history.json`. Downloaded copies are in `%LOCALAPPDATA%\Eleven\Copies`. Eleven does not store SSH passwords, Claude credentials or proxy settings. Messages and context use the server’s Claude configuration. Remote events, approval diffs and attachments are kept under `~/.eleven/jobs` with user-only access. Starting a new job cleans up completed jobs older than seven days. Attachment links may then expire. The CLI retains its own history separately.

### Appearance and usage

The top-right menu includes rename, directories, diff and export. The gear controls theme, zoom and desktop notifications. Use Ctrl+wheel or Ctrl+plus/minus to zoom between 80% and 150%, and Ctrl+0 to reset. Click a notification to return to the chat. Notifications include chat titles, so consider disabling them during screen sharing.

Context and Usage appear below the composer. Hover for details, click for panels or use ↻ to refresh. Context can be estimated while streaming. Usage refreshes every four minutes in the foreground and after replies when the last check is over a minute old. A dash means the CLI has no data.

### Build and test

Run `./Build.ps1` in PowerShell with the .NET 8 SDK to build and test `release/Eleven.exe`. For the installer, use NSIS 3 Unicode and run `./Package.ps1` with `makensis.exe` on PATH, or pass `-MakeNSIS 'C:\Tools\NSIS\makensis.exe'`. The installer, portable ZIP and checksums are written under `bin/dist/<version>/`.

- Local checks use `--test` and `--test-desktop` for parsing, UI, paths, history and export. Tests write logs and screenshots in the working directory.
- `--test-startup`, `--test-usage`, `--test-commands`, `--test-panels`, `--test-directories`, `--test-parallel` and `--test-remote` require a configured server. Some create temporary projects, upload files, start real sessions or consume model quota. See [TESTING.md](TESTING.md) for the test matrix in Chinese.

### License and credits

Eleven is released under the [MIT License](LICENSE). [Markdig](https://github.com/xoofx/markdig) renders Markdown. Markdig and .NET retain their own licenses and notices, included with the binaries. [CloudCLI](https://github.com/devbravo-ai/cloudcli) and [Claude Code Web](https://github.com/fafawlf/claude-code-web) were references during research. Eleven implements its own remote integration.
