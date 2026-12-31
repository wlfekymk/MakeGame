#!/usr/bin/env python3
"""
시설(제작대, 용광로, 베틀, 훈연기, 물증류기, 밭)에만 쓰는 재질 한 장: build_station(+_n), 숯불의 빛 build_station_e.

나무, 통나무, 노끈, 쇠, 이엉은 build_wood를, 돌은 build_stone_a를 그대로 쓴다. 여기에는 거기 없는 것만 있다.
1.25m 한 장이고 1m당 화소 수는 건축 그림과 같다. LAYOUT이 자리의 단일 소스이며 Tools/blender/units/stations.py가 읽는다.

사용법: python3 Tools/textures/make_station_atlas.py   (필요: numpy, pillow)
"""
import os

import numpy as np
from PIL import Image

import make_building_atlas as A
from make_building_atlas import cavity, grid, noise, rgb, smooth

SIZE = 1.25
A.N = N = 1024
LAYOUT = {
    "soil": (0.0, 0.0, 0.62, 0.62),
    "cloth": (0.64, 0.0, 0.29, 0.62),
    "meat": (0.945, 0.0, 0.30, 0.30),
    "ember": (0.945, 0.31, 0.30, 0.30),
    "clay": (0.0, 0.64, 0.62, 0.30),
    "drum": (0.0, 0.955, 0.62, 0.29),
    "tarp": (0.64, 0.64, 0.60, 0.36),
    "leaves": [(0.64 + 0.15 * i, 1.01, 0.145, 0.235) for i in range(4)],   # 야자, 약초, 해조류, 겉껍질과 꽃
}


def soil(rng, w, h):
    """갈아엎은 젖은 흙: 덩어리, 잔돌, 검불."""
    X, _ = grid(w, h)
    s = X.shape
    lump = noise(rng, *s, 16, 16, 5, 0.62)
    fine = noise(rng, *s, 130, 130, 2)
    hgt = lump * 0.0032 + fine * 0.0006
    c = rgb(0.255, 0.180, 0.120) * (1 + lump * 0.13 + fine * 0.10)[..., None]
    pale = smooth(0.3, 1.6, noise(rng, *s, 5, 5, 4))
    c = c * (1 - 0.35 * pale[..., None]) + rgb(0.38, 0.295, 0.205) * (1 + fine * 0.08)[..., None] * 0.35 * pale[..., None]
    grit = smooth(2.1, 2.5, noise(rng, *s, 75, 75, 1))
    c = c * (1 - grit[..., None] * 0.7) + rgb(0.50, 0.46, 0.40) * grit[..., None] * 0.7
    for _ in range(70):
        x, y, a, L = rng.uniform(0, w), rng.uniform(0, h), rng.uniform(0, np.pi), rng.uniform(0.01, 0.035)
        dx, dy = X - x, grid_y(w, h) - y
        u, v = dx * np.cos(a) + dy * np.sin(a), -dx * np.sin(a) + dy * np.cos(a)
        k = smooth(0.0013, 0.0004, np.abs(v + u * u * 6)) * (np.abs(u) < L)
        c = c * (1 - k[..., None] * 0.8) + rgb(0.55, 0.44, 0.27) * rng.uniform(0.6, 1.1) * k[..., None] * 0.8
        hgt = hgt + k * 0.001
    return np.clip(c * cavity(hgt, 0.012, 1.3)[..., None], 0, 1), hgt


def grid_y(w, h):
    return grid(w, h)[1]


