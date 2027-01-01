#!/usr/bin/env python3
"""
오프닝에서 날아가는 온전한 여객기의 겉면(airliner_clean 4096 x 2048, airliner_clean_n 2048 x 1024).

    python3 Tools/textures/make_airliner_clean.py

모델(Tools/blender/units/airliner_intact.py)이 아래 자리표를 그대로 가져다 쓰므로 칸을 옮기면 모델도 다시 구워야 한다.
해변의 잔해(make_airliner.py)와 같은 비행기로 보이도록 흰 바탕, 창 아래의 굵고 가는 붉은 띠, 회색 배, 붉은 꼬리와
흰 원 안의 해를 같은 자리에 둔다. 동체는 좌우를 접어 한쪽 그림을 함께 쓴다(글자를 넣으면 한쪽이 뒤집힌다).
"""
import math
import os

import numpy as np
from PIL import Image

import make_airliner as base
from make_airliner import mix, noise, step

W, H = 4096, 2048
# ── 자리표: (왼쪽, 위, 폭, 높이) ─────────────────────────────────────────────────
FUSE_Z0, FUSE_PX = -17.3, 106.5        # 동체: 가로 = 길이 방향(왼쪽 끝의 z, 1m의 픽셀), 세로 = 꼭대기에서 배까지 반 바퀴
FUSE = (0, 0, W, 704)
WING_TOP = (0, 712, 2040, 660)         # 날개: 가로 = 뿌리에서 윙렛 끝, 세로 = 앞전에서 뒷전
WING_LOW = (2052, 712, 2040, 660)
FIN = (0, 1380, 1080, 664)             # 수직 꼬리날개: 가로 = z(앞이 왼쪽), 세로 = 높이(위가 0)
FIN_Z, FIN_Y = (-6.9, -17.8), (7.75, 0.9)
STAB = (1090, 1380, 1000, 664)         # 수평 꼬리날개(위아래 함께)
COWL = (2100, 1380, 1000, 664)         # 엔진 덮개: 가로 = 앞 입술에서 뒤, 세로 = 꼭대기에서 아래까지 반 바퀴
PLAIN = (3110, 1380, 976, 664)         # 날개 밑 덮개와 플랩 레일: 이음매만 있는 밝은 회색

WIN_PITCH, WIN_W, WIN_LO, WIN_HI = base.WIN_PITCH, base.WIN_W, base.WIN_LO, base.WIN_HI
WINDOWS = [-7.6 + WIN_PITCH * i for i in range(30)]
DOORS = [(15.35, 0.44, 0.98, -2.0), (-9.55, 0.42, 0.95, -2.0)]     # (가운데 z, 반폭, 반높이, 가운데 각도)
EXITS = [(2.93, 0.27, 0.52, 11.0), (4.41, 0.27, 0.52, 11.0)]       # 날개 위 비상구

WHITE = np.array((0.76, 0.77, 0.77))
RED = np.array((0.52, 0.035, 0.03))
GREY = np.array((0.44, 0.46, 0.48))
WINGC = np.array((0.50, 0.52, 0.54))
BARE = np.array((0.58, 0.59, 0.60))


def grid(w, h):
    return np.mgrid[0:h, 0:w].astype(np.float32)


def rounded(xx, yy, cx, cy, hx, hy, r):
    """둥근 네모까지의 거리(안쪽이 음수, 픽셀)."""
    return np.hypot(np.maximum(np.abs(xx - cx) - hx + r, 0), np.maximum(np.abs(yy - cy) - hy + r, 0)) \
        + np.minimum(np.maximum(np.abs(xx - cx) - hx, np.abs(yy - cy) - hy) + r, 0) - r


def stroke(q, width):
    return np.exp(-(q / width) ** 2)


def seams(c, h, w, hh, xs, ys, rivet=13, dark=0.20):
    """얇은 이음매와 아주 옅은 리벳."""
    bump, line, riv = base.panels(w, hh, xs, ys, rivet)
    c = c * (1 - dark * line[..., None]) * (1 - 0.05 * riv[..., None])
    return c, h - 0.8 * line + 0.25 * riv


