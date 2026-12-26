import datetime as dt
import fcntl
import hashlib
import io
import json
import os
from pathlib import Path
import runpy
import sqlite3
import stat
import sys
from contextlib import redirect_stdout, nullcontext

LIMIT = 10**15 - 1
TOOLS = ('agy', 'codex')
FIELDS = ('input', 'output', 'cache_read', 'cache_write')


def regular(p):
    try:
        s = p.lstat()
    except FileNotFoundError:
        return None
    if not stat.S_ISREG(s.st_mode) or s.st_uid != os.getuid():
        raise ValueError()
    return s


def codex_total(home):
    # Native counter is independent of the AgentCapsule ledger. No text columns.
    path = home / '.codex/state_5.sqlite'
    if path.resolve() != path or not regular(path):
        return '-'
    wal = regular(Path(str(path) + '-wal'))
    shm = regular(Path(str(path) + '-shm'))
    if wal and wal.st_size and not shm:
        raise ValueError()
    opts = '?mode=ro' if wal and shm else '?mode=ro&immutable=1'
    if regular(Path(str(path) + '-journal')):
        raise ValueError()
    conn = sqlite3.connect(path.as_uri() + opts, uri=True, timeout=0.08)
    try:
        conn.execute('pragma query_only=on')
        conn.execute('pragma trusted_schema=off')
        def authorize(action, a, b, db, trigger):
            if trigger is None and (action == sqlite3.SQLITE_SELECT or
                action == sqlite3.SQLITE_READ and (db, a, b) == ('main', 'threads', 'tokens_used') or
                action == sqlite3.SQLITE_FUNCTION and b in ('sum', 'typeof')):
                return sqlite3.SQLITE_OK
            return sqlite3.SQLITE_DENY
        conn.set_authorizer(authorize)
        n, = conn.execute("SELECT SUM(tokens_used) FROM main.threads "
                          "WHERE typeof(tokens_used)='integer' AND tokens_used>=0").fetchone()
        if n is None:
            return '-'
        if type(n) is not int or not 0 <= n <= LIMIT:
            raise ValueError()
        return str(n)
    finally:
        conn.close()


def add(row, item, event):
    base = TOOLS.index(item['tool']) * 4
    for offset, field in enumerate(FIELDS, base):
        n = item['delta_' + field if event else field + '_tokens']
        if type(n) is not int or not 0 <= n <= LIMIT:
            raise ValueError()
        row[offset] = (row[offset] or 0) + n
        if row[offset] > LIMIT:
            raise ValueError()


def ledger(directory, today, previous=''):
    if directory.resolve() != directory:
        raise ValueError()
    sessions, events, lock = (directory / x for x in
                               ('token-sessions.json', 'token-events.jsonl', 'tokens.lock'))
    with (lock.open('rb') if regular(lock) else nullcontext()) as guard:
        if guard:
            fcntl.flock(guard, fcntl.LOCK_SH | fcntl.LOCK_NB)
        def stamp():
            return tuple((s.st_ino, s.st_mtime_ns, s.st_size) if (s := regular(f)) else ()
                         for f in (sessions, events))
        key = stamp()
        tag = hashlib.sha256(str((today, key)).encode()).hexdigest()[:20]
        if previous == tag:
            return 'same:' + tag
        rows = [[None] * 8 for _ in range(8)]  # 0..6 = WSL dates; 7 = session totals
        if key[0]:
            if key[0][2] > 16 * 1024**2:
                raise ValueError()
            obj = json.loads(sessions.read_bytes())
            for item in obj.values():
                add(rows[7], item, False)
        if key[1]:
            with events.open('rb') as stream:
                # Events are monotone counter deltas, not session totals.
                for line in stream:
                    if not line.strip():
                        continue
                    item = json.loads(line)
                    day = dt.date.fromisoformat(item['date'])
                    index = (today - day).days
                    if 0 <= index < 7:
                        add(rows[index], item, True)
        if key != stamp():
            raise ValueError()
        return tag + ':' + ','.join('-' if v is None else str(v) for row in rows for v in row)


def snapshot(home, previous):
    buf = io.StringIO()
    try:
        with redirect_stdout(buf):
            runpy.run_path(str(home / '.local/lib/agent-capsule/status.py'))['snapshot']()
        print(buf.getvalue(), end='')
    except Exception:
        print('AGENTCAPSULE1\nunavailable')
    today = dt.datetime.now().astimezone().date()
    try:
        native = codex_total(home)
    except Exception:
        native = '!'
    try:
        folder = os.getenv('AGENT_CAPSULE_STATE_DIR', '').strip()
        base = Path(os.getenv('XDG_STATE_HOME', '').strip() or home / '.local/state')
        directory = Path(folder) if folder else base / 'agent-capsule'
        directory.relative_to(home)
        hub = ledger(directory, today, previous)
    except Exception:
        hub = '!'
    print('usage', today.isoformat(), native, hub, sep='\t')


if __name__ == '__main__':
    snapshot(Path.home(), sys.argv[1] if len(sys.argv) == 2 else '')
