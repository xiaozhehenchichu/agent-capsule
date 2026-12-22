"""Local event adapter. Only snapshot output crosses the WSL boundary."""
import hashlib
import json
import os
from pathlib import Path
import re
import stat
import subprocess
import sys
import tempfile
import time

TOOLS = ("AGY", "Codex")
CODEX = {"UserPromptSubmit": "working", "PermissionRequest": "pending",
         "Interrupt": "interrupted", "Stop": "reply"}
OUTCOMES = {"working", "pending", "interrupted", "reply", "error", "ended"}


def locations():
    home = Path(os.environ["HOME"])
    state = home / ".local/state/pane-beacon"
    if not home.is_absolute() or home.stat().st_uid != os.geteuid() or home.resolve() != home:
        raise ValueError("Invalid home")
    attrs = state.stat()
    if (state.resolve() != state or attrs.st_uid != os.geteuid()
            or not state.is_dir() or stat.S_IMODE(attrs.st_mode) != 0o700):
        raise ValueError("Invalid state directory")
    return home, state


def interpret(tool, event):
    if tool == "Codex":
        result = CODEX.get(event.get("hook_event_name"))
        if result == "reply" and not event.get("last_assistant_message"):
            result = "ended"
        return event.get("session_id"), result
    key = event.get("conversationId")
    if event.get("rootConversationId") not in (None, "", key):
        return None, None
    action = event.get("hookEventName")
    if action == "PreInvocation":
        return key, "working"
    if action != "Stop":
        return None, None
    reason = event.get("terminationReason")
    if reason == "USER_CANCELED":
        return key, "interrupted"
    if reason in ("ERROR", "MAX_INVOCATIONS", "MAX_FORCED_INVOCATIONS", "MAX_TOKEN_BUDGET_EXCEEDED"):
        return key, "error"
    if event.get("fullyIdle") is False:
        return key, "pending"
    if event.get("fullyIdle") is True and reason in ("NO_TOOL_CALL", "INJECTED_RESPONSE"):
        return key, "reply"
    return key, "ended"


def record(tool, boot):
    home, folder = locations()
    limit = 8 * 1024 * 1024
    blob = sys.stdin.buffer.read(limit + 1)
    if len(blob) > limit:
        return
    data = json.loads(blob)
    if not isinstance(data, dict) or not isinstance(data.get("cwd"), str):
        return
    cwd = Path(data["cwd"])
    root = home / "work"
    if not cwd.is_absolute() or root.resolve() != root or not cwd.resolve().is_relative_to(root):
        return
    key, result = interpret(tool, data)
    if result not in OUTCOMES or not isinstance(key, str) or not re.fullmatch("[a-zA-Z0-9_-]{1,120}", key):
        return
    suffix = hashlib.sha256(key.encode()).hexdigest()[:16]
    dest = folder / f"{tool}-{suffix}.json"
    with tempfile.NamedTemporaryFile(mode="w", dir=folder, delete=False) as tmp:
        try:
            json.dump({"boot": boot, "ts": int(time.time()), "state": result}, tmp)
            tmp.flush()
            os.replace(tmp.name, dest)
        finally:
            Path(tmp.name).unlink(missing_ok=True)


def panels():
    # Only window metadata is queried. Do not collect terminal output.
    proc = subprocess.run(
        ["/usr/bin/tmux", "-L", "pane-beacon", "list-panes", "-a", "-F",
         "#{window_name}\t#{pane_dead}\t#{pane_current_command}"],
        stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True, timeout=1)
    return set(proc.stdout.splitlines()) if proc.returncode == 0 else set()


def snapshot(boot):
    _, folder = locations()
    active = panels()
    now = int(time.time())
    rows = []
    for item in folder.iterdir():
        match = re.fullmatch(r"(AGY|Codex)-([0-9a-f]{16})\.json", item.name)
        if not match:
            continue
        try:
            attrs = item.lstat()
            if (not stat.S_ISREG(attrs.st_mode) or attrs.st_size > 512
                    or attrs.st_uid != os.geteuid() or attrs.st_nlink != 1):
                continue
            with item.open("rb") as fp:
                obj = json.loads(fp.read(513))
            stamp, state = obj["ts"], obj["state"]
            if (obj["boot"] != boot or type(stamp) is not int or state not in OUTCOMES
                    or not now - 86400 <= stamp <= now + 5):
                continue
            if stamp < now - 1800 and state in ("working", "pending"):
                state = "unknown"
            tool, key = match.groups()
            rows.append((stamp, tool, key[:8], state))
        except (OSError, ValueError, KeyError, TypeError, RecursionError):
            continue
    print("PANEBEACON1")
    for tool in TOOLS:
        found = f"{tool}\t0\t{tool.lower()}" in active
        print("panel", tool, int(found), sep="\t")
    for stamp, tool, short, state in sorted(rows, reverse=True)[:8]:
        print("event", tool, short, state, stamp, sep="\t")


def main():
    if len(sys.argv) != 2 or sys.argv[1] not in (*TOOLS, "snapshot"):
        return 2
    mode = sys.argv[1]
    try:
        boot = Path("/proc/sys/kernel/random/boot_id").read_text().strip()
        if mode == "snapshot":
            snapshot(boot)
        else:
            record(mode, boot)
    except (KeyError, TypeError, ValueError, OSError, RuntimeError, subprocess.TimeoutExpired):
        if mode == "snapshot":
            return 1
    if mode != "snapshot":
        print("{}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
