#!/usr/bin/env python3
"""Generate a multi-resolution Windows .ico for AgentCapsule (pure Python stdlib).

v8 Smoked Titanium Studio Edition:
  - Brushed titanium-carbon squircle with concentric inner bezel & top catch-light
  - Centered horizontal capsule lens backlit by iris-violet (left) and glacier-cyan (right) aura
  - Crisp iris 4-point spark (AGY) & glacier-cyan >_ terminal mark (Codex)
  - Emerald signal jewel docked at bottom-right with dark cutout rim & specular glint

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
    return 0.0 if v <= 0.0 else (1.0 if v >= 1.0 else v)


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
    return (
        (src_rgb[0] * sa + dr * da * inv_a) / out_a,
        (src_rgb[1] * sa + dg * da * inv_a) / out_a,
        (src_rgb[2] * sa + db * da * inv_a) / out_a,
        out_a,
    )


def sd_round_box(px: float, py: float, bx: float, by: float, r: float) -> float:
    qx = abs(px) - bx + r
    qy = abs(py) - by + r
    outside = math.hypot(max(qx, 0.0), max(qy, 0.0))
    inside = min(max(qx, qy), 0.0)
    return outside + inside - r


def sd_segment(px: float, py: float, ax: float, ay: float, bx: float, by: float) -> float:
    pax, pay = px - ax, py - ay
    bax, bay = bx - ax, by - ay
    denom = bax * bax + bay * bay
    h = clamp01((pax * bax + pay * bay) / denom) if denom > 0.0 else 0.0
    return math.hypot(pax - bax * h, pay - bay * h)


def sample_icon(u: float, v: float, aa: float) -> tuple[float, float, float, float]:
    cx, cy = u - 0.5, v - 0.5

    # Outer brushed titanium-carbon squircle
    d_body = sd_round_box(cx, cy, 0.460, 0.460, 0.215)
    body_alpha = 1.0 - smoothstep(-aa * 0.5, aa * 0.5, d_body)
    px_col = (0.0, 0.0, 0.0, 0.0)

    if body_alpha > 0.0:
        # Neutral smoked titanium vertical-diagonal gradient (#262A35 -> #0D0F15)
        t_grad = clamp01(0.72 * v + 0.28 * u)
        br = lerp(0x26 / 255.0, 0x0D / 255.0, t_grad)
        bg = lerp(0x2A / 255.0, 0x0F / 255.0, t_grad)
        bb = lerp(0x35 / 255.0, 0x15 / 255.0, t_grad)

        # Subtle micro-brushed horizontal texture (extremely faint)
        grain = (math.sin(v * 180.0) * 0.5 + 0.5) * 0.012
        px_col = (clamp01(br + grain), clamp01(bg + grain), clamp01(bb + grain * 1.15), body_alpha)

        # Soft upper studio catch-light dome
        d_top = math.hypot((u - 0.50) / 0.65, (v - 0.03) / 0.28)
        sheen = math.exp(-d_top * d_top * 2.2) * 0.16 * body_alpha
        px_col = blend(px_col, (0.94, 0.96, 1.0), sheen)

        # Concentric inner bezel ring
        d_bezel = abs(sd_round_box(cx, cy, 0.415, 0.415, 0.175))
        bez_a = (1.0 - smoothstep(0.0, max(0.009, aa * 0.6), d_bezel)) * 0.20 * body_alpha
        px_col = blend(px_col, (0.76, 0.80, 0.90), bez_a)

        # Outer machined rim (high contrast on both light & dark taskbars)
        rim_half = max(0.018, aa * 0.90)
        d_rim = abs(d_body + rim_half * 0.72) - rim_half * 0.72
        rim_a = (1.0 - smoothstep(-aa * 0.5, aa * 0.5, d_rim)) * body_alpha
        rim_t = clamp01(1.0 - v * 0.92)
        rim_rgb = (
            lerp(0x30 / 255.0, 0x8F / 255.0, rim_t),
            lerp(0x35 / 255.0, 0x99 / 255.0, rim_t),
            lerp(0x45 / 255.0, 0xB4 / 255.0, rim_t),
        )
        px_col = blend(px_col, rim_rgb, rim_a * 0.96)

        # Centered horizontal smoked capsule lens (brand signature!)
        d_lens = sd_round_box(cx, cy + 0.01, 0.375, 0.245, 0.220)
        lens_a = (1.0 - smoothstep(-aa * 0.5, aa * 0.5, d_lens)) * body_alpha
        if lens_a > 0.0:
            lr = lerp(0x11 / 255.0, 0x0A / 255.0, clamp01((v - 0.24) / 0.52))
            lg_c = lerp(0x13 / 255.0, 0x0C / 255.0, clamp01((v - 0.24) / 0.52))
            lb = lerp(0x1B / 255.0, 0x12 / 255.0, clamp01((v - 0.24) / 0.52))
            # Iris-violet left backlight
            d_vl = math.hypot(u - 0.31, v - 0.49)
            vl = math.exp(-d_vl * d_vl * 16.0) * 0.44
            lr = lerp(lr, 0x8B / 255.0, vl)
            lg_c = lerp(lg_c, 0x5C / 255.0, vl)
            lb = lerp(lb, 0xF6 / 255.0, vl)
            # Glacier-cyan right backlight
            d_cy = math.hypot(u - 0.67, v - 0.49)
            cy_g = math.exp(-d_cy * d_cy * 15.0) * 0.40
            lr = lerp(lr, 0x0E / 255.0, cy_g)
            lg_c = lerp(lg_c, 0xA5 / 255.0, cy_g)
            lb = lerp(lb, 0xE9 / 255.0, cy_g)
            px_col = blend(px_col, (lr, lg_c, lb), lens_a * 0.96)

            # Lens hairline titanium rim (stronger on top edge)
            lens_rim_w = max(0.013, aa * 0.68)
            d_lr = abs(d_lens + lens_rim_w * 0.5) - lens_rim_w * 0.5
            lr_a = (1.0 - smoothstep(-aa * 0.5, aa * 0.5, d_lr)) * lens_a
            top_boost = lerp(0.32, 0.92, clamp01(1.0 - (v - 0.24) / 0.50))
            px_col = blend(px_col, (0.72, 0.78, 0.92), lr_a * top_boost)

            # Center hairline divider inside lens
            d_mid = sd_segment(u, v, 0.495, 0.33, 0.495, 0.65)
            mid_a = (1.0 - smoothstep(0.0, 0.008 + aa * 0.35, d_mid)) * 0.24 * lens_a
            px_col = blend(px_col, (0.85, 0.90, 1.0), mid_a)

        # Left glyph inside lens: crisp Iris 4-point star (AGY)
        sx = (u - 0.320) / 0.145
        sy = (v - 0.490) / 0.172
        star_val = (abs(sx) ** 0.56) + (abs(sy) ** 0.56)
        star_glow = math.exp(-max(star_val - 0.62, 0.0) * 3.0) * 0.42 * body_alpha
        if star_glow > 0.002 and math.hypot(sx, sy) < 2.0:
            px_col = blend(px_col, (0x8B / 255.0, 0x5C / 255.0, 0xF6 / 255.0), star_glow)
        star_edge = max(0.055, aa * 4.4)
        star_a = (1.0 - smoothstep(1.0 - star_edge, 1.0 + star_edge, star_val)) * body_alpha
        if star_a > 0.0:
            st = clamp01((v - 0.33) / 0.32)
            star_rgb = (
                lerp(0xF5 / 255.0, 0xBC / 255.0, st),
                lerp(0xEE / 255.0, 0x98 / 255.0, st),
                1.0,
            )
            px_col = blend(px_col, star_rgb, star_a)
            d_core = math.hypot(u - 0.320, v - 0.490)
            px_col = blend(px_col, (1.0, 1.0, 1.0), (1.0 - smoothstep(0.016, 0.055, d_core)) * 0.45 * star_a)

        # Right glyph inside lens: crisp Glacier-cyan chevron '>' + '_' (Codex)
        d_chev = min(
            sd_segment(u, v, 0.558, 0.388, 0.678, 0.482),
            sd_segment(u, v, 0.678, 0.482, 0.558, 0.576),
        )
        d_bar = sd_segment(u, v, 0.618, 0.628, 0.720, 0.628)
        d_codex = min(d_chev, d_bar)
        codex_glow = math.exp(-max(d_codex - 0.032, 0.0) * 14.0) * 0.36 * body_alpha
        if codex_glow > 0.002:
            px_col = blend(px_col, (0x0E / 255.0, 0xA5 / 255.0, 0xE9 / 255.0), codex_glow)
        stroke_r = max(0.039, aa * 0.88)
        codex_a = (1.0 - smoothstep(stroke_r - aa * 0.45, stroke_r + aa * 0.45, d_codex)) * body_alpha
        if codex_a > 0.0:
            ct = clamp01((v - 0.36) / 0.28)
            codex_rgb = (
                lerp(0xBF / 255.0, 0x38 / 255.0, ct),
                lerp(0xF1 / 255.0, 0xBC / 255.0, ct),
                1.0,
            )
            px_col = blend(px_col, codex_rgb, codex_a)

    # Bottom-right emerald signal jewel with machined cutout ring & bright specular glint
    ox, oy = u - 0.790, v - 0.790
    d_orb = math.hypot(ox, oy)
    ring_r, dot_r = 0.136, 0.094
    ring_a = 1.0 - smoothstep(ring_r - aa * 0.5, ring_r + aa * 0.5, d_orb)
    if ring_a > 0.0:
        px_col = blend(px_col, (0x0B / 255.0, 0x0C / 255.0, 0x10 / 255.0), ring_a)
    dot_a = 1.0 - smoothstep(dot_r - aa * 0.5, dot_r + aa * 0.5, d_orb)
    if dot_a > 0.0:
        dt_g = clamp01((oy + dot_r) / (dot_r * 2.0))
        dot_rgb = (
            lerp(0x86 / 255.0, 0x10 / 255.0, dt_g),
            lerp(0xF7 / 255.0, 0xB9 / 255.0, dt_g),
            lerp(0xC9 / 255.0, 0x81 / 255.0, dt_g),
        )
        px_col = blend(px_col, dot_rgb, dot_a)
        d_spec = math.hypot(ox + 0.026, oy + 0.029)
        px_col = blend(px_col, (1.0, 1.0, 1.0), (1.0 - smoothstep(0.011, 0.036, d_spec)) * 0.68 * dot_a)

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
                out_r, out_g, out_b = clamp01(ar / aa_sum), clamp01(ag / aa_sum), clamp01(ab / aa_sum)
            else:
                out_r = out_g = out_b = 0.0
            buf[idx] = int(round(out_r * 255.0))
            buf[idx + 1] = int(round(out_g * 255.0))
            buf[idx + 2] = int(round(out_b * 255.0))
            buf[idx + 3] = int(round(clamp01(out_a) * 255.0))
            idx += 4
    return buf


def encode_bmp_dib(size: int, rgba: bytearray) -> bytes:
    header = struct.pack("<IIIHHIIIIII", 40, size, size * 2, 1, 32, 0, size * size * 4, 0, 0, 0, 0)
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
        raw.append(0)
        raw.extend(rgba[y * row_bytes:(y + 1) * row_bytes])
    ihdr = struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)
    return b"\x89PNG\r\n\x1a\n" + png_chunk(b"IHDR", ihdr) + png_chunk(b"IDAT", zlib.compress(bytes(raw), 9)) + png_chunk(b"IEND", b"")


def build_ico(out_path: Path) -> None:
    blobs = [(sz, encode_png(sz, rgba) if sz >= 256 else encode_bmp_dib(sz, rgba)) for sz in SIZES for rgba in (render_rgba(sz),)]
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
        w, h = (256 if bw == 0 else bw), (256 if bh == 0 else bh)
        kind = "PNG" if data[off:off + 4] == b"\x89PNG" else "DIB"
        dims.append(f"{w}x{h}:{kind}:{bpp}bpp:{sz_bytes}B")
    print(f"Generated ICO: {out_path} ({len(data)} bytes, {count} frames)")
    print("  " + ", ".join(dims))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
