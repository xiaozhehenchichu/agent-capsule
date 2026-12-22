"""Run with python3 -I -B. No real agent, user profile or existing tmux server."""
import json
import fcntl
import pty
import struct
import termios
import select
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import time

ROOT = Path(__file__).resolve().parents[1] / "wsl"


def exercise(tmp):
    home = tmp / "home"
    sockets = tmp / "sockets"
    home.mkdir()
    sockets.mkdir(mode=0o700)
    local = home / ".local"
    tools = local / "bin"
    hub = tools / "pane-beacon"
    status = local / "lib/pane-beacon/status.py"
    state = local / "state/pane-beacon"
    env = dict(HOME=str(home), PATH=f"{tools}:/usr/bin:/bin", LANG="C.UTF-8",
               SHELL="/bin/bash", TERM="xterm-256color", TMUX_TMPDIR=str(sockets),
               XDG_CONFIG_HOME=str(home / ".config"), PYTHONDONTWRITEBYTECODE="1")

    def run(*args, ok=True, data=""):
        ret = subprocess.run(args, cwd=home, input=data, text=True, env=env, timeout=10,
                             stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        if (ret.returncode == 0) != ok:
            raise RuntimeError((args[0], ret.returncode, ret.stderr[:150]))
        return ret.stdout

    def install(action, ok=True):
        run("/usr/bin/python3", "-I", "-B", ROOT / "install.py", action, ok=ok)

    run("/bin/bash", "-n", ROOT / "files/bin/pane-beacon")
    for file in ROOT.rglob("*.py"):
        compile(file.read_bytes(), str(file), "exec")
    # Exercise the fixed Windows -c payload against a synthetic account record.
    # Neither the real passwd database nor the default tmux socket is used.
    bridge = (ROOT.parent / "windows/Source.cs").read_text(encoding="utf-8")
    parts = bridge.split("const string Bootstrap=", 1)[1].split("internal string Arguments", 1)[0]
    payload = "".join(re.findall(r'"([^"]*)"', parts))
    selected = tmp / "selected home"
    fixture = selected / ".local/lib/pane-beacon/status.py"
    fixture.parent.mkdir(parents=True)
    fixture.write_text("import os,sys,pathlib\n"
                       "assert sys.argv[1:] == ['snapshot']\n"
                       "assert pathlib.Path(os.environ['HOME']) == pathlib.Path(__file__).parents[3]\n"
                       "print('PANEBEACON1')\n")
    setup = ("import pwd,os,types; "
             "pwd.getpwuid=lambda uid: types.SimpleNamespace("
             f"pw_uid=os.getuid(),pw_name='sample_a',pw_dir={str(selected)!r}); ")
    python = ["/usr/bin/python3", "-I", "-B", "-c", setup + payload]
    assert run(*python, "sample_a").strip() == "PANEBEACON1"
    run(*python, "sample_b", ok=False)
    print("PASS selected home and identity mismatch")

    install("check")
    assert not local.exists()
    tools.mkdir(parents=True)
    hub.write_text("keep")
    install("install", False)
    assert hub.read_text() == "keep" and not status.exists()
    hub.unlink()
    hub.symlink_to(tmp / "absent")
    install("install", False)
    hub.unlink()
    install("install")
    install("install")
    assert state.stat().st_mode & 0o777 == 0o700
    assert "pane-beacon" in run(hub, "--help")
    assert "PaneBeacon" in run(hub, "--preview")
    project = home / "work/Sample Space"
    project.mkdir()
    assert run(hub, "--list").strip() == project.name
    run(hub, "--detached", home, ok=False)
    print("PASS syntax, dry run, conflict, symlink, idempotence, workspace guard")

    # Give the two short-lived local stand-ins the expected process names.
    stubs = tmp / "stubs"
    stubs.mkdir()
    for tool, args in [("agy", "--sandbox agentview"), ("codex", "agents")]:
        fake = stubs / tool
        shutil.copyfile("/usr/bin/sleep", fake)
        fake.chmod(0o700)
        wrapper = tools / tool
        wrapper.write_text(f'#!/bin/bash\n[[ "$*" == "{args}" ]] || exit 2\n'
                           f'exec -a {tool} "{fake}" 60\n')
        wrapper.chmod(0o700)
    run(hub, "--check")
    socket = sockets / f"tmux-{os.getuid()}/pane-beacon"
    socket.parent.mkdir(mode=0o700)

    def direct(*args):
        return run("/usr/bin/tmux", "-S", socket, "-f", "/dev/null", *args)

    def wire():
        return run("/usr/bin/python3", "-I", "-B", status, "snapshot").splitlines()

    try:
        direct("new-session", "-d", "-s", "guard", "-c", home, "sleep 60")
        actual = run("/usr/bin/tmux", "-L", "pane-beacon", "display-message", "-p", "#{socket_path}")
        if actual.strip() != str(socket):
            raise RuntimeError("tmux isolation failed")
        assert wire() == ["PANEBEACON1", "panel\tAGY\t0", "panel\tCodex\t0"]
        first = run(hub, "--detached", project.name)
        assert re.fullmatch(r"session=PB-[0-9a-f]{16}\n", first)
        assert first == run(hub, "--detached", project.name)
        name = first.strip().split("=")[1]
        time.sleep(0.4)
        wins = direct("list-windows", "-t", "=" + name, "-F", "#{window_name}").splitlines()
        assert sorted(wins) == ["AGY", "Code", "Codex", "Home", "Processes"], wins
        assert direct("display-message", "-t", name, "-p", "#{window_name}").strip() == "Home"
        keys = direct("list-keys", "-T", "root", "C-q")
        assert all(x in keys for x in ("Home", "AGY", "Codex", "detach-client", "send-keys"))
        assert wire() == ["PANEBEACON1", "panel\tAGY\t1", "panel\tCodex\t1"]
        print("PASS isolated socket, five windows, reuse, installed bindings, panel only")
        # Drive a disposable terminal. Discard screen updates without logging them.
        master, slave = pty.openpty()
        fcntl.ioctl(slave, termios.TIOCSWINSZ, struct.pack("HHHH", 30, 100, 0, 0))
        client = subprocess.Popen([hub, project.name], env=env, cwd=home,
                                  stdin=slave, stdout=slave, stderr=slave)
        os.close(slave)

        def until(check, message):
            stop = time.monotonic() + 4
            while time.monotonic() < stop:
                if check():
                    return
                if select.select([master], [], [], 0.08)[0]:
                    try:
                        os.read(master, 8192)
                    except OSError:
                        time.sleep(0.05)
            raise AssertionError(message)

        def active(label):
            return direct("display-message", "-t", name, "-p",
                          "#{session_attached}:#{window_name}").strip() == "1:" + label

        try:
            until(lambda: active("Home"), "attach")
            time.sleep(0.2)
            os.write(master, b"\r")
            until(lambda: active("AGY"), "Home to AGY")
            os.write(master, b"\x11")
            until(lambda: active("Home"), "AGY to Home")
            os.write(master, b"\x11")
            until(lambda: client.poll() is not None, "detach")
            assert client.returncode == 0
            print("PASS PTY attach, Enter, Ctrl+Q home, Ctrl+Q detach")
        finally:
            os.close(master)
            if client.poll() is None:
                client.terminate()
                client.wait(timeout=3)
        templates = {tool: json.loads((ROOT / f"templates/{tool}.hooks.json.example").read_text())
                     for tool in ("AGY", "Codex")}
        assert templates["AGY"]["pane-beacon"]["enabled"] is False

        def emit(tool, event, where=project, **fields):
            if tool == "AGY":
                handler = templates[tool]["pane-beacon"][event][0]
                fields.update(conversationId="sample", hookEventName=event)
            else:
                handler = templates[tool]["hooks"][event][0]["hooks"][0]
                fields.update(session_id="sample", hook_event_name=event)
            cmd = '/usr/bin/python3 -I -B "$HOME/.local/lib/pane-beacon/status.py" ' + tool
            if handler != {"command": cmd, "type": "command", "timeout": 2}:
                raise ValueError("Unexpected hook")
            fields.update(cwd=str(where))
            assert json.loads(run("/bin/sh", "-c", cmd, data=json.dumps(fields))) == {}

        emit("AGY", "PreInvocation", home)
        emit("AGY", "PreInvocation", rootConversationId="different")
        assert not list(state.iterdir())
        cases = [("AGY", "PreInvocation", {}, "working"),
                 ("AGY", "Stop", dict(terminationReason="ERROR"), "error"),
                 ("AGY", "Stop", dict(fullyIdle=True, terminationReason="NO_TOOL_CALL"), "reply"),
                 ("Codex", "UserPromptSubmit", {}, "working"),
                 ("Codex", "PermissionRequest", {}, "pending"),
                 ("Codex", "Interrupt", {}, "interrupted"),
                 ("Codex", "Stop", {}, "ended"),
                 ("Codex", "Stop", dict(last_assistant_message="synthetic"), "reply")]
        for tool, event, fields, expected in cases:
            emit(tool, event, **fields)
            pattern = "event\t" + tool + r"\t[0-9a-f]{8}\t" + expected + r"\t\d{10}"
            assert any(re.fullmatch(pattern, line) for line in wire())
        for path in state.iterdir():
            assert set(json.loads(path.read_text())) == {"boot", "state", "ts"}
        print("PASS templates, scope checks, eight transitions, state minimization")
    finally:
        if socket.is_socket():
            subprocess.run(["/usr/bin/tmux", "-S", socket, "kill-server"], env=env,
                           cwd=home, timeout=4, capture_output=True)
    original = hub.read_bytes()
    hub.write_bytes(original + b"\n")
    install("rollback", False)
    assert status.is_file()
    hub.write_bytes(original)
    install("rollback")
    install("rollback")
    assert not hub.exists() and not status.exists() and project.is_dir() and state.is_dir()
    print("PASS modified file protection and rollback twice")


if __name__ == "__main__":
    if not __debug__ or os.geteuid() == 0:
        raise SystemExit("Use a normal user and enable assertions.")
    with tempfile.TemporaryDirectory(dir="/tmp", prefix="pane-beacon-test-") as folder:
        exercise(Path(folder))
