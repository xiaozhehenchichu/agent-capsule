"""Isolated WSL tests for AgentCapsule. Run with: /usr/bin/python3 -I -B tests/wsl_test.py"""
import hashlib
import importlib.machinery
import importlib.util
import json
import os
import re
import shutil
import subprocess
import tempfile
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1] / "wsl"


def extract_const(cs_text: str, name: str) -> str:
    m = re.search(rf"internal const string {re.escape(name)} =(.*?);\n", cs_text, re.S)
    assert m is not None, f"Could not find {name}"
    return "".join(re.findall(r'"([^"]*)"', m.group(1)))


def exercise(tmp: Path) -> None:
    home = tmp / "home"
    sockets = tmp / "sockets"
    home.mkdir()
    sockets.mkdir(mode=0o700)
    local = home / ".local"
    tools = local / "bin"
    hub = tools / "agent-capsule"
    tok_bin = tools / "agent-capsule-tokens"
    mob_bin = tools / "agent-capsule-mobile"
    home_py = local / "lib/agent-capsule/home.py"
    status_py = local / "lib/agent-capsule/status.py"
    bridge_py = local / "lib/agent-capsule/bridge.py"
    state = local / "state/agent-capsule"
    sock_name = f"pbtest-{os.getpid()}"
    env = dict(
        HOME=str(home),
        PATH=f"{tools}:/usr/bin:/bin",
        LANG="C.UTF-8",
        LC_ALL="C.UTF-8",
        SHELL="/bin/bash",
        TERM="xterm-256color",
        TMUX_TMPDIR=str(sockets),
        AGENT_CAPSULE_SOCKET=sock_name,
        XDG_CONFIG_HOME=str(home / ".config"),
        PYTHONDONTWRITEBYTECODE="1",
    )

    def run(*args, ok=True, data=""):
        ret = subprocess.run(
            [str(a) for a in args],
            cwd=str(home),
            input=data,
            text=True,
            env=env,
            timeout=10,
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
        )
        if (ret.returncode == 0) != ok:
            raise RuntimeError((str(args[0]), ret.returncode, ret.stdout[:200], ret.stderr[:200]))
        return ret.stdout

    def tmux(*args):
        return subprocess.run(
            ["/usr/bin/tmux", "-L", sock_name, *args],
            capture_output=True,
            text=True,
            errors="replace",
            env=env,
            timeout=5,
        )

    def install(action, ok=True):
        return run("/usr/bin/python3", "-I", "-B", ROOT / "install.py", action, ok=ok)

    # 1. Syntax checks
    run("/bin/bash", "-n", ROOT / "files/bin/agent-capsule")
    for pyf in [
        ROOT / "install.py",
        ROOT / "files/bin/agent-capsule-tokens",
        ROOT / "files/bin/agent-capsule-mobile",
        ROOT / "files/lib/agent-capsule/home.py",
        ROOT / "files/lib/agent-capsule/status.py",
        ROOT / "files/lib/agent-capsule/bridge.py",
    ]:
        compile(pyf.read_bytes(), str(pyf), "exec")
    print("PASS syntax checks")

    # 2. Extract and verify SnapshotBootstrap & SendBootstrap from windows/Source.cs
    source_cs = (ROOT.parent / "windows/Source.cs").read_text(encoding="utf-8")
    snap_boot = extract_const(source_cs, "SnapshotBootstrap")
    send_boot = extract_const(source_cs, "SendBootstrap")
    selected = tmp / "selected home"
    for rel, body in (
        (".local/lib/agent-capsule/bridge.py", "import sys\nprint('BRIDGE_OK', sys.argv[1:])\n"),
        (".local/lib/agent-capsule/status.py", "import sys\nprint('STATUS_OK', sys.argv[1:])\n"),
    ):
        fp = selected / rel
        fp.parent.mkdir(parents=True, exist_ok=True)
        fp.write_text(body, encoding="utf-8")
    setup = (
        "import pwd,os,types; "
        f"pwd.getpwuid=lambda uid: types.SimpleNamespace(pw_uid=os.getuid(),pw_name='sample_a',pw_dir={str(selected)!r}); "
    )
    assert "BRIDGE_OK ['0123456789abcdef0123']" in run("/usr/bin/python3", "-I", "-B", "-c", setup + snap_boot, "sample_a", "0123456789abcdef0123")
    run("/usr/bin/python3", "-I", "-B", "-c", setup + snap_boot, "sample_b", ok=False)
    assert "STATUS_OK ['send']" in run("/usr/bin/python3", "-I", "-B", "-c", setup + send_boot, "sample_a")
    run("/usr/bin/python3", "-I", "-B", "-c", setup + send_boot, "sample_b", ok=False)
    print("PASS Windows SnapshotBootstrap & SendBootstrap identity checks")

    # 3. Installer check, conflict, symlink guard, idempotence, rollback
    install("check")
    assert not local.exists()
    tools.mkdir(parents=True)
    hub.write_text("keep", encoding="utf-8")
    install("install", ok=False)
    assert hub.read_text(encoding="utf-8") == "keep" and not status_py.exists()
    hub.unlink()
    hub.symlink_to(tmp / "absent")
    install("install", ok=False)
    hub.unlink()
    install("install")
    install("install")
    assert state.stat().st_mode & 0o777 == 0o700
    assert "agent-capsule" in run(hub, "--help")
    assert "AgentCapsule" in run(hub, "--preview")
    project = home / "work/Sample Space"
    project.mkdir()
    assert run(hub, "--list").strip() == project.name
    run(hub, "--detached", home, ok=False)
    print("PASS installer dry-run, conflict, symlink, idempotence, workspace guard")

    # 4. Lazy on-demand startup + Home Enter launch + isolation badge & project switcher
    for agent_name in ("agy", "codex"):
        stub = tools / agent_name
        stub.write_text("#!/usr/bin/env bash\nexec sleep 300\n", encoding="utf-8")
        stub.chmod(0o755)
    try:
        out = run(hub, "--detached", project)
        sess = out.strip().split("session=", 1)[1]
        assert re.fullmatch(r"AC-[0-9a-f]{16}", sess)
        wins = [x.strip() for x in tmux("list-windows", "-t", f"={sess}", "-F", "#{window_name}").stdout.splitlines() if x.strip()]
        assert "Home" in wins and "Tokens" in wins and "AGY" not in wins and "Codex" not in wins, wins
        # Wait for Home to render [按需启动] & single-project isolation badge without any │
        home_cap = ""
        for _ in range(40):
            home_cap = tmux("capture-pane", "-p", "-t", f"={sess}:Home").stdout
            if "[按需启动]" in home_cap and "单项目隔离" in home_cap:
                break
            time.sleep(0.05)
        assert "单项目隔离" in home_cap, home_cap
        assert "│" not in home_cap, home_cap
        # Open single-column project picker with 'p', verify zero │, then close with Esc
        tmux("select-window", "-t", f"={sess}:Home")
        tmux("send-keys", "-t", f"={sess}:Home", "p")
        picker_cap = ""
        for _ in range(30):
            picker_cap = tmux("capture-pane", "-p", "-t", f"={sess}:Home").stdout
            if "选择单项目隔离工作台" in picker_cap:
                break
            time.sleep(0.05)
        assert "选择单项目隔离工作台" in picker_cap and project.name in picker_cap, picker_cap
        assert "│" not in picker_cap, picker_cap
        tmux("send-keys", "-t", f"={sess}:Home", "Escape")
        for _ in range(30):
            if "[按需启动]" in tmux("capture-pane", "-p", "-t", f"={sess}:Home").stdout:
                break
            time.sleep(0.05)
        tmux("send-keys", "-t", f"={sess}:Home", "Enter")
        ok_agy = False
        for _ in range(40):
            w2 = [x.strip() for x in tmux("list-windows", "-t", f"={sess}", "-F", "#{window_name}").stdout.splitlines() if x.strip()]
            if "AGY" in w2 and "Codex" not in w2:
                ok_agy = True
                break
            time.sleep(0.05)
        assert ok_agy, "AGY did not start on demand"
        print("PASS lazy startup, isolation badge, project picker, and on-demand AGY launch")
    finally:
        tmux("kill-server")

    # 5. status.py hooks, reboot survival, prompt parsing & false-positive guards
    for tool, payload in (
        ("AGY", {"conversationId": "agy-done-1", "hookEventName": "Stop", "terminationReason": "TERMINAL_STEP_TYPE", "cwd": "/tmp/any"}),
        ("Codex", {"session_id": "cdx-done-1", "hook_event_name": "Stop", "cwd": "/tmp/any"}),
    ):
        run("/usr/bin/python3", "-I", "-B", status_py, tool, data=json.dumps(payload))
    old_key = hashlib.sha256(b"old-work").hexdigest()[:16]
    (state / f"AGY-{old_key}.json").write_text(json.dumps({"boot": "old-boot", "state": "working", "ts": int(time.time()) - 30}))
    snap = run("/usr/bin/python3", "-I", "-B", status_py, "snapshot")
    assert snap.startswith("AGENTCAPSULE1\n")
    assert old_key[:8] not in snap
    assert "\treply\t" in snap

    spec = importlib.util.spec_from_file_location("pb_status", str(status_py))
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    assert mod.parse_prompt("Hooks need review\n  1. Trust once\n› 2. Trust all\nPress enter to confirm\n", "Codex")["risky"] is True
    assert mod.parse_prompt("Command Center\n  › ○ Untitled task\n  ? help · ↑/↓ move · enter open …\n", "Codex") is None
    assert mod.parse_prompt("Sessions │ Preview\n  › ● Demo │ Hi\nalt+] split · ↑/↓ move · enter open │\n", "AGY") is None
    assert mod.parse_prompt("Tips:\n1. First\n2. Second\n❯ \n", "AGY") is None
    print("PASS status.py hooks, reboot survival, and false-positive guards")

    # 6. Isolated tmux send (choice + UTF-8 Chinese reply + Layer-2 block)
    log_file = tmp / "mock_events.jsonl"
    mock_py = tmp / "mock_agy.py"
    mock_py.write_text(
        f"""import json, os, select, sys, termios, tty
log_path = {str(log_file)!r}
opts = ["Option Alpha", "Option Beta", "Option Gamma"]
cur = 0
def log(obj):
    with open(log_path, "a", encoding="utf-8") as f:
        f.write(json.dumps(obj, ensure_ascii=False) + "\\n")
def draw_menu():
    sys.stdout.write("\\x1b[2J\\x1b[HChoose next step:\\r\\n")
    for i, label in enumerate(opts):
        sys.stdout.write(("›" if i == cur else " ") + f" {{i+1}}. {{label}}\\r\\n")
    sys.stdout.write("↑/↓ to navigate · Enter to select\\r\\n"); sys.stdout.flush()
def draw_chat(msg=""):
    sys.stdout.write(f"\\x1b[2J\\x1b[HSelected: {{msg}}\\r\\n❯ "); sys.stdout.flush()
fd = sys.stdin.fileno(); old = termios.tcgetattr(fd); tty.setraw(fd)
mode = "menu"; buf = bytearray()
try:
    draw_menu()
    while True:
        if not select.select([fd], [], [], 0.2)[0]: continue
        data = os.read(fd, 1024)
        if not data: break
        if mode == "menu":
            i = 0
            while i < len(data):
                if data[i:i+3] == b"\\x1b[B": cur = min(2, cur + 1); draw_menu(); i += 3
                elif data[i:i+1] in (b"\\r", b"\\n"): log({{"e": "choice", "i": cur}}); mode = "chat"; draw_chat(opts[cur]); i += 1
                else: i += 1
        elif mode == "chat":
            for ch in data:
                if ch in (13, 10):
                    txt = buf.decode("utf-8", "replace"); buf.clear()
                    if txt == "__L2__":
                        mode = "l2"; sys.stdout.write("\\x1b[2J\\x1b[HSessions\\r\\nalt+] chat\\r\\n"); sys.stdout.flush()
                    else:
                        log({{"e": "text", "t": txt}}); draw_chat(txt)
                else: buf.append(ch)
finally:
    termios.tcsetattr(fd, termios.TCSADRAIN, old)
""",
        encoding="utf-8",
    )
    try:
        tmux("new-session", "-d", "-x", "100", "-y", "24", "-s", "AC-1111111111111111", "-n", "AGY", "bash", "-c", f"exec -a agy /usr/bin/python3 {mock_py}")
        s_txt = ""
        for _ in range(30):
            s_txt = run("/usr/bin/python3", "-I", "-B", status_py, "snapshot")
            if "\nprompt\tAGY\t" in s_txt:
                break
            time.sleep(0.05)
        pr_line = next(ln.split("\t") for ln in s_txt.splitlines() if ln.startswith("prompt\tAGY\t"))
        phash = pr_line[2]
        stale = json.loads(run("/usr/bin/python3", "-I", "-B", status_py, "send", data=json.dumps({"tool": "AGY", "action": "choice", "hash": "000000000000", "index": 1})))
        assert not stale["ok"] and stale["error"] == "stale_prompt"
        ch = json.loads(run("/usr/bin/python3", "-I", "-B", status_py, "send", data=json.dumps({"tool": "AGY", "action": "choice", "hash": phash, "index": 2})))
        assert ch["ok"]
        rep = json.loads(run("/usr/bin/python3", "-I", "-B", status_py, "send", data=json.dumps({"tool": "AGY", "action": "text", "text": "继续优化，保留备份"})))
        assert rep["ok"]
        for _ in range(20):
            evs = [json.loads(ln) for ln in log_file.read_text(encoding="utf-8").splitlines() if ln.strip()] if log_file.exists() else []
            if any(e.get("e") == "choice" and e.get("i") == 2 for e in evs) and any(e.get("e") == "text" and e.get("t") == "继续优化，保留备份" for e in evs):
                break
            time.sleep(0.05)
        else:
            raise AssertionError("mock events missing")
        tmux("send-keys", "-t", "=AC-1111111111111111:AGY", "-l", "--", "__L2__")
        tmux("send-keys", "-t", "=AC-1111111111111111:AGY", "Enter")
        for _ in range(20):
            if "ready\tAGY\t0\tlayer2" in run("/usr/bin/python3", "-I", "-B", status_py, "snapshot"):
                break
            time.sleep(0.05)
        blocked = json.loads(run("/usr/bin/python3", "-I", "-B", status_py, "send", data=json.dumps({"tool": "AGY", "action": "text", "text": "不应发送"})))
        assert not blocked["ok"] and blocked["error"] == "layer2_focused"
        print("PASS status.py tmux choice, UTF-8 Chinese reply, and Layer-2 guard")
    finally:
        tmux("kill-server")

    # 7. agent-capsule-tokens & bridge.py same:<tag> sync + 0-token/zero-delta guards
    run(tok_bin, "--agy-statusline", data=json.dumps({
        "session_id": "t-agy-empty", "model": "Gemini",
        "workspace": {"current_dir": str(project)},
        "context_window": {"total_input_tokens": 0, "total_output_tokens": 0},
    }))
    sess_file = state / "token-sessions.json"
    if sess_file.exists():
        assert "agy:t-agy-empty" not in json.loads(sess_file.read_text(encoding="utf-8"))
    run(tok_bin, "--agy-statusline", data=json.dumps({
        "session_id": "t-agy-1", "model": "Gemini",
        "workspace": {"current_dir": str(project)},
        "context_window": {"total_input_tokens": 1200, "total_output_tokens": 300},
    }))
    s_before = json.loads(sess_file.read_text(encoding="utf-8"))["agy:t-agy-1"]
    time.sleep(1.05)
    run(tok_bin, "--agy-statusline", data=json.dumps({
        "session_id": "t-agy-1", "title": "Renamed Title", "model": "Gemini",
        "workspace": {"current_dir": str(project)},
        "context_window": {"total_input_tokens": 1200, "total_output_tokens": 300},
    }))
    s_after = json.loads(sess_file.read_text(encoding="utf-8"))["agy:t-agy-1"]
    assert s_after["title"] == "Renamed Title", s_after
    assert s_after["last_seen"] == s_before["last_seen"], (s_before, s_after)
    assert s_after["updates"] == s_before["updates"], (s_before, s_after)
    b1 = run("/usr/bin/python3", "-I", "-B", bridge_py)
    usage1 = next(ln for ln in b1.splitlines() if ln.startswith("usage\t")).split("\t")
    assert usage1[3] != "!" and ":" in usage1[3]
    tag = usage1[3].split(":", 1)[0]
    b2 = run("/usr/bin/python3", "-I", "-B", bridge_py, tag)
    usage2 = next(ln for ln in b2.splitlines() if ln.startswith("usage\t")).split("\t")
    assert usage2[3] == f"same:{tag}"
    # Verify B/T unit formatting, Chinese scale, and net/cache summary telemetry
    tok_loader = importlib.machinery.SourceFileLoader("ac_tokens", str(tok_bin))
    tok_spec = importlib.util.spec_from_loader("ac_tokens", tok_loader)
    tok_mod = importlib.util.module_from_spec(tok_spec)
    tok_loader.exec_module(tok_mod)
    assert tok_mod.fmt_tok(1_000_000_000) == "1.00B"
    assert tok_mod.fmt_tok(1_500_000_000_000) == "1.50T"
    assert tok_mod.fmt_cn_scale(184_213_845) == "1.84亿"
    assert tok_mod.fmt_cn_scale(1_250_000_000) == "12.5亿"
    assert tok_mod.fmt_cn_scale(528_800) == "52.9万"
    assert tok_mod.fmt_cn_scale(9_999) == ""
    summ = json.loads(run(tok_bin, "--summary", "--json", "--no-sync"))
    assert summ["totals"]["net_tokens"] == 1500, summ["totals"]
    assert summ["totals"]["cache_hit_pct"] == 0.0, summ["totals"]
    print("PASS agent-capsule-tokens guards, units, telemetry, and bridge.py same:<tag> sync")

    # 7b. agent-capsule-mobile HTTP PWA, auth, pairing, control, screen, traversal, rotation
    import http.client
    import socket as _sock
    with _sock.socket() as _s:
        _s.bind(("127.0.0.1", 0))
        mport = _s.getsockname()[1]
    mob_proc = subprocess.Popen(
        ["/usr/bin/python3", "-S", str(mob_bin), "serve", "--host", "127.0.0.1", "--port", str(mport)],
        env=env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
    )
    try:
        for _ in range(40):
            try:
                with _sock.create_connection(("127.0.0.1", mport), timeout=0.15):
                    break
            except OSError:
                time.sleep(0.05)
        else:
            raise AssertionError("mobile server failed to bind")

        def req(method, path, body=None, headers=None):
            conn = http.client.HTTPConnection("127.0.0.1", mport, timeout=4)
            hdrs = dict(headers or {})
            payload = None
            if body is not None:
                payload = json.dumps(body).encode("utf-8")
                hdrs["Content-Type"] = "application/json"
            conn.request(method, path, body=payload, headers=hdrs)
            resp = conn.getresponse()
            data = resp.read().decode("utf-8", "replace")
            res = (resp.status, dict((k.lower(), v) for k, v in resp.getheaders()), data)
            conn.close()
            return res

        code, hdrs, html = req("GET", "/")
        assert code == 200 and "AgentCapsule" in html and "\u5df2\u56de\u590d" not in html and "\u672c\u8f6e\u56de\u590d\u7ed3\u675f" not in html
        assert "AgentCapsuleApp" in html and "__acHandleBack" in html and "appCfgBtn" in html and "loginCfgBtn" in html and "data-spawn-agy" in html
        assert hdrs.get("x-frame-options") == "DENY" and hdrs.get("x-content-type-options") == "nosniff"
        assert req("GET", "/manifest.webmanifest")[0] == 200
        assert req("GET", "/icon.svg")[0] == 200
        assert req("GET", "/api/state")[0] == 401
        assert req("GET", "/api/screen?tool=AGY")[0] == 401
        assert req("POST", "/api/control", {"cmd": "launch", "tool": "AGY"})[0] == 401

        tok1 = (state / "mobile.key").read_text(encoding="utf-8").strip()
        assert (state / "mobile.key").stat().st_mode & 0o777 == 0o600
        pcode, phdrs, _ = req("GET", f"/pair?token={tok1}")
        assert pcode == 302 and phdrs.get("location") == "/"
        cookie_val = phdrs["set-cookie"].split(";", 1)[0]
        assert "httponly" in phdrs["set-cookie"].lower() and "samesite=strict" in phdrs["set-cookie"].lower()
        ch = {"Cookie": cookie_val}
        sc, _, sbody = req("GET", "/api/state", headers=ch)
        sobj = json.loads(sbody)
        assert sc == 200 and sobj["ok"] and project.name in sobj["projects"] and sobj["tokens"]["ok"] and isinstance(sobj.get("agy_slots"), list)
        sp_code, _, sp_body = req("POST", "/api/control", {"cmd": "spawn_agy"}, headers=ch)
        assert sp_code == 200 and json.loads(sp_body)["ok"] and json.loads(sp_body).get("window", "").startswith("AGY")
        scc, _, scbody = req("GET", "/api/screen?tool=AGY", headers=ch)
        assert scc == 200 and json.loads(scbody)["ok"]
        # Reject path traversal and arbitrary commands
        tc, _, tbody = req("POST", "/api/control", {"cmd": "switch_project", "project": "../etc"}, headers=ch)
        assert tc == 200 and not json.loads(tbody)["ok"]
        ac, _, abody = req("POST", "/api/control", {"cmd": "exec", "shell": "id"}, headers=ch)
        assert ac == 200 and not json.loads(abody)["ok"]
        # Reject invalid send action
        assert req("POST", "/api/send", {"tool": "AGY", "action": "shell", "text": "id"}, headers=ch)[0] == 400
        # Rotate token immediately invalidates old cookie!
        run(mob_bin, "rotate-token")
        assert req("GET", "/api/state", headers=ch)[0] == 401
        tok2 = (state / "mobile.key").read_text(encoding="utf-8").strip()
        assert tok2 != tok1
        assert req("GET", "/api/state", headers={"Authorization": f"Bearer {tok2}"})[0] == 200
        assert req("POST", "/api/logout")[0] == 200
        print("PASS agent-capsule-mobile PWA, auth, cookie, security guards, and token rotation")
    finally:
        mob_proc.terminate()
        try:
            mob_proc.wait(timeout=4)
        except subprocess.TimeoutExpired:
            mob_proc.kill()
        (state / "mobile.pid").unlink(missing_ok=True)

    # 7b. Android native APK source contracts (minimal permissions, zero popups/forbidden wording)
    import xml.etree.ElementTree as ET
    android_root = ROOT.parent / "android"
    manifest_p = android_root / "app" / "src" / "main" / "AndroidManifest.xml"
    main_java_p = android_root / "app" / "src" / "main" / "java" / "com" / "agentcapsule" / "mobile" / "MainActivity.java"
    build_py_p = android_root / "build.py"
    assert manifest_p.is_file() and main_java_p.is_file() and build_py_p.is_file()
    m_root = ET.fromstring(manifest_p.read_text(encoding="utf-8"))
    ns = "{http://schemas.android.com/apk/res/android}"
    assert m_root.attrib.get("package") == "com.agentcapsule.mobile"
    perms = sorted(el.attrib.get(ns + "name", "") for el in m_root.findall("uses-permission"))
    assert perms == ["android.permission.ACCESS_NETWORK_STATE", "android.permission.INTERNET"], perms
    app_el = m_root.find("application")
    assert app_el is not None and app_el.attrib.get(ns + "allowBackup") == "false"
    act_el = app_el.find("activity")
    assert act_el is not None and act_el.attrib.get(ns + "exported") == "true"
    java_src = main_java_p.read_text(encoding="utf-8")
    build_src = build_py_p.read_text(encoding="utf-8")
    assert "AgentCapsuleApp" in java_src and "__acHandleBack" in java_src
    assert "setAllowFileAccess(false)" in java_src and "setAllowContentAccess(false)" in java_src
    for bad in (
        "Alert" + "Dialog",
        "Message" + "Box",
        "ShowBalloon" + "Tip",
        "\u5df2\u56de\u590d",
        "\u672c\u8f6e\u56de\u590d\u7ed3\u675f",
        "ai-" + "lab",
        "18" + "243",
        "ai-" + "hub",
    ):
        assert bad not in java_src, f"forbidden token in MainActivity.java: {bad}"
        assert bad not in build_src, f"forbidden token in build.py: {bad}"
    print("PASS android source contracts")

    # 7c. Multi-AGY keep-alive slots, busy-guard auto-preview protection, and cross-slot status.py routing
    mp_sock = env["AGENT_CAPSULE_SOCKET"]
    mp_sess = run(hub, "--detached", str(project)).strip().split("session=", 1)[1].strip()
    w1 = run(hub, "--spawn-agy", mp_sock, mp_sess, str(project)).strip()
    w2 = run(hub, "--spawn-agy", mp_sock, mp_sess, str(project)).strip()
    w3 = run(hub, "--spawn-agy", mp_sock, mp_sess, str(project)).strip()
    wins_now = run("tmux", "-L", mp_sock, "list-windows", "-t", f"={mp_sess}", "-F", "#{window_name}").splitlines()
    assert "AGY" in wins_now and "AGY-2" in wins_now and "AGY-3" in wins_now, (wins_now, w1, w2, w3)

    # Busy-guard test in isolated pane: Working section + ◆ title must block auto-preview Enter
    busy_log = tmp / "busy_preview.log"
    busy_script = tmp / "busy_agy.py"
    busy_script.write_text(
        "import sys, time, tty, termios, select\n"
        "lines = [\n"
        "  ' ◆ Agent View  · ● server               │  ◆ Build agent supervision bot',\n"
        "  '  ▾ Working  1                          │  Working on edits...',\n"
        "  '  ● Build agent supervision bot     1m  │  esc to cancel',\n"
        "  '  ▾ Unread  0                           │  body',\n"
        "  '›   Other idle task                 2m  │  body',\n"
        "  ' ? all keys · alt+] chat                │  status',\n"
        "]\n"
        "if sys.argv[1] == 'idle':\n"
        "    lines[0] = ' ◆ Agent View  · ● server               │  ◆ Finished old task'\n"
        "    lines[2] = '  ● Build agent supervision bot     1m  │  idle'\n"
        "sys.stdout.write('\\x1b[2J\\x1b[H' + '\\r\\n'.join(lines) + '\\r\\n')\n"
        "sys.stdout.flush()\n"
        "fd = sys.stdin.fileno()\n"
        "old = termios.tcgetattr(fd)\n"
        "tty.setraw(fd)\n"
        "try:\n"
        "    end = time.time() + 4.0\n"
        "    while time.time() < end:\n"
        "        r, _, _ = select.select([fd], [], [], 0.1)\n"
        "        if r:\n"
        "            b = sys.stdin.buffer.read1(32)\n"
        "            with open(sys.argv[2], 'ab') as fh: fh.write(b)\n"
        "finally:\n"
        "    termios.tcsetattr(fd, termios.TCSADRAIN, old)\n",
        encoding="utf-8",
    )
    bp_id = run("tmux", "-L", mp_sock, "new-window", "-d", "-P", "-F", "#{pane_id}", "-t", f"={mp_sess}:", "-n", "AGY-4", f"python3 {busy_script} busy {busy_log}").strip()
    run("tmux", "-L", mp_sock, "resize-window", "-t", f"={mp_sess}:AGY-4", "-x", "120", "-y", "28")
    run("tmux", "-L", mp_sock, "select-window", "-t", f"={mp_sess}:AGY-4")
    time.sleep(0.25)
    run(hub, "--preview-sync", mp_sock, mp_sess, "AGY-4", bp_id, "120")
    got_busy = busy_log.read_bytes() if busy_log.exists() else b""
    assert b"\r" not in got_busy and b"\n" not in got_busy, f"busy guard failed: {got_busy!r}"

    idle_log = tmp / "idle_preview.log"
    ip_id = run("tmux", "-L", mp_sock, "new-window", "-d", "-P", "-F", "#{pane_id}", "-t", f"={mp_sess}:", "-n", "AGY-5", f"python3 {busy_script} idle {idle_log}").strip()
    run("tmux", "-L", mp_sock, "resize-window", "-t", f"={mp_sess}:AGY-5", "-x", "120", "-y", "28")
    run("tmux", "-L", mp_sock, "select-window", "-t", f"={mp_sess}:AGY-5")
    time.sleep(0.25)
    run(hub, "--preview-sync", mp_sock, mp_sess, "AGY-5", ip_id, "120")
    got_idle = idle_log.read_bytes() if idle_log.exists() else b""
    assert b"\r" in got_idle or b"\n" in got_idle, f"idle preview should send Enter, got: {got_idle!r}"

    # Multi-AGY status.py snapshot + exact hash routing to AGY-2 while AGY has no prompt
    prompt_log = tmp / "agy2_prompt.log"
    prompt_script = tmp / "agy2_prompt.py"
    prompt_script.write_text(
        "import sys, time, tty, termios, select\n"
        "sys.stdout.write('\\x1b[2J\\x1b[HAllow running build script?\\r\\n› 1. Allow once\\r\\n  2. Cancel\\r\\n↑/↓ to navigate · Enter to confirm\\r\\n')\n"
        "sys.stdout.flush()\n"
        "fd = sys.stdin.fileno()\n"
        "old = termios.tcgetattr(fd)\n"
        "tty.setraw(fd)\n"
        "try:\n"
        "    end = time.time() + 5.0\n"
        "    while time.time() < end:\n"
        "        r, _, _ = select.select([fd], [], [], 0.1)\n"
        "        if r:\n"
        "            b = sys.stdin.buffer.read1(32)\n"
        "            with open(sys.argv[1], 'ab') as fh: fh.write(b)\n"
        "finally:\n"
        "    termios.tcsetattr(fd, termios.TCSADRAIN, old)\n",
        encoding="utf-8",
    )
    run("tmux", "-L", mp_sock, "respawn-pane", "-k", "-t", f"={mp_sess}:AGY-2", "/usr/bin/python3", str(prompt_script), str(prompt_log))
    spec_st = importlib.util.spec_from_file_location("st_mod_multi", str(status_py))
    st_mod = importlib.util.module_from_spec(spec_st)
    spec_st.loader.exec_module(st_mod)
    assert st_mod.AGY_WIN_RE.fullmatch("AGY") and st_mod.AGY_WIN_RE.fullmatch("AGY-6") and not st_mod.AGY_WIN_RE.fullmatch("AGY-7")
    p_a1 = run("tmux", "-L", mp_sock, "display-message", "-p", "-t", f"={mp_sess}:AGY", "#{pane_id}").strip()
    p_a2 = run("tmux", "-L", mp_sock, "display-message", "-p", "-t", f"={mp_sess}:AGY-2", "#{pane_id}").strip()
    time.sleep(0.25)
    orig_find = st_mod._find_agent_panes_all
    orig_sock = st_mod._tmux_sock
    orig_tmpdir = os.environ.get("TMUX_TMPDIR")
    os.environ["TMUX_TMPDIR"] = env["TMUX_TMPDIR"]
    st_mod._find_agent_panes_all = lambda sock=None: {"AGY": [p_a1, p_a2]}
    st_mod._tmux_sock = lambda: mp_sock
    try:
        import io, contextlib
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf):
            st_mod.snapshot()
        snap_out = buf.getvalue()
        plines = [ln for ln in snap_out.splitlines() if ln.startswith("prompt\tAGY\t")]
        assert len(plines) == 1, snap_out
        phash = plines[0].split("\t")[2]
        buf2 = io.StringIO()
        old_stdin = __import__("sys").stdin
        class _FakeStdin:
            buffer = io.BytesIO(json.dumps({"tool": "AGY", "action": "choice", "hash": phash, "index": 0}).encode("utf-8"))
        __import__("sys").stdin = _FakeStdin()
        try:
            with contextlib.redirect_stdout(buf2):
                st_mod.send_action()
        finally:
            __import__("sys").stdin = old_stdin
        res2 = json.loads(buf2.getvalue().strip())
        assert res2.get("ok") is True, res2
        time.sleep(0.2)
        sent_bytes = prompt_log.read_bytes() if prompt_log.exists() else b""
        assert b"\r" in sent_bytes or b"\n" in sent_bytes, f"AGY-2 did not receive choice Enter: {sent_bytes!r}"
    finally:
        st_mod._find_agent_panes_all = orig_find
        st_mod._tmux_sock = orig_sock
        if orig_tmpdir is None:
            os.environ.pop("TMUX_TMPDIR", None)
        else:
            os.environ["TMUX_TMPDIR"] = orig_tmpdir
    print("PASS multi-AGY slots, busy-guard auto-preview protection, and cross-slot status.py routing")

    # 8. Rollback cleanly removes installed scripts
    install("rollback")
    for p in (hub, tok_bin, mob_bin, home_py, status_py, bridge_py):
        assert not p.exists(), p
    print("PASS rollback")


def main() -> int:
    with tempfile.TemporaryDirectory(prefix="agent-capsule-test-") as td:
        exercise(Path(td))
    print("ALL WSL TESTS PASSED")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
