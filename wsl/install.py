#!/usr/bin/env python3
"""Install exactly the reviewed user scripts. No shell, CLI, tmux or network calls."""
from pathlib import Path
import argparse
import hashlib
import json
import os
import stat
import sys
import tempfile

HASHES = {
    "bin/agent-capsule": "555b23b9805b2d2b89fc140b5405a9496ed9c85924ff43a37497115c403ace1a",
    "bin/agent-capsule-tokens": "f0f31fdbfdacf40bd76f7ce66c28db63d31f62149f606a03993b8ab0f834fa81",
    "bin/agent-capsule-mobile": "f94d75594d7cd6482b0b1f75ef194431e6daf64a49b2e160e881fd438277c0c4",
    "lib/agent-capsule/home.py": "3fc35664123fc6dcdd5533575603cf395a82627e980306bb1bc9ef1f36568949",
    "lib/agent-capsule/status.py": "b1b4a1ebb7be003e929356ff48395a84fa45d3c1a73e188cd7083b9b34104691",
    "lib/agent-capsule/bridge.py": "b251f4a842199d3e50f1f040de4b963d92a40ea8375e7b09611354f77aea7c71"
}
ROOT = Path(__file__).resolve().parent / "files"
HOME = Path(os.environ.get("HOME", ""))
BASE = HOME / ".local"
RECEIPT = BASE / "share/agent-capsule/installed.json"
STATE = BASE / "state/agent-capsule"
WORK = HOME / "work"

def require(ok, message):
    if not ok:
        raise ValueError(message)

def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def inspect_path(path, directory=False):
    current = HOME
    for part in path.relative_to(HOME).parts:
        current = current / part
        require(not current.is_symlink(), "拒绝符号链接 " + str(current))
        if not current.exists():
            return False
        if current != path or directory:
            require(current.is_dir(), "预期目录 " + str(current))
        else:
            require(current.is_file(), "预期普通文件 " + str(current))
    return True

def create(path, data, mode):
    # Link a complete file without ever replacing an existing name.
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as f:
        temp = Path(f.name)
        try:
            f.write(data)
            f.flush()
            os.fchmod(f.fileno(), mode)
            os.link(temp, path)
        finally:
            temp.unlink(missing_ok=True)

def main():
    p = argparse.ArgumentParser(description="AgentCapsule 用户级安装。省略操作时仅检查。")
    p.add_argument("action", choices=["check", "install", "rollback"], nargs="?", default="check")
    action = p.parse_args().action
    require(os.geteuid() != 0, "请使用普通 WSL 用户，不能使用 sudo。")
    require(HOME.is_absolute() and HOME.is_dir() and HOME == HOME.resolve() and HOME.stat().st_uid == os.geteuid(), "请使用真实的绝对 HOME 路径。")
    os.umask(0o077)
    tracked = {}
    if inspect_path(RECEIPT):
        tracked = json.loads(RECEIPT.read_text())
        require(isinstance(tracked, dict) and all(k in HASHES and v == HASHES[k]
                for k, v in tracked.items()), "安装记录异常，未执行。")
    if action == "rollback":
        if not tracked:
            print("无本包新增文件。")
            return
        for rel, expected in tracked.items():
            f = BASE / rel
            if inspect_path(f):
                require(digest(f) == expected, "已修改，取消回退 " + str(f))
        for rel in tracked:
            f = BASE / rel
            if inspect_path(f):
                require(digest(f) == tracked[rel], "文件已变化 " + str(f))
                f.unlink()
                print("已移除", f)
        RECEIPT.unlink()
        print("保留目录、用户文件及本地状态。")
        return

    todo = {}
    for folder in (WORK, STATE, RECEIPT.parent):
        inspect_path(folder, directory=True)
    if STATE.exists():
        info = STATE.stat()
        require(info.st_uid == os.geteuid() and stat.S_IMODE(info.st_mode) == 0o700,
                "状态目录应归当前用户且权限为 700，请先人工检查。")
    for rel, expected in HASHES.items():
        src, dst = ROOT / rel, BASE / rel
        require(src.is_file() and not src.is_symlink() and digest(src) == expected,
                "包内脚本校验失败 " + rel)
        if inspect_path(dst):
            require(digest(dst) == expected, "内容不同，停止且不覆盖 " + str(dst))
            require(not rel.startswith("bin/") or os.access(dst, os.X_OK),
                    "已存在且没有执行权限，请人工检查 " + str(dst))
            print("保留", dst)
        else:
            todo[rel] = src.read_bytes()
            print("待新增", dst)
    if action == "check":
        print("检查完成，未写入。")
        return
    if tracked and any(k not in tracked for k in todo):
        raise ValueError("上次安装后有未托管文件缺失，请先核实并回退上次安装。")
    for folder in (WORK, STATE):
        folder.mkdir(mode=0o700, parents=True, exist_ok=True)
    created = []
    try:
        for rel, data in todo.items():
            dst = BASE / rel
            dst.parent.mkdir(mode=0o700, parents=True, exist_ok=True)
            create(dst, data, 0o700 if rel.startswith("bin/") else 0o600)
            created.append(rel)
        if created and not tracked:
            RECEIPT.parent.mkdir(mode=0o700, parents=True, exist_ok=True)
            create(RECEIPT, json.dumps({k: HASHES[k] for k in created}).encode(), 0o600)
    except Exception:
        for rel in reversed(created):
            dst = BASE / rel
            if inspect_path(dst) and digest(dst) == HASHES[rel]:
                dst.unlink()
        raise
    print("安装完成，新增 %d 个脚本。未修改钩子配置或启动服务。" % len(created))

if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError) as exc:
        sys.exit("停止：" + str(exc))