def tint(c, w, hh, patches=(22, 6)):
    """판마다 조금씩 다른 밝기와 공기 흐름을 따라 난 옅은 때."""
    big = noise(w, hh, patches[0], patches[1], 3)
    flow = noise(w, hh, 10, 120, 3)
    return c * (0.955 + 0.06 * big[..., None]) * (0.975 + 0.035 * flow[..., None])


def fuselage():
    _, _, w, hh = FUSE
    yy, xx = grid(w, hh)
    z = FUSE_Z0 + (xx + 0.5) / FUSE_PX
    elev = 90.0 - (yy + 0.5) / hh * 180.0                          # +X에서 위쪽으로 잰 각도
    PY = hh / (math.pi * 1.95)               # 둘레 방향 1m의 픽셀
    c = np.ones((hh, w, 3), np.float32) * WHITE
    edge = -44.4 - 50.0 * step(15.5, 19.6, z) ** 1.5                # 회색 배: 기수에서는 밑으로 물러나 정면에서 수염처럼 보이지 않는다
    c = mix(c, GREY, step(edge + 0.6, edge - 0.6, elev))
    nose = step(19.6, 18.4, z)                                     # 기수 앞에서 띠가 좁아지며 끝난다
    mid, half = -16.1, 8.9 * nose
    lo, hi = mid - half, mid + half
    c = mix(c, RED, step(-0.35, 0.35, elev - lo) * step(0.35, -0.35, elev - hi) * (half > 0.2))
    c = mix(c, RED, step(-31.0, -30.5, elev) * step(-27.6, -28.1, elev) * step(18.9, 18.8, z))
    # 꼬리로 갈수록 붉은 띠가 위로 번져 꼬리날개와 이어진다
    rise = -7.2 + np.clip(-10.2 - z, 0, None) ** 1.35 * 9.0
    c = mix(c, RED, step(-0.4, 0.4, elev + 25.0) * step(0.5, -0.5, elev - rise) * step(-10.0, -10.2, z))
    c = tint(c, w, hh, (30, 7))
    h = (noise(w, hh, 60, 12, 2) - 0.5) * 1.0
    frames = [(v - FUSE_Z0) * FUSE_PX for v in np.arange(-16.0, 18.0, 2.22)]
    longs = [a / 180 * hh for a in (24, 52, 84, 119.5, 146, 168)]
    c, h = seams(c, h, w, hh, frames, longs)
    c, h = seams(c, h, w, hh, [(18.62 - FUSE_Z0) * FUSE_PX], [], 9, 0.35)      # 레이더 덮개

    def box(at, hx, hy, ang):
        return rounded(xx, yy, (at - FUSE_Z0) * FUSE_PX, (90 - ang) / 180 * hh, hx * FUSE_PX, hy * PY, 0.13 * FUSE_PX)
    for at, hx, hy, ang in DOORS:
        q = box(at, hx, hy, ang)
        c = mix(c, WHITE * 0.9, stroke(np.abs(q) - 5.0, 2.4) * 0.75)            # 문 둘레의 밝은 테
        c = c * (1 - 0.80 * stroke(q, 1.5)[..., None])
        h -= stroke(q, 1.8) * 2.2
        g = rounded(xx, yy, (at - FUSE_Z0) * FUSE_PX, (90 - 17) / 180 * hh, 8, 12, 6)
        c = mix(c, (0.02, 0.022, 0.026), step(1, -1, g))
        g = rounded(xx, yy, (at + hx * 0.55 - FUSE_Z0) * FUSE_PX, (90 - 1) / 180 * hh, 11, 3.2, 3)
        c = mix(c, (0.16, 0.16, 0.17), step(1, -1, g))
    for at, hx, hy, ang in EXITS:
        q = box(at, hx, hy, ang)
        c = c * (1 - 0.65 * stroke(q, 1.5)[..., None])
        h -= stroke(q, 1.7) * 1.8
    # 승객 창: 살짝 들어간 은빛 테와 어두운 유리
    cy, hy = (90 - (WIN_LO + WIN_HI) / 2) / 180 * hh, (WIN_HI - WIN_LO) / 2 / 180 * hh
    cx = (((z - WINDOWS[0]) / WIN_PITCH) % 1.0) * WIN_PITCH * FUSE_PX           # 창 간격 안에서의 자리
    inrow = (z > WINDOWS[0] - 0.15) & (z < WINDOWS[-1] + WIN_W + 0.15)
    cell = np.where(cx > (WIN_PITCH + WIN_W) / 2 * FUSE_PX, cx - WIN_PITCH * FUSE_PX, cx)
    q = np.where(inrow, rounded(cell, yy, WIN_W / 2 * FUSE_PX, cy, WIN_W / 2 * FUSE_PX - 2, hy, 13), 99)
    c = mix(c, WHITE * 0.60, step(7.0, 5.6, q))
    c = mix(c, WHITE * 1.02, step(5.0, 3.8, q) * step(0.6, -0.6, cy - yy))      # 아래 테는 빛을 받는다
    c = mix(c, (0.018, 0.020, 0.024), step(1.0, -0.6, q))
    h -= step(6.5, 3.0, q) * 2.0
    # 창 아래로 흐른 빗물 자국
    run = step(0, 6, yy - cy - hy) * np.exp(-np.clip(yy - cy - hy, 0, None) / 42) * stroke(np.abs(cell - WIN_W / 2 * FUSE_PX) - 15, 3)
    c = mix(c, (0.40, 0.38, 0.34), np.where(inrow, run, 0) * 0.16)
    # 배: 점검구, 배기구, 기름때
    rng = np.random.default_rng(91)
    for i in range(20):
        at, ang = -14 + 1.55 * i + rng.uniform(-0.3, 0.3), rng.uniform(-82, -52)
        q = box(at, rng.uniform(0.12, 0.38), rng.uniform(0.10, 0.26), ang)
        c = c * (1 - 0.34 * stroke(q, 1.3)[..., None])
        h -= stroke(q, 1.5) * 1.2
    oil = step(0.60, 0.95, noise(w, hh, 14, 60, 4)) * step(-52, -72, elev) * step(8, 2, z)
    c = mix(c, (0.20, 0.18, 0.16), oil * 0.30)
    for at, ang in ((15.9, 2.0), (15.9, -8.0), (16.35, -3.0)):                  # 피토관 둘레의 금속판
        c = mix(c, BARE, step(1, -1, box(at, 0.10, 0.06, ang)) * 0.9)
    c = mix(c, (0.10, 0.10, 0.10), step(-16.75, -16.85, z))                     # 보조 동력의 배기구
    return c, h


