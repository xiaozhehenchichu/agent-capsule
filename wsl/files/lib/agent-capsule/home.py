#!/usr/bin/env python3
import curses, datetime, json, os, pathlib, re, subprocess, time, unicodedata

PANE = os.environ.get("TMUX_PANE", "")
ITEMS = (
    ("AGY", "Antigravity 会话列表"),
    ("Codex", "Codex 会话列表"),
    ("Tokens", "Token 消耗统计与记录"),
    ("Code", "项目代码与 Git"),
    ("Processes", "实时进程"),
    ("QUIT", "暂离工作台，后台继续"),
)


def tmux(*args):
    return subprocess.run(
        ["/usr/bin/tmux", *args],
        capture_output=True,
        text=True,
        errors="replace",
        timeout=2,
    )


def cells(ch):
    return (
        0
        if unicodedata.combining(ch)
        else 2
        if unicodedata.east_asian_width(ch) in ("F", "W")
        else 1
    )


def fit(text, width):
    out = []
    total = 0
    for ch in text:
        if not ch.isprintable():
            ch = "?"
        total += cells(ch)
        if total > width:
            break
        out.append(ch)
    return "".join(out)


def fmt_tok(val):
    try:
        n = max(0, int(val or 0))
    except (TypeError, ValueError):
        return "0"
    if n >= 1_000_000:
        return f"{n / 1_000_000:.2f}M"
    if n >= 1_000:
        s = f"{n / 1_000:.1f}k"
        return s[:-3] + "k" if s.endswith(".0k") else s
    return str(n)


def ledger_dir():
    override = os.environ.get("AGENT_CAPSULE_STATE_DIR", "").strip()
    if override:
        return pathlib.Path(override)
    xdg = os.environ.get("XDG_STATE_HOME", "").strip()
    if xdg:
        return pathlib.Path(xdg) / "agent-capsule"
    return pathlib.Path.home() / ".local" / "state" / "agent-capsule"


def ledger_stamp(d):
    out = []
    for name in ("token-sessions.json", "token-events.jsonl"):
        try:
            st = (d / name).lstat()
            out.append((st.st_ino, st.st_mtime_ns, st.st_size))
        except OSError:
            out.append(None)
    return tuple(out)


def read_token_strip(d):
    today = datetime.datetime.now().astimezone().date()
    cutoff = today - datetime.timedelta(days=6)
    all_agy = all_cdx = t1 = t7 = 0
    sf = d / "token-sessions.json"
    ef = d / "token-events.jsonl"
    try:
        if sf.exists():
            obj = json.loads(sf.read_text(encoding="utf-8"))
            if isinstance(obj, dict):
                for s in obj.values():
                    if not isinstance(s, dict):
                        continue
                    tot = sum(max(0, int(s.get(f) or 0)) for f in ("input_tokens", "output_tokens", "cache_read_tokens", "cache_write_tokens"))
                    if s.get("tool") == "agy":
                        all_agy += tot
                    elif s.get("tool") == "codex":
                        all_cdx += tot
    except (OSError, ValueError, TypeError):
        pass
    try:
        if ef.exists():
            with ef.open("r", encoding="utf-8", errors="replace") as fh:
                for ln in fh:
                    ln = ln.strip()
                    if not ln:
                        continue
                    try:
                        ev = json.loads(ln)
                        ds = str(ev.get("date") or ev.get("ts") or "")[:10]
                        day = datetime.date.fromisoformat(ds)
                    except (ValueError, TypeError, AttributeError):
                        continue
                    if cutoff <= day <= today:
                        dtot = sum(max(0, int(ev.get(f) or 0)) for f in ("delta_input", "delta_output", "delta_cache_read", "delta_cache_write"))
                        t7 += dtot
                        if day == today:
                            t1 += dtot
    except (OSError, ValueError, TypeError):
        pass
    all_tot = all_agy + all_cdx
    return f"Token 实时: 今日 {fmt_tok(t1)}  ·  近7天 {fmt_tok(t7)}  ·  累计 {fmt_tok(all_tot)}  (AGY {fmt_tok(all_agy)} / Codex {fmt_tok(all_cdx)})"


