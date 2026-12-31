#!/usr/bin/env python3
"""
turf_detail - 풀밭 바닥의 가까운 무늬(잔풀, 낙엽, 잔가지, 잔돌, 드러난 흙).

    python3 Tools/textures/turf_detail.py [미리보기.png]

산출물 (Assets/_Project/Resources/Textures/):
  turf_detail.png    RGB = 평균이 정확히 1/3인 색 배율(선형, 셰이더가 3을 곱한다), A = 풀 1, 흙·낙엽·돌 0
  turf_detail_n.png  노멀맵

평균 배율이 1이라 밉이 뭉개지는 먼 곳에서는 배율이 1로 돌아간다. 그래서 먼 풀밭의 색은 바뀌지 않는다.
한 장이 2.4m이고 무이음이다. 시드 고정.
"""
import os
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

SIZE = 1024
SS = 2
METERS = 2.4
PX = SIZE * SS / METERS   # 1m당 픽셀(그리는 크기)
N = SIZE * SS

rng = np.random.default_rng(60701)
color = Image.new("RGB", (N, N), (58, 46, 32))
height = Image.new("L", (N, N), 40)
grass = Image.new("L", (N, N), 0)
dc, dh, dg = ImageDraw.Draw(color), ImageDraw.Draw(height), ImageDraw.Draw(grass)


def poly(points, rgb, h, g):
    """가장자리를 넘는 도형은 반대쪽에도 그려 이음매를 없앤다."""
    p = np.asarray(points)
    lo, hi = p.min(0), p.max(0)
    xs = [0] + ([N] if lo[0] < 0 else []) + ([-N] if hi[0] >= N else [])
    ys = [0] + ([N] if lo[1] < 0 else []) + ([-N] if hi[1] >= N else [])
    rgb = tuple(int(np.clip(c, 0, 255)) for c in rgb)
    for ox in xs:
        for oy in ys:
            q = [(float(a + ox), float(b + oy)) for a, b in p]
            dc.polygon(q, fill=rgb)
            dh.polygon(q, fill=int(np.clip(h, 0, 255)))
            dg.polygon(q, fill=g)


def soil():
    # 흙 알갱이
    for _ in range(9000):
        c = rng.random(2) * N
        r = rng.uniform(0.002, 0.007) * PX
        a = np.sort(rng.random(6)) * 6.283
        k = rng.uniform(0.6, 1.35)
        poly(np.c_[c[0] + np.cos(a) * r, c[1] + np.sin(a) * r], (58 * k, 46 * k, 32 * k), 40 + rng.uniform(-14, 16), 0)


def pebbles(count):
    for _ in range(count):
        c = rng.random(2) * N
        r = rng.uniform(0.006, 0.020) * PX * (1.4 if rng.random() < 0.1 else 1.0)
        turn, flat = rng.random() * 6.283, rng.uniform(0.6, 0.95)
        a = np.linspace(0, 6.283, 11, endpoint=False)
        rr = r * rng.uniform(0.82, 1.1, 11)
        x, y = np.cos(a) * rr, np.sin(a) * rr * flat
        k = rng.uniform(0.75, 1.25)
        for step, (s, l) in enumerate(((1.0, 0.72), (0.86, 1.0), (0.55, 1.12))):
            px = c[0] + (x * np.cos(turn) - y * np.sin(turn)) * s - step * r * 0.05
            py = c[1] + (x * np.sin(turn) + y * np.cos(turn)) * s - step * r * 0.05
            poly(np.c_[px, py], (112 * k * l, 104 * k * l, 92 * k * l), 75 + step * 22, 0)


