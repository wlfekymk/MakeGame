#!/usr/bin/env python3
"""건축 부품 전용 텍스처(build_wood, build_reed, build_stone_a/b, build_steel_a/b, build_marble_a/b)와 노멀맵을 만든다.

한 장이 실제 2.5m x 2.5m다(2048px, 1m = 819px). 색과 때, 틈의 그늘까지 그림에 넣으므로 머티리얼 색은 흰색으로 둔다.
어느 자리에 무엇이 있는지는 아래 LAYOUT이 단일 소스이고, Tools/blender/units/buildparts.py가 그대로 읽는다.
돌, 강철, 대리석 벽의 높낮이는 heights()로 돌려줘 모델의 울퉁불퉁함도 같은 그림에서 나온다.

사용법: python3 Tools/textures/make_building_atlas.py [이름...]   (필요: numpy, pillow)
"""
import hashlib
import os
import sys

import numpy as np
from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(ROOT, "Assets/_Project/Resources/Textures")
SIZE = 2.5
N = 2048
PX = N / SIZE

# 자리: (x0, y0, 폭, 높이) 미터. y는 아래에서 위로.
LAYOUT = {
    "planks": [(0.205 * i, 0.0, 0.20, 2.5) for i in range(5)],
    "logs": [(1.03 + 0.285 * i, 0.0, 0.28, 2.5) for i in range(2)],
    "thatch": (1.605, 0.0, 0.52, 2.5),
    "rope": (2.13, 0.0, 0.10, 2.5),
    "ends": [(2.24, 0.255 * i, 0.25, 0.25) for i in range(4)],
    "iron": (2.24, 1.05, 0.25, 1.45),
    "wall": (0.0, 0.0, 2.0, 2.5),
    "trim": (2.02, 0.0, 0.30, 2.5),
    "plain": (2.34, 0.0, 0.16, 2.5),
    "floor": (0.0, 0.5, 2.0, 2.0),
    "tread": (0.0, 0.0, 2.0, 0.48),
    # build_reed: 대나무, 엮은 야자잎, 돛천
    "culms": [(0.285 * i, 0.0, 0.28, 2.5) for i in range(3)],
    "weave": (0.86, 0.0, 0.80, 2.5),
    "cloth": (1.665, 0.0, 0.62, 2.5),
    "reed_rope": (2.29, 0.0, 0.10, 2.5),
    "culm_end": (2.395, 0.0, 0.10, 0.10),
}
CULM_NODES = [(0.17, 0.52, 0.88, 1.23, 1.60, 1.95, 2.31), (0.30, 0.63, 0.98, 1.36, 1.71, 2.08, 2.40), (0.08, 0.45, 0.80, 1.14, 1.52, 1.86, 2.22)]


# ── 공통 ─────────────────────────────────────────────────────────────────────
def noise(rng, h, w, fy, fx, octaves=4, gain=0.5):
    """이어지는 노이즈(평균 0, 표준편차 약 1). fy, fx는 1m당 물결 수다."""
    out = np.zeros((h, w), np.float32)
    ky, kx = np.fft.fftfreq(h) * PX, np.fft.rfftfreq(w) * PX
    amp = 1.0
    for o in range(octaves):
        s = 2.0 ** o
        g = np.exp(-((kx[None] / (fx * s)) ** 2 + (ky[:, None] / (fy * s)) ** 2))
        x = np.fft.irfft2(np.fft.rfft2(rng.standard_normal((h, w))) * g, (h, w))
        out += amp * (x - x.mean()) / (x.std() + 1e-9)
        amp *= gain
    return out / out.std()


def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def grid(w, h):
    """폭 w, 높이 h(m) 칸의 x, y 좌표(m). y는 위로 갈수록 크다."""
    nx, ny = int(round(w * PX)), int(round(h * PX))
    x = (np.arange(nx) + 0.5) / PX
    y = (ny - np.arange(ny) - 0.5) / PX
    return np.meshgrid(x, y)


def rgb(*c):
    return np.array(c, np.float32)


def shade(base, tone):
    return base[None, None] * tone[..., None] if base.ndim == 1 else base * tone[..., None]


def blur(a, r):
    """주파수 공간 흐림(가장자리 이어짐). r은 m."""
    ky, kx = np.fft.fftfreq(a.shape[0]) * PX, np.fft.rfftfreq(a.shape[1]) * PX
    g = np.exp(-2 * (np.pi * r) ** 2 * (kx[None] ** 2 + ky[:, None] ** 2))
    return np.fft.irfft2(np.fft.rfft2(a) * g, a.shape)


def cavity(h, r=0.012, k=1.0):
    """둘레보다 낮은 곳은 어둡게, 튀어나온 모서리는 조금 밝게. h는 m."""
    d = h - blur(h, r)
    return np.clip(1 + d * k * 55, 0.35, 1.18)


class Atlas:
    """2.5m 한 장. 칸마다 색과 높이(m)를 채운 뒤 색, 노멀을 저장한다."""

    def __init__(self, fill):
        self.color = np.ones((N, N, 3), np.float32) * rgb(*fill)
        self.height = np.zeros((N, N), np.float32)

    def put(self, rect, color, height):
        x0, y0, _, _ = rect
        h, w = height.shape
        c = int(round(x0 * PX))
        b = N - int(round(y0 * PX))
        r = max(0, b - h)
        w = min(w, N - c)
        self.color[r:b, c:c + w] = color[-(b - r):, :w]
        self.height[r:b, c:c + w] = height[-(b - r):, :w]

    def save(self, name, strength=1.0):
        Image.fromarray((np.clip(self.color, 0, 1) * 255 + 0.5).astype(np.uint8)).save(os.path.join(OUT, name + ".png"))
        h = self.height * PX * strength
        dx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * 0.5
        dy = (np.roll(h, 1, 0) - np.roll(h, -1, 0)) * 0.5
        n = np.stack([-dx, -dy, np.ones_like(dx)], -1)
        n /= np.linalg.norm(n, axis=-1, keepdims=True)
        Image.fromarray(((n * 0.5 + 0.5) * 255 + 0.5).astype(np.uint8)).save(os.path.join(OUT, name + "_n.png"))
        for src, dst in (("metal", name), ("metal_n", name + "_n")):
            meta = os.path.join(OUT, dst + ".png.meta")
            if os.path.exists(meta):
                continue
            text = open(os.path.join(OUT, src + ".png.meta"), encoding="utf-8").read()
            old = text.split("guid: ", 1)[1][:32]
            text = text.replace(old, hashlib.md5(("LostSurvivor/tex/" + dst).encode()).hexdigest())
            for a in ("512", "256", "1024"):
                text = text.replace("maxTextureSize: " + a, "maxTextureSize: 2048")
            open(meta, "w", encoding="utf-8", newline="\n").write(text)


