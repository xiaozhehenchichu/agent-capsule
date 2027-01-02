import hashlib, json, os, re, subprocess, sys, tempfile, time
from pathlib import Path

HOME = Path.home()
STATE = HOME / ".local/state/agent-capsule"
BOOT = Path("/proc/sys/kernel/random/boot_id").read_text().strip()
AGENTS = {"Codex", "AGY"}
STATES = {"working", "reply", "pending", "interrupted", "error", "ended"}
ACTIVE_STATES = {"working", "pending"}
ID = re.compile(r"[A-Za-z0-9_-]{1,120}")
FILE = re.compile(r"(Codex|AGY)-([0-9a-f]{16})\.json")
AGY_WIN_RE = re.compile(r"^AGY(?:-[2-6])?$")
SOCK_RE = re.compile(r"^[a-zA-Z0-9_-]{1,40}$")
PANE_RE = re.compile(r"^%[0-9]+$")
HASH_RE = re.compile(r"^[0-9a-f]{12}$")

CURSOR_NUM_RE = re.compile(
    r"^\s*(?P<cur>[›❯▸▶→●◉>])\s*(?:\[(?P<chk>[ xX✓])\]\s*)?(?P<num>[1-9])[.)]\s+(?P<label>.+?)\s*$"
)
PLAIN_NUM_RE = re.compile(
    r"^\s*(?:\[(?P<chk>[ xX✓])\]\s*)?(?P<num>[1-9])[.)]\s+(?P<label>.+?)\s*$"
)
CURSOR_ONLY_RE = re.compile(r"^\s*(?P<cur>[›❯▸▶])\s+(?P<label>\S.+?)\s*$")
EMPTY_INPUT_RE = re.compile(r"^\s*[›❯>]\s*$")
YN_RE = re.compile(r"(\[y/n\]|\[Y/n\]|\[y/N\]|\(y/n\)|\(Y/n\)|\(y/N\))")
PROMPT_HINT_RE = re.compile(
    r"enter to (?:confirm|select|submit|choose)|"
    r"press enter to (?:confirm|select|submit|choose)|"
    r"↑/↓ to (?:navigate|select|choose)|"
    r"esc(?:ape)? to cancel|"
    r"select an option|choose \[?1-|"
    r"enter\s*确认|esc\s*取消|回车确认",
    re.I,
)
LIST_CHROME_RE = re.compile(
    r"\?\s*help|enter\s+open|(?:alt|option)\+[\[\]]|\^x\s+a\s+focus|←\s*for\s+agents|\?\s*for\s+shortcuts",
    re.I,
)
TASK_BULLET_RE = re.compile(r"^\s*[›❯▸▶]\s*[○●◉◎✓✗•·]\s+")
MODAL_ALLOW_RE = re.compile(
    r"hooks need review|review hooks|permission|allow once|always allow|do you trust|trust this directory",
    re.I,
)
WELCOME_RE = re.compile(
    r"Welcome to the Antigravity CLI|Select login method|Welcome to Codex|Resume a previous session|"
    r"Select a workspace|Choose a workspace|Trust this directory|Do you trust the contents"
)
RISKY_RE = re.compile(
    r"allow|always allow|trust|approve|permission|hooks need review|run command|"
    r"execute|delete|remove|sudo|bypass|grant|允许|信任|授权|执行命令|批准|全部信任|删除",
    re.I,
)
RULE_RE = re.compile(r"^[─━╭╮╰╯┌┐└┘├┤┬┴┼=\-\s]+$")


def _first_id(data, *keys):
    for k in keys:
        v = data.get(k)
        if isinstance(v, str) and ID.fullmatch(v):
            return v
    return None


def _clean_text(s, limit):
    if not isinstance(s, str):
        return ""
    out = re.sub(r"[\x00-\x1f\x7f]+", " ", s)
    out = re.sub(r"\s+", " ", out).strip()
    if len(out) > limit:
        out = out[: limit - 1].rstrip() + "…"
    return out


def _strip_box(ln):
    s = ln.strip()
    if len(s) >= 2 and s[0] in "│┃" and s[-1] in "│┃":
        return s[1:-1]
    return ln


def _tmux_sock():
    sock = os.getenv("AGENT_CAPSULE_SOCKET", "agent-capsule").strip() or "agent-capsule"
    if not SOCK_RE.fullmatch(sock):
        return "agent-capsule"
    return sock