def wing(top):
    _, _, w, hh = WING_TOP
    yy, xx = grid(w, hh)
    u, v = xx / w, yy / hh
    c = np.ones((hh, w, 3), np.float32) * (WINGC if top else GREY * 1.02)
    c = tint(c, w, hh, (12, 9))
    h = (noise(w, hh, 16, 8, 2) - 0.5) * 0.8
    c, h = seams(c, h, w, hh, [w * k for k in (0.09, 0.2, 0.31, 0.42, 0.53, 0.64, 0.75)], [hh * k for k in (0.17, 0.33, 0.50)], 15, 0.16)
    hinge = 0.70 if top else 0.74
    gap = np.zeros((hh, w), np.float32)
    span = (u > 0.035) & (u < 0.80)
    gap = np.maximum(gap, stroke((v - hinge) * hh, 2.6) * span)                 # 플랩과 보조익의 앞 틈
    for k in (0.035, 0.30, 0.315, 0.575, 0.80):
        gap = np.maximum(gap, stroke((u - k) * w, 2.0) * (v > hinge))
    if top:
        gap = np.maximum(gap, 0.8 * stroke((v - 0.585) * hh, 1.8) * ((u > 0.09) & (u < 0.55)))    # 스포일러
        for k in (0.09, 0.18, 0.27, 0.36, 0.455, 0.55):
            gap = np.maximum(gap, 0.8 * stroke((u - k) * w, 1.6) * ((v > 0.585) & (v < hinge)))
        walk = rounded(xx, yy, 0.17 * w, 0.40 * hh, 0.13 * w, 0.14 * hh, 8)      # 밟아도 되는 자리
        c = mix(c, WINGC * 0.86, step(1, -1, walk) * 0.7)
        c = mix(c, (0.05, 0.05, 0.05), stroke(walk, 1.5) * 0.7)
    c = c * (1 - 0.72 * gap[..., None])
    c = mix(c, WINGC * 1.12, stroke((v - hinge) * hh - 7, 4) * span * 0.5)
    h -= gap * 2.4
    slat = step(0.105, 0.095, v) * step(0.045, 0.05, u) * step(0.83, 0.825, u)   # 앞전 슬랫은 맨 금속
    c = mix(c, BARE, slat * 0.9)
    cut = stroke((v - 0.10) * hh, 1.8) * ((u > 0.045) & (u < 0.83))
    for k in (0.045, 0.23, 0.42, 0.61, 0.83):
        cut = np.maximum(cut, stroke((u - k) * w, 1.6) * (v < 0.10))
    c = c * (1 - 0.6 * cut[..., None])
    h -= cut * 1.6
    if not top:
        for k in np.arange(0.07, 0.80, 0.052):                                  # 연료 탱크 점검구
            q = np.hypot((xx - k * w) / 17, (yy - 0.42 * hh) / 11) - 1
            c = c * (1 - 0.32 * stroke(q, 0.10)[..., None])
        soot = stroke(u - 0.29, 0.035) * step(0.45, 0.95, v)                     # 엔진 뒤의 그을음
        c = mix(c, (0.16, 0.15, 0.14), soot * 0.35)
    grime = step(0.5, 0.9, noise(w, hh, 110, 3, 3)) * step(hinge - 0.02, 1.0, v)
    c = mix(c, (0.26, 0.25, 0.23), grime * 0.30)
    c = mix(c, RED, step(0.900, 0.904, u))                                       # 윙렛
    c = mix(c, WHITE, stroke((u - 0.895) * w, 5) * 0.9)
    return c, h


