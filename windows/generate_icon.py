#!/usr/bin/env python3
"""Generate a multi-resolution Windows .ico for AgentCapsule (pure Python stdlib).

Sizes embedded:
  - 16, 24, 32, 48, 64: 32-bit BGRA BMP-DIB + 1bpp AND mask (max .NET 4.x / Explorer compat)
  - 256: PNG-compressed RGBA frame
"""
from __future__ import annotations

import math
import struct
import sys
import zlib
from pathlib import Path

SIZES = (16, 24, 32, 48, 64, 256)


def clamp01(v: float) -> float:
    if v <= 0.0:
        return 0.0
    if v >= 1.0:
        return 1.0
    return v


def smoothstep(edge0: float, edge1: float, x: float) -> float:
    t = clamp01((x - edge0) / (edge1 - edge0))
    return t * t * (3.0 - 2.0 * t)


def lerp(a: float, b: float, t: float) -> float:
    return a + (b - a) * t


def blend(dst: tuple[float, float, float, float],
          src_rgb: tuple[float, float, float],
          src_a: float) -> tuple[float, float, float, float]:
    sa = clamp01(src_a)
    if sa <= 0.0:
        return dst
    dr, dg, db, da = dst
    out_a = sa + da * (1.0 - sa)
    if out_a <= 1e-9:
        return (0.0, 0.0, 0.0, 0.0)
    inv_a = 1.0 - sa
    out_r = (src_rgb[0] * sa + dr * da * inv_a) / out_a
    out_g = (src_rgb[1] * sa + dg * da * inv_a) / out_a
    out_b = (src_rgb[2] * sa + db * da * inv_a) / out_a
    return (out_r, out_g, out_b, out_a)


def sd_round_box(px: float, py: float, bx: float, by: float, r: float) -> float:
    qx = abs(px) - bx + r
    qy = abs(py) - by + r
    outside = math.hypot(max(qx, 0.0), max(qy, 0.0))
    inside = min(max(qx, qy), 0.0)
    return outside + inside - r


def sd_segment(px: float, py: float, ax: float, ay: float, bx: float, by: float) -> float:
    pax = px - ax
    pay = py - ay
    bax = bx - ax
    bay = by - ay
    denom = bax * bax + bay * bay
    h = clamp01((pax * bax + pay * bay) / denom) if denom > 0.0 else 0.0
    dx = pax - bax * h
    dy = pay - bay * h
    return math.hypot(dx, dy)