def _find_agent_panes_all(sock=None):
    sock = sock or _tmux_sock()
    try:
        r = subprocess.run(
            [
                "/usr/bin/tmux",
                "-L",
                sock,
                "list-panes",
                "-a",
                "-F",
                "#{session_attached}|#{window_active}|#{session_activity}|#{pane_id}|#{window_name}|#{pane_dead}|#{pane_current_command}",
            ],
            capture_output=True,
            text=True,
            timeout=1.0,
        )
    except (OSError, subprocess.TimeoutExpired):
        return {}
    if r.returncode != 0:
        return {}
    candidates = {}
    for raw in r.stdout.splitlines():
        parts = raw.split("|")
        if len(parts) != 7:
            continue
        att_s, wact_s, act_s, pane_id, win, dead, cmd = parts
        if dead != "0" or not PANE_RE.fullmatch(pane_id):
            continue
        if AGY_WIN_RE.fullmatch(win) and cmd == "agy":
            tool = "AGY"
            slot_ord = 0 if win == "AGY" else int(win.split("-", 1)[1])
        elif (win, cmd) == ("Codex", "codex"):
            tool = "Codex"
            slot_ord = 0
        else:
            continue
        try:
            att = int(att_s)
        except ValueError:
            att = 0
        try:
            wact = int(wact_s)
        except ValueError:
            wact = 0
        try:
            act = int(act_s)
        except ValueError:
            act = 0
        candidates.setdefault(tool, []).append((-att, -wact, -act, slot_ord, pane_id))
    picked = {}
    for tool, items in candidates.items():
        items.sort()
        picked[tool] = [item[4] for item in items]
    return picked


def _find_agent_panes(sock=None):
    return {tool: p_list[0] for tool, p_list in _find_agent_panes_all(sock).items() if p_list}


def _capture_pane(sock, pane_id):
    try:
        r = subprocess.run(
            ["/usr/bin/tmux", "-L", sock, "capture-pane", "-p", "-t", pane_id],
            capture_output=True,
            text=True,
            errors="replace",
            timeout=0.8,
        )
        if r.returncode != 0:
            return None
        return r.stdout
    except (OSError, subprocess.TimeoutExpired):
        return None


def _extract_active_view(screen, agent):
    lines = screen.splitlines()
    non_empty = [ln for ln in lines if ln.strip()]
    bottom_lines = non_empty[-3:]
    bottom_left = "\n".join(ln.split("│", 1)[0] for ln in bottom_lines)
    top = "\n".join(non_empty[:4])
    in_welcome = bool(WELCOME_RE.search(screen))
    if agent == "AGY":
        in_layer2 = bool(
            re.search(
                r"(?:^|[\s·])(?:alt|option)\+\]\s+(?:chat|split)(?:$|[\s·])",
                bottom_left,
                re.I,
            )
        )
    else:
        in_layer2 = (
            ("^x a focus Command Center" not in bottom_left)
            and (not in_welcome)
            and (not re.search(r"(esc\s+cancel|rename)", bottom_left, re.I))
            and (("command center" in top.lower()) or ("? help" in bottom_left))
        )

    right_lines = None
    if len(non_empty) >= 4:
        max_w = max(len(ln) for ln in non_empty)
        lo = int(max_w * 0.15)
        hi = int(max_w * 0.65)
        counts = {}
        for ln in non_empty:
            for c in range(lo, min(len(ln), hi + 1)):
                if ln[c] == "│":
                    counts[c] = counts.get(c, 0) + 1
        if counts:
            best_col, best_cnt = max(counts.items(), key=lambda kv: kv[1])
            if best_cnt >= len(non_empty) * 0.4:
                right_lines = [ln[best_col + 1 :] if len(ln) > best_col + 1 else "" for ln in lines]

    return {
        "in_welcome": in_welcome,
        "in_layer2": in_layer2,
        "lines": lines,
        "right_lines": right_lines,
    }


def _make_prompt(agent, mode, title, options, cur):
    clean_title = _clean_text(title, 84)
    clean_opts = []
    for idx, (key, label) in enumerate(options):
        cl = _clean_text(label, 76)
        if not cl:
            cl = str(key)
        clean_opts.append({"index": idx, "key": str(key), "label": cl})
    if not clean_opts:
        return None
    if cur < 0 or cur >= len(clean_opts):
        cur = 0
    combined = clean_title + " " + " ".join(o["label"] for o in clean_opts)
    risky = bool(RISKY_RE.search(combined))
    digest = hashlib.sha256(
        json.dumps([agent, mode, clean_title, [o["label"] for o in clean_opts]], ensure_ascii=False).encode("utf-8")
    ).hexdigest()[:12]
    return {
        "tool": agent,
        "hash": digest,
        "mode": mode,
        "risky": risky,
        "cur": cur,
        "title": clean_title or "请选择",
        "options": clean_opts,
    }


