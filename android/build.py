#!/usr/bin/env python3
"""Build, sign, verify, and optionally ADB-test the AgentCapsule Android APK.

Zero Gradle or Android Studio dependency: uses official Android SDK build-tools
33.0.3 + platform android-33 + system OpenJDK 11 (aapt2, javac, d8, zipalign,
apksigner).

Subcommands:
  build     Download/verify SDK if missing, render legacy launcher PNGs, compile,
            package, zipalign, sign (v1+v2+v3), and verify AgentCapsule.apk.
  adb-test  Detect WSL or Windows adb, reverse tcp:8765, install APK, optionally
            pass local mobile.key pair URL, check logcat, and capture screenshot.
"""
from __future__ import annotations

import argparse
import hashlib
import math
import os
import pathlib
import secrets
import shutil
import stat
import struct
import subprocess
import sys
import tempfile
import time
import urllib.request
import zipfile
import zlib

BUILD_TOOLS_VER = "33.0.3"
PLATFORM_VER = "android-33"
BUILD_TOOLS_URL = "https://dl.google.com/android/repository/build-tools_r33.0.3-linux.zip"
BUILD_TOOLS_SHA1 = "83d08ea1cdad9733cae08e33c84758835987a508"
PLATFORM_URL = "https://dl.google.com/android/repository/platform-33-ext3_r03.zip"
PLATFORM_SHA1 = "394bc86d8d3452aa4d419b67743025a6fb2cd9d0"

ANDROID_DIR = pathlib.Path(__file__).resolve().parent
APP_MAIN = ANDROID_DIR / "app" / "src" / "main"
BUILD_DIR = ANDROID_DIR / "build"
GEN_RES = BUILD_DIR / "gen_res"
GEN_JAVA = BUILD_DIR / "gen_java"
OBJ_DIR = BUILD_DIR / "obj"
DEX_DIR = BUILD_DIR / "dex"
APK_OUT = BUILD_DIR / "AgentCapsule.apk"
DEFAULT_SDK_DIR = pathlib.Path.home() / ".local" / "share" / "agent-capsule" / "android-sdk"
KEYSTORE_DIR = pathlib.Path.home() / ".local" / "state" / "agent-capsule"
KEYSTORE_PATH = KEYSTORE_DIR / "android-release.jks"
KEYPASS_PATH = KEYSTORE_DIR / "android-release.pass"
KEY_ALIAS = "agentcapsule"
PKG_NAME = "com.agentcapsule.mobile"
MAIN_ACTIVITY = ".MainActivity"

ICON_DENSITIES = {
    "mdpi": 48,
    "hdpi": 72,
    "xhdpi": 96,
    "xxhdpi": 144,
    "xxxhdpi": 192,
}


