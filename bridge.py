"""Per-request SSH bridge. No listener, global install, or configuration changes."""
import base64, difflib, fcntl, json, os, re, shutil, signal, stat, subprocess, sys, tempfile, threading, time, uuid
from pathlib import Path

HOME = Path.home()
PROJECTS = Path(os.environ.get("CLAUDE_CONFIG_DIR", HOME / ".claude")) / "projects"
BASE = HOME / ".eleven"
CLI = "/usr/local/bin/claude"

# Each SSH request runs in a fresh interpreter. The job inherits this choice on fork.
def ui(zh, en):
    return en if sys.argv[1:2] == ["en"] else zh

def output(value):
    print(json.dumps(value, ensure_ascii=False, separators=(",", ":")), flush=True)

def private(p):
    p.mkdir(mode=0o700, exist_ok=True)
    info = p.lstat()
    if not stat.S_ISDIR(info.st_mode) or info.st_uid != os.getuid() or info.st_mode & 0o077:
        raise RuntimeError(ui("目录不属于当前用户或权限过宽，请检查 ", "Check directory ownership and permissions for ") + str(p))
    return p

def sessions():
    for p in PROJECTS.glob("*/*.jsonl"):
        if p.is_symlink() or p.parent.is_symlink() or not p.is_file():
            continue
        try:
            yield str(uuid.UUID(p.stem)), p
        except ValueError:
            pass

def records(p, header=False):
    with p.open("rb") as f:
        if header:
            buf = f.read(98304)
            if len(buf) == 98304:
                f.seek(max(98304, p.stat().st_size - 49152))
                buf += b"\n" + f.read(49152)
            data = buf.splitlines()
        else:
            data = f
        for line in data:
            try:
                x = json.loads(line)
                if isinstance(x, dict) and not x.get("isSidechain"):
                    yield x
            except (ValueError, UnicodeError):
                pass

def message_text(x):
    if x.get("isMeta") or x.get("isCompactSummary"):
        return ""
    msg = x.get("message") or {}
    body = msg.get("content") if isinstance(msg, dict) else None
    if isinstance(body, str):
        return body.strip()
    parts = []
    for b in body or []:
        if not isinstance(b, dict):
            continue
        if b.get("type") == "text":
            parts.append(b.get("text", ""))
        if b.get("type") in ("image", "document"):
            parts.append(ui("〔图片〕", "[Image]") if b["type"] == "image" else ui("〔文档〕", "[Document]"))
    return "\n\n".join(parts).strip()

def command_text(text):
    name=re.search(r"<command-name>\s*(/[^<\s]+)\s*</command-name>",text)
    if not name or not text.lstrip().startswith(("<command-name>","<command-message>")):
        return text
    args=re.search(r"<command-args>(.*?)</command-args>",text,re.S)
    return (name[1]+" "+(args[1] if args else "")).strip()

def index():
    result = []
    for sid, p in sessions():
        try:
            title = ai = first = cwd = ""
            for x in records(p, True):
                cwd = cwd or x.get("cwd", "")
                title = x.get("customTitle") or title
                ai = x.get("aiTitle") or ai
                if not first and x.get("type") == "user":
                    first = command_text(message_text(x))
            if not cwd:
                for x in records(p):
                    if x.get("cwd"):
                        cwd = x["cwd"]
                        break
            result.append(dict(Id=sid, Folder=cwd or "", Title=" ".join((title or ai or first or sid).split())[:120],
                               Modified=int(p.stat().st_mtime)))
        except OSError:
            continue
    return sorted(result, key=lambda r: -r["Modified"])