def _find_title(tail, start_idx):
    for i in range(start_idx - 1, max(-1, start_idx - 5), -1):
        cand = tail[i].strip()
        if not cand or RULE_RE.fullmatch(cand):
            continue
        if PROMPT_HINT_RE.search(cand):
            continue
        if EMPTY_INPUT_RE.fullmatch(cand):
            continue
        return cand
    return ""


def _parse_prompt_lines(raw_lines, agent):
    tail = [_strip_box(ln).rstrip() for ln in raw_lines[-35:]]
    ne_positions = [i for i, ln in enumerate(tail) if ln.strip() and not RULE_RE.fullmatch(ln)]
    if not ne_positions:
        return None
    pos_to_ne_rank = {pos: rank for rank, pos in enumerate(ne_positions)}
    total_ne = len(ne_positions)

    def has_hint_after(line_idx, max_lines=6):
        end = min(len(tail), line_idx + 1 + max_lines)
        for j in range(line_idx + 1, end):
            if PROMPT_HINT_RE.search(tail[j]) and not LIST_CHROME_RE.search(tail[j]):
                return True
        return False

    def has_empty_input_after(line_idx):
        for j in range(line_idx + 1, len(tail)):
            if EMPTY_INPUT_RE.fullmatch(tail[j]):
                return True
        return False

    # Pattern A1: Ascending numbered rows 1..6 (cursor or explicit selection hint)
    parsed_num = {}
    for pos in ne_positions:
        ln = tail[pos]
        m = CURSOR_NUM_RE.match(ln)
        if m:
            parsed_num[pos] = (int(m.group("num")), m.group("cur"), m.group("label"))
            continue
        m = PLAIN_NUM_RE.match(ln)
        if m:
            parsed_num[pos] = (int(m.group("num")), None, m.group("label"))

    best_run = None
    for idx_r, start_pos in enumerate(ne_positions):
        info = parsed_num.get(start_pos)
        if not info or info[0] != 1:
            continue
        run = [(start_pos, info[0], info[1], info[2])]
        expect = 2
        j = idx_r + 1
        while j < total_ne and expect <= 6:
            p = ne_positions[j]
            nxt = parsed_num.get(p)
            if nxt and nxt[0] == expect:
                run.append((p, nxt[0], nxt[1], nxt[2]))
                expect += 1
                j += 1
                continue
            # Allow at most 1 short indented continuation line between consecutive numbered items
            if j + 1 < total_ne and not EMPTY_INPUT_RE.fullmatch(tail[p]):
                p2 = ne_positions[j + 1]
                nxt2 = parsed_num.get(p2)
                if nxt2 and nxt2[0] == expect and (tail[p].startswith("  ") or tail[p].startswith("\t")):
                    run.append((p2, nxt2[0], nxt2[1], nxt2[2]))
                    expect += 1
                    j += 2
                    continue
            break
        if len(run) < 2:
            continue
        last_pos = run[-1][0]
        if total_ne - pos_to_ne_rank[last_pos] > 10:
            continue
        hint = has_hint_after(last_pos, 6)
        empty_below = has_empty_input_after(last_pos)
        cursors = [(k, item[2]) for k, item in enumerate(run) if item[2] is not None]
        if len(cursors) == 1:
            cur_idx, cur_ch = cursors[0]
            # Bare '>' can appear in markdown quotes; require a prompt hint if it's bare '>'
            if cur_ch == ">" and not hint:
                continue
            if empty_below and not hint:
                continue
            mode = "cursor"
            cur = cur_idx
        elif len(cursors) == 0 and hint:
            mode = "number"
            cur = 0
        else:
            continue
        best_run = (run, mode, cur)

    if best_run is not None:
        run, mode, cur = best_run
        title = _find_title(tail, run[0][0])
        options = [(str(item[1]), item[3]) for item in run]
        return _make_prompt(agent, mode, title, options, cur)

    # Pattern A2: Non-numbered cursor menu (requires explicit navigation/confirm hint below)
    for idx_r in range(total_ne - 1, -1, -1):
        pos = ne_positions[idx_r]
        if LIST_CHROME_RE.search(tail[pos]) or not PROMPT_HINT_RE.search(tail[pos]):
            continue
        # Inspect up to 6 non-empty lines immediately above this hint line
        block_end = idx_r
        block_start = max(0, idx_r - 6)
        block = ne_positions[block_start:block_end]
        # Trim trailing empty-input lines or very long prose paragraphs
        short_block = []
        for bp in reversed(block):
            txt = tail[bp].strip()
            if not txt or EMPTY_INPUT_RE.fullmatch(txt):
                if short_block:
                    break
                continue
            if len(txt) > 76:
                break
            short_block.append(bp)
        short_block.reverse()
        if len(short_block) < 2:
            continue
        cur_matches = [k for k, bp in enumerate(short_block) if CURSOR_ONLY_RE.match(tail[bp])]
        if len(cur_matches) != 1:
            continue
        cur_idx = cur_matches[0]
        if TASK_BULLET_RE.match(tail[short_block[cur_idx]]):
            continue
        # Only keep contiguous options matching either cursor line or concise label
        last_pos = short_block[-1]
        if total_ne - pos_to_ne_rank[last_pos] > 10:
            continue
        options = []
        for k, bp in enumerate(short_block):
            cm = CURSOR_ONLY_RE.match(tail[bp])
            label = cm.group("label") if cm else tail[bp].strip()
            options.append((str(k + 1), label))
        title = _find_title(tail, short_block[0])
        return _make_prompt(agent, "cursor", title, options, cur_idx)

    # Pattern B: Inline y/n confirmation in last 4 non-empty lines
    for pos in reversed(ne_positions[-4:]):
        ln = tail[pos].strip()
        if YN_RE.search(ln):
            return _make_prompt(agent, "yn", ln, [("y", "是 (y)"), ("n", "否 (n)")], 0)

    return None