def sha1_file(path: pathlib.Path) -> str:
    h = hashlib.sha1()
    with open(path, "rb") as fh:
        for chunk in iter(lambda: fh.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def sha256_file(path: pathlib.Path) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as fh:
        for chunk in iter(lambda: fh.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def download_and_extract(url: str, expected_sha1: str, dest_dir: pathlib.Path, label: str) -> None:
    BUILD_DIR.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=str(BUILD_DIR), suffix=".zip", delete=False) as tf:
        tmp_zip = pathlib.Path(tf.name)
    try:
        print(f"[sdk] Downloading {label} from {url} ...")
        req = urllib.request.Request(url, headers={"User-Agent": "AgentCapsule-Builder/1.0"})
        with urllib.request.urlopen(req, timeout=60) as resp, open(tmp_zip, "wb") as out:
            shutil.copyfileobj(resp, out, length=1 << 20)
        got = sha1_file(tmp_zip)
        if got != expected_sha1:
            raise RuntimeError(f"SHA-1 mismatch for {label}: expected {expected_sha1}, got {got}")
        print(f"[sdk] SHA-1 verified ({got[:12]}...), extracting ...")
        if dest_dir.exists():
            shutil.rmtree(dest_dir)
        dest_dir.parent.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(dir=str(dest_dir.parent)) as tmp_ex:
            ex_root = pathlib.Path(tmp_ex)
            with zipfile.ZipFile(tmp_zip) as zf:
                for info in zf.infolist():
                    target = (ex_root / info.filename).resolve()
                    if ex_root.resolve() not in target.parents and target != ex_root.resolve():
                        raise RuntimeError(f"Unsafe zip path: {info.filename}")
                    zf.extract(info, ex_root)
                    mode = info.external_attr >> 16
                    if mode & stat.S_IXUSR:
                        os.chmod(target, mode & 0o777)
            entries = [p for p in ex_root.iterdir() if p.is_dir()]
            if len(entries) != 1:
                raise RuntimeError(f"Unexpected archive layout for {label}: {entries}")
            shutil.move(str(entries[0]), str(dest_dir))
    finally:
        tmp_zip.unlink(missing_ok=True)


def locate_or_install_sdk() -> tuple[pathlib.Path, pathlib.Path]:
    candidates = []
    for env_key in ("ANDROID_SDK_ROOT", "ANDROID_HOME"):
        val = os.environ.get(env_key, "").strip()
        if val:
            candidates.append(pathlib.Path(val))
    candidates.append(DEFAULT_SDK_DIR)

    for root in candidates:
        bt = root / "build-tools" / BUILD_TOOLS_VER
        aj = root / "platforms" / PLATFORM_VER / "android.jar"
        if (bt / "aapt2").is_file() and (bt / "d8").is_file() and aj.is_file():
            return bt, aj

    bt = DEFAULT_SDK_DIR / "build-tools" / BUILD_TOOLS_VER
    pf = DEFAULT_SDK_DIR / "platforms" / PLATFORM_VER
    if not ((bt / "aapt2").is_file() and (bt / "d8").is_file() and (bt / "apksigner").is_file()):
        download_and_extract(BUILD_TOOLS_URL, BUILD_TOOLS_SHA1, bt, f"build-tools {BUILD_TOOLS_VER}")
        for tool in ("aapt2", "aapt", "d8", "zipalign", "apksigner", "dx"):
            tp = bt / tool
            if tp.is_file():
                os.chmod(tp, tp.stat().st_mode | 0o755)
    aj = pf / "android.jar"
    if not aj.is_file():
        download_and_extract(PLATFORM_URL, PLATFORM_SHA1, pf, f"platform {PLATFORM_VER}")
    return bt, aj


# --- Pure-stdlib SDF PNG generator for legacy API 24-25 launcher icons ---

def _clamp(v: float, lo: float = 0.0, hi: float = 1.0) -> float:
    return lo if v < lo else (hi if v > hi else v)


def _blend(dst: tuple[float, float, float, float], rgb: tuple[int, int, int], alpha: float) -> tuple[float, float, float, float]:
    a = _clamp(alpha)
    if a <= 0.0:
        return dst
    sr, sg, sb = rgb[0] / 255.0, rgb[1] / 255.0, rgb[2] / 255.0
    dr, dg, db, da = dst
    oa = a + da * (1.0 - a)
    if oa <= 1e-6:
        return (0.0, 0.0, 0.0, 0.0)
    or_ = (sr * a + dr * da * (1.0 - a)) / oa
    og = (sg * a + dg * da * (1.0 - a)) / oa
    ob = (sb * a + db * da * (1.0 - a)) / oa
    return (or_, og, ob, oa)


def _sd_round_box(px: float, py: float, cx: float, cy: float, hx: float, hy: float, r: float) -> float:
    qx = abs(px - cx) - (hx - r)
    qy = abs(py - cy) - (hy - r)
    return math.hypot(max(qx, 0.0), max(qy, 0.0)) + min(max(qx, qy), 0.0) - r


def _sd_segment(px: float, py: float, ax: float, ay: float, bx: float, by: float) -> float:
    vx, vy = bx - ax, by - ay
    wx, wy = px - ax, py - ay
    vv = vx * vx + vy * vy
    t = _clamp((wx * vx + wy * vy) / vv) if vv > 1e-9 else 0.0
    return math.hypot(wx - vx * t, wy - vy * t)


def _point_in_star(px: float, py: float, cx: float, cy: float, outer_r: float, inner_r: float) -> bool:
    # Exact 8-vertex concave four-point star (0, -outer), (+inner, -inner), ...
    pts = [
        (cx, cy - outer_r),
        (cx + inner_r, cy - inner_r),
        (cx + outer_r, cy),
        (cx + inner_r, cy + inner_r),
        (cx, cy + outer_r),
        (cx - inner_r, cy + inner_r),
        (cx - outer_r, cy),
        (cx - inner_r, cy - inner_r),
    ]
    inside = False
    n = len(pts)
    j = n - 1
    for i in range(n):
        xi, yi = pts[i]
        xj, yj = pts[j]
        if (yi > py) != (yj > py):
            x_int = (xj - xi) * (py - yi) / (yj - yi) + xi
            if px < x_int:
                inside = not inside
        j = i
    return inside


def _write_png(path: pathlib.Path, size: int, rgba_bytes: bytes) -> None:
    raw = bytearray()
    stride = size * 4
    for y in range(size):
        raw.append(0)
        raw.extend(rgba_bytes[y * stride : (y + 1) * stride])

    def chunk(tag: bytes, data: bytes) -> bytes:
        crc = zlib.crc32(tag + data) & 0xFFFFFFFF
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", crc)

    ihdr = struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)
    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", zlib.compress(bytes(raw), 9)) + chunk(b"IEND", b"")
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(png)