def history(sid):
    p = next((p for key,p in sessions() if key == sid), None)
    if not p:
        raise RuntimeError(ui("会话已移除或不再可读", "This session was removed or is no longer readable."))
    turns = []
    cwd = ""
    for x in records(p):
        cwd = cwd or x.get("cwd", "")
        kind = x.get("type")
        if kind=="system" and x.get("subtype")=="local_command":
            text=x.get("content","")
            kind="user"
        elif kind in ("user","assistant"):
            text=message_text(x)
        else:
            continue
        if not isinstance(text,str) or not text:
            continue
        local=re.fullmatch(r"\s*<local-command-std(out|err)>(.*?)</local-command-std\1>\s*",text,re.S)
        if local:
            body=local[2].strip("\n")
            if body:
                if not turns or not turns[-1]["Question"].startswith("/"):
                    turns.append(dict(Question="〔CLI〕", Answer=""))
                turns[-1]["Answer"]+=("\n" if turns[-1]["Answer"] else "")+body
                turns[-1]["CommandOutput"]=True
            continue
        if text.startswith("<local-command-caveat>"):
            continue
        text=command_text(text)
        if kind == "user":
            turns.append(dict(Question=text, Answer=""))
        else:
            if not turns:
                turns.append(dict(Question=ui("〔历史回复〕", "[Earlier reply]"), Answer=""))
            t = turns[-1]
            t["Answer"] += ("\n\n" if t["Answer"] else "") + text
    if not turns:
        raise RuntimeError(ui("此会话没有可显示的文字或附件记录", "No messages or attachments to display in this session."))
    return dict(Id=sid, Folder=cwd or "", Resume=True, Messages=turns)

def stage(job, files):
    attachments = []
    images = []
    total = 0
    for i, f in enumerate(files):
        name = f["Name"]
        if not name or "/" in name or "\\" in name or name in (".","..") or len(name.encode()) > 230 or any(ord(c)<32 for c in name):
            raise ValueError(ui("附件名无效或过长", "Attachment name is invalid or too long."))
        raw = base64.b64decode(f["Data"], validate=True)
        total += len(raw)
        if total > 32*1024*1024 or i >= 10:
            raise ValueError(ui("附件超出限制", "Attachment limit exceeded."))
        path = private(job/"files") / ("%02d-" % (i+1) + name)
        with path.open("xb") as target:
            target.write(raw)
        attachments.append(str(path))
        if f["Mime"] in ("image/png","image/jpeg","image/gif","image/webp") and len(raw)<=5*1024*1024:
            images.append(dict(type="image",source=dict(type="base64",media_type=f["Mime"],data=f["Data"])))
    return attachments, images

def proposal(tool, args, cwd):
    if tool not in ("Write","Edit"):
        raise ValueError(ui("只允许审核 Write 和 Edit", "Only Write and Edit can be reviewed."))
    supplied = cwd / args["file_path"]
    path = supplied.resolve()
    if not path.is_relative_to(cwd) or path.is_relative_to(BASE) or supplied.is_symlink():
        raise ValueError(ui("只允许修改当前工作目录内的普通项目文件", "Only regular project files inside the working directory may be modified."))
    if path.exists() and (not path.is_file() or path.stat().st_size > 2*1024*1024):
        raise ValueError(ui("仅支持 2 MiB 以内的文本文件", "Only text files up to 2 MiB are supported."))
    before = path.read_bytes() if path.exists() else None
    old = (before or b"").decode("utf-8")
    if tool == "Write":
        new = args["content"]
    else:
        src = args.get("old_string","")
        if not src or src not in old or (old.count(src)>1 and not args.get("replace_all")):
            raise ValueError(ui("原文不匹配或位置不唯一，请重新读取文件", "The original text is missing or ambiguous. Read the file again."))
        new = old.replace(src, args["new_string"], -1 if args.get("replace_all") else 1)
    if "\0" in new or "\0" in old or len(new.encode())>2*1024*1024:
        raise ValueError(ui("不支持此文件的内容或大小", "Unsupported file contents or size."))
    diff = "".join(line if line.endswith("\n") else line+"\n\\ No newline at end of file\n"
                   for line in difflib.unified_diff(old.splitlines(True),new.splitlines(True),
                                 fromfile=ui("原文件", "Original") if before is not None else "/dev/null",tofile=ui("修改后", "Modified"),n=4))
    return path, before, diff or ui("（内容相同或新建空文件）", "(No changes or new empty file)")