def fin():
    _, _, w, hh = FIN
    yy, xx = grid(w, hh)
    z = FIN_Z[0] + (FIN_Z[1] - FIN_Z[0]) * xx / w
    y = FIN_Y[0] + (FIN_Y[1] - FIN_Y[0]) * yy / hh
    lead = np.interp(y, (1.3, 3.4, 7.55), (-10.2, -12.2, -15.4))
    chord = np.interp(y, (1.3, 3.4, 7.55), (5.8, 4.4, 2.3))
    k = (lead - z) / chord                                                      # 앞전 0, 뒷전 1
    c = np.ones((hh, w, 3), np.float32) * RED
    edge = 2.95 + (z + 14.0) * 0.18                                             # 뿌리의 흰색과 만나는 비스듬한 선
    c = mix(c, WHITE, step(0.01, -0.01, y - edge))
    c = mix(c, WHITE, step(0.13, 0.11, np.abs(y - edge - 0.62)))
    disc = np.hypot(z + 15.35, y - 5.35) / 0.80                                  # 흰 원 안의 붉은 해
    c = mix(c, WHITE, step(1.0, 0.98, disc))
    c = mix(c, RED, step(0.72, 0.70, disc))
    c = tint(c, w, hh, (8, 7))
    h = (noise(w, hh, 8, 7, 2) - 0.5) * 0.8
    c, h = seams(c, h, w, hh, [], [hh * (FIN_Y[0] - v) / (FIN_Y[0] - FIN_Y[1]) for v in (2.3, 3.6, 4.9, 6.2)], 14, 0.16)
    gap = stroke((k - 0.68) * chord * 99, 2.2) * (y > 1.75)
    for v in (1.75, 4.4):
        gap = np.maximum(gap, stroke((y - v) * 99, 1.8) * (k > 0.68))
    c = c * (1 - 0.65 * gap[..., None])
    h -= gap * 2.2
    c = mix(c, BARE, step(0.055, 0.045, k) * (y > 2.9) * 0.9)
    return c, h


