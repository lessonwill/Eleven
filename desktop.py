"""Read-only desktop queries and explicit session edits on 11."""

def desktop_query(x):
    action=x["action"]
    if action=="search":
        q=x["term"].strip().casefold()
        hits=[]
        for sid,p in sessions():
            if not q:
                break
            try:
                for r in records(p):
                    if r.get("type") in ("user","assistant") and q in message_text(r).casefold():
                        hits.append(sid)
                        break
            except OSError:
                continue
        return hits
    folder=Path(x["folder"]).resolve(strict=True)
    if not folder.is_dir():
        raise ValueError(ui("找不到工作目录", "Working directory not found"))
    if action=="directory":
        if not os.access(folder,os.R_OK|os.X_OK):
            raise ValueError(ui("没有目录访问权限", "Permission denied for this directory"))
        return str(folder)
    if action=="files":
        return file_matches(folder,x)
    if action=="changes":
        return changes(folder,x.get("path"))
    if action=="rename":
        name=x["name"].strip()
        if not name or len(name)>120 or any(ord(c)<32 for c in name):
            raise ValueError(ui("标题须为 1 到 120 个字符的单行文字", "Enter a single-line title of 1 to 120 characters."))
        sid=str(uuid.UUID(x["session"]))
        args=["--resume" if any(key==sid for key,_ in sessions()) else "--session-id",sid]
        result=local_report(folder,args,"/rename "+name)
        titles=[r["customTitle"] for key,p in sessions() if key==sid for r in records(p,True) if r.get("customTitle")]
        if not titles or titles[-1]!=name:
            raise ValueError(ui("CLI 未确认新标题。", "The CLI did not confirm the new title. ")+result.get("Text","")[:150])
        return name
    if action=="meter":
        if x["usage"]:
            return local_report(folder,["--no-session-persistence"],"/usage")
        return local_report(folder,session_args(x)+["--no-session-persistence"],"/context",x["mode"])
    raise ValueError(ui("未知请求", "Unknown request"))

def local_report(folder,args,cmd,mode="chat"):
    tools="" if mode=="chat" else "Read,Glob,Grep,Edit,Write" if mode=="review" else "Read,Glob,Grep"
    argv=[CLI,"-p","--output-format","stream-json","--verbose","--strict-mcp-config","--tools",tools,*args]
    if mode in ("review","plan") or cmd!="/context":
        argv.append("--restricted")
    if mode=="plan":
        argv.extend(["--permission-mode","plan"])
    p=subprocess.run([*argv,"--",cmd],input="",text=True,capture_output=True,cwd=folder,timeout=32)
    for line in p.stdout.splitlines():
        if not line.startswith("{"):
            continue
        msg=json.loads(line)
        if cmd=="/context" and msg.get("context_usage"):
            data=msg["context_usage"]
            return dict(Text=data.get("model",""),Used=data["total_tokens"],Limit=data["raw_max_tokens"])
        if msg.get("type")=="result" and not msg.get("is_error") and cmd!="/context":
            return dict(Text=msg.get("result",""),Used=0,Limit=0)
    raise ValueError((p.stderr or ui("CLI 未返回所需数据", "The CLI did not return the requested data."))[:250])

def extra_dirs(prefs):
    dirs=[]
    for value in prefs.get("Directories") or []:
        p=Path(value)
        if not p.is_absolute() or not p.is_dir():
            raise ValueError(ui("附加目录不可用，请用 /add-dir 移除或重新选择。", "An extra directory is unavailable. Remove or replace it with /add-dir."))
        dirs.append(p.resolve())
    return dirs

def file_matches(folder,x):
    # Bound the walk, never follow links, do not traverse hidden config/cache trees.
    roots=[folder,*extra_dirs(x.get("prefs") or {})]
    term=x["term"].strip().casefold()
    results=[]
    limit=time.monotonic()+1.6
    seen=set()
    for root in roots:
        for path,dirs,files in os.walk(root,followlinks=False):
            if time.monotonic()>limit or len(results)>180:
                break
            dirs[:]=sorted(d for d in dirs if not d.startswith(".") and d not in ("node_modules","__pycache__","venv","target","obj") and not os.path.islink(os.path.join(path,d)))
            if not term:
                dirs[:]=dirs[:120]
            rel=os.path.relpath(path,root)
            for name in sorted(files)+dirs:
                if name.startswith(".") or any(ord(c)<32 for c in name):
                    continue
                match=(name if rel=="." else rel+"/"+name).casefold()
                if term and term not in match:
                    continue
                f=Path(path)/name
                if f in seen or f.is_symlink() or not (f.is_dir() or f.is_file()):
                    continue
                seen.add(f)
                results.append((not name.casefold().startswith(term),len(match),str(f)+("/" if f.is_dir() else "")))
                if len(results)>180:
                    break
            if not term:
                break
    return [r[-1] for r in sorted(results)[:60]]

def changes(folder,selected):
    def git(*args,required=True):
        p=subprocess.run(["git","--no-pager","-c","core.fsmonitor=false","--literal-pathspecs",*args],
            cwd=folder,capture_output=True,timeout=18)
        if required and p.returncode:
            raise RuntimeError(ui("无法读取 Git 工作区。", "Could not read the Git working tree. ")+p.stderr.decode(errors="replace")[:190])
        return p.stdout if not p.returncode else None
    root=Path(git("rev-parse","--show-toplevel").decode().rstrip("\n")).resolve()
    folder=root
    if not selected:
        status=git("status","--porcelain=v1","-z","--no-renames","--untracked-files=all")
        return dict(Root=str(root),Files=[dict(State=s[:2].decode(),Path=s[3:].decode(errors="replace"))
                                         for s in status.split(b"\0") if s])
    p=root/selected
    if not p.resolve().is_relative_to(root) or p.is_symlink() or ".." in Path(selected).parts or Path(selected).is_absolute():
        raise ValueError(ui("文件不在工作区内或为符号链接", "The file is outside the working tree or is a symbolic link."))
    spec="HEAD:"+selected
    size=git("cat-file","-s",spec,required=False)
    if (size and int(size)>2097152) or (p.exists() and (not p.is_file() or p.stat().st_size>2097152)):
        raise ValueError(ui("仅支持 2 MiB 以内的普通文本文件", "Only regular text files up to 2 MiB are supported."))
    old=git("cat-file","blob",spec) if size else b""
    new=p.read_bytes() if p.exists() else b""
    if b"\0" in old+new:
        raise ValueError(ui("二进制文件不提供逐行对比", "Line comparison is unavailable for binary files."))
    before=old.decode("utf-8").splitlines(keepends=True)
    after=new.decode("utf-8").splitlines(keepends=True)
    rows=[]
    for group in difflib.SequenceMatcher(None,before,after).get_grouped_opcodes(4):
        rows.append(dict(Kind="gap",Left=0,Right=0,Old="···",New="···"))
        for tag,a,b,c,d in group:
            for n in range(max(b-a,d-c)):
                left=a+n if a+n<b else None
                right=c+n if c+n<d else None
                def display(lines,i):
                    if i is None:
                        return ""
                    line=lines[i]
                    return line.rstrip("\r\n")+(" ↵" if line.endswith("\r\n") else "" if line.endswith("\n") else " ⟂")
                rows.append(dict(Kind=tag,Left=0 if left is None else left+1,Right=0 if right is None else right+1,
                         Old=display(before,left),New=display(after,right)))
    return dict(Root=str(root),Rows=rows,Before="".join(before),After="".join(after))