def cloth(rng, w, h):
    """손으로 짠 거친 천: 굵기가 고르지 않은 씨실과 날실, 물들인 줄무늬 몇 줄."""
    X, Y = grid(w, h)
    s = X.shape
    p = 0.0050
    x, y = X + noise(rng, *s, 3, 3, 3) * 0.0007, Y + noise(rng, *s, 3, 3, 3) * 0.0009
    i, j = np.floor(x / p), np.floor(y / p)
    fx, fy = x / p % 1 * 2 - 1, y / p % 1 * 2 - 1
    over = (i + j) % 2
    a, b = np.sqrt(np.clip(1 - fx ** 2, 0, 1)), np.sqrt(np.clip(1 - fy ** 2, 0, 1))
    hh = np.where(over > 0, a * (0.6 + 0.4 * b), b * (0.6 + 0.4 * a))
    c = rgb(0.660, 0.590, 0.455) * (0.52 + 0.48 * hh)[..., None]
    slub = rng.normal(0, 0.055, int(h / p) + 3)[np.clip(j.astype(int) + 1, 0, int(h / p) + 2)]
    c = c * (1 + slub + noise(rng, *s, 4, 4, 3) * 0.045)[..., None]
    for y0, t, d in ((0.10, 0.018, rgb(0.42, 0.19, 0.13)), (0.135, 0.006, rgb(0.42, 0.19, 0.13)), (0.40, 0.018, rgb(0.16, 0.24, 0.30)), (0.435, 0.006, rgb(0.16, 0.24, 0.30))):
        k = (np.abs(y - y0 - t / 2) < t / 2)[..., None] * 0.80
        c = c * (1 - k) + d * 1.25 * (0.5 + 0.5 * hh)[..., None] * k
    return np.clip(c, 0, 1), hh * 0.0011


def meat(rng, w, h):
    """연기에 말린 고기: 세로 힘줄, 검붉은 가장자리, 기름기."""
    X, Y = grid(w, h)
    s = X.shape
    g = noise(rng, *s, 5, 60, 3)
    big = noise(rng, *s, 4, 14, 3)
    fat = smooth(1.1, 1.7, noise(rng, *s, 3, 26, 3))
    dark = smooth(-0.2, 1.6, noise(rng, *s, 5, 7, 4))
    c = rgb(0.285, 0.128, 0.078) * (1 + g * 0.16 + big * 0.12)[..., None]
    c = c * (1 - dark[..., None] * 0.60) + rgb(0.105, 0.055, 0.040) * dark[..., None] * 0.60
    c = c * (1 - fat[..., None] * 0.55) + rgb(0.52, 0.36, 0.23) * fat[..., None] * 0.55
    hgt = g * 0.0009 + big * 0.0013
    return np.clip(c * cavity(hgt, 0.008, 1)[..., None], 0, 1), hgt


def ember(rng, w, h):
    """숯: 갈라진 검은 덩어리와 흰 재, 틈에서 비치는 불빛. 세 번째 값이 빛이다."""
    X, Y, ident, dist, lx, ly, n = A.flags(rng, w, h, 60, 0.004, 0.0)
    s = X.shape
    d = np.clip(dist, 0, 0.02)
    rough = noise(rng, *s, 45, 45, 3)
    ash = smooth(0.2, 1.4, noise(rng, *s, 9, 9, 4) + d * 30 - 0.3)
    c = rgb(0.075, 0.066, 0.062) * (1 + rough * 0.25)[..., None]
    c = c * (1 - ash[..., None] * 0.5) + rgb(0.42, 0.40, 0.385) * (1 + rough * 0.12)[..., None] * ash[..., None] * 0.5
    heat = smooth(0.0085, 0.0, dist + rough * 0.0012) * smooth(-1.0, 0.8, noise(rng, *s, 5, 5, 3))
    heat = heat + 0.16 * smooth(0.3, 1.6, noise(rng, *s, 7, 7, 3))
    glow = np.stack([heat * 1.0, heat ** 1.8 * 0.42, heat ** 3.2 * 0.11], -1)
    return np.clip(c, 0, 1), d * 0.35 + rough * 0.0006, np.clip(glow, 0, 1)


