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
AGY_WIN_RE = re.compile(r"^AGY(?:-[2-6])?$")
ACTIVE_STATES = {"working", "pending"}


def agy_windows(wins_now):
    def _key(w):
        return (0 if w == "AGY" else int(w.split("-", 1)[1]))
    return sorted((w for w in wins_now if AGY_WIN_RE.fullmatch(w)), key=_key)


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
    if n >= 1_000_000_000_000:
        return f"{n / 1_000_000_000_000:.2f}T"
    if n >= 1_000_000_000:
        return f"{n / 1_000_000_000:.2f}B"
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
    agy_wins = agy_windows(wins_now) if tool == "AGY" else []
    running = bool(agy_wins) if tool == "AGY" else (tool in wins_now)
    run_tag = f"[{len(agy_wins)} 窗格保活]" if len(agy_wins) >= 2 else "[运行中]"
    info = states_map.get(tool)
    if not running:
        return ("◌ [按需启动]", "dim")
    if not info:
        return (f"○ 空闲 {run_tag}", "dim")
    st, ts = info
    hhmm = ""
    if ts > 1_600_000_000:
        try:
            hhmm = " " + datetime.datetime.fromtimestamp(ts).strftime("%H:%M")
        except (OSError, ValueError, OverflowError):
            hhmm = ""
    if st == "working":
        return (f"● 执行中 {run_tag}", "blue")
    if st == "pending":
        return (f"◆ 等待中 {run_tag}", "gold")
    if st == "reply":
        return (f"✓ 已完成{hhmm} {run_tag}", "green")
    if st in ("error", "interrupted"):
        label = "异常" if st == "error" else "已中断"
        return (f"! {label}{hhmm} {run_tag}", "red")
    return (f"○ 空闲 {run_tag}", "dim")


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
    picking_project = False
    mobile_view = False
    agy_slots_view = False
    slot_rows = []
    slot_idx = 0
    mobile_lines = []
    mobile_running = False
    proj_list = []
    proj_idx = 0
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
    work_root = (pathlib.Path.home() / "work").resolve()
    is_root_shared = (here == work_root)
    try:
        short = "~/" + str(here.relative_to(pathlib.Path.home()))
    except ValueError:
        short = str(here)

    def list_work_projects():
        try:
            if not work_root.is_dir():
                return []
            return [
                p for p in sorted(work_root.iterdir(), key=lambda x: x.name)
                if p.is_dir() and not p.name.startswith(".")
            ]
        except OSError:
            return []

    def switch_to_project(target_path):
        tmux_env = os.environ.get("TMUX", "")
        sock = os.path.basename(tmux_env.split(",", 1)[0]) if tmux_env else "agent-capsule"
        legacy = os.path.join(os.path.expanduser("~"), ".local", "bin", "agent-capsule")
        env = dict(os.environ, AGENT_CAPSULE_SOCKET=sock)
        try:
            r = subprocess.run(
                [legacy, "--detached", str(target_path)],
                capture_output=True, text=True, env=env, timeout=8,
            )
        except (OSError, subprocess.TimeoutExpired):
            return "切换项目工作台失败，请稍后重试。"
        if r.returncode != 0:
            return "切换项目工作台失败，请稍后重试。"
        target_sess = ""
        for ln in r.stdout.splitlines():
            if ln.startswith("session="):
                target_sess = ln.split("=", 1)[1].strip()
                break
        if not target_sess:
            return "切换项目工作台失败，请稍后重试。"
        if target_sess == session:
            return "已在当前项目工作台。"
        rc = tmux("list-clients", "-t", "=" + session, "-F", "#{client_tty}")
        clients = [
            c for c in rc.stdout.splitlines() if c.startswith("/dev/") and "\t" not in c
        ]
        if rc.returncode == 0 and len(clients) == 1:
            sw = tmux("switch-client", "-c", clients[0], "-t", "=" + target_sess)
        else:
            sw = tmux("switch-client", "-t", "=" + target_sess)
        return "" if sw.returncode == 0 else "切换项目工作台失败，请稍后重试。"

    def run_mobile_cmd(action):
        nonlocal mobile_lines, mobile_running
        mbin = os.path.join(os.path.expanduser("~"), ".local", "bin", "agent-capsule-mobile")
        if not os.path.isfile(mbin):
            mobile_running = False
            mobile_lines = ["未找到 agent-capsule-mobile，请重新运行 install.py 安装。"]
            return "手机远程服务脚本缺失"
        try:
            r = subprocess.run([mbin, action], capture_output=True, text=True, timeout=6)
            out = [ln.strip() for ln in r.stdout.splitlines() if ln.strip()]
            mobile_lines = out if out else ["无输出"]
            mobile_running = any("STATUS: running" in ln for ln in out)
            if action == "rotate-token":
                return "已轮换密钥，旧手机配对已失效"
            if action == "start":
                return "手机远程服务已启动" if r.returncode == 0 else "启动失败"
            if action == "stop":
                return "手机远程服务已停止"
            return ""
        except (OSError, subprocess.TimeoutExpired):
            mobile_lines = ["手机远程服务命令超时"]
            return "操作超时"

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

    def spawn_agy_slot():
        nonlocal wins_now
        tmux_env = os.environ.get("TMUX", "")
        sock = os.path.basename(tmux_env.split(",", 1)[0]) if tmux_env else "agent-capsule"
        legacy = os.path.join(os.path.expanduser("~"), ".local", "bin", "agent-capsule")
        try:
            r = subprocess.run(
                [legacy, "--spawn-agy", sock, session, str(here)],
                capture_output=True, text=True, timeout=6,
            )
        except (OSError, subprocess.TimeoutExpired):
            return "新建独立 AGY 窗格超时。"
        if r.returncode == 3 or "MAX_REACHED" in r.stdout:
            return "已达独立 AGY 窗格上限（6 个）。"
        slot = ""
        for ln in r.stdout.splitlines():
            if ln.startswith("window="):
                slot = ln.split("=", 1)[1].strip()
                break
        if r.returncode != 0 or not slot:
            return "新建独立 AGY 窗格失败。"
        wins_now = open_windows()
        if tmux("select-window", "-t", "=" + session + ":" + slot).returncode != 0:
            return f"已创建 {slot}，但切换失败。"
        return f"已打开独立保活窗格 {slot}"

    def list_agy_slot_details():
        items = []
        for w in agy_windows(open_windows()):
            cap = tmux("capture-pane", "-p", "-t", "=" + session + ":" + w).stdout
            lines = cap.splitlines()
            rtitle = ""
            rparts = []
            bl = ""
            non_empty = [ln for ln in lines if ln.strip()]
            if non_empty:
                bl = "\n".join(ln.split("│", 1)[0] for ln in non_empty[-3:])
            for ln in lines:
                if "│" in ln:
                    rp = ln.split("│", 1)[1].strip()
                    rparts.append(rp)
                    if not rtitle and rp.startswith("◆"):
                        rtitle = re.sub(r"^◆\s*", "", rp).strip()
            rtext = "\n".join(rparts) if rparts else cap
            if re.search(r"allow once|always allow|waiting for approval|tool confirmation", rtext, re.I):
                st_lbl, st_key = "◆ 待确认", "gold"
            elif re.search(r"esc to cancel|esc to stop|esc to interrupt|[⠋⠙⠹⠸⠼⠴⠦⠧⠇⠏]", rtext, re.I):
                st_lbl, st_key = "● 运行中", "blue"
            elif not rtitle and re.search(r"(?:alt|option)\+\]\s+(?:chat|split)", bl, re.I):
                st_lbl, st_key = "· 列表页", "dim"
            else:
                st_lbl, st_key = "○ 空闲", "dim"
            if len(rtitle) > 48:
                rtitle = rtitle[:47].rstrip() + "…"
            items.append((w, st_lbl, st_key, rtitle or "(未选择会话)"))
        return items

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
        agy_n = len(agy_windows(wins_now))
        agy_tag = f" (AGY×{agy_n})" if agy_n >= 2 else ""
        clock_s = f"{active_cnt}/2 运行{agy_tag} · " + datetime.datetime.now().strftime("%H:%M")
        path_txt = f"/  工作台   {short}"
        path_x = 1 + text_cells(brand) + 2
        put(0, path_x, path_txt, attrs["dim"])
        clock_x = cols - 2 - text_cells(clock_s)
        iso_txt = "⚠ 根目录共享(按p隔离)" if is_root_shared else "✓ 单项目隔离"
        iso_attr = attrs["gold"] if is_root_shared else attrs["green"]
        iso_x = path_x + text_cells(path_txt) + 2
        iso_drawn = False
        if iso_x + text_cells(iso_txt) + 2 < (clock_x if cols > 54 else cols - 2):
            put(0, iso_x, iso_txt, iso_attr)
            iso_drawn = True
        if cols > 54:
            put(0, clock_x, clock_s, attrs["dim"])

        if rows > 10:
            put(1, 1, "─" * rule_w, attrs["dim"])

        if rows > 12:
            bar = make_prop_bar(tok_data["agy"], tok_data["cdx"], 12) if cols >= 68 else ""
            tok_txt = (
                f"Token 实时: 今日 {fmt_tok(tok_data['t1'])} · 近7天 {fmt_tok(tok_data['t7'])}"
                f" · 累计 {fmt_tok(tok_data['all'])}"
            )
            put(2, 1, tok_txt, attrs["title"])
            if not iso_drawn:
                ix2 = cols - 2 - text_cells(iso_txt)
                if 1 + text_cells(tok_txt) + 2 < ix2:
                    put(2, ix2, iso_txt, iso_attr)
                else:
                    short_iso = "⚠ 共享(p)" if is_root_shared else "✓ 隔离"
                    ix3 = cols - 2 - text_cells(short_iso)
                    if 1 + text_cells(tok_txt) + 2 < ix3:
                        put(2, ix3, short_iso, iso_attr)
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

        if agy_slots_view:
            put(first, 1, "独立 AGY 保活窗格 (每窗格独立保活自动审批流)", attrs["title"])
            list_first = first + 1
            if not slot_rows:
                put(list_first, 1, "  当前未打开任何 AGY 窗格，按 a 立即新建。", attrs["dim"])
            else:
                s_count = max(1, min(len(slot_rows), rows - list_first - 3))
                s_start = min(max(slot_idx - s_count + 1, 0), max(0, len(slot_rows) - s_count))
                for sj in range(s_start, s_start + s_count):
                    wname, st_lbl, st_key, rtitle = slot_rows[sj]
                    row_y = list_first + sj - s_start
                    sel = (slot_idx == sj)
                    line_s = f"{'▶' if sel else ' '} [{sj + 1}] {wname:<6} {st_lbl}  {rtitle}"
                    put(row_y, 1, line_s, attrs["picked"] if sel else attrs[st_key])
            if rows >= 6:
                put(rows - 3, 1, "─" * rule_w, attrs["dim"])
            put(rows - 2, 1, message or "↑↓/j/k 选择 · 1-6/Enter 跳转 · a 新开AGY窗格 · r 刷新 · Esc/q/w 返回", attrs["title"])
            put(rows - 1, 1, "说明：不同并发任务分居独立 AGY 窗格，切窗口不会断开自动审批流", attrs["dim"])
            scr.refresh()
            return

        if mobile_view:
            put(first, 1, "手机远程控制 (Android PWA · 密钥配对)", attrs["title"])
            my = first + 1
            for ln in mobile_lines[: max(1, rows - my - 6)]:
                color_attr = attrs["green"] if "STATUS: running" in ln else (attrs["gold"] if "STATUS: stopped" in ln else 0)
                put(my, 1, "  " + ln, color_attr)
                my += 1
            if my + 2 < rows - 3:
                put(my + 1, 1, "  Android 接入方式：", attrs["title"])
                put(my + 2, 1, "  1. Wi-Fi 局域网: 右键 Windows 托盘开启「手机远程中继 (:8766)」", attrs["dim"])
            if my + 3 < rows - 3:
                put(my + 3, 1, "  2. USB 数据线: 运行 adb reverse tcp:8765 tcp:8765 后打开本机地址", attrs["dim"])
            if rows >= 6:
                put(rows - 3, 1, "─" * rule_w, attrs["dim"])
            put(rows - 2, 1, message or "s 启动/停止 · r 轮换配对密钥 · Esc/q/m 返回首页", attrs["title"])
            put(rows - 1, 1, "提示：手机浏览器打开配对链接后，可「添加到主屏幕」作为独立 App 使用", attrs["dim"])
            scr.refresh()
            return

        if picking_project:
            put(first, 1, "选择单项目隔离工作台 (独立沙箱目录 · 互不串写)", attrs["title"])
            list_first = first + 1
            p_count = max(1, min(len(proj_list), rows - list_first - 3))
            p_start = min(max(proj_idx - p_count + 1, 0), max(0, len(proj_list) - p_count))
            for pj in range(p_start, p_start + p_count):
                p_item = proj_list[pj]
                row_y = list_first + pj - p_start
                sel = (proj_idx == pj)
                num_s = str(pj + 1) if pj < 9 else " "
                cur_tag = "  ✓ 当前" if p_item.resolve() == here else ""
                line_s = f"{'▶' if sel else ' '} [{num_s}] {p_item.name}{cur_tag}"
                put(row_y, 1, line_s, attrs["picked"] if sel else 0)
            if rows >= 6:
                put(rows - 3, 1, "─" * rule_w, attrs["dim"])
            put(rows - 2, 1, message or "↑↓/j/k 选择项目 · 1-9/Enter 切换独立工作台 · Esc/q 返回", attrs["title"])
            put(rows - 1, 1, "说明：进入单项目后，AGY/Codex 仅在所选子项目目录内运行与写入", attrs["dim"])
            scr.refresh()
            return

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
            put(rows - 2, 1, message or "↑↓/j/k · 1-6 直达 · a 新AGY窗格 · w 窗格 · p 切项目 · m 手机 · n 新会话 · Ctrl+q 暂离", attrs["title"])
            put(
                rows - 1,
                1,
                "AGY/Codex：↑↓ 自动预览(运行中防断流 · Ctrl+b P) · Ctrl+b A 独立AGY · Ctrl+q 返回",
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
        if agy_slots_view:
            if key in ("\x1b", "\x03", "q", "Q", "w", "W"):
                agy_slots_view = False
                message = ""
            elif key in (curses.KEY_UP, curses.KEY_LEFT, "k", "K"):
                if slot_rows:
                    slot_idx = (slot_idx - 1) % len(slot_rows)
            elif key in (curses.KEY_DOWN, curses.KEY_RIGHT, "j", "J"):
                if slot_rows:
                    slot_idx = (slot_idx + 1) % len(slot_rows)
            elif key in ("a", "A"):
                message = spawn_agy_slot()
                slot_rows = list_agy_slot_details()
                agy_slots_view = False
            elif key in ("r", "R"):
                wins_now = open_windows()
                slot_rows = list_agy_slot_details()
                message = f"已刷新 ({datetime.datetime.now().strftime('%H:%M:%S')})"
            elif isinstance(key, str) and key in "123456" and int(key) - 1 < len(slot_rows):
                slot_idx = int(key) - 1
                wname = slot_rows[slot_idx][0]
                agy_slots_view = False
                if tmux("select-window", "-t", "=" + session + ":" + wname).returncode != 0:
                    message = f"无法切换到 {wname}"
            elif key in ("\n", "\r", curses.KEY_ENTER) and slot_rows:
                wname = slot_rows[slot_idx][0]
                agy_slots_view = False
                if tmux("select-window", "-t", "=" + session + ":" + wname).returncode != 0:
                    message = f"无法切换到 {wname}"
            continue
        if mobile_view:
            if key in ("\x1b", "\x03", "q", "Q", "m", "M"):
                mobile_view = False
                message = ""
            elif key in ("s", "S"):
                message = run_mobile_cmd("stop" if mobile_running else "start")
            elif key in ("r", "R"):
                message = run_mobile_cmd("rotate-token")
            continue
        if picking_project:
            if key in ("\x1b", "\x03", "q", "Q", "p", "P"):
                picking_project = False
                message = ""
            elif key in (curses.KEY_UP, curses.KEY_LEFT, "k", "K"):
                if proj_list:
                    proj_idx = (proj_idx - 1) % len(proj_list)
            elif key in (curses.KEY_DOWN, curses.KEY_RIGHT, "j", "J"):
                if proj_list:
                    proj_idx = (proj_idx + 1) % len(proj_list)
            elif isinstance(key, str) and key in "123456789" and int(key) - 1 < len(proj_list):
                proj_idx = int(key) - 1
                message = switch_to_project(proj_list[proj_idx])
                picking_project = False
            elif key in ("\n", "\r", curses.KEY_ENTER) and proj_list:
                message = switch_to_project(proj_list[proj_idx])
                picking_project = False
            continue
        message = ""
        if key in (curses.KEY_UP, curses.KEY_LEFT, "k", "K"):
            i = (i - 1) % len(ITEMS)
        elif key in (curses.KEY_DOWN, curses.KEY_RIGHT, "j", "J"):
            i = (i + 1) % len(ITEMS)
        elif isinstance(key, str) and key in ("1", "2", "3", "4", "5", "6"):
            i = int(key) - 1
            message = activate_item(i)
        elif key in ("p", "P"):
            proj_list = list_work_projects()
            if not proj_list:
                message = "~/work 下暂无子项目目录"
            else:
                proj_idx = 0
                for pk, pp in enumerate(proj_list):
                    if pp.resolve() == here:
                        proj_idx = pk
                        break
                picking_project = True
        elif key in ("a", "A"):
            message = spawn_agy_slot()
        elif key in ("w", "W"):
            wins_now = open_windows()
            slot_rows = list_agy_slot_details()
            slot_idx = 0
            agy_slots_view = True
        elif key in ("m", "M"):
            message = run_mobile_cmd("status")
            mobile_view = True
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