def _render_icon(size: int, round_mask: bool) -> bytes:
    buf = bytearray(size * size * 4)
    ss = 2  # 2x2 supersampling gives crisp anti-aliased edges quickly
    inv_ss = 1.0 / (ss * ss)
    aa = 1.2 / size

    for y in range(size):
        for x in range(size):
            r_acc = g_acc = b_acc = a_acc = 0.0
            for sy in range(ss):
                for sx in range(ss):
                    u = (x + (sx + 0.5) / ss) / size
                    v = (y + (sy + 0.5) / ss) / size
                    px = (u - 0.5) * 100.0 + 50.0
                    py = (v - 0.5) * 100.0 + 50.0

                    if round_mask:
                        d_mask = math.hypot(px - 50.0, py - 50.0) - 46.5
                    else:
                        d_mask = _sd_round_box(px, py, 50.0, 50.0, 45.5, 45.5, 19.0)
                    mask_a = _clamp(0.5 - d_mask / (aa * 100.0))
                    if mask_a <= 0.0:
                        continue

                    col = (0.0, 0.0, 0.0, 0.0)
                    col = _blend(col, (11, 13, 18), 1.0)
                    if px + py < 78.0:
                        col = _blend(col, (124, 92, 252), 0.14 * (1.0 - (px + py) / 78.0))
                    if (100.0 - px) + (100.0 - py) < 78.0:
                        col = _blend(col, (14, 165, 233), 0.13 * (1.0 - ((100.0 - px) + (100.0 - py)) / 78.0))

                    # Outer subtle border on squircle/round badge
                    border_d = abs(d_mask + 0.8) - 1.1
                    col = _blend(col, (108, 118, 144), _clamp(0.5 - border_d / 1.2) * 0.55)

                    # Capsule shell (centered, wide pill)
                    d_cap = _sd_round_box(px, py, 50.0, 50.0, 35.0, 23.0, 23.0)
                    col = _blend(col, (19, 22, 30), _clamp(0.5 - d_cap / 1.2))
                    cap_ring = abs(d_cap + 1.0) - 1.15
                    col = _blend(col, (118, 130, 160), _clamp(0.5 - cap_ring / 1.2))

                    # Inner dark lens well
                    d_in = _sd_round_box(px, py, 50.0, 50.0, 30.8, 18.8, 18.8)
                    col = _blend(col, (13, 15, 22), _clamp(0.5 - d_in / 1.2))

                    # Left AGY four-point star
                    if _point_in_star(px, py, 36.2, 50.0, 11.4, 3.6):
                        col = _blend(col, (196, 168, 255), 1.0)

                    # Right Codex chevron '>' and underscore '_'
                    d_gt1 = _sd_segment(px, py, 54.5, 42.5, 63.0, 49.5) - 2.0
                    d_gt2 = _sd_segment(px, py, 63.0, 49.5, 54.5, 56.5) - 2.0
                    d_bar = _sd_segment(px, py, 62.0, 59.5, 72.0, 59.5) - 2.0
                    d_cdx = min(d_gt1, d_gt2, d_bar)
                    col = _blend(col, (124, 218, 255), _clamp(0.5 - d_cdx / 1.2))

                    # Bottom-right emerald status indicator
                    d_halo = math.hypot(px - 76.0, py - 71.0) - 8.6
                    col = _blend(col, (11, 13, 18), _clamp(0.5 - d_halo / 1.2))
                    d_dot = math.hypot(px - 76.0, py - 71.0) - 5.8
                    col = _blend(col, (62, 224, 162), _clamp(0.5 - d_dot / 1.2))

                    r_acc += col[0] * mask_a
                    g_acc += col[1] * mask_a
                    b_acc += col[2] * mask_a
                    a_acc += mask_a

            idx = (y * size + x) * 4
            if a_acc > 1e-6:
                buf[idx] = int(_clamp(r_acc / a_acc) * 255.0 + 0.5)
                buf[idx + 1] = int(_clamp(g_acc / a_acc) * 255.0 + 0.5)
                buf[idx + 2] = int(_clamp(b_acc / a_acc) * 255.0 + 0.5)
                buf[idx + 3] = int(_clamp(a_acc * inv_ss) * 255.0 + 0.5)
    return bytes(buf)