def clay(rng, w, h):
    """불에 구워진 진흙: 거북등 금, 아래로 갈수록 그을음."""
    X, Y, ident, dist, *_ = A.flags(rng, w, h, 26, 0.012, 0.0)
    s = X.shape
    crack = smooth(0.0016, 0.0002, dist) * smooth(-0.4, 0.7, noise(rng, *s, 5, 5, 3))
    rough = noise(rng, *s, 30, 30, 4)
    soot = smooth(-0.8, 1.5, noise(rng, *s, 5, 4, 4))
    c = rgb(0.455, 0.325, 0.235) * (1 + rough * 0.09)[..., None]
    c = c * (1 - soot[..., None] * 0.72) + rgb(0.095, 0.080, 0.072) * soot[..., None] * 0.72
    hgt = rough * 0.0010 - crack * 0.0045
    return np.clip(c * (1 - crack[..., None] * 0.75), 0, 1), hgt


def drum(rng, w, h):
    """잘라 쓴 기름통 철판: 벗겨진 푸른 칠, 불룩한 테, 흘러내린 녹. 좌우가 이어진다."""
    X, Y = grid(w, h)
    s = X.shape
    rib = np.exp(-((Y - h * 0.50) / 0.008) ** 2) + np.exp(-((Y - 0.012) / 0.007) ** 2) + np.exp(-((Y - h + 0.012) / 0.007) ** 2)
    n1, fine = noise(rng, *s, 9, 9, 5), noise(rng, *s, 70, 70, 3)
    run = noise(rng, *s, 1.2, 40, 3)
    chip = smooth(0.55, 0.75, n1 * 0.75 + rib * 0.55 + run * 0.35)
    c = rgb(0.130, 0.245, 0.300) * (1 + fine * 0.05 + noise(rng, *s, 3, 3, 3) * 0.10)[..., None]
    rust = rgb(0.345, 0.180, 0.095) * (1 + fine * 0.20 + n1 * 0.12)[..., None]
    c = c * (1 - chip[..., None]) + rust * chip[..., None]
    drip = smooth(0.7, 1.8, run) * 0.45
    c = c * (1 - drip[..., None]) + rgb(0.30, 0.175, 0.105) * drip[..., None]
    return np.clip(c, 0, 1), rib * 0.0040 - chip * 0.0006 + fine * 0.00012 * chip


def tarp(rng, w, h):
    """빛바랜 방수천: 촘촘한 격자 짜임, 접힌 자국, 물방울, 때."""
    X, Y = grid(w, h)
    s = X.shape
    wv = np.maximum(np.abs(np.sin(X * np.pi / 0.006)), np.abs(np.sin(Y * np.pi / 0.006)))
    fold = np.zeros_like(X)
    for v in (0.15, 0.30, 0.45):
        fold += np.exp(-np.abs(X - v + noise(rng, *s, 1, 1, 2) * 0.001) / 0.002)
    for v in (0.12, 0.24):
        fold += np.exp(-np.abs(Y - v + noise(rng, *s, 1, 1, 2) * 0.001) / 0.002)
    crease = noise(rng, *s, 9, 9, 4)
    dirt = smooth(0.1, 1.8, noise(rng, *s, 4, 4, 5))
    drops = smooth(1.5, 1.9, noise(rng, *s, 85, 85, 1))
    c = rgb(0.520, 0.585, 0.580) * (0.93 + 0.07 * wv + crease * 0.022)[..., None]
    c = c * (1 - 0.40 * dirt[..., None]) + rgb(0.50, 0.46, 0.37) * 0.40 * dirt[..., None]
    c = c * (1 - 0.16 * np.clip(fold, 0, 1)[..., None]) * (1 + drops * 0.10)[..., None]
    # 자리의 아래 끝이 천막의 아랫단이다. 물때가 층층이 마르고, 주름을 따라 때가 흘러내린다.
    low = smooth(0.24, 0.0, Y + noise(rng, *s, 3, 6, 4) * 0.022)
    tide = sum(np.exp(-((Y - y0 + noise(rng, *s, 2, 7, 3) * 0.006) / 0.0035) ** 2) for y0 in (0.045, 0.085, 0.150))
    run = smooth(0.2, 1.8, noise(rng, *s, 1.0, 22, 3)) * 0.34
    k = np.clip(low * 0.50 + tide * 0.22 + run * (0.35 + 0.65 * low), 0, 0.75)[..., None]
    c = c * (1 - k) + rgb(0.285, 0.265, 0.205) * k
    return np.clip(c, 0, 1), crease * 0.0009 + fold * 0.0016 + drops * 0.0011 + wv * 0.00012