def splash(rng, c, Y, top=0.30, k=0.82, soil=(0.215, 0.165, 0.115)):
    """땅에 닿는 아래쪽의 흙때와 튄 빗물 자국. 그림의 아래 끝이 벽의 바닥이다."""
    s = Y.shape
    edge = top * np.clip(0.55 + 0.22 * noise(rng, *s, 1.2, 5, 4), 0.1, 1.2)
    m = smooth(1.0, 0.0, Y / edge) ** 1.3 * k
    spots = smooth(1.3, 1.9, noise(rng, *s, 55, 55, 2)) * smooth(1.7, 0.4, Y / edge) * 0.35
    line = np.exp(-((Y - edge * 0.95) / 0.006) ** 2) * 0.16          # 물이 말라붙은 줄
    m = np.clip(m + spots + line, 0, 0.8)[..., None]
    return c * (1 - m) + np.array(soil, np.float32) * (0.80 + 0.35 * np.clip(c.mean(-1, keepdims=True) / 0.4, 0, 1.5)) * m


# ── 나무 ─────────────────────────────────────────────────────────────────────
def grain(rng, X, Y, knots, center, tilt):
    """통나무를 켠 단면. 나이테 중심에서 잰 거리로 결을 만들고, 옹이 둘레에서 결이 휜다."""
    h, w = X.shape
    bend = noise(rng, h, w, 0.5, 0.4, 2) * 0.010 + noise(rng, h, w, 2.5, 4, 3) * 0.0016
    x, y = X + bend, Y
    knot = np.zeros_like(X)
    for kx, ky, r in knots:
        d = np.hypot(X - kx, (Y - ky) * 0.42)
        x = x + np.sign(X - kx + 1e-5) * r * 1.3 * np.exp(-(d / (r * 1.9)) ** 2)
        knot = np.maximum(knot, smooth(r * 1.15, r * 0.80, np.hypot(X - kx, (Y - ky) * 0.8)))
    radius = np.sqrt((x - center) ** 2 + (0.022 + tilt * (y - 1.2)) ** 2)
    ring = radius * 150 + noise(rng, h, w, 0.8, 14, 2) * 0.22
    saw = ring % 1.0
    late = smooth(0.35, 0.95, saw) * (1 - smooth(0.95, 1.0, saw))
    fibre = noise(rng, h, w, 5, 330, 2)
    pores = np.clip(noise(rng, h, w, 14, 420, 1) - 1.2, 0, 2)
    return late, fibre, pores, knot


def plank(rng, w, h, tone):
    """켠 널 한 장: 나이테 결, 옹이, 갈라짐, 볕에 바랜 회색, 못 자국의 녹물, 닳은 가장자리."""
    X, Y = grid(w, h)
    knots = [(rng.uniform(0.04, w - 0.04), rng.uniform(0.15, h - 0.15), rng.uniform(0.008, 0.019)) for _ in range(rng.integers(3, 6))]
    late, fibre, pores, knot = grain(rng, X, Y, knots, rng.uniform(-0.05, w + 0.05), rng.uniform(-0.03, 0.03))
    fresh, dark, grey = rgb(0.500, 0.385, 0.265), rgb(0.265, 0.185, 0.120), rgb(0.470, 0.440, 0.395)
    weather = smooth(-1.0, 1.4, noise(rng, *X.shape, 0.9, 3.5, 4) + tone * 1.2)
    base = fresh * (1 - weather[..., None] * 0.78) + grey * weather[..., None] * 0.78
    c = base * (1 - late[..., None] * 0.36) + dark * late[..., None] * 0.36
    c = c * (1 + fibre[..., None] * 0.055 - pores[..., None] * 0.13)
    c = c * (1 - knot[..., None] * 0.62) + rgb(0.20, 0.115, 0.065) * knot[..., None] * 0.62
    c = c * (0.90 + 0.10 * tone + 0.06 * rng.random() + noise(rng, *X.shape, 1.2, 3, 4) * 0.045)[..., None]
    crack = np.zeros_like(X)
    for _ in range(rng.integers(3, 6)):
        cx, top = rng.uniform(0.02, w - 0.02), rng.random() < 0.5
        L = rng.uniform(0.12, 0.6)
        mid = rng.uniform(0.3, h - 0.3)
        along = (h - Y if top else Y) if rng.random() < 0.6 else np.abs(Y - mid)
        line = np.abs(X - cx - noise(rng, h := X.shape[0], X.shape[1], 1.5, 0.1, 3) * 0.0024)
        wid = 0.0016 * np.clip(1 - along / L, 0, 1) ** 0.6
        crack = np.maximum(crack, smooth(wid + 0.0009, wid * 0.4, line) * (along < L))
        h = SIZE
    edge = np.minimum(X, w - X)
    worn = smooth(0.010, 0.0, edge + noise(rng, *X.shape, 8, 20, 3) * 0.0016)
    stain = np.zeros_like(X)
    for ny in (0.45, 1.25, 2.05):
        for nx in (w * 0.28, w * 0.72):
            d = np.hypot(X - nx, Y - ny)
            stain = np.maximum(stain, np.exp(-((X - nx) / 0.006) ** 2) * smooth(-0.13, 0.0, Y - ny) * (Y < ny) * 0.8)
            stain = np.maximum(stain, np.exp(-(d / 0.011) ** 2))
    c = c * (1 - crack[..., None] * 0.78) * (1 - worn[..., None] * 0.34) * (1 - stain[..., None] * rgb(0.28, 0.40, 0.48))
    c = splash(np.random.default_rng(int(tone * 100) + 900), c, Y)
    hgt = -late * 0.00055 + fibre * 0.00011 - pores * 0.00022 - crack * 0.0030 - worn * 0.0011 + knot * 0.0006
    return np.clip(c, 0, 1), hgt