def sample_icon(u: float, v: float, aa: float) -> tuple[float, float, float, float]:
    # Normalized coordinates: u, v in [0, 1]
    cx = u - 0.5
    cy = v - 0.5

    # Squircle body
    d_body = sd_round_box(cx, cy, 0.455, 0.455, 0.215)
    body_alpha = 1.0 - smoothstep(-aa * 0.5, aa * 0.5, d_body)
    px_col = (0.0, 0.0, 0.0, 0.0)

    if body_alpha > 0.0:
        # Midnight diagonal gradient (#262E45 top-left -> #151925 bottom-right)
        t_grad = clamp01(0.55 * v + 0.45 * u)
        br = lerp(0x27 / 255.0, 0x15 / 255.0, t_grad)
        bg = lerp(0x2F / 255.0, 0x19 / 255.0, t_grad)
        bb = lerp(0x47 / 255.0, 0x25 / 255.0, t_grad)

        # Subtle ambient tints behind left AGY spark and right Codex terminal
        d_left_glow = math.hypot(u - 0.30, v - 0.46)
        lg = math.exp(-d_left_glow * d_left_glow * 14.0) * 0.26
        br = lerp(br, 0x8F / 255.0, lg)
        bg = lerp(bg, 0x70 / 255.0, lg)
        bb = lerp(bb, 0xFF / 255.0, lg)

        d_right_glow = math.hypot(u - 0.65, v - 0.49)
        rg = math.exp(-d_right_glow * d_right_glow * 13.0) * 0.22
        br = lerp(br, 0x2E / 255.0, rg)
        bg = lerp(bg, 0x9F / 255.0, rg)
        bb = lerp(bb, 0xFF / 255.0, rg)

        px_col = (br, bg, bb, body_alpha)

        # Subtle inner top sheen
        sheen = (1.0 - smoothstep(0.0, 0.26, v - 0.05)) * 0.08 * body_alpha
        px_col = blend(px_col, (1.0, 1.0, 1.0), sheen)

        # Crisp border rim so icon reads cleanly on both light & dark taskbars
        rim_half = max(0.017, aa * 0.85)
        d_rim = abs(d_body + rim_half * 0.7) - rim_half * 0.7
        rim_a = (1.0 - smoothstep(-aa * 0.5, aa * 0.5, d_rim)) * body_alpha
        rim_t = clamp01(1.0 - v * 0.85)
        rim_rgb = (
            lerp(0x41 / 255.0, 0x6B / 255.0, rim_t),
            lerp(0x4B / 255.0, 0x7A / 255.0, rim_t),
            lerp(0x69 / 255.0, 0xA6 / 255.0, rim_t),
        )
        px_col = blend(px_col, rim_rgb, rim_a * 0.92)

        # Subtle center divider hairline (faint)
        d_div = sd_segment(u, v, 0.495, 0.28, 0.495, 0.72)
        div_a = (1.0 - smoothstep(0.0, 0.011 + aa * 0.4, d_div)) * 0.14 * body_alpha
        px_col = blend(px_col, (0.78, 0.84, 0.96), div_a)

        # Left emblem: AGY luminous purple 4-point spark
        sx = (u - 0.305) / 0.185
        sy = (v - 0.48) / 0.215
        star_val = (abs(sx) ** 0.62) + (abs(sy) ** 0.62)
        star_glow = math.exp(-max(star_val - 0.7, 0.0) * 3.4) * 0.32 * body_alpha
        if star_glow > 0.002 and math.hypot(sx, sy) < 1.8:
            px_col = blend(px_col, (0x8D / 255.0, 0x6E / 255.0, 0xFF / 255.0), star_glow)
        # Convert star scalar roughly to smooth AA edge
        star_edge = max(0.055, aa * 4.5)
        star_a = (1.0 - smoothstep(1.0 - star_edge, 1.0 + star_edge, star_val)) * body_alpha
        if star_a > 0.0:
            st = clamp01((u - 0.16) / 0.28 * 0.45 + (v - 0.30) / 0.36 * 0.55)
            star_rgb = (
                lerp(0xE0 / 255.0, 0xA9 / 255.0, st),
                lerp(0xD6 / 255.0, 0x8F / 255.0, st),
                lerp(1.0, 1.0, st),
            )
            px_col = blend(px_col, star_rgb, star_a)

        # Right emblem: Codex sky-blue terminal chevron '>' + underscore '_'
        d_chev = min(
            sd_segment(u, v, 0.56, 0.355, 0.705, 0.475),
            sd_segment(u, v, 0.705, 0.475, 0.56, 0.595),
        )
        d_bar = sd_segment(u, v, 0.56, 0.69, 0.665, 0.69)
        d_codex = min(d_chev, d_bar)
        codex_glow = math.exp(-max(d_codex - 0.04, 0.0) * 14.0) * 0.28 * body_alpha
        if codex_glow > 0.002:
            px_col = blend(px_col, (0x2E / 255.0, 0x9B / 255.0, 1.0), codex_glow)
        stroke_r = max(0.042, aa * 0.9)
        codex_a = (1.0 - smoothstep(stroke_r - aa * 0.45, stroke_r + aa * 0.45, d_codex)) * body_alpha
        if codex_a > 0.0:
            ct = clamp01((v - 0.32) / 0.42)
            codex_rgb = (
                lerp(0x98 / 255.0, 0x52 / 255.0, ct),
                lerp(0xDC / 255.0, 0xB4 / 255.0, ct),
                1.0,
            )
            px_col = blend(px_col, codex_rgb, codex_a)

    # Bottom-right mint live status orb (sits crisply at the squircle corner)
    ox = u - 0.79
    oy = v - 0.785
    d_orb = math.hypot(ox, oy)
    ring_r = 0.132
    dot_r = 0.090
    ring_a = 1.0 - smoothstep(ring_r - aa * 0.5, ring_r + aa * 0.5, d_orb)
    if ring_a > 0.0:
        px_col = blend(px_col, (0x16 / 255.0, 0x1A / 255.0, 0x26 / 255.0), ring_a)
    dot_a = 1.0 - smoothstep(dot_r - aa * 0.5, dot_r + aa * 0.5, d_orb)
    if dot_a > 0.0:
        dt_grad = clamp01((oy + dot_r) / (dot_r * 2.0))
        dot_rgb = (
            lerp(0x88 / 255.0, 0x42 / 255.0, dt_grad),
            lerp(0xF2 / 255.0, 0xCC / 255.0, dt_grad),
            lerp(0xC9 / 255.0, 0x9C / 255.0, dt_grad),
        )
        px_col = blend(px_col, dot_rgb, dot_a)
        # Tiny bright specular dot
        d_spec = math.hypot(ox + 0.025, oy + 0.028)
        spec_a = (1.0 - smoothstep(0.015, 0.036, d_spec)) * 0.45 * dot_a
        px_col = blend(px_col, (1.0, 1.0, 1.0), spec_a)

    return px_col