def parse_prompt(screen, agent):
    if not isinstance(screen, str) or not screen.strip():
        return None
    view = _extract_active_view(screen, agent)
    if view["in_layer2"] and not MODAL_ALLOW_RE.search(screen):
        return None
    if view["right_lines"] is not None:
        pr = _parse_prompt_lines(view["right_lines"], agent)
        if pr is not None:
            return pr
    return _parse_prompt_lines(view["lines"], agent)


def record(agent):
    data = json.loads(sys.stdin.buffer.read(8 * 1024 * 1024 + 1))
    if not isinstance(data, dict):
        return
    if agent == "AGY":
        sid = _first_id(data, "conversationId", "sessionId", "session_id")
        root = data.get("rootConversationId")
        if isinstance(root, str) and root and sid and root != sid:
            return
        event = data.get("hookEventName")
        reason = data.get("terminationReason")
        if event == "PreInvocation":
            status = "working"
        elif event == "Stop":
            if reason == "USER_CANCELED":
                status = "interrupted"
            elif reason in (
                "ERROR",
                "MAX_INVOCATIONS",
                "MAX_FORCED_INVOCATIONS",
                "MAX_TOKEN_BUDGET_EXCEEDED",
            ):
                status = "error"
            elif data.get("fullyIdle") is False or data.get("continuationActive") is True:
                status = "pending"
            elif (
                reason in ("NO_TOOL_CALL", "INJECTED_RESPONSE", "TERMINAL_STEP_TYPE")
                or data.get("fullyIdle") is True
            ):
                status = "reply"
            else:
                status = "ended"
        else:
            return
    else:
        sid = _first_id(data, "session_id", "sessionId", "thread_id", "conversation_id")
        event = data.get("hook_event_name")
        if event == "UserPromptSubmit":
            status = "working"
        elif event == "PermissionRequest":
            status = "pending"
        elif event == "Interrupt":
            status = "interrupted"
        elif event == "Stop":
            if data.get("error"):
                status = "error"
            elif data.get("interrupted"):
                status = "interrupted"
            else:
                status = "reply"
        else:
            return

    if not isinstance(sid, str) or not ID.fullmatch(sid):
        return
    STATE.mkdir(parents=True, exist_ok=True, mode=0o700)
    key = hashlib.sha256(sid.encode()).hexdigest()[:16]
    out = {"boot": BOOT, "state": status, "ts": int(time.time())}
    fd, name = tempfile.mkstemp(prefix=".event-", dir=STATE)
    try:
        with os.fdopen(fd, "w") as f:
            json.dump(out, f, separators=(",", ":"))
        try:
            os.chmod(name, 0o600)
        except OSError:
            pass
        os.replace(name, STATE / f"{agent}-{key}.json")
    finally:
        if os.path.exists(name):
            os.unlink(name)
    _prune_stale(out["ts"])


