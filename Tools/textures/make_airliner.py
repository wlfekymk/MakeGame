#!/usr/bin/env python3
"""
여객기 잔해의 겉면 그림 한 벌(airliner_skin, airliner_skin_n). 2048 x 2048 한 장을 부위별로 나눠 쓴다.

    python3 Tools/textures/make_airliner.py

모델(Tools/blender/units/airliner.py)이 아래 자리표(PX, FRONT, REAR, COWL, WING, FIN)를 그대로 가져다 쓰므로
칸을 옮기면 모델도 다시 구워야 한다. 동체는 좌우를 접어 한쪽 그림을 함께 쓴다(글자를 넣으면 한쪽이 뒤집힌다).
난수 씨앗이 고정이라 다시 구우면 같은 그림이 나온다.
"""
import math
import os

import numpy as np
from PIL import Image

N = 2048
OUT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../Assets/_Project/Resources/Textures"))

# ── 자리표(픽셀, 왼쪽 위가 0) ─────────────────────────────────────────────────────
PX = 102.4                          # 동체 길이 방향 1m
ROW = 704                           # 동체 한 칸의 높이 = 꼭대기(위)에서 배(아래)까지 반 바퀴
FRONT = (0, 0, 1.0)                 # (왼쪽, 위, 왼쪽 끝의 z)
REAR = (0, ROW, -17.3)
COWL = (1790, ROW, 258, ROW)        # 엔진 덮개: 가로 = 길이, 세로 = 반 바퀴
WING = (0, 2 * ROW, 1200, 640)      # 날개: 가로 = 뿌리에서 끝, 세로 = 앞전에서 뒷전
FIN = (1216, 2 * ROW, 832, 640)     # 꼬리날개: 가로 = 앞뒤, 세로 = 위에서 아래

# 창문: airliner_intact.py와 같은 간격과 각도(+X에서 위쪽으로 잰 도)
WIN_PITCH, WIN_W, WIN_LO, WIN_HI = 0.74, 0.34, 14.0, 25.0
FRONT_WIN = [3.20 + WIN_PITCH * i for i in range(16)]          # 왼쪽 가장자리 z
REAR_WIN = [-2.60 - WIN_PITCH * i for i in range(12)]
FRONT_BREAK, REAR_BREAK = 2.0, -1.0

rng = np.random.default_rng(78211)


def noise(w, h, cx, cy, octaves=4, gain=0.55):
    """0~1 잡음. cx, cy = 가로와 세로의 칸 수."""
    out, amp, tot = np.zeros((h, w)), 1.0, 0.0
    for o in range(octaves):
        a, b = max(2, int(cy * 2 ** o)), max(2, int(cx * 2 ** o))
        if a > h or b > w:
            break
        g = Image.fromarray(rng.random((a, b)).astype(np.float32))
        out += amp * np.asarray(g.resize((w, h), Image.BICUBIC))
        tot += amp
        amp *= gain
    out /= tot
    return (out - out.min()) / (out.max() - out.min())