def render_rgba(size: int) -> bytearray:
    ss = 4 if size <= 64 else 2
    inv_ss2 = 1.0 / (ss * ss)
    aa = 1.0 / size
    buf = bytearray(size * size * 4)
    idx = 0
    for y in range(size):
        for x in range(size):
            ar = ag = ab = aa_sum = 0.0
            for sy in range(ss):
                v = (y + (sy + 0.5) / ss) / size
                for sx in range(ss):
                    u = (x + (sx + 0.5) / ss) / size
                    r, g, b, a = sample_icon(u, v, aa)
                    ar += r * a
                    ag += g * a
                    ab += b * a
                    aa_sum += a
            out_a = aa_sum * inv_ss2
            if out_a > 1e-6:
                out_r = clamp01(ar / aa_sum)
                out_g = clamp01(ag / aa_sum)
                out_b = clamp01(ab / aa_sum)
            else:
                out_r = out_g = out_b = 0.0
            buf[idx] = int(round(out_r * 255.0))
            buf[idx + 1] = int(round(out_g * 255.0))
            buf[idx + 2] = int(round(out_b * 255.0))
            buf[idx + 3] = int(round(clamp01(out_a) * 255.0))
            idx += 4
    return buf


def encode_bmp_dib(size: int, rgba: bytearray) -> bytes:
    header = struct.pack(
        "<IIIHHIIIIII",
        40,            # biSize
        size,          # biWidth
        size * 2,      # biHeight (XOR + AND masks)
        1,             # biPlanes
        32,            # biBitCount
        0,             # biCompression (BI_RGB)
        size * size * 4,
        0, 0, 0, 0,
    )
    xor_rows = bytearray()
    mask_stride = ((size + 31) // 32) * 4
    and_rows = bytearray()
    for y in range(size - 1, -1, -1):
        row_off = y * size * 4
        mask_row = bytearray(mask_stride)
        for x in range(size):
            p = row_off + x * 4
            r, g, b, a = rgba[p], rgba[p + 1], rgba[p + 2], rgba[p + 3]
            xor_rows.extend((b, g, r, a))
            if a == 0:
                mask_row[x >> 3] |= 1 << (7 - (x & 7))
        and_rows.extend(mask_row)
    return header + bytes(xor_rows) + bytes(and_rows)


def png_chunk(chunk_type: bytes, data: bytes) -> bytes:
    crc = zlib.crc32(chunk_type + data) & 0xFFFFFFFF
    return struct.pack(">I", len(data)) + chunk_type + data + struct.pack(">I", crc)


def encode_png(size: int, rgba: bytearray) -> bytes:
    raw = bytearray()
    row_bytes = size * 4
    for y in range(size):
        raw.append(0)  # filter type 0 (None)
        raw.extend(rgba[y * row_bytes:(y + 1) * row_bytes])
    ihdr = struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)
    idat = zlib.compress(bytes(raw), level=9)
    return (
        b"\x89PNG\r\n\x1a\n"
        + png_chunk(b"IHDR", ihdr)
        + png_chunk(b"IDAT", idat)
        + png_chunk(b"IEND", b"")
    )


def build_ico(out_path: Path) -> None:
    blobs: list[tuple[int, bytes]] = []
    for sz in SIZES:
        rgba = render_rgba(sz)
        blob = encode_png(sz, rgba) if sz >= 256 else encode_bmp_dib(sz, rgba)
        blobs.append((sz, blob))

    header = struct.pack("<HHH", 0, 1, len(blobs))
    offset = 6 + 16 * len(blobs)
    entries = bytearray()
    payload = bytearray()
    for sz, blob in blobs:
        bw = 0 if sz >= 256 else sz
        bh = 0 if sz >= 256 else sz
        entries.extend(struct.pack("<BBBBHHII", bw, bh, 0, 0, 1, 32, len(blob), offset))
        payload.extend(blob)
        offset += len(blob)

    out_path.parent.mkdir(parents=True, exist_ok=True)
    out_path.write_bytes(header + bytes(entries) + bytes(payload))


def main() -> int:
    out_path = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent / "agent-capsule.ico"
    build_ico(out_path)
    data = out_path.read_bytes()
    reserved, img_type, count = struct.unpack_from("<HHH", data, 0)
    if reserved != 0 or img_type != 1 or count != len(SIZES):
        raise SystemExit(f"Invalid ICO generated: reserved={reserved} type={img_type} count={count}")
    dims = []
    for i in range(count):
        bw, bh, _cc, _res, _pl, bpp, sz_bytes, off = struct.unpack_from("<BBBBHHII", data, 6 + i * 16)
        w = 256 if bw == 0 else bw
        h = 256 if bh == 0 else bh
        kind = "PNG" if data[off:off + 4] == b"\x89PNG" else "DIB"
        dims.append(f"{w}x{h}:{kind}:{bpp}bpp:{sz_bytes}B")
    print(f"Generated ICO: {out_path} ({len(data)} bytes, {count} frames)")
    print("  " + ", ".join(dims))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
