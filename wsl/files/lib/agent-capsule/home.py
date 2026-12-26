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
STATUS_FILE_RE = re.compile(r"^(Codex|AGY)-([0-9a-f]{16})\.json$")
ACTIVE_STATES = {"working", "pending"}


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


def text_cells(text):
    return sum(cells(ch) for ch in text)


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


def current_boot_id():
    try:
        return pathlib.Path("/proc/sys/kernel/random/boot_id").read_text(encoding="utf-8").strip()
    except OSError:
        return ""


def ledger_dir():
    override = os.environ.get("AGENT_CAPSULE_STATE_DIR", "").strip()
    if override:
        return pathlib.Path(override)
    xdg = os.environ.get("XDG_STATE_HOME", "").strip()
    if xdg:
        return pathlib.Path(xdg) / "agent-capsule"
    return pathlib.Path.home() / ".local" / "state" / "agent-capsule"


def status_dir():
    return ledger_dir()


def state_stamp(led_d, stat_d):
    out = []
    for name in ("token-sessions.json", "token-events.jsonl"):
        try:
            st = (led_d / name).lstat()
            out.append((name, st.st_ino, st.st_mtime_ns, st.st_size))
        except OSError:
            out.append((name, None))
    try:
        if stat_d.is_dir():
            files = []
            for p in sorted(stat_d.iterdir()):
                if STATUS_FILE_RE.match(p.name):
                    try:
                        st = p.lstat()
                        files.append((p.name, st.st_mtime_ns, st.st_size))
                    except OSError:
                        pass
            out.append(("status", tuple(files)))
    except OSError:
        out.append(("status", None))
    return tuple(out)


def read_agent_states(stat_d, boot_id):
    best = {}
    try:
        if not stat_d.is_dir():
            return best
        for p in stat_d.iterdir():
            m = STATUS_FILE_RE.match(p.name)
            if not m:
                continue
            tool = m.group(1)
            try:
                data = json.loads(p.read_text(encoding="utf-8"))
                st = str(data.get("state") or "")
                ts = float(data.get("ts") or 0)
                bt = str(data.get("boot") or "")
            except (OSError, ValueError, TypeError):
                continue
            if st not in ("working", "pending", "reply", "interrupted", "error", "ended"):
                continue
            if st in ACTIVE_STATES and boot_id and bt != boot_id:
                continue
            if tool not in best or ts > best[tool][1]:
                best[tool] = (st, ts)
    except OSError:
        pass
    return best


def read_token_data(d):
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
    return {
        "t1": t1,
        "t7": t7,
        "agy": all_agy,
        "cdx": all_cdx,
        "all": all_agy + all_cdx,
    }


def make_prop_bar(agy_val, cdx_val, width=14):
    tot = agy_val + cdx_val
    if tot <= 0 or width < 4:
        return "·" * max(0, width)
    a_len = int(round(width * (agy_val / tot))) if agy_val > 0 else 0
    if agy_val > 0 and a_len == 0:
        a_len = 1
    c_len = width - a_len
    if cdx_val > 0 and c_len == 0 and a_len > 1:
        a_len -= 1
        c_len = 1
    return ("█" * a_len) + ("▓" * c_len)