def generate_legacy_icons() -> None:
    if GEN_RES.exists():
        shutil.rmtree(GEN_RES)
    for density, px in ICON_DENSITIES.items():
        d = GEN_RES / f"mipmap-{density}"
        _write_png(d / "ic_launcher.png", px, _render_icon(px, round_mask=False))
        _write_png(d / "ic_launcher_round.png", px, _render_icon(px, round_mask=True))


def ensure_keystore() -> tuple[pathlib.Path, str]:
    env_pass = os.environ.get("AGENT_CAPSULE_KEYSTORE_PASS", "").strip()
    KEYSTORE_DIR.mkdir(mode=0o700, parents=True, exist_ok=True)
    if env_pass:
        pw = env_pass
    elif KEYPASS_PATH.is_file():
        pw = KEYPASS_PATH.read_text(encoding="utf-8").strip()
    else:
        pw = secrets.token_urlsafe(24)
        KEYPASS_PATH.write_text(pw + "\n", encoding="utf-8")
        os.chmod(KEYPASS_PATH, 0o600)

    if not KEYSTORE_PATH.is_file():
        print(f"[sign] Generating local signing keystore at {KEYSTORE_PATH}")
        subprocess.run(
            [
                "keytool",
                "-genkeypair",
                "-v",
                "-keystore",
                str(KEYSTORE_PATH),
                "-storetype",
                "JKS",
                "-storepass",
                pw,
                "-keypass",
                pw,
                "-alias",
                KEY_ALIAS,
                "-keyalg",
                "RSA",
                "-keysize",
                "2048",
                "-validity",
                "10000",
                "-dname",
                "CN=AgentCapsule, O=AgentCapsule, C=CN",
            ],
            check=True,
            capture_output=True,
            text=True,
        )
        os.chmod(KEYSTORE_PATH, 0o600)
    return KEYSTORE_PATH, pw


def run_cmd(cmd: list[str], label: str) -> subprocess.CompletedProcess[str]:
    print(f"[build] {label}")
    r = subprocess.run(cmd, capture_output=True, text=True)
    if r.returncode != 0:
        sys.stderr.write(f"FAILED: {label}\nCMD: {' '.join(cmd)}\nSTDOUT:\n{r.stdout}\nSTDERR:\n{r.stderr}\n")
        raise RuntimeError(f"{label} failed with exit {r.returncode}")
    return r