def log(rng, w, h):
    """껍질을 벗긴 통나무를 편 그림. 남은 속껍질, 마른 갈라짐, 옹이. 좌우가 이어진다."""
    X, Y = grid(w, h)
    s = X.shape
    fibre = noise(rng, *s, 2.2, 190, 3)
    long = noise(rng, *s, 0.7, 16, 4)
    bark = smooth(0.95, 1.45, noise(rng, *s, 2.0, 7, 5))
    c = rgb(0.445, 0.345, 0.245) * (1 + fibre * 0.075 + long * 0.075)[..., None]
    grey = smooth(-0.6, 1.4, noise(rng, *s, 1.0, 4, 4))
    c = c * (1 - 0.45 * grey[..., None]) + rgb(0.50, 0.455, 0.40) * (1 + fibre * 0.06)[..., None] * 0.45 * grey[..., None]
    crack_f = noise(rng, *s, 1.1, 34, 2)
    crack = smooth(0.16, 0.02, np.abs(crack_f)) * smooth(0.5, 1.2, noise(rng, *s, 1.2, 9, 2))
    rough = noise(rng, *s, 22, 60, 3)
    bc = rgb(0.255, 0.180, 0.125) * (1 + rough * 0.20)[..., None]
    c = c * (1 - bark[..., None] * 0.85) + bc * bark[..., None] * 0.85
    hgt = fibre * 0.00025 + long * 0.0007 - crack * 0.0040 + bark * (0.0022 + rough * 0.0005)
    for _ in range(7):
        kx, ky, r = rng.uniform(0, w), rng.uniform(0.05, h), rng.uniform(0.010, 0.020)
        dx = (X - kx + w / 2) % w - w / 2
        d = np.hypot(dx, (Y - ky) * 0.72)
        k = smooth(r * 1.1, r * 0.75, d)
        ring = 0.5 + 0.5 * np.sin(d * 900)
        c = c * (1 - k[..., None]) + rgb(0.235, 0.145, 0.085) * (0.8 + 0.35 * ring)[..., None] * k[..., None]
        hgt = hgt + 0.0045 * np.exp(-(d / (r * 1.6)) ** 2)
    c = c * (1 - crack[..., None] * 0.70) * cavity(hgt, 0.006, 0.6)[..., None]
    return np.clip(splash(np.random.default_rng(907), c, Y, 0.30), 0, 1), hgt


