#!/usr/bin/env python3
"""
가라앉은 배의 그림 두 벌(이음매 없이 되풀이, 한 장이 2.5m).

    python3 Tools/textures/make_wreck.py

wreck_hull = 녹슨 선체 철판(이은 자리, 리벳, 흘러내린 녹물, 따개비와 물때), wreck_paint = 벗겨진 옅은 칠 아래로 드러난 녹.
각각 _n(노멀, 초록 = 위쪽)이 함께 나온다. 모델은 Tools/blender/units/shipwreck.py.
"""
import os

import numpy as np
from PIL import Image

N = 1024
OUT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../Assets/_Project/Resources/Textures"))
rng = np.random.default_rng(1928)


def noise(fx, fy, octaves=4, gain=0.55):
    """이어지는 잡음(0~1). fx, fy = 한 장 안의 칸 수."""
    out, amp, tot = np.zeros((N, N)), 1.0, 0.0
    for o in range(octaves):
        a, b = fy * 2 ** o, fx * 2 ** o
        if max(a, b) > N // 2:
            break
        g = rng.random((a, b))
        y, x = np.arange(N) * a / N, np.arange(N) * b / N
        y0, x0 = y.astype(int), x.astype(int)
        ty, tx = (y - y0)[:, None], (x - x0)[None]
        ty, tx = ty * ty * (3 - 2 * ty), tx * tx * (3 - 2 * tx)
        G = lambda i, j: g[np.ix_((y0 + i) % a, (x0 + j) % b)]
        out += amp * ((G(0, 0) * (1 - tx) + G(0, 1) * tx) * (1 - ty) + (G(1, 0) * (1 - tx) + G(1, 1) * tx) * ty)
        tot += amp
        amp *= gain
    out /= tot
    return (out - out.min()) / (out.max() - out.min())