def main(scr):
    if not re.fullmatch(r"%\d+", PANE):
        return
    session = tmux("display-message", "-p", "-t", PANE, "#{session_name}").stdout.strip()
    if not re.fullmatch(r"AC-[a-f0-9]{16}", session):
        return
    scr.keypad(True)
    curses.noecho()
    try:
        curses.curs_set(0)
    except curses.error:
        pass
    title = curses.A_BOLD
    picked = curses.A_REVERSE | curses.A_BOLD
    if curses.has_colors():
        curses.start_color()
        try:
            curses.use_default_colors()
            curses.init_pair(1, curses.COLOR_CYAN, -1)
            curses.init_pair(2, curses.COLOR_BLACK, curses.COLOR_YELLOW)
            title = curses.color_pair(1) | curses.A_BOLD
            picked = curses.color_pair(2) | curses.A_BOLD
        except curses.error:
            pass

    i = 0
    command = None
    message = ""
    scr.timeout(1000)

    state_d = ledger_dir()
    last_stamp = ledger_stamp(state_d)
    last_poll = time.monotonic()
    token_line = read_token_strip(state_d)

    here = pathlib.Path.cwd().resolve()
    try:
        short = "~/" + str(here.relative_to(pathlib.Path.home()))
    except ValueError:
        short = str(here)

    def leave():
        r = tmux("list-clients", "-t", "=" + session, "-F", "#{client_tty}")
        clients = [
            c for c in r.stdout.splitlines() if c.startswith("/dev/") and "\t" not in c
        ]
        if r.returncode == 0 and len(clients) == 1:
            out = tmux("detach-client", "-t", clients[0])
            if out.returncode == 0:
                return "已暂离，后台会话继续运行。"
        return "请按 Ctrl+q 或 Ctrl+b d，只暂离当前终端。"

    def open_windows():
        r = tmux("list-windows", "-t", "=" + session, "-F", "#{window_name}")
        if r.returncode != 0:
            return set()
        return {ln.strip() for ln in r.stdout.splitlines() if ln.strip()}

    def ensure_agent_window(name):
        if name not in ("AGY", "Codex"):
            return True
        if name in open_windows():
            return True
        tmux_env = os.environ.get("TMUX", "")
        sock = os.path.basename(tmux_env.split(",", 1)[0]) if tmux_env else "agent-capsule"
        legacy = os.path.join(os.path.expanduser("~"), ".local", "bin", "agent-capsule")
        try:
            r = subprocess.run(
                [legacy, "--ensure-window", sock, session, name, str(here)],
                capture_output=True, text=True, timeout=5,
            )
            return r.returncode == 0
        except (OSError, subprocess.TimeoutExpired):
            return False

    def new_session_for(name):
        if name not in ("AGY", "Codex"):
            return "请先选中 AGY 或 Codex，再按 n / Ctrl+n 新增会话。"
        if not ensure_agent_window(name):
            return f"{name} 启动失败，请检查环境。"
        if tmux("select-window", "-t", "=" + session + ":" + name).returncode != 0:
            return "这个窗口已关闭，重开工作台后再查看。"
        info = tmux(
            "display-message", "-p", "-t", "=" + session + ":" + name,
            "#{pane_id}|#{pane_in_mode}",
        ).stdout.strip()
        if "|" not in info:
            return ""
        pane_id, in_mode = info.split("|", 1)
        tmux_env = os.environ.get("TMUX", "")
        sock = os.path.basename(tmux_env.split(",", 1)[0]) if tmux_env else "agent-capsule"
        legacy = os.path.join(os.path.expanduser("~"), ".local", "bin", "agent-capsule")
        try:
            subprocess.run(
                [legacy, "--ctrl-n", sock, session, name, pane_id, in_mode],
                capture_output=True, text=True, timeout=3,
            )
        except (OSError, subprocess.TimeoutExpired):
            pass
        return ""

    wins_now = open_windows()

    def show():
        scr.erase()
        rows, cols = scr.getmaxyx()

        def line(y, s, attr=0, x=1):
            if not 0 <= y < rows or cols < 4:
                return
            limit = cols - 2
            try:
                scr.addstr(y, x, fit(s, max(0, limit - x)), attr)
            except curses.error:
                pass

        line(0, "AgentCapsule  /  工作台", title)
        if rows > 9:
            line(1, "项目  " + short, curses.A_DIM)
        if rows > 11:
            line(2, token_line, title)
        first = 4 if rows > 11 else (3 if rows > 9 else 1)
        count = max(1, min(len(ITEMS), rows - first - 3))
        start = min(max(i - count + 1, 0), len(ITEMS) - count)
        for j in range(start, start + count):
            name, desc = ITEMS[j]
            if name in ("AGY", "Codex"):
                tag = "[运行中]" if name in wins_now else "[按需启动]"
                label = f"{name:<10}  {desc} {tag}"
            else:
                label = f"{name:<10}  {desc}"
            line(first + j - start, ("▶ " if i == j else "  ") + label, picked if i == j else 0)

        if command is not None:
            line(rows - 2, command + " ▌", title)
            line(rows - 1, "Enter 确认  ·  Esc 取消")
        else:
            line(rows - 2, message or "↑↓ 选择  ·  Enter 进入  ·  n/Ctrl+n 新会话  ·  Ctrl+q 暂离", title)
            line(
                rows - 1,
                "AGY/Codex：↑↓ 自动预览右侧对话(Ctrl+b P 开关) · Ctrl+q 返回 · Ctrl+b T Tokens",
                curses.A_DIM,
            )
        scr.refresh()

    dirty = True
    while True:
        if dirty:
            show()
            dirty = False
        try:
            key = scr.get_wch()
        except curses.error:
            now_m = time.monotonic()
            if now_m - last_poll >= 2.0:
                last_poll = now_m
                cur_wins = open_windows()
                if cur_wins != wins_now:
                    wins_now = cur_wins
                    dirty = True
                cur_stamp = ledger_stamp(state_d)
                if cur_stamp != last_stamp:
                    last_stamp = cur_stamp
                    token_line = read_token_strip(state_d)
                    dirty = True
            continue
        dirty = True
        if command is not None:
            if key in ("\x1b", "\x03"):
                command = None
                message = ""
            elif key in ("\n", "\r", curses.KEY_ENTER):
                message = leave() if command.strip() == "/exit" else "命令：/exit"
                command = None
            elif key in ("\b", "\x7f", curses.KEY_BACKSPACE):
                if len(command) > 1:
                    command = command[:-1]
            elif isinstance(key, str) and key.isprintable() and len(command) < 40:
                command += key
            continue
        message = ""
        if key in (curses.KEY_UP, curses.KEY_LEFT):
            i = (i - 1) % len(ITEMS)
        elif key in (curses.KEY_DOWN, curses.KEY_RIGHT):
            i = (i + 1) % len(ITEMS)
        elif key == "/":
            command = "/"
        elif key == "q":
            message = leave()
        elif key in ("n", "\x0e"):
            message = new_session_for(ITEMS[i][0])
        elif key in ("\n", "\r", curses.KEY_ENTER):
            target = ITEMS[i][0]
            if target == "QUIT":
                message = leave()
            elif target in ("AGY", "Codex") and not ensure_agent_window(target):
                message = f"{target} 启动失败，请检查环境。"
            elif tmux("select-window", "-t", "=" + session + ":" + target).returncode:
                message = "这个窗口已关闭，重开工作台后再查看。"
            else:
                wins_now = open_windows()


if __name__ == "__main__":
    import sys
    if sys.argv[1:] == ["--preview"]:
        print("AgentCapsule")
        for _name, _desc in ITEMS:
            print(_name, _desc)
    else:
        curses.wrapper(main)
