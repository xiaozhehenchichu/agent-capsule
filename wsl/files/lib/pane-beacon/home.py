"""PaneBeacon local menu. Read only tmux window names, never pane contents."""
import curses
import os
import re
import subprocess
import sys

ITEMS = [("AGY", "进入 AGY"), ("Codex", "进入 Codex"),
         ("Code", "项目终端"), ("Processes", "本用户进程"), ("Leave", "暂离，后台继续")]
PANE = os.getenv("TMUX_PANE", "")


def tm(*args):
    return subprocess.run(["/usr/bin/tmux", *args], capture_output=True, text=True,
                          errors="replace", timeout=2)


def dashboard(screen, session):
    screen.keypad(True)
    screen.timeout(1500)
    try:
        curses.curs_set(0)
    except curses.error:
        pass
    index, command, note = 0, None, ""
    while True:
        opened = tm("list-windows", "-t", "=" + session, "-F", "#{window_name}").stdout.splitlines()
        screen.erase()
        h, w = screen.getmaxyx()

        def write(y, msg, attr=0):
            if y < 0 or y >= h or w < 6:
                return
            try:
                screen.addstr(y, 1, msg[:(w - 2) // 2], attr)
            except curses.error:
                pass

        write(0, "PaneBeacon", curses.A_BOLD)
        for i, (name, label) in enumerate(ITEMS):
            status = "" if name == "Leave" else ("已打开" if name in opened else "未打开")
            write(i + 2, f"{name:<10} {label}   {status}",
                  curses.A_REVERSE if i == index else 0)
        write(h - 2, note or "方向键选择 · Enter 进入")
        write(h - 1, command if command is not None else "Ctrl+Q 暂离 · F6 返回首页")
        screen.refresh()
        try:
            key = screen.get_wch()
        except curses.error:
            continue
        leave = False
        note = ""
        if command is not None:
            if key in ("\n", "\r", curses.KEY_ENTER):
                leave = command == "/exit"
                command = None
            elif key in ("\x1b", "\x03"):
                command = None
            elif key in (curses.KEY_BACKSPACE, "\b", "\x7f"):
                command = command[:-1] or None
            elif isinstance(key, str) and key.isprintable() and len(command) < 12:
                command += key
        elif key == "/":
            command = "/"
        elif key in (curses.KEY_UP, curses.KEY_LEFT):
            index = (index - 1) % len(ITEMS)
        elif key in (curses.KEY_DOWN, curses.KEY_RIGHT):
            index = (index + 1) % len(ITEMS)
        elif key in ("\r", "\n", curses.KEY_ENTER):
            dest = ITEMS[index][0]
            leave = dest == "Leave"
            if not leave and tm("select-window", "-t", session + ":" + dest).returncode:
                note = "窗口已关闭，请重新运行 pane-beacon"
        elif key == "q":
            leave = True
        if leave:
            clients = tm("list-clients", "-t", session, "-F", "#{client_tty}").stdout.splitlines()
            if len(clients) == 1 and re.fullmatch(r"/dev/pts/\d+", clients[0]):
                tm("detach-client", "-t", clients[0])
            else:
                note = "请按 Ctrl+B D 暂离当前客户端"


if __name__ == "__main__":
    if sys.argv[1:] == ["--preview"]:
        print("PaneBeacon")
        for name, label in ITEMS:
            print(name, label)
    elif re.fullmatch(r"%\d+", PANE):
        name = tm("display-message", "-p", "-t", PANE, "#{session_name}").stdout.strip()
        if re.fullmatch(r"PB-[0-9a-f]{16}", name):
            curses.wrapper(dashboard, name)