def _prune_stale(now_ts, max_age_s=30 * 86400):
    cutoff = now_ts - max_age_s
    try:
        for p in STATE.iterdir():
            if not FILE.fullmatch(p.name) or p.is_symlink():
                continue
            try:
                if p.stat().st_mtime < cutoff:
                    p.unlink()
            except OSError:
                pass
    except OSError:
        pass


def snapshot():
    sock = _tmux_sock()
    panes_all = _find_agent_panes_all(sock)
    now = int(time.time())
    print("AGENTCAPSULE1")
    for agent in sorted(AGENTS):
        print(f"panel\t{agent}\t{int(bool(panes_all.get(agent)))}")
    latest = []
    if STATE.is_dir():
        for p in STATE.iterdir():
            match = FILE.fullmatch(p.name)
            if not match or not p.is_file() or p.is_symlink():
                continue
            try:
                with p.open() as f:
                    item = json.loads(f.read(512))
                ts, state = item["ts"], item["state"]
                if (
                    type(ts) is not int
                    or not now - 86400 <= ts <= now + 5
                    or state not in STATES
                ):
                    continue
                same_boot = item.get("boot") == BOOT
                if state in ACTIVE_STATES:
                    if not same_boot:
                        continue
                    if ts < now - 1800:
                        state = "unknown"
                agent, key = match.groups()
                latest.append((ts, agent, key, state))
            except (OSError, ValueError, KeyError, TypeError):
                pass
    for ts, agent, key, state in sorted(latest, reverse=True)[:8]:
        print(f"event\t{agent}\t{key[:8]}\t{state}\t{ts}")

    for agent in sorted(AGENTS):
        p_list = panes_all.get(agent) or []
        if not p_list:
            continue
        chosen = None
        first_seen = None
        first_ready = None
        for pane_id in p_list:
            screen = _capture_pane(sock, pane_id)
            if screen is None:
                continue
            view = _extract_active_view(screen, agent)
            pr = parse_prompt(screen, agent)
            if view["in_welcome"]:
                ready_ok, reason = 0, "welcome"
            elif view["in_layer2"] and pr is None:
                ready_ok, reason = 0, "layer2"
            else:
                ready_ok, reason = 1, "ok"
            cand = (ready_ok, reason, pr)
            if first_seen is None:
                first_seen = cand
            if pr is not None:
                chosen = cand
                break
            if ready_ok == 1 and first_ready is None:
                first_ready = cand
        picked = chosen or first_ready or first_seen
        if picked is None:
            continue
        ready_ok, reason, pr = picked
        print(f"ready\t{agent}\t{ready_ok}\t{reason}")
        if pr is not None:
            risky = 1 if pr["risky"] else 0
            print(f"prompt\t{agent}\t{pr['hash']}\t{pr['mode']}\t{risky}\t{pr['cur']}\t{pr['title']}")
            for opt in pr["options"]:
                print(f"opt\t{agent}\t{pr['hash']}\t{opt['index']}\t{opt['key']}\t{opt['label']}")


def _tmux_send(sock, pane_id, *args):
    r = subprocess.run(
        ["/usr/bin/tmux", "-L", sock, "send-keys", "-t", pane_id, *args],
        capture_output=True,
        text=True,
        timeout=1.0,
    )
    if r.returncode != 0:
        raise RuntimeError("tmux send-keys failed")


def _emit_result(ok, message, error=""):
    print(json.dumps({"ok": bool(ok), "error": error, "message": message}, ensure_ascii=False))