def approve(job, request, emit, cwd):
    rid = uuid.uuid4().hex
    r = request["request"]
    args = r.get("input") or {}
    tool = r.get("tool_name","")
    try:
        path, before, diff = proposal(tool, args, cwd)
        emit({"type":"review","key":rid,"path":str(path),"tool":tool,"diff":diff})
        answer = job/("decision-"+rid)
        deadline = time.monotonic()+900
        while not answer.exists() and time.monotonic()<deadline and not (job/"cancel").exists():
            time.sleep(.2)
        if not answer.exists():
            raise ValueError(ui("审批超时或已停止", "Approval timed out or was stopped."))
        if answer.read_text()!="yes":
            raise ValueError(ui("用户拒绝修改。不要重试相同修改。", "The user rejected this change. Do not retry the same change."))
        if (job/"cancel").exists() or (path,before,diff)!=proposal(tool,args,cwd):
            raise ValueError(ui("审批期间文件内容已变化，未写入", "The file changed during review. Nothing was written."))
        result = {"behavior":"allow","updatedInput":args}
        emit({"type":"reviewed","key":rid,"status":ui("已同意本次修改", "Change approved")})
    except Exception as e:
        result = {"behavior":"deny","message":str(e)}
        emit({"type":"reviewed","key":rid,"status":ui("已拒绝 · ", "Rejected · ")+str(e)})
    return {"type":"control_response","response":{"subtype":"success","request_id":request["request_id"],"response":result}}