def cmd_build() -> int:
    bt, android_jar = locate_or_install_sdk()
    aapt2 = str(bt / "aapt2")
    d8 = str(bt / "d8")
    zipalign = str(bt / "zipalign")
    apksigner = str(bt / "apksigner")

    for d in (GEN_RES, GEN_JAVA, OBJ_DIR, DEX_DIR):
        if d.exists():
            shutil.rmtree(d)
        d.mkdir(parents=True, exist_ok=True)
    BUILD_DIR.mkdir(parents=True, exist_ok=True)

    print("[icon] Rendering legacy PNG launcher icons (mdpi..xxxhdpi) ...")
    generate_legacy_icons()

    compiled_zip = BUILD_DIR / "res.zip"
    gen_zip = BUILD_DIR / "gen_res.zip"
    base_ap = BUILD_DIR / "base.ap_"
    unsigned_apk = BUILD_DIR / "unsigned.apk"
    aligned_apk = BUILD_DIR / "aligned.apk"

    run_cmd([aapt2, "compile", "--dir", str(APP_MAIN / "res"), "-o", str(compiled_zip)], "aapt2 compile (res)")
    run_cmd([aapt2, "compile", "--dir", str(GEN_RES), "-o", str(gen_zip)], "aapt2 compile (legacy icons)")
    run_cmd(
        [
            aapt2,
            "link",
            "-o",
            str(base_ap),
            "-I",
            str(android_jar),
            "--manifest",
            str(APP_MAIN / "AndroidManifest.xml"),
            "--java",
            str(GEN_JAVA),
            "--min-sdk-version",
            "24",
            "--target-sdk-version",
            "33",
            "--version-code",
            "1",
            "--version-name",
            "1.0.0",
            "--auto-add-overlay",
            str(compiled_zip),
            str(gen_zip),
        ],
        "aapt2 link",
    )

    java_files = sorted(
        str(p)
        for root_dir in (APP_MAIN / "java", GEN_JAVA)
        for p in root_dir.rglob("*.java")
    )
    run_cmd(
        [
            "javac",
            "-source",
            "8",
            "-target",
            "8",
            "-encoding",
            "UTF-8",
            "-bootclasspath",
            str(android_jar),
            "-d",
            str(OBJ_DIR),
            *java_files,
        ],
        "javac",
    )

    class_files = sorted(str(p) for p in OBJ_DIR.rglob("*.class"))
    run_cmd([d8, "--min-api", "24", "--lib", str(android_jar), "--output", str(DEX_DIR), *class_files], "d8 dex")

    with zipfile.ZipFile(base_ap, "r") as zin, zipfile.ZipFile(unsigned_apk, "w") as zout:
        for info in zin.infolist():
            data = zin.read(info.filename)
            zi = zipfile.ZipInfo(info.filename, date_time=info.date_time)
            zi.compress_type = info.compress_type
            zi.external_attr = info.external_attr
            zout.writestr(zi, data)
        dex_bytes = (DEX_DIR / "classes.dex").read_bytes()
        dex_info = zipfile.ZipInfo("classes.dex", date_time=(2027, 1, 1, 0, 0, 0))
        dex_info.compress_type = zipfile.ZIP_STORED
        zout.writestr(dex_info, dex_bytes)

    run_cmd([zipalign, "-f", "-p", "4", str(unsigned_apk), str(aligned_apk)], "zipalign")

    ks_path, ks_pass = ensure_keystore()
    env = dict(os.environ)
    env["AC_KS_PASS"] = ks_pass
    print("[build] apksigner sign (v1+v2+v3)")
    r_sign = subprocess.run(
        [
            apksigner,
            "sign",
            "--ks",
            str(ks_path),
            "--ks-key-alias",
            KEY_ALIAS,
            "--ks-pass",
            "env:AC_KS_PASS",
            "--key-pass",
            "env:AC_KS_PASS",
            "--v1-signing-enabled",
            "true",
            "--v2-signing-enabled",
            "true",
            "--v3-signing-enabled",
            "true",
            "--out",
            str(APK_OUT),
            str(aligned_apk),
        ],
        capture_output=True,
        text=True,
        env=env,
    )
    if r_sign.returncode != 0:
        sys.stderr.write(r_sign.stdout + r_sign.stderr)
        raise RuntimeError(f"apksigner sign failed ({r_sign.returncode})")

    rv = run_cmd([apksigner, "verify", "--verbose", "--print-certs", str(APK_OUT)], "apksigner verify")
    rb = run_cmd([aapt2, "dump", "badging", str(APK_OUT)], "aapt2 dump badging")

    size = APK_OUT.stat().st_size
    digest = sha256_file(APK_OUT)
    print("\n=== APK BUILD SUCCESS ===")
    print(f"Path   : {APK_OUT}")
    print(f"Size   : {size:,} bytes ({size / 1024:.1f} KiB)")
    print(f"SHA-256: {digest}")
    print("--- Verify ---")
    for line in rv.stdout.splitlines():
        if any(k in line for k in ("Verifies", "Verified using", "Signer #1 certificate DN", "SHA-256 digest")):
            print(" ", line)
    print("--- Badging ---")
    for line in rb.stdout.splitlines():
        if line.startswith(("package:", "sdkVersion:", "targetSdkVersion:", "uses-permission:", "application-label:")):
            print(" ", line)
    return 0


