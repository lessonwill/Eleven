# Bundled before bridge.py and executed by the same SSH-only Python interpreter.
from contextlib import contextmanager
from concurrent.futures import ThreadPoolExecutor
import re
import select

PANEL_NAMES = {"stats","cost","usage","status","help","model","config","permissions","skills","agents","mcp","hooks",
               "memory","output-style","theme","effort","tasks","diff","sandbox","plugin","changelog"}
KEYS = {"Up","Down","Left","Right","Escape","Enter","Tab","BTab","BSpace","Home","End","Delete","PageUp","PageDown","C-c","C-u"}
NAME_PATTERN = r"[a-zA-Z0-9][a-zA-Z0-9_.:-]{0,150}"

def mode_args(mode):
    return (["--restricted"] if mode=="review" else [])+["--strict-mcp-config","--tools",
        "" if mode=="chat" else "Read,Glob,Grep"]

@contextmanager
def cli_screen(folder,mode,width,height,chat=None):
    with tempfile.TemporaryDirectory(prefix="eleven-cmd-") as d:
        def tm(*args):
            return subprocess.check_output(["/usr/bin/tmux","-f","/dev/null","-S",d+"/s",*args],
                       cwd=folder,text=True,timeout=4,stderr=subprocess.DEVNULL)
        try:
            tm("new-session","-d","-x",str(width),"-y",str(height),"-s","c",
               CLI,*mode_args(mode),*(session_args(chat) if chat else []))
            deadline=time.monotonic()+14
            while time.monotonic()<deadline:
                time.sleep(.22)
                screen=tm("capture-pane","-p")
                if any(t in screen.lower() for t in ("trust this","trust the files","sign in to claude")):
                    raise RuntimeError(ui("11 的 CLI 正在等待项目授权或登录，未自动确认。", "The CLI on 11 needs project approval or sign-in. No prompt was accepted automatically."))
                if "❯" in screen and any(k in screen for k in ("for shortcuts","permission","shift+","Try \"")):
                    yield tm
                    return
            raise RuntimeError(ui("11 上的 CLI 交互页面未就绪。", "The interactive CLI on 11 is not ready."))
        finally:
            try:
                tm("kill-server")
            except (OSError,subprocess.SubprocessError):
                pass

def tui_commands(folder, mode):
    with cli_screen(folder,mode,150,540) as tm:
        tm("send-keys","-l","/")
        found={}
        for delay in (.4,.5,.8):
            time.sleep(delay)
            pane=tm("capture-pane","-p")
            rows=re.findall(r"^ +(?:❯ +)?/("+NAME_PATTERN+r")[ \t]{2,}([^\n]+)$",pane,re.M)
            for name,desc in rows:
                found[name]=desc.strip()
            if len(found)>25:
                break
        return found

def session_args(chat):
    sid=str(uuid.UUID(chat["session"]))
    # A CLI menu may have already created the file for this chat.
    exists=chat["resume"] or any(key==sid for key,_ in sessions())
    args=["--resume" if exists else "--session-id",sid]
    prefs=chat.get("prefs") or {}
    model=prefs.get("Model")
    if model:
        if not re.fullmatch(r"[a-zA-Z0-9][a-zA-Z0-9_.:\[\]-]{0,149}",model):
            raise ValueError(ui("无效模型", "Invalid model"))
        args.extend(["--model",model])
    effort=prefs.get("Effort")
    if effort:
        if effort not in ("low","medium","high","xhigh","max"):
            raise ValueError(ui("不支持此推理强度", "Unsupported reasoning effort"))
        args.extend(["--effort",effort])
    settings={}
    if prefs.get("Style"):
        settings["outputStyle"]=str(prefs["Style"])
    if isinstance(prefs.get("Fast"),bool):
        settings["fastMode"]=prefs["Fast"]
    if settings:
        args.extend(["--settings",json.dumps(settings)])
    for d in extra_dirs(prefs):
        args.extend(["--add-dir",str(d)])
    if prefs.get("Name"):
        args.extend(["--name",str(prefs["Name"])[:120]])
    return args

def sdk_commands(folder,mode):
    init={"type":"control_request","request_id":"list","request":{"subtype":"initialize"}}
    p=subprocess.run([CLI,"-p","--verbose","--no-session-persistence","--input-format","stream-json",
        "--output-format","stream-json",*mode_args(mode)],cwd=folder,input=json.dumps(init)+"\n",
        text=True,capture_output=True,timeout=21)
    result={}
    models=[]
    styles=[]
    for line in p.stdout.splitlines():
        try:
            e=json.loads(line)
        except ValueError:
            continue
        if e.get("type")!="control_response":
            continue
        info=e["response"].get("response",{})
        for m in info.get("models",[]):
            if not m.get("value") or not m.get("resolvedModel"):
                continue
            models.append(dict(Value=m["value"], Id=m["resolvedModel"],Label=m.get("displayName") or m["value"],
                Description=m.get("description") or "", Efforts=m.get("supportedEffortLevels") or [],
                Fast=bool(m.get("supportsFastMode"))))
        styles=info.get("available_output_styles") or []
        for c in info.get("commands",[]):
            name=c.get("name","")
            for item in [name]+(c.get("aliases") or []):
                if not re.fullmatch(NAME_PATTERN,item) or item=="workflow-launch-exec":
                    continue
                desc=" ".join((c.get("description") or "").split())[:400]
                hint=" ".join((c.get("argumentHint") or "").split())[:125]
                result[item]=dict(Name=item,Description=desc,Hint=hint,Terminal=False)
    return result,models,styles