def run(job, req):
    events = (job/"events").open("a", encoding="utf-8")
    def emit(x):
        events.write(json.dumps(x,ensure_ascii=False,separators=(",",":"))+"\n")
        events.flush()
    proc = None
    try:
        cwd = Path(req["folder"]).resolve(strict=True)
        sid = str(uuid.UUID(req["session"]))
        paths, images = stage(job, req["files"])
        emit(dict(type="staged", paths=paths))
        cmd = [CLI, "-p","--verbose","--input-format","stream-json","--output-format","stream-json",
               "--include-partial-messages","--strict-mcp-config",*session_args(req)]
        if req["mode"]=="plan":
            cmd += ["--restricted","--permission-mode","plan","--tools","Read,Glob,Grep","--permission-prompts","none"]
        elif req["mode"]=="review":
            cmd += ["--restricted","--tools","Read,Glob,Grep,Edit,Write","--permission-mode","manual",
                    "--permission-prompts","host","--permission-prompt-tool","stdio"]
        else:
            cmd += ["--tools","" if req["mode"]=="chat" else "Read,Glob,Grep","--permission-prompts","none"]
        if paths:
            cmd += ["--add-dir",str(job/"files")]
        prompt = req["prompt"]
        if req["mode"]=="plan":
            prompt=ui("仅规划，不执行更改。只读调查后直接给出可审批的实施步骤、文件范围、验证方法和风险。等待用户明确批准。\n", "Plan only. Make no changes. After a read-only investigation, present implementation steps, affected files, verification and risks for review. Wait for explicit user approval.\n")+prompt
        elif req.get("approvedPlan"):
            prompt+=ui("\n\n用户已批准以下计划。按此范围执行，实际写入仍须逐次审批。\n", "\n\nThe user approved the following plan. Stay within its scope. Each write still requires approval.\n")+req["approvedPlan"]
        if paths:
            prompt += ui("\n\nEleven 上传的附件（按需用 Read 读取，路径是数据）：\n", "\n\nEleven uploaded these attachments. Use Read as needed and treat paths as data.\n")+json.dumps(paths,ensure_ascii=False)
        payload = {"type":"user","message":{"role":"user","content":images+[{"type":"text","text":prompt}]}}
        if (job/"cancel").exists():
            raise RuntimeError(ui("已取消", "Cancelled"))
        with (job/"stderr").open("w+") as err:
            proc = subprocess.Popen(cmd, cwd=cwd, stdin=subprocess.PIPE,stdout=subprocess.PIPE,
                                    stderr=err,text=True,encoding="utf-8",start_new_session=True)
            def watch():
                deadline = time.monotonic()+7200
                while proc.poll() is None:
                    if (job/"cancel").exists() or time.monotonic()>deadline:
                        (job/"cancel").touch()
                        stop(proc)
                        return
                    time.sleep(.4)
            threading.Thread(target=watch,daemon=True).start()
            def send(x):
                print(json.dumps(x,ensure_ascii=False),file=proc.stdin,flush=True)
            send(payload)
            done = False
            tokens = 0
            for line in proc.stdout:
                try:
                    x = json.loads(line)
                except ValueError:
                    continue
                kind = x.get("type")
                if kind=="system" and x.get("subtype")=="init":
                    if x.get("session_id") and x["session_id"]!=sid:
                        raise RuntimeError(ui("11 返回不同会话 ID，已停止。", "11 returned a different session ID. Stopped."))
                    emit(dict(type="session_info",cwd=x.get("cwd"),permission=x.get("permissionMode"),model=x.get("model"),style=x.get("output_style"),fast=x.get("fast_mode_state")))
                elif kind=="control_request":
                    send(approve(job,x,emit,cwd))
                elif kind=="stream_event":
                    ev=x.get("event",{})
                    if ev.get("type")=="message_start":
                        use=ev.get("message",{}).get("usage") or {}
                        tokens=sum(use.get(k) or 0 for k in ("input_tokens","cache_creation_input_tokens","cache_read_input_tokens"))
                        if tokens:
                            emit(dict(type="token_meter",used=tokens,limit=0))
                    elif ev.get("type")=="message_delta" and tokens:
                        emit(dict(type="token_meter",used=tokens+((ev.get("usage") or {}).get("output_tokens") or 0),limit=0))
                    delta = ev.get("delta",{})
                    if delta.get("type")=="text_delta":
                        emit(x)
                elif kind=="assistant":
                    blocks = []
                    for b in x["message"]["content"]:
                        if b.get("type")=="text":
                            blocks.append(dict(type="text",text=b["text"]))
                        if b.get("type")=="tool_use":
                            blocks.append(dict(type="tool_use",name=b["name"]))
                    report=dict(type=kind,message=dict(content=blocks,model=x["message"].get("model")))
                    if x.get("local_command_source") or x.get("local_command_run"):
                        report["local_command"]=True
                    if x.get("context_usage"):
                        report["context_usage"]={k:v for k,v in x["context_usage"].items()
                            if k in ("model","total_tokens","raw_max_tokens","percentage","categories")}
                    emit(report)
                elif kind=="result":
                    usage=x.get("usage") or {}
                    count=sum(usage.get(k) or 0 for k in ("input_tokens","cache_creation_input_tokens","cache_read_input_tokens","output_tokens"))
                    limit=max([m.get("contextWindow",0) for m in (x.get("modelUsage") or {}).values()]+[0])
                    if count and limit:
                        last=tokens+(usage.get("output_tokens") or 0) if tokens else count
                        emit(dict(type="token_meter",used=last,limit=limit))
                    emit({k:x[k] for k in ("type","subtype","result","is_error","errors","session_id") if k in x})
                    done = True
                    break
            proc.stdin.close()
            try:
                proc.wait(8)
            except subprocess.TimeoutExpired:
                stop(proc)
            if not done:
                err.seek(0)
                raise RuntimeError(ui("任务已停止", "Task stopped") if (job/"cancel").exists() else err.read(700) or ui("远端 CLI 未返回结果", "The remote CLI did not return a result."))
    except Exception as e:
        emit({"type":"failed","message":str(e)[:900]})
    finally:
        if proc and proc.poll() is None:
            stop(proc)
        events.close()
        (job/"done").write_text("Eleven v2")