def _find_adb() -> tuple[str, bool]:
    w_wsl = shutil.which("adb")
    if w_wsl:
        return w_wsl, False
    # Probe common Windows SDK platform-tools path under /mnt/c/Users/*/AppData/Local/Android/Sdk/platform-tools/adb.exe
    users_dir = pathlib.Path("/mnt/c/Users")
    if users_dir.is_dir():
        for udir in sorted(users_dir.iterdir()):
            cand = udir / "AppData" / "Local" / "Android" / "Sdk" / "platform-tools" / "adb.exe"
            if cand.is_file():
                rel = cand.relative_to("/mnt/c")
                win_path = "C:\\" + str(rel).replace("/", "\\")
                return win_path, True
    return "", False


def _run_adb(adb_path: str, is_win: bool, args: list[str], timeout: int = 20) -> tuple[int, str, str]:
    if not is_win:
        r = subprocess.run([adb_path, *args], capture_output=True, text=True, timeout=timeout)
        return r.returncode, r.stdout, r.stderr

    # Use PowerShell Start-Process with file redirection so forked adb daemon never hangs pipes
    quoted = ",".join('"' + a.replace('"', '`"') + '"' for a in args)
    ps = (
        "$o = [IO.Path]::GetTempFileName(); $e = [IO.Path]::GetTempFileName(); "
        f"$p = Start-Process -FilePath \"{adb_path}\" -ArgumentList @({quoted}) "
        "-NoNewWindow -PassThru -RedirectStandardOutput $o -RedirectStandardError $e; "
        f"$ok = $p.WaitForExit({timeout * 1000}); "
        "if (-not $ok) { try { $p.Kill() } catch {}; Write-Output \"TIMEOUT=1\"; exit 124 }; "
        "$code = $p.ExitCode; "
        "Write-Output \"EXIT=$code\"; "
        "Write-Output \"<<<OUT>>>\"; if (Test-Path $o) { Get-Content $o -Raw }; "
        "Write-Output \"<<<ERR>>>\"; if (Test-Path $e) { Get-Content $e -Raw }; "
        "Remove-Item $o,$e -Force -ErrorAction SilentlyContinue"
    )
    r = subprocess.run(
        ["/mnt/c/Windows/System32/WindowsPowerShell/v1.0/powershell.exe", "-NoProfile", "-Command", ps],
        stdin=subprocess.DEVNULL,
        capture_output=True,
        text=True,
        timeout=timeout + 10,
    )
    if "TIMEOUT=1" in r.stdout:
        return 124, "", "adb timed out"
    out_txt = ""
    err_txt = ""
    exit_code = r.returncode
    if "EXIT=" in r.stdout:
        first_line = r.stdout.splitlines()[0]
        val = first_line.split("=", 1)[1].strip()
        exit_code = int(val) if val.lstrip("-").isdigit() else 0
    if "<<<OUT>>>" in r.stdout and "<<<ERR>>>" in r.stdout:
        _, rest = r.stdout.split("<<<OUT>>>", 1)
        out_txt, err_txt = rest.split("<<<ERR>>>", 1)
    else:
        out_txt, err_txt = r.stdout, r.stderr
    return exit_code, out_txt.strip(), err_txt.strip()