def step(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def mix(a, b, t):
    return a + (np.asarray(b, float) - a) * t[..., None]


def drip(mask, length):
    """mask에서 아래로 흐르는 자국. 그림의 아래 = 행이 늘어나는 쪽."""
    out, cur = mask.copy(), mask.copy()
    keep = 1 - 1 / length
    for _ in range(2):
        for r in range(N):
            cur[r] = np.maximum(mask[r], cur[r - 1] * keep)
        out = np.maximum(out, cur)
    return out


def dots(count, r0, r1):
    """둥근 돌기(따개비)의 높이와 안쪽 구멍."""
    h = np.zeros((N, N))
    for _ in range(count):
        r = rng.uniform(r0, r1)
        cx, cy = rng.integers(N, size=2)
        k = int(r + 2)
        ys, xs = np.mgrid[-k:k + 1, -k:k + 1]
        d = np.hypot(xs, ys) / r
        cone = np.clip(1.25 * (1 - d), 0, 1) - 0.9 * np.clip(1 - d / 0.38, 0, 1)
        ij = np.ix_((cy + np.arange(-k, k + 1)) % N, (cx + np.arange(-k, k + 1)) % N)
        h[ij] = np.maximum(h[ij], cone)
    return np.clip(h, 0, 1)


def save(name, col, h, strength):
    col = col + (col.mean(2, keepdims=True) - col) * 0.22                   # 물속에 오래 있던 녹은 덜 붉다
    col = np.clip(col, 0, 1) ** 0.82                                         # 깊은 곳은 어두우므로 밝게 굽는다
    dx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * strength
    dy = (np.roll(h, 1, 0) - np.roll(h, -1, 0)) * strength
    n = np.dstack([-dx, -dy, np.ones_like(h)])
    n /= np.linalg.norm(n, axis=2, keepdims=True)
    Image.fromarray((np.clip(col, 0, 1) * 255).astype(np.uint8)).save(os.path.join(OUT, name + ".png"))
    Image.fromarray(((n * 0.5 + 0.5) * 255).astype(np.uint8)).save(os.path.join(OUT, name + "_n.png"))


def rust(base):
    big, mid, fine = noise(3, 3, 5), noise(9, 9, 5), noise(40, 40, 4)
    c = np.ones((N, N, 3)) * base
    c = mix(c, (0.30, 0.150, 0.075), step(0.35, 0.75, big) * 0.85)
    c = mix(c, (0.42, 0.215, 0.090), step(0.55, 0.85, mid) * 0.55)
    c = mix(c, (0.085, 0.060, 0.050), step(0.62, 0.9, noise(6, 6, 5)) * 0.7)
    return c * (0.78 + 0.44 * fine[..., None]), big, mid, fine


def seams():
    """이은 자리 홈, 겹친 턱, 리벳. 가로 이음 둘, 세로 이음은 줄마다 어긋난다."""
    yy, xx = np.mgrid[0:N, 0:N]
    h = np.zeros((N, N))
    line = np.zeros((N, N))
    riv = np.zeros((N, N))
    half = N // 2
    for r in range(2):
        d = (yy - r * half) % N
        h += np.where(d < half, 0.35 * r, 0) * 0.0 + np.exp(-((d - 5) / 3.0) ** 2) * -0.6 + np.where(d < 34, 0.35, 0) * (d > 6)
        line = np.maximum(line, np.exp(-((d - 5) / 3.5) ** 2))
        for x in range(0, N, 64):
            q = np.hypot((xx - x - 32 + half) % N - half, d - 20)
            riv = np.maximum(riv, np.clip(1 - (q / 8.5) ** 2, 0, 1))
        x0 = 300 if r else 780
        band = d < half
        e = (xx - x0 + half) % N - half
        h += np.exp(-(e / 3.0) ** 2) * -0.6 * band
        line = np.maximum(line, np.exp(-(e / 3.5) ** 2) * band)
        for y in range(48, half - 20, 64):
            for s in (-18, 18):
                q = np.hypot(e - s, d - y - 16)
                riv = np.maximum(riv, np.clip(1 - (q / 8.5) ** 2, 0, 1))
    return h, line, riv


def hull():
    c, big, mid, fine = rust((0.20, 0.115, 0.075))
    h, line, riv = seams()
    old = step(0.60, 0.72, noise(5, 5, 6)) * step(0.35, 0.6, fine)          # 남은 옛 칠
    c = mix(c, (0.13, 0.16, 0.17), old * 0.75)
    run = drip(np.clip(line * step(0.45, 0.8, noise(30, 2, 3)) + riv * 0.5 * step(0.5, 0.8, noise(24, 24, 2)), 0, 1), 150)
    c = mix(c, (0.40, 0.19, 0.07), np.clip(run - line * 0.4, 0, 1) * 0.55)
    c *= (1 - 0.55 * line)[..., None]
    slime = step(0.52, 0.80, noise(4, 4, 6))
    c = mix(c, np.array((0.115, 0.150, 0.075)) * 1.0, slime * 0.70)
    bar = dots(520, 5, 13) * step(0.40, 0.62, noise(5, 5, 4))
    c = mix(c, (0.52, 0.50, 0.43), np.clip(bar * 1.5, 0, 1) * 0.85)
    c = mix(c, (0.47, 0.44, 0.38), step(0.72, 0.9, noise(7, 7, 5)) * 0.25)   # 내려앉은 모래먼지
    save("wreck_hull", c, h * 0.9 + riv * 1.6 + mid * 1.2 + fine * 0.9 + bar * 2.6 - old * 0.3, 1.5)


def paint():
    c, big, mid, fine = rust((0.23, 0.130, 0.080))
    h, line, riv = seams()
    p = noise(5, 5, 6) * 0.65 + noise(26, 26, 4) * 0.35
    p = (p - p.min()) / (p.max() - p.min())
    coat = 1 - step(0.52, 0.56, p + line * 0.22)
    lift = step(0.44, 0.52, p) * coat                                       # 떨어지기 직전에 들뜬 가장자리
    col = np.ones((N, N, 3)) * (0.40, 0.455, 0.415)
    col = mix(col, (0.30, 0.36, 0.30), step(0.4, 0.8, noise(4, 4, 5)) * 0.7)
    col *= (0.86 + 0.24 * noise(60, 60, 3))[..., None]
    c = c * (1 - coat[..., None]) + col * coat[..., None]
    run = drip(((1 - coat) * (np.roll(coat, -3, 0)) > 0.3).astype(float) * step(0.35, 0.8, noise(60, 3, 2)), 190)
    c = mix(c, (0.36, 0.18, 0.075), run * coat * 0.62)
    c *= (1 - 0.40 * line)[..., None]
    c = mix(c, (0.13, 0.165, 0.09), step(0.60, 0.86, noise(3, 3, 6)) * 0.55)
    save("wreck_paint", c, h * 0.6 + riv * 1.2 + coat * 1.4 + lift * 0.9 + fine * 0.6 * (1 - coat) + mid * 0.4, 1.5)


def metas():
    """메타가 없을 때만 만든다. guid는 파일 이름에서 정해져 다시 만들어도 같다."""
    import uuid
    for name, like in (("wreck_hull", "build_station"), ("wreck_paint", "build_station"), ("wreck_hull_n", "build_station_n"), ("wreck_paint_n", "build_station_n")):
        path = os.path.join(OUT, name + ".png.meta")
        if os.path.exists(path):
            continue
        with open(os.path.join(OUT, like + ".png.meta"), encoding="utf-8") as f:
            text = f.read().split("\n")
        text[1] = "guid: " + uuid.uuid5(uuid.NAMESPACE_URL, "makegame/" + name + ".png").hex
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            f.write("\n".join(text))


if __name__ == "__main__":
    hull()
    paint()
    metas()