def stab():
    _, _, w, hh = STAB
    yy, xx = grid(w, hh)
    u, v = xx / w, yy / hh
    c = tint(np.ones((hh, w, 3), np.float32) * WINGC, w, hh, (8, 6))
    h = (noise(w, hh, 8, 6, 2) - 0.5) * 0.8
    c, h = seams(c, h, w, hh, [w * t for t in (0.2, 0.42, 0.64, 0.86)], [hh * 0.36], 15, 0.16)
    gap = stroke((v - 0.68) * hh, 2.6) * (u > 0.06)
    gap = np.maximum(gap, stroke((u - 0.06) * w, 2.0) * (v > 0.68))
    c = c * (1 - 0.7 * gap[..., None])
    h -= gap * 2.4
    return mix(c, BARE, step(0.075, 0.065, v) * 0.9), h


def cowl():
    _, _, w, hh = COWL
    yy, xx = grid(w, hh)
    u, v = xx / w, yy / hh
    c = tint(np.ones((hh, w, 3), np.float32) * WHITE * 0.97, w, hh, (8, 6))
    c = mix(c, RED, step(0.40, 0.402, u) * step(0.52, 0.518, u))                # 잔해의 엔진과 같은 붉은 띠
    h = (noise(w, hh, 8, 6, 2) - 0.5) * 0.8
    c, h = seams(c, h, w, hh, [w * 0.30, w * 0.62], [hh * 0.06, hh * 0.47], 12, 0.3)
    for cu, cv, hx, hy in ((0.20, 0.30, 46, 30), (0.47, 0.72, 30, 44), (0.80, 0.34, 60, 36)):
        q = rounded(xx, yy, cu * w, cv * hh, hx, hy, 9)
        c = c * (1 - 0.4 * stroke(q, 1.5)[..., None])
        h -= stroke(q, 1.7) * 1.5
    c = mix(c, (0.25, 0.24, 0.22), step(0.90, 1.0, u) * 0.6)
    drip = step(0.55, 0.9, noise(w, hh, 5, 90, 3)) * step(0.45, 0.9, u) * step(0.5, 0.9, v)
    return mix(c, (0.24, 0.21, 0.18), drip * 0.35), h


def plain():
    _, _, w, hh = PLAIN
    c = tint(np.ones((hh, w, 3), np.float32) * GREY * 1.05, w, hh, (6, 5))
    return seams(c, (noise(w, hh, 8, 6, 2) - 0.5) * 0.8, w, hh, [w * t for t in (0.25, 0.5, 0.75)], [hh * t for t in (0.33, 0.66)], 14, 0.25)


def main():
    col = np.ones((H, W, 3), np.float32) * GREY
    height = np.zeros((H, W), np.float32)
    for (x, y, w, h), (c, b) in ((FUSE, fuselage()), (WING_TOP, wing(True)), (WING_LOW, wing(False)), (FIN, fin()),
                                 (STAB, stab()), (COWL, cowl()), (PLAIN, plain())):
        col[y:y + h, x:x + w] = c
        height[y:y + h, x:x + w] = b
    c = np.clip(col, 0, 1)                                                       # 값은 선형 밝기다
    srgb = np.where(c <= 0.0031308, c * 12.92, 1.055 * c ** (1 / 2.4) - 0.055)
    Image.fromarray((srgb * 255 + 0.5).astype(np.uint8)).save(os.path.join(base.OUT, "airliner_clean.png"), optimize=True)
    soft = (height[0::2, 0::2] + height[1::2, 0::2] + height[0::2, 1::2] + height[1::2, 1::2]) / 4
    dx = (np.roll(soft, -1, 1) - np.roll(soft, 1, 1)) * 0.5
    dy = (np.roll(soft, 1, 0) - np.roll(soft, -1, 0)) * 0.5
    n = np.dstack([-dx, -dy, np.ones_like(dx)])
    n /= np.linalg.norm(n, axis=2, keepdims=True)
    Image.fromarray(((n * 0.5 + 0.5) * 255 + 0.5).astype(np.uint8)).save(os.path.join(base.OUT, "airliner_clean_n.png"), optimize=True)
    print("OK", W, H)


if __name__ == "__main__":
    main()