def _to_win_path(p: pathlib.Path) -> str:
    resolved = str(p.resolve())
    if resolved.startswith("/mnt/") and len(resolved) > 7 and resolved[6] == "/":
        drive = resolved[5].upper()
        rest = resolved[7:].replace("/", "\\")
        return f"{drive}:\\{rest}"
    # Fallback via wslpath
    r = subprocess.run(["wslpath", "-w", resolved], capture_output=True, text=True, check=True)
    return r.stdout.strip()


def cmd_adb_test(args: argparse.Namespace) -> int:
    apk = pathlib.Path(args.apk).resolve()
    if not apk.is_file():
        print(f"APK not found: {apk}", file=sys.stderr)
        return 1
    adb_path, is_win = _find_adb()
    if not adb_path:
        print("ADB not found in PATH or Windows Android SDK platform-tools.", file=sys.stderr)
        return 2
    print(f"[adb] Using {'Windows' if is_win else 'WSL'} adb: {adb_path}")
    rc, out, err = _run_adb(adb_path, is_win, ["devices", "-l"])
    print(f"[adb] devices (rc={rc}):\n{out}")
    if err:
        print(f"[adb] stderr: {err}")

    devices = [ln for ln in out.splitlines() if "\tdevice" in ln or " device " in ln]
    if not devices:
        print("[adb] No connected device detected.")
        print("[adb] Connect your Android phone with USB debugging enabled (or wireless adb connect IP:PORT), then re-run:")
        print(f"      python3 {pathlib.Path(__file__).name} adb-test --apk {apk}")
        return 3

    _run_adb(adb_path, is_win, ["reverse", "tcp:8765", "tcp:8765"])
    install_target = _to_win_path(apk) if is_win else str(apk)
    rc_i, out_i, err_i = _run_adb(adb_path, is_win, ["install", "-r", install_target], timeout=60)
    print(f"[adb] install (rc={rc_i}): {out_i} {err_i}".strip())
    if rc_i != 0 or "Success" not in out_i:
        return 4

    tok = ""
    if args.token:
        tp = pathlib.Path(args.token)
        if tp.is_file():
            tok = tp.read_text(encoding="utf-8").strip()
    else:
        cand = pathlib.Path.home() / ".local" / "state" / "agent-capsule" / "mobile.key"
        if cand.is_file():
            tok = cand.read_text(encoding="utf-8").strip()

    am_args = ["shell", "am", "start", "-n", f"{PKG_NAME}/{MAIN_ACTIVITY}"]
    if args.lan_url and tok:
        am_args += ["--es", "pair_url", f"{args.lan_url.rstrip('/')}/pair?token={tok}"]
    elif tok:
        am_args += ["--es", "pair_url", f"http://127.0.0.1:8765/pair?token={tok}"]
    rc_s, out_s, err_s = _run_adb(adb_path, is_win, am_args)
    print(f"[adb] launch (rc={rc_s}): {out_s} {err_s}".strip())
    time.sleep(3.0)

    rc_l, out_l, _ = _run_adb(adb_path, is_win, ["logcat", "-d", "-s", "AndroidRuntime:E"])
    crashes = [ln for ln in out_l.splitlines() if PKG_NAME in ln]
    print(f"[adb] crash lines for {PKG_NAME}: {len(crashes)}")
    for ln in crashes[:15]:
        print(" ", ln)
    if args.screenshot and not is_win:
        sp = pathlib.Path(args.screenshot)
        with open(sp, "wb") as fh:
            subprocess.run([adb_path, "exec-out", "screencap", "-p"], stdout=fh, timeout=15)
        print(f"[adb] screenshot saved: {sp}")
    return 0 if not crashes else 5


def main(argv: list[str] | None = None) -> int:
    p = argparse.ArgumentParser(description="Build and ADB-test AgentCapsule Android APK")
    sub = p.add_subparsers(dest="action")
    sub.add_parser("build")
    at = sub.add_parser("adb-test")
    at.add_argument("--apk", default=str(APK_OUT))
    at.add_argument("--token", default="")
    at.add_argument("--lan-url", default="")
    at.add_argument("--screenshot", default="")
    args = p.parse_args(argv)
    if args.action == "adb-test":
        return cmd_adb_test(args)
    return cmd_build()


if __name__ == "__main__":
    raise SystemExit(main())