def step(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def mix(a, b, t):
    return a + (np.asarray(b, float) - a) * t[..., None]


WHITE = np.array((0.80, 0.81, 0.80))
RED = np.array((0.60, 0.065, 0.055))
SOOT = np.array((0.028, 0.026, 0.025))
BARE = np.array((0.46, 0.47, 0.48))
MUD = np.array((0.30, 0.215, 0.135))


def panels(w, h, xs, ys, rivet):
    """이음매 홈과 리벳. (높이, 홈 자국, 리벳 자국)"""
    yy, xx = np.mgrid[0:h, 0:w].astype(float)
    line, riv = np.zeros((h, w)), np.zeros((h, w))
    for x in xs:
        line = np.maximum(line, np.exp(-((xx - x) / 1.3) ** 2))
        for s in (-7, 7):
            q = np.hypot(xx - x - s, (yy + rivet / 2) % rivet - rivet / 2)
            riv = np.maximum(riv, np.clip(1 - (q / 2.6) ** 2, 0, 1))
    for y in ys:
        line = np.maximum(line, np.exp(-((yy - y) / 1.3) ** 2))
        for s in (-7, 7):
            q = np.hypot(yy - y - s, (xx + rivet / 2) % rivet - rivet / 2)
            riv = np.maximum(riv, np.clip(1 - (q / 2.6) ** 2, 0, 1))
    return -1.0 * line + 0.8 * riv, line, riv


def weather(c, h, line, riv, burn, mud, w, hh, scratch=1.0):
    """칠 벗겨짐, 그을음, 흙탕물을 차례로 얹는다. burn과 mud는 0~1."""
    big, mid, fine = noise(w, hh, 7, 4, 5), noise(w, hh, 26, 14, 4), noise(w, hh, 160, 80, 3)
    c = c * (0.90 + 0.13 * big[..., None]) * (0.95 + 0.08 * fine[..., None])
    c = c * (1 - 0.45 * line[..., None]) * (1 - 0.12 * riv[..., None])
    # 빗물에 씻겨 내린 때
    grime = step(0.45, 0.9, noise(w, hh, 90, 3, 4)) * (0.35 + 0.65 * big)
    c = mix(c, (0.40, 0.38, 0.34), grime * 0.32)
    # 긁혀 드러난 알루미늄: 앞뒤로 길게 난다
    scrape = step(0.70, 0.76, noise(w, hh, 9, 60, 4) * 0.75 + mid * 0.25) * scratch
    chip = step(0.52, 0.60, burn * 0.55 + mid * 0.45) * step(0.22, 0.5, burn) * (1 - step(0.75, 0.95, burn))
    bare = np.clip(scrape + chip * 0.9, 0, 1)
    c = mix(c, BARE * 0.9, bare * 0.85)
    # 열을 받아 누렇게 그을린 테두리, 그 안쪽은 검댕
    c = mix(c, (0.36, 0.23, 0.12), step(0.10, 0.45, burn) * 0.62)
    soot = step(0.26, 0.74, burn + (mid - 0.5) * 0.35)
    c = mix(c, SOOT * (0.8 + 0.8 * fine[..., None]), soot * 0.95)
    c = mix(c, MUD * (0.75 + 0.5 * fine[..., None]), step(0.30, 0.62, mud + (mid - 0.5) * 0.5) * 0.85)
    h = h - bare * 0.35 + (fine - 0.5) * 0.35 + soot * (mid - 0.5) * 1.6
    return c, h


def fuselage(left_z, w, windows, brk, sign):
    """동체 반쪽. sign=+1이면 절단부가 왼쪽(전방 동체), -1이면 오른쪽(후방 동체)."""
    hh = ROW
    yy, xx = np.mgrid[0:hh, 0:w].astype(float)
    z = left_z + (xx + 0.5) / PX
    top = (yy + 0.5) / hh * 180.0                  # 꼭대기에서 잰 각도
    elev = 90.0 - top                              # +X에서 위쪽으로 잰 각도
    c = np.ones((hh, w, 3)) * WHITE
    c = mix(c, (0.50, 0.52, 0.54), step(-44, -47, elev))                       # 회색 배
    c = mix(c, RED, step(-25.5, -24.8, elev) * step(-7.0, -7.7, elev))         # 창 아래 굵은 띠
    c = mix(c, RED, step(-31.0, -30.4, elev) * step(-27.4, -28.0, elev))       # 그 아래 가는 줄
    if sign < 0:                                                                # 꼬리로 갈수록 붉은 띠가 위로 번진다
        c = mix(c, RED, step(0, 0.06, ((-9.6 - z) * 22 - (elev + 24)) / 40) * step(-25.5, -24.8, elev))
    frames = [(round((left_z + 1) / 1.48) * 1.48 + 1.48 * i - 0.20 - left_z) * PX for i in range(16)]
    longs = [ang / 180 * hh for ang in (22, 48, 60, 81, 103, 122, 141, 160)]
    h, line, riv = panels(w, hh, frames, longs, 15)
    h = h + (noise(w, hh, 18, 8, 3) - 0.5) * 9.0                                # 우그러진 자국
    # 창틀: 둥근 네모. 안쪽은 모델의 어두운 유리가 덮고, 구석만 그림으로 메운다.
    glass, ring = np.zeros((hh, w)), np.zeros((hh, w))
    cy = (90 - (WIN_LO + WIN_HI) / 2) / 180 * hh
    hy = (WIN_HI - WIN_LO) / 2 / 180 * hh
    streak = np.zeros((hh, w))
    for i, z0 in enumerate(windows):
        cx, hx = (z0 + WIN_W / 2 - left_z) * PX, WIN_W / 2 * PX
        r = 11.0
        q = np.hypot(np.maximum(np.abs(xx - cx) - hx + r, 0), np.maximum(np.abs(yy - cy) - hy + r, 0)) - r
        glass = np.maximum(glass, step(0.8, -0.8, q))
        ring = np.maximum(ring, step(6.5, 5.0, q) * step(0.0, 1.0, q))
        near = np.exp(-abs(z0 - brk) / 5.0)
        tall = 120 + 260 * near
        wide = hx * (1 + 0.5 * np.clip((cy - yy) / tall, 0, 1))
        flame = np.clip(1 - np.abs(xx - cx) / wide, 0, 1) ** 0.6 * step(tall, 0, cy - yy) * step(-hy, hy * 0.4, cy - yy)
        streak = np.maximum(streak, flame * near * 1.25)                        # 창에서 치솟은 불에 그을린 자리
    c = mix(c, (0.55, 0.56, 0.57), ring * 0.9)
    h += ring * 2.2
    # 문: 절단부와 끝의 가운데쯤
    dz = 13.9 if sign > 0 else -12.6
    q = np.maximum(np.abs(xx - (dz - left_z) * PX) - 0.44 * PX, np.abs(yy - 78 / 180 * hh) - 0.98 * hh / (math.pi * 1.95))
    door = np.exp(-(q / 1.8) ** 2)
    c = c * (1 - 0.6 * door[..., None])
    h -= door * 1.6
    # 절단부에서 번진 불길: 위쪽이 더 멀리까지 탄다
    d = np.abs(z - brk)
    reach = 1.5 + 4.6 * step(150, 10, top) + 2.4 * (noise(w, hh, 5, 9, 4) - 0.5)
    burn = np.clip(1.15 - d / np.maximum(reach, 0.4), 0, 1.15)
    burn = np.maximum(burn, streak * (0.6 + 0.6 * noise(w, hh, 40, 6, 3)))
    mud = step(118, 176, top) * 0.62 + (0.15 if sign > 0 else 0.0) * step(100, 160, top)
    c, h = weather(c, h, line, riv, burn, mud, w, hh, 0.8)
    c = mix(c, (0.012, 0.014, 0.017), glass)
    return c, h * (1 - glass)


def cowl():
    w, hh = COWL[2], COWL[3]
    yy, xx = np.mgrid[0:hh, 0:w].astype(float)
    c = np.ones((hh, w, 3)) * (0.62, 0.63, 0.64)
    lip = step(w * 0.90, w * 0.92, xx)
    c = mix(c, (0.40, 0.41, 0.42), lip)
    c = mix(c, RED, step(w * 0.52, w * 0.53, xx) * step(w * 0.66, w * 0.65, xx))
    h, line, riv = panels(w, hh, [w * 0.12, w * 0.45, w * 0.90], [hh * 0.03, hh * 0.5, hh * 0.72], 15)
    burn = np.clip(1.05 - xx / w * 1.5 + 0.8 * (noise(w, hh, 3, 8, 4) - 0.5), 0, 1)
    return weather(c, h, line, riv, burn, step(0.62, 0.95, yy / hh) * 0.6, w, hh, 0.8)


def wing():
    w, hh = WING[2], WING[3]
    yy, xx = np.mgrid[0:hh, 0:w].astype(float)
    u, v = xx / w, yy / hh
    c = np.ones((hh, w, 3)) * (0.60, 0.62, 0.64)
    c = mix(c, (0.42, 0.43, 0.45), step(0.085, 0.075, v))                       # 앞전 금속
    c = mix(c, RED, step(0.915, 0.92, u))
    walk = (np.abs(u - 0.22) < 0.17) & (np.abs(v - 0.40) < 0.20)
    edge = np.exp(-(np.maximum(np.abs(u - 0.22) - 0.17, (np.abs(v - 0.40) - 0.20) * hh / w) * w / 2.5) ** 2)
    c = mix(c, (0.52, 0.54, 0.56), walk * 1.0)
    c = mix(c, (0.12, 0.12, 0.12), edge * 0.8)
    h, line, riv = panels(w, hh, [w * k for k in (0.04, 0.15, 0.27, 0.40, 0.53, 0.66, 0.79, 0.915)],
                          [hh * k for k in (0.08, 0.24, 0.62)], 17)
    flap = np.exp(-((v - 0.74) * hh / 2.6) ** 2) + sum(np.exp(-((u - k) * w / 2.6) ** 2) * (v > 0.74) for k in (0.34, 0.62, 0.88))
    flap = np.clip(flap, 0, 1)
    c = c * (1 - 0.6 * flap[..., None])
    h -= flap * 1.8
    h += (noise(w, hh, 10, 6, 3) - 0.5) * 7
    burn = np.clip(1.05 - u / (0.22 + 0.30 * noise(w, hh, 4, 9, 4)), 0, 1)
    return weather(c, h, line, riv, burn, 0.24 * noise(w, hh, 5, 4, 3), w, hh)


def fin():
    w, hh = FIN[2], FIN[3]
    yy, xx = np.mgrid[0:hh, 0:w].astype(float)
    u, v = xx / w, yy / hh
    c = np.ones((hh, w, 3)) * RED
    c = mix(c, WHITE, step(0.0, 0.012, v - 0.70 - 0.22 * (u - 0.5)))            # 뿌리 쪽은 흰색
    c = mix(c, WHITE, np.exp(-((v - 0.60 - 0.22 * (u - 0.5)) / 0.018) ** 4))    # 흰 줄 하나
    disc = np.hypot((u - 0.31) * w, (v - 0.35) * hh) / 88.0                     # 흰 원 안의 붉은 해
    c = mix(c, WHITE, step(1.0, 0.97, disc))
    c = mix(c, RED, step(0.72, 0.69, disc))
    h, line, riv = panels(w, hh, [w * 0.66], [hh * k for k in (0.2, 0.42, 0.64, 0.86)], 17)
    h += (noise(w, hh, 6, 5, 3) - 0.5) * 6
    burn = np.clip(0.42 * step(0.55, 1.0, v) + 0.5 * (noise(w, hh, 4, 4, 4) - 0.55), 0, 1)
    return weather(c, h, line, riv, burn, 0 * u, w, hh)


def main():
    col = np.ones((N, N, 3)) * WHITE * 0.7
    height = np.zeros((N, N))

    def put(x, y, part):
        c, h = part
        col[y:y + c.shape[0], x:x + c.shape[1]] = c
        height[y:y + c.shape[0], x:x + c.shape[1]] = h

    put(0, 0, fuselage(FRONT[2], N, FRONT_WIN, FRONT_BREAK, +1))
    put(0, ROW, fuselage(REAR[2], COWL[0] - 8, REAR_WIN, REAR_BREAK, -1))
    put(COWL[0], COWL[1], cowl())
    put(WING[0], WING[1], wing())
    put(FIN[0], FIN[1], fin())

    # 값은 선형 밝기로 정했으므로 sRGB로 굽는다.
    c = np.clip(col, 0, 1)
    srgb = np.where(c <= 0.0031308, c * 12.92, 1.055 * c ** (1 / 2.4) - 0.055)
    soft = height
    for ax in (0, 1):                                                           # 살짝 흐려 노멀의 계단을 없앤다
        soft = (np.roll(soft, 1, ax) + 2 * soft + np.roll(soft, -1, ax)) / 4
    dx = (np.roll(soft, -1, 1) - np.roll(soft, 1, 1)) * 0.55
    dy = (np.roll(soft, 1, 0) - np.roll(soft, -1, 0)) * 0.55
    n = np.dstack([-dx, -dy, np.ones_like(dx)])
    n /= np.linalg.norm(n, axis=2, keepdims=True)
    Image.fromarray((srgb * 255).astype(np.uint8)).save(os.path.join(OUT, "airliner_skin.png"), optimize=True)
    Image.fromarray(((n * 0.5 + 0.5) * 255).astype(np.uint8)).save(os.path.join(OUT, "airliner_skin_n.png"), optimize=True)


if __name__ == "__main__":
    main()