def command_list(x):
    folder=x["folder"]
    with ThreadPoolExecutor(max_workers=2) as pool:
        sdk=pool.submit(sdk_commands,folder,x["mode"])
        tty=pool.submit(tui_commands,folder,x["mode"])
        try:
            items,models,styles=sdk.result()
        except (OSError,RuntimeError,subprocess.SubprocessError):
            items,models,styles={},[],[]
        try:
            for name,desc in tty.result().items():
                if name not in items:
                    items[name]=dict(Name=name,Description=desc,Hint="",Terminal=True)
        except (OSError,RuntimeError,subprocess.SubprocessError):
            pass
    if not items:
        raise RuntimeError(ui("未收到 CLI 命令列表，请检查目录或刷新连接。", "No CLI commands returned. Check the directory or refresh the connection."))
    return dict(Commands=list(items.values()), Models=models, Styles=styles)

SGR=re.compile(r"\x1b\[([0-9;:]*)m")

def settings_view(frame):
    """Read the remote tab order and selection from the actual Settings strip."""
    lines=frame.split("\n")
    for i in range(len(lines)-1,-1,-1):
        line=lines[i]
        if "Settings" not in line and "Help" not in line:
            continue
        labels=SGR.sub("",line).split()
        if labels[:4]==["Settings","Status","Config","Usage"]:
            tabs=labels[1:]
        elif labels[:5]==["Help","General","Commands","Custom","commands"]:
            tabs=["General","Commands","Custom commands"]
        else:
            continue
        # tmux renders the active tab with a background or reverse video.
        for codes,label in re.findall(r"\x1b\[([0-9;:]*)m([^\x1b]+)",line):
            if label.strip() in tabs and any(n in (7,48) or 40<=n<=47 or 100<=n<=107
                    for n in (int(v) for v in re.split("[;:]",codes) if v)):
                return tabs,label.strip(),"\n".join(lines[i+1:]).lstrip("\n")
    return None

def switch_settings(tm,target=None,key=None):
    # Config may have focus on its search box or an arbitrary row. Only use the
    # shortcuts advertised by the current view. Never press Enter or Space.
    previous=None
    deadline=time.monotonic()+3
    while time.monotonic()<deadline:
        view=settings_view(tm("capture-pane","-p","-e"))
        if not view:
            return
        tabs,active,body=view
        if target is not None and target not in tabs:
            return
        hint=SGR.sub("",body).rstrip().split("\n")[-1]
        if active=="Config" and "/ to search" in hint:
            step="/"
        elif active=="Config" and "↑ to switch tabs" in hint:
            step="Up"
        elif target is None:
            tm("send-keys",key)
            return
        elif target==active:
            return
        else:
            step="Right" if tabs.index(target)>tabs.index(active) else "Left"
        # Wait for the actual selection to change instead of predicting it.
        if (active,step)!=previous:
            tm("send-keys",step)
            previous=(active,step)
        time.sleep(.06)

def interact(x):
    cmd=x["command"]
    if not re.fullmatch(r"/"+NAME_PATTERN+r"( [^\x00-\x1f\x7f]{0,2048})?",cmd):
        raise ValueError(ui("请输入单行命令", "Enter a single-line command."))
    # Settings can be taller than the visible viewport. Keep the tab strip in the capture.
    settings=cmd in ("/usage","/status","/config","/cost","/stats","/help")
    height=100 if settings else 28
    with cli_screen(x["folder"],x["mode"],86,height,x) as tm:
        if cmd[1:] in PANEL_NAMES:
            tm("send-keys","-l",cmd)
            time.sleep(.45)
            if not any(re.fullmatch(r"❯\s*"+re.escape(cmd),s.strip()) for s in tm("capture-pane","-p").splitlines()):
                raise RuntimeError(ui("未能在当前会话打开命令。", "Could not open the command in this chat."))
            tm("send-keys","Enter")
            time.sleep(.5)
            if cmd in ("/config","/cost","/stats"):
                switch_settings(tm,target={"/config":"Config","/cost":"Usage","/stats":"Stats"}[cmd])
        else:
            tm("send-keys","-l",cmd)
        last=None
        sent_key=False
        buffered=b""
        end=time.monotonic()+1800
        while time.monotonic()<end:
            try:
                frame=tm("capture-pane","-p","-e").rstrip()
            except subprocess.CalledProcessError:
                break
            if frame!=last:
                if sent_key and cmd[1:] in PANEL_NAMES:
                    plain=re.sub(r"\x1b\[[0-9;:]*m","",frame)
                    if re.search(r"^─{20,}\n❯[^\S\n]*\n─{20,}",plain,re.M):
                        return
                view=settings_view(frame) if settings else None
                if view:
                    tabs,active,body=view
                    output({"Screen":body,"Session":x["session"],"Tabs":tabs,"Selected":active})
                else:
                    output({"Screen":frame,"Session":x["session"]})
                last=frame
            if b"\n" not in buffered:
                if not select.select([sys.stdin.buffer],[],[],.25)[0]:
                    continue
                chunk=os.read(sys.stdin.fileno(),16384)
                if not chunk:
                    break
                buffered+=chunk
                if b"\n" not in buffered:
                    continue
            line,buffered=buffered.split(b"\n",1)
            req=json.loads(line)
            key=req.get("key")
            text=req.get("text","")
            if settings and isinstance(req.get("tab"),str):
                switch_settings(tm,target=req["tab"])
            elif settings and key in ("Left","Right") and settings_view(frame):
                switch_settings(tm,key=key)
            elif key in KEYS:
                sent_key=True
                tm("send-keys",key)
                if key=="Escape" and settings:
                    return
            elif text and len(text)<=2048 and all(c.isprintable() for c in text):
                tm("send-keys","-l","--",text)