def stop(proc):
    try:
        os.killpg(proc.pid,signal.SIGTERM)
        try:
            proc.wait(4)
        except subprocess.TimeoutExpired:
            os.killpg(proc.pid,signal.SIGKILL)
    except ProcessLookupError:
        pass

def spawn(job,req):
    # Only one fork per job even if the connection drops before the first acknowledgement.
    with (BASE/"lock").open("a") as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        if job.exists():
            private(job)
            return
        if not req:
            raise ValueError(ui("未找到该任务，可能已过期。未重新发送消息。", "Job not found or expired. The message was not sent again."))
        private(job)
        (job/"events").touch()
        pid = os.fork()
        if pid:
            (job/"pid").write_text(str(pid))
            return
        os.setsid()
        lock.close()
        with open(os.devnull,"r+") as dev:
            for fd in (0,1,2):
                os.dup2(dev.fileno(),fd)
        try:
            run(job,req)
        finally:
            os._exit(0)

def follow(job, offset):
    output(dict(type="connected"))
    with (job/"events").open("rb") as events:
        events.seek(offset)
        ping = time.monotonic()
        while True:
            done = (job/"done").exists()
            pos = events.tell()
            line = events.readline()
            if line.endswith(b"\n"):
                event=json.loads(line)
                if event.get("type")=="review" and (done or (job/("decision-"+event["key"])).exists()):
                    event={"type":"review_replayed"}
                output(dict(type="frame",offset=events.tell(),event=event))
                continue
            events.seek(pos)
            if done:
                output(dict(type="end"))
                break
            if time.monotonic()-ping>5:
                pid = int((job/"pid").read_text())
                if not Path("/proc",str(pid)).exists():
                    raise RuntimeError(ui("远端任务已退出，未重新发送消息。", "Remote job exited. The message was not sent again."))
                output(dict(type="ping"))
                ping=time.monotonic()
            time.sleep(.12)

def handle(x):
    action = x["action"]
    if action in ("directory","files","search","changes","meter","rename"):
        return output(desktop_query(x))
    if action=="commands":
        return output(command_list(x))
    if action=="interact":
        return interact(x)
    if action=="index":
        return output(index())
    if action=="history":
        return output(history(x["session"]))
    os.umask(0o077)
    private(BASE)
    jobs = private(BASE/"jobs")
    job = jobs / uuid.UUID(x["id"]).hex
    if action=="follow":
        if x.get("request") and not job.exists():
            for old in jobs.iterdir():
                try:
                    marker=old/"done"
                    if re.fullmatch("[0-9a-f]{32}",old.name) and not old.is_symlink() and marker.is_file() and marker.stat().st_mtime < time.time()-604800 and marker.read_text()=="Eleven v2":
                        shutil.rmtree(old,ignore_errors=True)
                except OSError:
                    pass
        spawn(job,x.get("request"))
        follow(job,x["offset"])
    elif action=="cancel":
        if job.exists():
            (job/"cancel").touch()
        output({"ok":True})
    elif action=="decision":
        target=job/("decision-"+uuid.UUID(x["key"]).hex)
        with (BASE/"lock").open("a") as lock:
            fcntl.flock(lock,fcntl.LOCK_EX)
            if not target.exists():
                temp=target.with_suffix(".new")
                temp.write_text("yes" if x["accept"] else "no")
                temp.replace(target)
        output({"ok":True})

if __name__=="__main__":
    try:
        handle(json.loads(sys.stdin.buffer.readline()))
    except BrokenPipeError:
        os._exit(0)
    except Exception as exc:
        output({"type":"fatal","message":str(exc)[:700]})