def thatch(rng, w, h):
    """세로로 겹겹이 쌓은 마른 잎. 가는 줄기를 한 올씩 얹어 그린다. 아래로 갈수록 끝이 어둡다."""
    ny, nx = int(round(h * PX)), int(round(w * PX))
    c = np.ones((ny, nx, 3), np.float32) * rgb(0.16, 0.115, 0.07)
    hgt = np.zeros((ny, nx), np.float32)
    tones = [rgb(0.68, 0.545, 0.335), rgb(0.60, 0.465, 0.275), rgb(0.50, 0.395, 0.25), rgb(0.72, 0.61, 0.42), rgb(0.43, 0.335, 0.215), rgb(0.55, 0.49, 0.38)]
    n = 9000
    for i in range(n):
        L = int(rng.uniform(0.18, 0.55) * PX)
        wd = rng.uniform(1.6, 5.2)
        x0, y0 = rng.uniform(0, nx), rng.integers(-L // 2, ny)
        t = np.arange(L)
        lean, curve = rng.normal(0, 0.055), rng.normal(0, 0.00012)
        xs = x0 + lean * t + curve * t * t
        ys = (y0 + t) % ny
        k = tones[rng.integers(len(tones))] * rng.uniform(0.72, 1.14)
        lift = i / n * 0.006
        for o in range(-int(wd), int(wd) + 1):
            f = o / wd
            if abs(f) > 1:
                continue
            xi = np.round(xs + o * np.clip((L - t) / (L * 0.15), 0.15, 1)).astype(int) % nx
            p = np.sqrt(1 - f * f)
            c[ys, xi] = k * (0.62 + 0.42 * p) * (1.0 - 0.10 * f)
            hgt[ys, xi] = lift + 0.0016 * p
    c = c * cavity(hgt, 0.008, 0.55)[..., None]
    c *= (1 + noise(rng, ny, nx, 1.5, 5, 3) * 0.06)[..., None]
    return np.clip(c, 0, 1), hgt


def rope(rng, w, h):
    """나란히 감은 노끈. u가 둘레, v가 감긴 줄 방향으로 한 줄 폭이 0.0125m다."""
    X, Y = grid(w, h)
    row = Y / 0.0125
    p = np.sqrt(np.clip(1 - (2 * (row % 1) - 1) ** 2, 0, 1))
    tw = (X / 0.0125 * 1.0 + (row % 1) * 1.1 + np.floor(row) * 0.37) % 1
    st = np.sqrt(np.clip(1 - (2 * tw - 1) ** 2, 0, 1))
    fib = noise(rng, *X.shape, 160, 160, 2)
    tone = 0.30 + 0.70 * p ** 0.7 * (0.5 + 0.5 * st) + fib * 0.07
    c = rgb(0.665, 0.545, 0.370) * tone[..., None] * (1 + noise(rng, *X.shape, 5, 5, 3) * 0.08)[..., None]
    return np.clip(c, 0, 1), 0.0045 * p * (0.6 + 0.4 * st)


def end_grain(rng, w, h):
    """톱으로 자른 마구리: 나이테와 방사 갈라짐."""
    X, Y = grid(w, h)
    cx, cy = w / 2 + rng.uniform(-0.02, 0.02), h / 2 + rng.uniform(-0.02, 0.02)
    a = np.arctan2(Y - cy, X - cx)
    r = np.hypot(X - cx, Y - cy) * (1 + 0.06 * np.sin(a * 2 + rng.uniform(0, 6)) + 0.03 * np.sin(a * 5)) + noise(rng, *X.shape, 12, 12, 2) * 0.0008
    ring = smooth(0.4, 0.95, (r * 190) % 1)
    crack = np.zeros_like(X)
    for _ in range(5):
        b = rng.uniform(-np.pi, np.pi)
        d = np.abs((a - b + np.pi) % (2 * np.pi) - np.pi + noise(rng, *X.shape, 14, 14, 2) * 0.03) * r
        crack = np.maximum(crack, smooth(0.0016, 0.0004, d) * smooth(0.004, 0.02, r) * smooth(rng.uniform(0.07, 0.13), 0.03, r))
    c = rgb(0.60, 0.45, 0.30) * (1 - ring * 0.30 + noise(rng, *X.shape, 60, 60, 2) * 0.05)[..., None]
    c = c * (1 - 0.30 * smooth(0.07, 0.125, r))[..., None] * (1 - crack * 0.75)[..., None] * (1 + noise(rng, *X.shape, 4, 4, 3) * 0.08)[..., None]
    return np.clip(c, 0, 1), -ring * 0.0004 - crack * 0.003


def iron(rng, w, h):
    """두드려 편 검은 쇠. 띠쇠, 못, 경첩에 쓴다."""
    X, _ = grid(w, h)
    dent = noise(rng, *X.shape, 22, 22, 2)
    rust = smooth(0.4, 1.6, noise(rng, *X.shape, 7, 7, 5))
    c = rgb(0.205, 0.200, 0.200) * (1 + dent * 0.10)[..., None]
    c = c * (1 - rust[..., None] * 0.65) + rgb(0.36, 0.20, 0.115) * (1 + noise(rng, *X.shape, 60, 60, 2) * 0.16)[..., None] * rust[..., None] * 0.65
    return np.clip(c, 0, 1), dent * 0.0007 + rust * 0.0004


def make_wood():
    rng = np.random.default_rng(41)
    a = Atlas((0.42, 0.32, 0.22))
    for i, r in enumerate(LAYOUT["planks"]):
        a.put(r, *plank(rng, r[2] + 0.005, r[3], (-0.7, 0.4, -0.1, 0.9, 0.1)[i]))
    for r in LAYOUT["logs"]:
        a.put(r, *log(rng, r[2] + 0.005, r[3]))
    r = LAYOUT["thatch"]
    a.put(r, *thatch(rng, r[2] + 0.005, r[3]))
    a.put(LAYOUT["rope"], *rope(rng, LAYOUT["rope"][2] + 0.01, 2.5))
    for r in LAYOUT["ends"]:
        a.put(r, *end_grain(rng, r[2] + 0.01, r[3]))
    a.put(LAYOUT["iron"], *iron(rng, 0.26, 1.45))
    a.save("build_wood", 1.0)


# ── 대나무, 잎, 천 ───────────────────────────────────────────────────────────
def culm(rng, w, h, nodes, tone):
    """대나무 줄기를 편 그림. 마디의 테와 흰 가루, 마디 사이의 옅은 줄, 마른 얼룩. 좌우가 이어진다."""
    X, Y = grid(w, h)
    s = X.shape
    fibre = noise(rng, *s, 1.2, 240, 2)
    blotch = noise(rng, *s, 1.6, 7, 4)
    dry = smooth(-0.9, 1.2, noise(rng, *s, 0.8, 3.5, 3) + tone)[..., None]
    c = rgb(0.395, 0.375, 0.205) * (1 - dry) + rgb(0.580, 0.475, 0.285) * dry
    c = c * (1 + fibre * 0.050 + blotch * 0.060)[..., None]
    hgt = fibre * 0.00012
    wave = noise(rng, *s, 0.1, 9, 2) * 0.0012
    for n in nodes:
        d = Y - n - wave
        lip = np.exp(-((d - 0.004) / 0.0045) ** 2)
        groove = np.exp(-((d + 0.006) / 0.0030) ** 2)
        powder = np.exp(-((d + 0.022) / 0.016) ** 2) * (0.7 + 0.3 * np.clip(blotch, -1, 1))
        c = c * (1 - 0.62 * groove - 0.20 * np.exp(-((d - 0.013) / 0.006) ** 2))[..., None] * (1 + 0.10 * lip)[..., None]
        c = c * (1 - 0.34 * powder[..., None]) + rgb(0.66, 0.62, 0.50) * 0.34 * powder[..., None]
        hgt = hgt + lip * 0.0045 - groove * 0.0020
    spots = smooth(1.9, 2.4, noise(rng, *s, 26, 40, 3))
    scar = smooth(0.05, 0.01, np.abs(noise(rng, *s, 0.9, 20, 2))) * smooth(1.0, 1.6, noise(rng, *s, 1.4, 8, 2))
    c = c * (1 - spots * 0.34)[..., None] * (1 - scar * 0.50)[..., None]
    return np.clip(splash(np.random.default_rng(911), c, Y, 0.16, 0.6), 0, 1), hgt - scar * 0.0012


def weave(rng, w, h):
    """마른 야자잎을 두 올씩 건너 엮은 거적. 올 폭 0.04m, 가로와 세로의 색이 조금 다르다."""
    X, Y = grid(w, h)
    s = X.shape
    t = 0.04
    X = X + noise(rng, *s, 1.5, 1.5, 2) * 0.0022
    Y2 = Y + noise(rng, *s, 1.5, 1.5, 2) * 0.0022
    i, j = np.floor(X / t).astype(int), np.floor(Y2 / t).astype(int)
    fx, fy = X / t - i, Y2 / t - j
    over = ((i + j) % 4) < 2                                  # 능직: 두 올 위, 두 올 아래
    tone = rng.uniform(0.84, 1.10, (2, 200))
    green = rng.random((2, 200)) < 0.07
    vert = tone[0][i % 200] * over + tone[1][j % 200] * ~over
    gr = green[0][i % 200] * over + green[1][j % 200] * ~over
    f = np.where(over, fx, fy)                                # 올의 폭 방향
    ph = np.where(over, (Y2 / t - i) % 4, (X / t - j - 2) % 4)  # 올이 위로 드러난 구간
    along = np.clip(np.where(ph > 3, ph - 4, ph) / 2, 0, 1)
    arch = np.sin(np.pi * np.clip(0.08 + 0.84 * along, 0, 1))
    edge = np.minimum(f, 1 - f)
    rib = np.exp(-((f - 0.5) / 0.055) ** 2)
    veins = np.where(over, noise(rng, *s, 2, 260, 2), noise(rng, *s, 260, 2, 2))
    gap = smooth(0.075, 0.02, edge)
    c = rgb(0.590, 0.470, 0.285) * (1 - gr[..., None] * 0.7) + rgb(0.42, 0.42, 0.21) * gr[..., None] * 0.7
    c = c * (vert * (0.72 + 0.30 * arch) * (1 + veins * 0.07 + rib * 0.10) * (1 - gap * 0.62))[..., None]
    c = c * (1 + noise(rng, *s, 1.5, 2, 4) * 0.075)[..., None]
    torn = smooth(2.2, 2.6, noise(rng, *s, 9, 9, 3))
    c = c * (1 - torn * 0.45)[..., None]
    hgt = arch * 0.0032 + rib * 0.0006 - gap * 0.0022 + veins * 0.00012
    return np.clip(splash(np.random.default_rng(912), c, Y, 0.24, 0.6), 0, 1), hgt


def cloth(rng, w, h):
    """볕에 바랜 돛천: 굵은 실, 폭을 이은 바느질 줄, 물 얼룩, 덧댄 조각."""
    X, Y = grid(w, h)
    s = X.shape
    k = 2 * np.pi / 0.0052
    warp = np.sin(X * k) * np.sin(Y * k)
    slub = noise(rng, *s, 3, 200, 2) + noise(rng, *s, 200, 3, 2)
    fold = noise(rng, *s, 1.4, 5, 4)
    c = rgb(0.720, 0.650, 0.530) * (1 + warp * 0.040 + slub * 0.030 + fold * 0.045)[..., None]
    ring_f = noise(rng, *s, 1.8, 2.2, 3)
    ring = smooth(0.10, 0.0, np.abs(ring_f - 0.7)) * 0.16 + smooth(0.6, 1.6, ring_f) * 0.13
    c = c * (1 - ring[..., None] * rgb(0.75, 1.0, 1.45))
    hgt = warp * 0.00022 + slub * 0.00012 + fold * 0.0010

    def stitches(d, along, width):
        """d = 바느질 줄까지의 거리, along = 줄을 따라 잰 길이."""
        on = (along / 0.016 % 1) < 0.62
        return np.exp(-(d / 0.0016) ** 2) * on, smooth(width, width * 0.7, np.abs(d))
    for y in (0.62, 1.25, 1.88):
        st1, lap = stitches(Y - y - 0.010, X, 0.020)
        st2, _ = stitches(Y - y + 0.010, X, 0.020)
        st = np.maximum(st1, st2)
        c = c * (1 - 0.10 * lap - 0.18 * np.exp(-((Y - y + 0.021) / 0.002) ** 2))[..., None]
        c = c * (1 - st[..., None] * 0.55) + rgb(0.33, 0.26, 0.17) * st[..., None] * 0.55
        hgt = hgt + lap * 0.0010 - st * 0.0008
    for px, py, pw, ph, tint in ((0.42, 0.86, 0.075, 0.095, rgb(1.0, 0.97, 0.92)), (0.18, 2.12, 0.090, 0.070, rgb(1.0, 0.92, 0.80))):
        d = np.maximum(np.abs(X - px) - pw, np.abs(Y - py) - ph)
        m = smooth(0.001, -0.001, d)
        st = np.exp(-((d + 0.009) / 0.0016) ** 2) * (((X + Y) / 0.016 % 1) < 0.6)
        c = c * (1 - m[..., None]) + c * tint * 0.92 * m[..., None]
        c = c * (1 - 0.35 * np.exp(-(d / 0.0018) ** 2))[..., None] * (1 - st * 0.45)[..., None]
        hgt = hgt + m * 0.0010
    return np.clip(c, 0, 1), hgt


def culm_end(rng, w, h):
    """대나무 마구리: 두꺼운 벽과 어두운 속."""
    X, Y = grid(w, h)
    r = np.hypot(X - w / 2, Y - h / 2) / (w / 2)
    hole = smooth(0.70, 0.64, r)
    c = rgb(0.62, 0.52, 0.33) * (1 + noise(rng, *X.shape, 120, 120, 2) * 0.07 - 0.25 * smooth(0.85, 1.0, r))[..., None]
    c = c * (1 - hole[..., None]) + rgb(0.085, 0.060, 0.035) * hole[..., None]
    return np.clip(c, 0, 1), -hole * 0.004


def make_reed():
    rng = np.random.default_rng(43)
    a = Atlas((0.45, 0.36, 0.20))
    for i, r in enumerate(LAYOUT["culms"]):
        a.put(r, *culm(rng, r[2] + 0.005, r[3], CULM_NODES[i], (0.5, 1.2, 0.8)[i]))
    for name, make in (("weave", weave), ("cloth", cloth), ("culm_end", culm_end)):
        r = LAYOUT[name]
        a.put(r, *make(rng, r[2] + (0.005 if name != "culm_end" else 0), r[3]))
    a.put(LAYOUT["reed_rope"], *rope(rng, 0.105, 2.5))
    a.save("build_reed", 1.0)


# ── 쌓은 돌, 판 (칸마다 다른 모양) ───────────────────────────────────────────
def courses(rng, w, h, rows, wmin, wmax, warp, joint, jitter=0.0):
    """줄지어 쌓은 칸. 칸 번호, 칸 가장자리까지 거리(m), 칸 안 좌표. 가로로 이어진다(폭 w)."""
    X, Y = grid(w, h)
    s = X.shape
    Xw = X + noise(rng, *s, 9, 9, 3) * warp
    Yw = Y + noise(rng, *s, 9, 9, 3) * warp
    ident = np.zeros(s, np.int32)
    dist = np.full(s, -1.0, np.float32)
    lx, ly = np.zeros(s, np.float32), np.zeros(s, np.float32)
    n = 0
    for j in range(len(rows) - 1):
        xs = [rng.uniform(0, wmax)]
        while xs[-1] < xs[0] + w - wmin:
            step = rng.uniform(wmin, wmax)
            if xs[0] + w - (xs[-1] + step) < wmin:
                break
            xs.append(xs[-1] + step)
        for i, x0 in enumerate(xs):
            x1 = xs[i + 1] if i + 1 < len(xs) else xs[0] + w
            y0, y1 = rows[j] + rng.uniform(-jitter, jitter) * (j > 0), rows[j + 1] + rng.uniform(-jitter, jitter) * (j < len(rows) - 2)
            cx, cy, hx, hy = (x0 + x1) / 2, (y0 + y1) / 2, (x1 - x0) / 2, (y1 - y0) / 2
            u, v = (Xw - cx + w / 2) % w - w / 2, Yw - cy
            r = min(hx, hy) * rng.uniform(0.15, 0.45) if warp > 0.001 else 0.002
            qx, qy = np.abs(u) - hx + joint + r, np.abs(v) - hy + joint + r
            d = -(np.hypot(np.maximum(qx, 0), np.maximum(qy, 0)) + np.minimum(np.maximum(qx, qy), 0) - r)
            m = d > dist
            n += 1
            dist[m], ident[m], lx[m], ly[m] = d[m], n, u[m], v[m]
    return X, Y, ident, dist, lx, ly, n


def flags(rng, w, h, count, warp, joint):
    """불규칙한 판돌 바닥(이어지는 보로노이)."""
    X, Y = grid(w, h)
    s = X.shape
    Xw, Yw = X + noise(rng, *s, 7, 7, 3) * warp, Y + noise(rng, *s, 7, 7, 3) * warp
    k = int(np.sqrt(count))
    P = np.array([((i + 0.5 + rng.uniform(-0.36, 0.36)) * w / k, (j + 0.5 + rng.uniform(-0.36, 0.36)) * h / k) for i in range(k) for j in range(k)])
    D = []
    for px, py in P:
        D.append(np.hypot((Xw - px + w / 2) % w - w / 2, (Yw - py + h / 2) % h - h / 2))
    D = np.array(D, np.float32)
    o = np.argsort(D, 0)[:2]
    d1, d2 = np.take_along_axis(D, o[:1], 0)[0], np.take_along_axis(D, o[1:2], 0)[0]
    a, b = P[o[0]], P[o[1]]
    gap = np.hypot((a[..., 0] - b[..., 0] + w / 2) % w - w / 2, (a[..., 1] - b[..., 1] + h / 2) % h - h / 2)
    dist = (d2 ** 2 - d1 ** 2) / (2 * gap + 1e-6) - joint
    lx, ly = (Xw - a[..., 0] + w / 2) % w - w / 2, (Yw - a[..., 1] + h / 2) % h - h / 2
    return X, Y, o[0] + 1, dist, lx, ly, len(P)


def rock_face(rng, cells, relief, tones, mortar, rough=1.0, wear=0.018):
    """칸마다 색과 기울기가 다른 돌의 면. (색, 높이 m)"""
    X, Y, ident, dist, lx, ly, n = cells
    s = X.shape
    pick = rng.integers(0, len(tones), n + 1)
    T = np.array(tones, np.float32)[pick] * rng.uniform(0.80, 1.12, (n + 1, 1))
    lift, ax, ay = rng.uniform(0.62, 1.0, n + 1), rng.normal(0, 0.055, n + 1), rng.normal(0, 0.055, n + 1)
    body = smooth(-0.001, wear, dist)
    big, mid, fine = noise(rng, *s, 8, 8, 4), noise(rng, *s, 30, 30, 3), noise(rng, *s, 190, 190, 2)
    pits = np.clip(noise(rng, *s, 70, 70, 2) - 1.35, 0, 2)
    h = body * relief * lift[ident] + body * (ax[ident] * lx + ay[ident] * ly) * rough * 0.8
    h = h + body * rough * (big * 0.0016 + mid * 0.0008 + fine * 0.00016 - pits * 0.0012)
    grit = noise(rng, *s, 120, 120, 2)
    m = dist < 0
    h = np.where(m, grit * 0.0006 + big * 0.0007, h)
    c = T[ident] * (1 + big * 0.075 + mid * 0.05 + fine * 0.045 - pits * 0.16)[..., None]
    speck = np.clip(noise(rng, *s, 260, 260, 1) - 1.5, 0, 1.5)
    c = c * (1 + speck[..., None] * 0.22)
    mc = np.array(mortar, np.float32) * (1 + grit * 0.09 + big * 0.06)[..., None]
    c = np.where(m[..., None], mc, c)
    return c, h


def weather(rng, c, h, Y, lichen=0.5, streak=0.25, moss=0.5):
    """비 자국, 이끼, 지의류로 새 벽 느낌을 지운다."""
    s = Y.shape
    st = np.clip(noise(rng, *s, 0.6, 16, 3), 0, 3) * smooth(0.0, 1.0, noise(rng, *s, 1.0, 1.5, 2) + 0.4)
    c = c * (1 - np.clip(st * streak * 0.32, 0, 0.45))[..., None]
    li = smooth(1.15, 1.5, noise(rng, *s, 9, 9, 5)) * (h > 0.004)
    c = c * (1 - li[..., None] * lichen * 0.6) + rgb(0.66, 0.66, 0.54) * li[..., None] * lichen * 0.6
    low = smooth(0.55, 0.0, Y + noise(rng, *s, 3, 3, 4) * 0.14) + 0.55 * smooth(0.8, 1.7, noise(rng, *s, 3, 3, 5))
    mo = np.clip(low, 0, 1) * smooth(0.004, -0.004, h - blur(h, 0.02) + noise(rng, *s, 40, 40, 2) * 0.0010)
    c = c * (1 - mo[..., None] * moss) + rgb(0.235, 0.275, 0.120) * (1 + noise(rng, *s, 90, 90, 2) * 0.22)[..., None] * mo[..., None] * moss
    return c


def rows_of(rng, h, lo, hi):
    r = [0.0]
    while h - r[-1] > hi * 1.4:
        r.append(r[-1] + rng.uniform(lo, hi))
    r.append(h)
    return r


STONES = [(0.47, 0.445, 0.41), (0.53, 0.495, 0.435), (0.41, 0.405, 0.395), (0.56, 0.515, 0.44), (0.45, 0.415, 0.365), (0.50, 0.49, 0.47)]


def stone_cells(which, rng):
    if which == "wall":
        return courses(rng, 2.0, 2.5, rows_of(rng, 2.5, 0.13, 0.27), 0.17, 0.46, 0.0050, 0.006, 0.016)
    return flags(rng, 2.0, 2.0, 25, 0.0060, 0.007)


def make_stone():
    rng = np.random.default_rng(52)
    a = Atlas((0.46, 0.44, 0.41))
    cells = stone_cells("wall", rng)
    c, h = rock_face(rng, cells, 0.022, STONES, (0.40, 0.375, 0.335))
    c = splash(np.random.default_rng(911), weather(rng, c, h, cells[1]) * cavity(h, 0.010, 0.75)[..., None], cells[1], 0.32, 0.72)
    a.put(LAYOUT["wall"], np.clip(c, 0, 1), h)
    dressed(a, rng, STONES[1:2] + STONES[3:4] + STONES[5:], 0.34)
    a.save("build_stone_a", 0.75)

    b = Atlas((0.46, 0.44, 0.41))
    cells = stone_cells("floor", rng)
    c, h = rock_face(rng, cells, 0.013, STONES, (0.33, 0.30, 0.255), 0.55, 0.012)
    b.put(LAYOUT["floor"], np.clip(weather(rng, c, h, cells[1] + 3, 0.3, 0.0, 0.55) * cavity(h, 0.010, 0.75)[..., None], 0, 1), h)
    x = courses(rng, 2.0, 0.48, [0, 0.16, 0.32, 0.48], 0.45, 0.7, 0.0018, 0.003)
    c, h = rock_face(rng, x, 0.009, STONES, (0.33, 0.30, 0.255), 0.5, 0.010)
    b.put(LAYOUT["tread"], np.clip(c * cavity(h, 0.010, 0.7)[..., None], 0, 1), h)
    dressed(b, rng, STONES, 0.25)
    b.save("build_stone_b", 0.75)


def dressed(a, rng, tones, block):
    """다듬은 돌 띠(trim)와 이음매 없는 돌결(plain)."""
    rows = list(np.arange(0, 2.5 - block * 0.5, block)) + [2.5]
    cells = courses(rng, 0.31, 2.5, rows, 0.31, 0.32, 0.0016, 0.0025)
    c, h = rock_face(rng, cells, 0.010, tones, (0.38, 0.355, 0.315), 0.55, 0.010)
    chisel = noise(rng, *h.shape, 45, 9, 1)
    h = h + chisel * 0.0007
    a.put(LAYOUT["trim"], np.clip(weather(rng, c, h, cells[1] + 3, 0.4, 0.2, 0.2) * cavity(h, 0.010, 0.7)[..., None], 0, 1), h)
    X, Y = grid(0.16, 2.5)
    s = X.shape
    tone, big, fine = noise(rng, *s, 1.2, 1.2, 2), noise(rng, *s, 26, 26, 5, 0.65), noise(rng, *s, 210, 210, 2)
    pits, chis = np.clip(noise(rng, *s, 75, 75, 2) - 1.2, 0, 2), noise(rng, *s, 34, 34, 2)
    c = np.array(tones[0], np.float32) * 0.80 * (0.93 + tone * 0.06 + big * 0.055 + fine * 0.05 - pits * 0.20 + chis * 0.03)[..., None]
    c = c * (1 + tone[..., None] * rgb(0.02, 0.0, -0.03))
    a.put(LAYOUT["plain"], np.clip(c, 0, 1), big * 0.0011 + fine * 0.0002 + chis * 0.0008 - pits * 0.0015)


# ── 강철 ─────────────────────────────────────────────────────────────────────
def steel_face(rng, X, Y, seams_x, seams_y, rivets, rust_amount=1.0, wrap=None):
    """이음매와 리벳이 있는 철판. 녹은 이음매와 리벳에서 번져 아래로 흐른다."""
    s = X.shape
    h = noise(rng, *s, 2.2, 2.2, 3) * 0.0011
    seam = np.zeros(s, np.float32)
    for x in seams_x:
        d = np.abs(X - x) if wrap is None else np.abs((X - x + wrap / 2) % wrap - wrap / 2)
        seam = np.maximum(seam, smooth(0.0040, 0.0012, d))
    for y in seams_y:
        seam = np.maximum(seam, smooth(0.0040, 0.0012, np.abs(Y - y)))
    src, dome = seam * 0.75, np.zeros(s, np.float32)
    for rx, ry in rivets:
        d = np.hypot(X - rx, Y - ry)
        dome = np.maximum(dome, np.sqrt(np.clip(1 - (d / 0.0125) ** 2, 0, 1)))
        src = np.maximum(src, np.exp(-(d / 0.017) ** 2))
    drip = np.zeros(s, np.float32)
    acc = np.zeros(s[1], np.float32)
    for r in range(s[0]):                       # 위에서 아래로 흘러내린 녹물
        acc = np.maximum(acc * 0.9945, src[r])
        drip[r] = acc
    streak = np.clip(0.55 + 0.40 * noise(rng, *s, 0.8, 75, 2), 0, 1.4)
    patch = smooth(2.0, 3.0, noise(rng, *s, 3.2, 3.2, 6))        # 넓은 판은 비우고 이음매와 못 아래에 모은다
    rust = np.clip((src * 0.75 + drip ** 1.4 * streak * 0.72 + patch * 0.60) * rust_amount * (0.75 + 0.30 * noise(rng, *s, 28, 28, 4)), 0, 1)
    mott, brush = noise(rng, *s, 4, 4, 5), noise(rng, *s, 120, 3, 2)
    c = rgb(0.430, 0.445, 0.460) * (1 + mott * 0.040 + brush * 0.018)[..., None]
    scr = np.clip(noise(rng, *s, 2.0, 170, 1) - 2.0, 0, 1) + np.clip(noise(rng, *s, 170, 2.0, 1) - 2.1, 0, 1)
    c = c * (1 + scr[..., None] * 0.35)
    rc = rgb(0.40, 0.215, 0.115) * (1 + noise(rng, *s, 45, 45, 4) * 0.24)[..., None]
    c = c * (1 - rust[..., None]) + rc * rust[..., None]
    c = c * (1 - seam[..., None] * 0.62)
    h = h - seam * 0.0045 + dome * 0.0060 + rust * (0.0004 + noise(rng, *s, 130, 130, 2) * 0.00022) - scr * 0.0003
    return np.clip(c * cavity(h, 0.007, 0.8)[..., None], 0, 1), h


def line_rivets(xs, ys):
    return [(x, y) for x in xs for y in ys]


def make_steel():
    rng = np.random.default_rng(63)
    a = Atlas((0.5, 0.51, 0.52))
    X, Y = grid(2.0, 2.5)
    rv = line_rivets((0.035, 0.965, 1.035, 1.965), np.arange(0.08, 2.5, 0.13)) + line_rivets(np.arange(0.13, 2.0, 0.145), (0.035, 0.905, 0.975, 1.885, 1.955, 2.465))
    a.put(LAYOUT["wall"], *steel_face(rng, X, Y, (0.0, 1.0, 2.0), (0.0, 0.94, 1.92, 2.5), rv))
    X, Y = grid(0.31, 2.5)
    a.put(LAYOUT["trim"], *steel_face(rng, X, Y, (), (), line_rivets((0.05, 0.25), np.arange(0.06, 2.5, 0.16)), 0.85))
    X, Y = grid(0.16, 2.5)
    a.put(LAYOUT["plain"], *steel_face(rng, X, Y, (), (), [], 0.8))
    a.save("build_steel_a", 1.0)

    b = Atlas((0.5, 0.51, 0.52))
    X, Y = grid(2.0, 2.0)
    c, h = steel_face(rng, X, Y, (0, 1.0, 2.0), (0, 1.0, 2.0), line_rivets((0.04, 0.96, 1.04, 1.96), (0.04, 0.5, 0.96, 1.04, 1.5, 1.96)), 0.75)
    b.put(LAYOUT["floor"], *tread_plate(c, h, X, Y))
    X, Y = grid(2.0, 0.48)
    c, h = steel_face(rng, X, Y, (), (), [], 0.75)
    b.put(LAYOUT["tread"], *tread_plate(c, h, X, Y))
    X, Y = grid(0.31, 2.5)
    b.put(LAYOUT["trim"], *steel_face(rng, X, Y, (), (), line_rivets((0.05, 0.25), np.arange(0.06, 2.5, 0.16)), 0.85))
    X, Y = grid(0.16, 2.5)
    b.put(LAYOUT["plain"], *steel_face(rng, X, Y, (), (), [], 1.1))
    b.save("build_steel_b", 1.0)


def tread_plate(c, h, X, Y):
    """미끄럼 방지 무늬. 짧은 돌기가 번갈아 엇갈린다. 돌기 윗면은 신발에 닳아 밝다."""
    p = 0.040
    bump = np.zeros_like(X)
    for ox, oy, s in ((0, 0, 1), (p / 2, p / 2, -1)):
        u, v = (X - ox) % p - p / 2, (Y - oy) % p - p / 2
        q, r = (u + s * v) * 0.7071, (v - s * u) * 0.7071
        bump = np.maximum(bump, smooth(1.0, 0.55, (q / 0.0135) ** 2 + (r / 0.0042) ** 2))
    return np.clip(c * (0.90 + bump * 0.32)[..., None], 0, 1), h + bump * 0.0022


# ── 대리석 ───────────────────────────────────────────────────────────────────
def marble_face(rng, cells, tones, relief, joint_color):
    """갈아 낸 대리석 판. 판마다 결의 방향과 자리가 다르다."""
    X, Y, ident, dist, lx, ly, n = cells
    s = X.shape
    a = rng.uniform(0, np.pi, n + 1)[ident]
    ox, oy = rng.uniform(0, 9, n + 1)[ident], rng.uniform(0, 9, n + 1)[ident]
    w1, w2, w3 = noise(rng, *s, 0.9, 0.9, 6, 0.42), noise(rng, *s, 1.5, 1.5, 6, 0.42), noise(rng, *s, 2.0, 2.0, 5)
    p = np.cos(a) * lx + np.sin(a) * ly
    v1 = np.abs(np.sin((p * 1.5 + ox + w1 * 0.17) * np.pi))
    v2 = np.abs(np.sin(((np.sin(a) * lx - np.cos(a) * ly) * 2.3 + oy + w2 * 0.20) * np.pi))
    thick = np.clip(0.55 + w3 * 0.45, 0, 1.5)
    vein = np.exp(-v1 * 34) * 0.46 * thick + np.exp(-v1 * 7) * 0.13 * thick + np.exp(-v2 * 55) * 0.15 * np.clip(1 - thick, 0, 1)
    T = np.array(tones, np.float32)[rng.integers(0, len(tones), n + 1)] * rng.uniform(0.95, 1.03, (n + 1, 1))
    c = T[ident] * (1 + w2 * 0.018)[..., None]
    c = c * (1 - np.clip(vein, 0, 0.7)[..., None] * rgb(1.0, 0.96, 0.88))
    body = smooth(-0.0005, 0.0045, dist)
    h = body * relief + noise(rng, *s, 3, 3, 2) * 0.00025
    c = np.where((dist < 0)[..., None], np.array(joint_color, np.float32) * (1 + noise(rng, *s, 60, 60, 2) * 0.06)[..., None], c)
    grime = np.clip(noise(rng, *s, 1.1, 9, 4) - 0.6, 0, 2) * 0.045
    return np.clip(c * (1 - grime)[..., None] * cavity(h, 0.007, 0.6)[..., None], 0, 1), h


WHITE = [(0.80, 0.79, 0.765), (0.78, 0.775, 0.76), (0.805, 0.79, 0.755)]    # 한낮에 하얗게 날아가지 않게 sRGB 215 아래


def make_marble():
    rng = np.random.default_rng(74)
    a = Atlas((0.86, 0.85, 0.83))
    cells = courses(rng, 2.0, 2.5, [0, 0.5, 1.0, 1.5, 2.0, 2.5], 0.72, 1.0, 0, 0.0018)
    a.put(LAYOUT["wall"], *marble_face(rng, cells, WHITE, 0.005, (0.52, 0.50, 0.465)))
    for at, name in ((a, "a"), (None, "b")):
        if at is None:
            at = Atlas((0.86, 0.85, 0.83))
            cells = courses(rng, 2.0, 2.0, [0, 0.5, 1.0, 1.5, 2.0], 0.5, 0.501, 0, 0.0012)
            X, Y, ident, dist, lx, ly, n = square_tiles(2.0, 0.5, 0.0012)
            c, h = marble_face(rng, (X, Y, ident, dist, lx, ly, n), WHITE, 0.0018, (0.48, 0.46, 0.43))
            dark = ((np.floor(X / 0.5) + np.floor(Y / 0.5)) % 2)[..., None] * (dist > 0)[..., None]
            c = c * (1 - dark * rgb(0.50, 0.505, 0.50)) + dark * (1 - c) * 0.10
            at.put(LAYOUT["floor"], np.clip(c, 0, 1), h)
            cells = courses(rng, 2.0, 0.48, [0, 0.16, 0.32, 0.48], 1.9, 2.0, 0, 0.0015)
            at.put(LAYOUT["tread"], *marble_face(rng, cells, WHITE, 0.002, (0.5, 0.48, 0.45)))
        cells = courses(rng, 0.31, 2.5, [0, 0.62, 1.25, 1.88, 2.5], 0.31, 0.32, 0, 0.0008)
        at.put(LAYOUT["trim"], *marble_face(rng, cells, [(0.745, 0.735, 0.71)], 0.002, (0.55, 0.53, 0.5)))
        cells = courses(rng, 0.16, 2.5, [0, 2.5], 0.16, 0.17, 0, -0.02)
        at.put(LAYOUT["plain"], *marble_face(rng, cells, [(0.765, 0.755, 0.735)], 0.0, (0.55, 0.53, 0.5)))
        at.save("build_marble_" + name, 0.8)


def square_tiles(w, t, joint):
    X, Y = grid(w, w)
    i, j = np.floor(X / t).astype(int), np.floor(Y / t).astype(int)
    k = int(round(w / t))
    lx, ly = X - (i + 0.5) * t, Y - (j + 0.5) * t
    return X, Y, i * k + j + 1, t / 2 - np.maximum(np.abs(lx), np.abs(ly)) - joint, lx, ly, k * k


MAKERS = {"wood": make_wood, "reed": make_reed, "stone": make_stone, "steel": make_steel, "marble": make_marble}

if __name__ == "__main__":
    for name in sys.argv[1:] or MAKERS:
        MAKERS[name]()
        print("ATLAS", name)