def leaf(rng, w, h, which):
    """잎 한 장(가운데 잎맥이 세로). 0 야자, 1 약초, 2 해조류, 3은 아래 절반이 야자 겉껍질, 위 절반이 꽃잎."""
    X, Y = grid(w, h)
    s = X.shape
    u, n1, fine = np.abs(X - w / 2), noise(rng, *s, 9, 9, 4), noise(rng, *s, 30, 160, 2)
    if which == 3:
        husk = rgb(0.36, 0.235, 0.135) * (1 + noise(rng, *s, 12, 150, 3) * 0.20 + n1 * 0.08)[..., None]
        petal = rgb(0.83, 0.80, 0.63) * (1 + noise(rng, *s, 6, 50, 2) * 0.05)[..., None]
        up = (Y > h / 2)[..., None]
        return np.clip(np.where(up, petal, husk), 0, 1), noise(rng, *s, 12, 150, 2) * 0.0005
    base = (rgb(0.225, 0.355, 0.115), rgb(0.200, 0.375, 0.135), rgb(0.330, 0.420, 0.165))[which]
    pitch, tilt = ((0.0042, 0.0), (0.020, 0.9), (0.030, 0.35))[which]
    q = (X if which == 0 else Y - u * tilt) / pitch
    vein = np.exp(-((q % 1 - 0.5) / 0.10) ** 2) * (0.45 if which else 0.30)
    mid = np.exp(-(u / 0.0028) ** 2)
    c = base * (1 + n1 * 0.12 + fine * 0.05)[..., None]
    c = c * (1 - 0.35 * np.maximum(vein, mid)[..., None]) + base * 1.9 * 0.35 * np.maximum(vein, mid)[..., None]
    dry = smooth(0.9, 2.0, noise(rng, *s, 7, 7, 4) + smooth(0.03, w / 2, u) * 0.8)
    c = c * (1 - dry[..., None] * 0.55) + rgb(0.44, 0.35, 0.15) * dry[..., None] * 0.55
    return np.clip(c, 0, 1), -np.maximum(vein, mid) * 0.0012 + n1 * 0.0004


def main():
    rng = np.random.default_rng(85)
    a = A.Atlas((0.30, 0.25, 0.20))
    for name, fn in (("soil", soil), ("cloth", cloth), ("meat", meat), ("clay", clay), ("drum", drum), ("tarp", tarp)):
        r = LAYOUT[name]
        a.put(r, *fn(rng, r[2], r[3]))
    r = LAYOUT["ember"]
    c, h, glow = ember(rng, r[2], r[3])
    a.put(r, c, h)
    for i, r in enumerate(LAYOUT["leaves"]):
        a.put(r, *leaf(rng, r[2], r[3], i))
    a.save("build_station", 1.0)
    e = A.Atlas((0, 0, 0))
    e.put(LAYOUT["ember"], glow, h * 0)
    e.save("build_station_e")
    for p in ("build_station_e_n.png", "build_station_e_n.png.meta"):
        os.remove(os.path.join(A.OUT, p))
    for f in ("build_station", "build_station_n", "build_station_e"):     # 1024 그림이다
        p = os.path.join(A.OUT, f + ".png.meta")
        t = open(p, encoding="utf-8").read().replace("maxTextureSize: 2048", "maxTextureSize: 1024")
        open(p, "w", encoding="utf-8", newline="\n").write(t)
    im = Image.open(os.path.join(A.OUT, "build_station_e.png")).resize((512, 512), Image.LANCZOS)   # 빛은 흐려도 된다
    im.save(os.path.join(A.OUT, "build_station_e.png"))
    print("ATLAS station", N)


if __name__ == "__main__":
    main()