def format_status_badge(tool, wins_now, states_map):
    running = tool in wins_now
    info = states_map.get(tool)
    if not running:
        return ("◌ [按需启动]", "dim")
    if not info:
        return ("○ 空闲 [运行中]", "dim")
    st, ts = info
    hhmm = ""
    if ts > 1_600_000_000:
        try:
            hhmm = " " + datetime.datetime.fromtimestamp(ts).strftime("%H:%M")
        except (OSError, ValueError, OverflowError):
            hhmm = ""
    if st == "working":
        return ("● 执行中 [运行中]", "blue")
    if st == "pending":
        return ("◆ 等待中 [运行中]", "gold")
    if st == "reply":
        return (f"✓ 已完成{hhmm} [运行中]", "green")
    if st in ("error", "interrupted"):
        label = "异常" if st == "error" else "已中断"
        return (f"! {label}{hhmm} [运行中]", "red")
    return ("○ 空闲 [运行中]", "dim")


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

    attrs = {
        "brand": curses.A_BOLD,
        "title": curses.A_BOLD,
        "picked": curses.A_REVERSE | curses.A_BOLD,
        "dim": curses.A_DIM,
        "purple": curses.A_BOLD,
        "blue": curses.A_BOLD,
        "green": curses.A_BOLD,
        "gold": curses.A_BOLD,
        "red": curses.A_BOLD,
    }
    if curses.has_colors():
        curses.start_color()
        try:
            curses.use_default_colors()
            curses.init_pair(1, curses.COLOR_CYAN, -1)
            curses.init_pair(2, curses.COLOR_BLACK, curses.COLOR_CYAN)
            curses.init_pair(3, curses.COLOR_MAGENTA, -1)
            curses.init_pair(4, curses.COLOR_GREEN, -1)
            curses.init_pair(5, curses.COLOR_YELLOW, -1)
            curses.init_pair(6, curses.COLOR_RED, -1)
            curses.init_pair(7, curses.COLOR_BLACK, curses.COLOR_MAGENTA)
            attrs["brand"] = curses.color_pair(7) | curses.A_BOLD
            attrs["title"] = curses.color_pair(1) | curses.A_BOLD
            attrs["picked"] = curses.color_pair(2) | curses.A_BOLD
            attrs["purple"] = curses.color_pair(3) | curses.A_BOLD
            attrs["blue"] = curses.color_pair(1) | curses.A_BOLD
            attrs["green"] = curses.color_pair(4) | curses.A_BOLD
            attrs["gold"] = curses.color_pair(5) | curses.A_BOLD
            attrs["red"] = curses.color_pair(6) | curses.A_BOLD
        except curses.error:
            pass

    i = 0
    command = None
    message = ""
    scr.timeout(1000)

    boot_id = current_boot_id()
    led_d = ledger_dir()
    stat_d = status_dir()
    last_stamp = state_stamp(led_d, stat_d)
    last_poll = time.monotonic()
    tok_data = read_token_data(led_d)
    agent_states = read_agent_states(stat_d, boot_id)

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

    def activate_item(idx):
        nonlocal wins_now
        target = ITEMS[idx][0]
        if target == "QUIT":
            return leave()
        if target in ("AGY", "Codex") and not ensure_agent_window(target):
            return f"{target} 启动失败，请检查环境。"
        if tmux("select-window", "-t", "=" + session + ":" + target).returncode:
            return "这个窗口已关闭，重开工作台后再查看。"
        wins_now = open_windows()
        return ""

    def show():
        scr.erase()
        rows, cols = scr.getmaxyx()

        def put(y, x, s, attr=0):
            if not 0 <= y < rows or cols < 4 or x >= cols - 1:
                return
            try:
                scr.addstr(y, x, fit(s, max(0, cols - 2 - x)), attr)
            except curses.error:
                pass

        rule_w = max(4, min(cols - 3, 96))
        brand = " ◆ AgentCapsule "
        put(0, 1, brand, attrs["brand"])
        active_cnt = sum(1 for t in ("AGY", "Codex") if t in wins_now)
        clock_s = f"{active_cnt}/2 运行 · " + datetime.datetime.now().strftime("%H:%M")
        put(0, 1 + text_cells(brand) + 2, f"/  工作台   {short}", attrs["dim"])
        if cols > 54:
            put(0, cols - 2 - text_cells(clock_s), clock_s, attrs["dim"])

        if rows > 10:
            put(1, 1, "─" * rule_w, attrs["dim"])

        if rows > 12:
            bar = make_prop_bar(tok_data["agy"], tok_data["cdx"], 12) if cols >= 68 else ""
            tok_txt = (
                f"Token 实时: 今日 {fmt_tok(tok_data['t1'])} · 近7天 {fmt_tok(tok_data['t7'])}"
                f" · 累计 {fmt_tok(tok_data['all'])}"
            )
            put(2, 1, tok_txt, attrs["title"])
            if cols >= 78:
                put(3, 1, f"✦ AGY {fmt_tok(tok_data['agy'])}", attrs["purple"])
                put(3, 1 + text_cells(f"✦ AGY {fmt_tok(tok_data['agy'])}") + 2, f"·  >_ Codex {fmt_tok(tok_data['cdx'])}", attrs["blue"])
                tail_x = 1 + text_cells(f"✦ AGY {fmt_tok(tok_data['agy'])}") + 2 + text_cells(f"·  >_ Codex {fmt_tok(tok_data['cdx'])}") + 3
                if bar and tail_x + 12 < cols - 2:
                    put(3, tail_x, bar, attrs["dim"])
            put(4, 1, "─" * rule_w, attrs["dim"])
            first = 5
        elif rows > 9:
            first = 2
        else:
            first = 1

        count = max(1, min(len(ITEMS), rows - first - 3))
        start = min(max(i - count + 1, 0), len(ITEMS) - count)
        for j in range(start, start + count):
            name, desc = ITEMS[j]
            row_y = first + j - start
            selected = (i == j)
            num_tag = f"{j + 1}"
            icon = "✦" if name == "AGY" else (">" if name == "Codex" else "·")
            if name in ("AGY", "Codex"):
                badge_txt, badge_key = format_status_badge(name, wins_now, agent_states)
                prefix = f"{'▶' if selected else ' '} [{num_tag}] {icon} {name:<9} {desc}"
                if selected:
                    put(row_y, 1, f"{prefix}  {badge_txt}", attrs["picked"])
                else:
                    put(row_y, 1, prefix, 0)
                    put(row_y, 1 + text_cells(f"  [{num_tag}] "), f"{icon} {name}", attrs["purple"] if name == "AGY" else attrs["blue"])
                    bx = 1 + text_cells(prefix) + 2
                    if bx + 4 < cols - 1:
                        put(row_y, bx, badge_txt, attrs[badge_key])
            else:
                line_s = f"{'▶' if selected else ' '} [{num_tag}] {icon} {name:<9} {desc}"
                put(row_y, 1, line_s, attrs["picked"] if selected else 0)

        if rows >= 6:
            put(rows - 3, 1, "─" * rule_w, attrs["dim"])
        if command is not None:
            put(rows - 2, 1, command + " ▌", attrs["title"])
            put(rows - 1, 1, "Enter 确认  ·  Esc 取消", attrs["dim"])
        else:
            put(rows - 2, 1, message or "↑↓/j/k 选择 · 1-6 直达 · Enter 进入 · r 刷新 · n/Ctrl+n 新会话 · Ctrl+q 暂离", attrs["title"])
            put(
                rows - 1,
                1,
                "AGY/Codex：↑↓ 自动预览右侧对话(Ctrl+b P 开关) · Ctrl+q 返回 · Ctrl+b T Tokens",
                attrs["dim"],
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
                cur_stamp = state_stamp(led_d, stat_d)
                if cur_stamp != last_stamp:
                    last_stamp = cur_stamp
                    tok_data = read_token_data(led_d)
                    agent_states = read_agent_states(stat_d, boot_id)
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
        if key in (curses.KEY_UP, curses.KEY_LEFT, "k", "K"):
            i = (i - 1) % len(ITEMS)
        elif key in (curses.KEY_DOWN, curses.KEY_RIGHT, "j", "J"):
            i = (i + 1) % len(ITEMS)
        elif isinstance(key, str) and key in ("1", "2", "3", "4", "5", "6"):
            i = int(key) - 1
            message = activate_item(i)
        elif key in ("r", "R"):
            wins_now = open_windows()
            last_stamp = state_stamp(led_d, stat_d)
            tok_data = read_token_data(led_d)
            agent_states = read_agent_states(stat_d, boot_id)
            message = f"已刷新 ({datetime.datetime.now().strftime('%H:%M:%S')})"
        elif key == "/":
            command = "/"
        elif key == "q":
            message = leave()
        elif key in ("n", "\x0e"):
            message = new_session_for(ITEMS[i][0])
        elif key in ("\n", "\r", curses.KEY_ENTER):
            message = activate_item(i)


if __name__ == "__main__":
    import sys
    if sys.argv[1:] == ["--preview"]:
        print("AgentCapsule")
        for _name, _desc in ITEMS:
            print(_name, _desc)
    else:
        curses.wrapper(main)