def send_action():
    raw = sys.stdin.buffer.read(4097)
    if len(raw) > 4096:
        _emit_result(False, "请求内容过长", "payload_too_large")
        return
    try:
        req = json.loads(raw.decode("utf-8"))
    except (UnicodeDecodeError, ValueError):
        _emit_result(False, "请求格式无效", "bad_json")
        return
    if not isinstance(req, dict):
        _emit_result(False, "请求格式无效", "bad_json")
        return
    tool = req.get("tool")
    action = req.get("action")
    if tool not in AGENTS or action not in ("choice", "cancel", "text"):
        _emit_result(False, "不支持的操作", "invalid_request")
        return

    sock = _tmux_sock()
    panes_all = _find_agent_panes_all(sock)
    p_list = panes_all.get(tool) or []
    if not p_list:
        _emit_result(False, f"{tool} 窗格未打开或已退出", "pane_missing")
        return

    scanned = []
    for pid in p_list:
        sc = _capture_pane(sock, pid)
        if sc is not None:
            scanned.append((pid, _extract_active_view(sc, tool), parse_prompt(sc, tool)))
    if not scanned:
        _emit_result(False, f"无法读取 {tool} 终端状态", "capture_failed")
        return

    try:
        if action == "choice":
            req_hash = req.get("hash")
            req_idx = req.get("index")
            if not isinstance(req_hash, str) or not HASH_RE.fullmatch(req_hash):
                _emit_result(False, "选项校验失败", "bad_hash")
                return
            if type(req_idx) is not int or req_idx < 0:
                _emit_result(False, "选项编号无效", "bad_index")
                return
            hit = next(((pid, pr) for pid, _vw, pr in scanned if pr is not None and pr["hash"] == req_hash), None)
            if hit is None or req_idx >= len(hit[1]["options"]):
                _emit_result(False, "选项已变化，已自动刷新", "stale_prompt")
                return
            pane_id, pr = hit
            opt = pr["options"][req_idx]
            if pr["mode"] == "cursor":
                delta = req_idx - pr["cur"]
                key_name = "Down" if delta > 0 else "Up"
                for _ in range(abs(delta)):
                    _tmux_send(sock, pane_id, key_name)
                    time.sleep(0.035)
                time.sleep(0.04)
                _tmux_send(sock, pane_id, "Enter")
            else:
                _tmux_send(sock, pane_id, "-l", "--", opt["key"])
                time.sleep(0.04)
                _tmux_send(sock, pane_id, "Enter")
            _emit_result(True, f"已选择: {opt['label']}")
            return

        if action == "cancel":
            req_hash = req.get("hash")
            if not isinstance(req_hash, str) or not HASH_RE.fullmatch(req_hash):
                _emit_result(False, "选项校验失败", "bad_hash")
                return
            hit = next((pid for pid, _vw, pr in scanned if pr is not None and pr["hash"] == req_hash), None)
            if hit is None:
                _emit_result(False, "选项已变化，已自动刷新", "stale_prompt")
                return
            _tmux_send(sock, hit, "Escape")
            _emit_result(True, "已取消当前选择")
            return

        # action == "text"
        text = req.get("text")
        if not isinstance(text, str):
            _emit_result(False, "回复内容无效", "bad_text")
            return
        clean = re.sub(r"[\x00-\x1f\x7f]+", " ", text).strip()
        if not clean:
            _emit_result(False, "回复内容不能为空", "empty_text")
            return
        if len(clean) > 500:
            _emit_result(False, "简短回复最多 500 字", "text_too_long")
            return
        ready_hit = next(
            (pid for pid, vw, pr in scanned if not vw["in_welcome"] and not vw["in_layer2"] and pr is None),
            None,
        )
        if ready_hit is None:
            _pane0, view, pr = scanned[0]
            if view["in_welcome"]:
                _emit_result(False, "请先在 WSL 中完成登录或选择会话", "welcome_screen")
            elif view["in_layer2"]:
                _emit_result(False, f"{tool} 当前停在会话列表，请先进入对话", "layer2_focused")
            else:
                _emit_result(False, "当前有待选项，请先在上方点击选择", "prompt_active")
            return
        _tmux_send(sock, ready_hit, "-l", "--", clean)
        time.sleep(0.08)
        _tmux_send(sock, ready_hit, "Enter")
        _emit_result(True, f"已发送到 {tool}")
    except (OSError, subprocess.TimeoutExpired, RuntimeError):
        _emit_result(False, f"发送到 {tool} 失败", "send_failed")


if __name__ == "__main__":
    if sys.argv[1:] == ["snapshot"]:
        snapshot()
    elif sys.argv[1:] == ["send"]:
        send_action()
    elif len(sys.argv) == 2 and sys.argv[1] in AGENTS:
        try:
            record(sys.argv[1])
        except (OSError, ValueError, KeyError, TypeError, RuntimeError):
            pass
        print("{}")