def blades(count, low, high, h0, h1, light):
    """누운 잔풀. 밀도에 얼룩을 주어 흙이 드러나는 자리를 남긴다."""
    for i in range(count):
        c = rng.random(2) * N
        if open_soil[int(c[1]) % N // 8, int(c[0]) % N // 8] > rng.uniform(0.66, 0.86):
            continue
        t = i / count
        length = rng.uniform(low, high) * PX
        w = rng.uniform(0.0022, 0.0042) * PX
        a = rng.random() * 6.283
        bend = rng.uniform(-0.7, 0.7)
        s = np.linspace(0, 1, 5)
        ang = a + bend * s
        x = c[0] + np.cumsum(np.r_[0, np.cos(ang[1:])]) * length / 4
        y = c[1] + np.cumsum(np.r_[0, np.sin(ang[1:])]) * length / 4
        half = w * np.array([0.8, 1.0, 0.9, 0.6, 0.05])
        nx, ny = -np.sin(ang) * half, np.cos(ang) * half
        kind = rng.random()
        base = np.array((74, 100, 42)) if kind < 0.60 else np.array((104, 124, 54)) if kind < 0.86 else np.array((128, 118, 68))
        k = light * rng.uniform(0.75, 1.2) * (0.72 + 0.45 * t)
        h = h0 + (h1 - h0) * t
        # 반쪽을 조금 밝게 칠해 잎이 접힌 느낌을 준다
        poly(np.r_[np.c_[x + nx, y + ny], np.c_[x - nx, y - ny][::-1]], base * k * 0.86, h, 255)
        poly(np.r_[np.c_[x + nx, y + ny], np.c_[x, y][::-1]], base * k * 1.08, h + 10, 255)


def leaves(count):
    tones = ((128, 84, 44), (150, 108, 58), (104, 66, 38), (164, 132, 74), (112, 104, 52))
    for _ in range(count):
        c = rng.random(2) * N
        length = rng.uniform(0.035, 0.080) * PX
        wide = length * rng.uniform(0.20, 0.34)
        a = rng.random() * 6.283
        s = np.linspace(0, 1, 9)
        half = wide * np.sin(np.pi * s ** 0.8) * rng.uniform(0.85, 1.1, 9)
        mid = np.sin(s * np.pi) * length * rng.uniform(-0.12, 0.12)
        x, y = (s - 0.5) * length, mid
        ca, sa = np.cos(a), np.sin(a)
        rot = lambda u, v: np.c_[c[0] + u * ca - v * sa, c[1] + u * sa + v * ca]
        tone = np.array(tones[rng.integers(len(tones))]) * rng.uniform(0.8, 1.15)
        shade = rot(x + wide * 0.22, y + half * 1.05), rot(x + wide * 0.22, y - half * 1.05)
        poly(np.r_[shade[0], shade[1][::-1]], (38, 34, 22), 60, 0)
        poly(np.r_[rot(x, y + half), rot(x, y)[::-1]], tone * 0.88, 176, 0)
        poly(np.r_[rot(x, y - half), rot(x, y)[::-1]], tone * 1.10, 200, 0)
        poly(np.r_[rot(x, y + length * 0.008), rot(x, y - length * 0.008)[::-1]], tone * 0.66, 170, 0)


def twigs(count):
    for _ in range(count):
        c = rng.random(2) * N
        length, w = rng.uniform(0.05, 0.16) * PX, rng.uniform(0.0025, 0.0045) * PX
        a = rng.random() * 6.283
        s = np.linspace(-0.5, 0.5, 6)
        x, y = s * length, np.cumsum(rng.uniform(-1, 1, 6)) * w * 0.8
        ca, sa = np.cos(a), np.sin(a)
        rot = lambda u, v: np.c_[c[0] + u * ca - v * sa, c[1] + u * sa + v * ca]
        k = rng.uniform(0.7, 1.2)
        poly(np.r_[rot(x, y + w), rot(x, y - w)[::-1]], (72 * k, 54 * k, 38 * k), 150, 0)
        poly(np.r_[rot(x, y - w * 0.1), rot(x, y - w)[::-1]], (108 * k, 86 * k, 62 * k), 175, 0)


def smooth_noise(cells, seed):
    from surface_set import periodic_value_noise
    return periodic_value_noise(N // 8, cells, seed, octaves=3)


open_soil = smooth_noise(5, 60702)
open_soil = (open_soil - open_soil.min()) / (open_soil.max() - open_soil.min())

soil()
pebbles(320)
blades(17000, 0.022, 0.050, 70, 130, 0.80)
leaves(46)
twigs(26)
blades(12000, 0.025, 0.060, 120, 215, 1.0)
leaves(22)

rgb = np.asarray(color.resize((SIZE, SIZE), Image.LANCZOS), float) / 255
h = np.asarray(height.resize((SIZE, SIZE), Image.LANCZOS), float) / 255
g = np.asarray(grass.resize((SIZE, SIZE), Image.LANCZOS), float) / 255


def wrap_blur(a, radius):
    f = np.fft.fftfreq(SIZE) * SIZE
    k = np.exp(-2 * (np.pi * radius / SIZE) ** 2 * (f[:, None] ** 2 + f[None, :] ** 2))
    return np.fft.ifft2(np.fft.fft2(a) * k).real


# 낮은 자리는 빛이 덜 들어 어둡다
ao = np.clip(1.0 + (h - wrap_blur(h, 7)) * 1.3, 0.55, 1.25)
lin = np.where(rgb <= 0.04045, rgb / 12.92, ((rgb + 0.055) / 1.055) ** 2.4) * ao[..., None]
# 큰 명암은 지면 쪽이 맡으므로 0.6m보다 넓은 밝기 차이는 뺀다
wide = wrap_blur(lin @ np.array((0.2126, 0.7152, 0.0722)), SIZE * 0.25)
lin /= (wide / wide.mean())[..., None]
ratio = lin / lin.mean((0, 1))
# 잔무늬가 자갈처럼 튀지 않게 명암을 누른다
ratio = ratio ** 0.72
ratio /= ratio.mean((0, 1))
# 배율이 너무 튀면 멀리서 반짝이므로 0.2배에서 2.9배까지로 자르고 평균을 다시 맞춘다
for _ in range(6):
    ratio = np.clip(ratio, 0.2, 2.9)
    ratio /= ratio.mean((0, 1))
out = np.dstack([np.clip(ratio / 3, 0, 1), g])

hb = wrap_blur(h, 0.8)
dx = (np.roll(hb, -1, 1) - np.roll(hb, 1, 1)) * 2.6
dy = (np.roll(hb, 1, 0) - np.roll(hb, -1, 0)) * 2.6   # 그림의 위쪽이 v의 +
n = np.dstack([-dx, -dy, np.ones_like(dx)])
n /= np.linalg.norm(n, axis=2, keepdims=True)

where = os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../Assets/_Project/Resources/Textures")
Image.fromarray((out * 255 + 0.5).astype(np.uint8), "RGBA").save(os.path.join(where, "turf_detail.png"))
Image.fromarray(((n * 0.5 + 0.5) * 255 + 0.5).astype(np.uint8), "RGB").save(os.path.join(where, "turf_detail_n.png"))
print("배율 평균", (out[..., :3].mean((0, 1)) * 3).round(3), "풀 비율", g.mean().round(3))

if len(sys.argv) > 1:
    # 지면색을 곱해 실제 보일 색으로 본다
    ground = np.array((0.17, 0.21, 0.085))
    img = np.clip(out[..., :3] * 3 * ground, 0, 1) ** (1 / 2.2)
    Image.fromarray((img * 255).astype(np.uint8)).save(sys.argv[1])
