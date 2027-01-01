#!/usr/bin/env python3
"""
deep_* - 깊은 바다의 생물: 혹등고래(whale), 초롱아귀(angler) (2027-01-01).

    python3 Tools/blender/units/deepsea_sculpt.py            # 전부
    python3 Tools/blender/units/deepsea_sculpt.py whale      # 한 종만

조형, 굽기, 내보내기는 wildlife_sculpt.py와 같다. 산출물은 Models/deep_*.obj와 Textures/deep_*.png / _n.png이고,
끝에 찍히는 WILD_RIG 줄의 offset을 DeepCreatureVisual의 표에 옮겨 적는다(값 = 조형 좌표 + offset).
고래는 길이 약 14m, 아귀는 약 1.1m. 앞이 +z, 원점은 몸 가운데.
"""

import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import sculpt as sc  # noqa: E402
import wildlife_sculpt as wl  # noqa: E402
from boss_sculpt import Jaw, Parts, fin, head_and_jaw, mix, mouth_mask, rgb, tooth_row, trunk, worley  # noqa: E402
from sculpt import curve, fbm, sstep  # noqa: E402
from wildlife_sculpt import BLACK_EYE, both, shade  # noqa: E402


def flat(v, c):
    return np.tile(np.asarray(c, float), (len(v), 1))


# ══════════════════════════════════════════════════════════════════════════════
# 혹등고래: 긴 가슴지느러미, 턱 아래의 깊은 주름, 머리의 혹, 가운데가 팬 꼬리.
# ══════════════════════════════════════════════════════════════════════════════
WHALE = [  # z, 중심 y, 반폭, 위 반높이, 아래 반높이
    (-6.35, 0.10, 0.06, 0.07, 0.07), (-6.00, 0.10, 0.17, 0.26, 0.24), (-5.30, 0.08, 0.27, 0.42, 0.38),
    (-4.20, 0.05, 0.50, 0.62, 0.58), (-3.00, 0.02, 0.82, 0.86, 0.84), (-1.50, 0.00, 1.22, 1.12, 1.16),
    (0.20, 0.00, 1.52, 1.28, 1.42), (1.80, 0.00, 1.60, 1.28, 1.60), (3.20, 0.00, 1.50, 1.12, 1.56),
    (4.40, 0.00, 1.30, 0.86, 1.34), (5.40, -0.02, 1.04, 0.60, 1.02), (6.20, -0.06, 0.74, 0.38, 0.70),
    (6.75, -0.10, 0.42, 0.20, 0.40), (7.00, -0.12, 0.10, 0.07, 0.10)]


def lip_y(z):
    """입선. 코끝에서 눈 밑으로 활처럼 처진다."""
    t = np.clip((7.0 - z) / 3.6, 0.0, 1.0)
    return 0.02 - 0.10 * np.sin(np.pi * np.minimum(t * 1.1, 1.0)) - 0.42 * t ** 3


def whale_knobs():
    k = [(0.0, 6.55 - 0.42 * i, 0.070) for i in range(5)]
    for s in (-1, 1):
        k += [(s * (0.20 + 0.10 * i), 6.45 - 0.36 * i, 0.062 + 0.004 * (i % 2)) for i in range(6)]
        k += [(s * (0.42 + 0.11 * i), 6.05 - 0.34 * i, 0.055) for i in range(5)]
    return k


def build_whale(rng):
    fd = sc.Field((-5.6, -2.3, -7.35), (5.6, 1.9, 7.25), 0.050)
    X, Y, Z = fd.grid()
    fd.d[:] = trunk(WHALE)(X, Y, Z)
    zs = Z[0, 0, :]

    # 턱 아래에서 배꼽까지의 주름. 둘레 각으로 재면 배를 따라 나란히 흐른다.
    cy, rx, rt, rb = curve(zs, WHALE)
    ang = np.arctan2(X / rx, -(Y - cy) / rb)
    pleat = (1 - sstep(1.02, 1.32, np.abs(ang))) * sstep(-1.9, -0.6, Z) * (1 - sstep(6.3, 6.8, Z))
    fd.d += (0.050 * np.clip(rb, 0.3, 1) * (0.5 - 0.5 * np.cos(ang * 21.0)) ** 2 * pleat).astype(np.float32)
    # 입선: 얕은 골. 아래턱은 위턱보다 살짝 넓다.
    dl = Y - lip_y(Z)
    head = sstep(3.3, 3.7, Z) * sstep(0.12, 0.30, np.abs(X) + 0.5 * sstep(6.3, 6.9, Z))
    fd.d += (0.085 * np.exp(-(dl / 0.050) ** 2) * head).astype(np.float32)
    fd.d -= (0.055 * np.exp(-((dl + 0.16) / 0.10) ** 2) * head).astype(np.float32)

    def top(x, z):
        c, w, t, _ = curve(np.array([z]), WHALE)
        return float(c[0] + t[0] * np.sqrt(max(1 - (x / w[0]) ** 2, 0.0)))
    for x, z, r in whale_knobs():
        if abs(x) < float(curve(np.array([z]), WHALE)[1][0]) * 0.9:
            fd.blob((x, top(x, z), z), (r, r * 0.9, r), 0.05)
    both(lambda s: [fd.blob((s * 0.95, -0.42, 6.0 - 0.45 * i - 0.3), (0.06, 0.05, 0.06), 0.05) for i in range(3)])
    fd.blob((0, top(0, 4.35) - 0.02, 4.35), (0.20, 0.10, 0.34), 0.14)                    # 숨구멍 둔덕
    both(lambda s: fd.blob((s * 0.065, top(0, 4.35) + 0.085, 4.33), (0.024, 0.07, 0.13), 0.03, carve=True))
    both(lambda s: fd.blob((s * 1.36, -0.46, 3.55), (0.16, 0.14, 0.24), 0.14))           # 눈두덩
    both(lambda s: fd.blob((s * 1.475, -0.47, 3.58), (0.07, 0.07, 0.08), 0.03, carve=True))

    U, V = (0, 0, 1), (0, 1, 0)
    fin(fd, (0, 0, 0), U, V, [(-1.60, 0.90), (-2.15, 1.20), (-2.62, 1.42), (-2.92, 1.46), (-2.95, 1.28), (-3.25, 1.00), (-3.6, 0.70), (-2.6, 0.55)], 0.13, 0.35, 0.28)
    for i in range(6):                                                                     # 꼬리 등의 마디
        z = -3.75 - 0.36 * i
        fd.blob((0, top(0, z) - 0.02, z), (0.05, 0.075, 0.15), 0.10)
    lead = [(0.30, 0.52), (0.95, 0.62), (1.70, 0.52), (2.45, 0.22), (3.10, -0.18), (3.62, -0.62), (3.86, -1.02)]
    knob = [(u, w + 0.055 * (i % 2)) for i, (u, w) in enumerate(lead)]
    back = [(3.80, -1.16), (3.35, -0.98), (2.75, -0.72), (2.00, -0.46), (1.20, -0.36), (0.45, -0.46), (-0.25, -0.42), (-0.25, 0.44)]
    both(lambda s: fin(fd, (s * 1.28, -0.80, 2.35), (s * 0.90, -0.34, -0.28), U, knob + back, 0.17, 0.42, 0.34, 0.05, 41 + int(s)))
    fluke = [(-0.15, -5.35), (0.50, -5.62), (1.20, -5.98), (1.85, -6.42), (2.28, -6.86), (2.42, -7.16), (2.24, -7.18),
             (1.80, -6.98), (1.25, -6.84), (0.70, -6.78), (0.30, -6.72), (0.06, -6.52), (-0.15, -6.42)]
    both(lambda s: fin(fd, (0, 0.10, 0), (s, 0, 0), U, fluke, 0.115, 0.42, 0.22, 0.035, 51 + int(s)))

    parts = Parts()
    both(lambda s: parts.eye((s * 1.478, -0.47, 3.58), (s, -0.05, 0.12), 0.062, BLACK_EYE, 0.9))

    def paint(v, n):
        x, y, z = v.T
        N1, N2, N3 = fbm(v, 0.55, 201, 5), fbm(v, 3.2, 202, 4), fbm(v, 12.0, 203, 3)
        cy_, rx_, rt_, rb_ = curve(z, WHALE)
        c = flat(v, rgb(0.050, 0.060, 0.070))
        c = mix(c, rgb(0.095, 0.110, 0.120), sstep(-0.1, 0.5, N1) * 0.7)
        body = (np.abs(x) < 1.66) * (z > -5.4)
        a = np.arctan2(x / rx_, -(y - cy_) / rb_)
        belly = (1 - sstep(0.55, 1.05, np.abs(a) + 0.45 * N1 + 0.15 * N2)) * body * sstep(-3.0, -1.0, z)
        c = mix(c, rgb(0.46, 0.47, 0.45), belly * 0.85)
        pl = (1 - sstep(1.02, 1.32, np.abs(a))) * sstep(-1.9, -0.6, z) * (1 - sstep(6.3, 6.8, z)) * body
        c = mix(c, c * 0.42, pl * (0.5 - 0.5 * np.cos(a * 21.0)) ** 2)
        pect = sstep(1.75, 2.25, np.abs(x)) * (z > -4.0)                                   # 가슴지느러미 아래와 앞 가장자리는 희다
        c = mix(c, rgb(0.52, 0.53, 0.51), pect * np.clip(sstep(0.25, -0.35, n[:, 1] + 0.35 * N1) + 0.35 * sstep(0.1, 0.5, N2), 0, 1) * 0.9)
        tail = (z < -5.5) * sstep(0.35, 0.8, np.abs(x))
        c = mix(c, rgb(0.48, 0.49, 0.47), tail * sstep(0.1, -0.4, n[:, 1]) * sstep(-0.35, 0.25, N1 + 0.5 * N2) * 0.9)
        spot = (1 - sstep(0.18, 0.34, worley(v, 5.5, 9)))                                  # 따개비와 그 자국
        where = np.clip(sstep(5.0, 6.6, z) * sstep(0.1, -0.5, y) + sstep(2.8, 4.6, np.abs(x)) + sstep(1.4, 2.3, np.abs(x)) * (z < -5.5) + 0.25 * sstep(0.2, 0.5, N1), 0, 1)
        c = mix(c, rgb(0.42, 0.40, 0.35), spot * where * 0.75)
        scratch = sstep(0.86, 0.97, np.sin(z * 9.0 + y * 14.0 + 7.0 * N1)) * sstep(0.1, 0.5, fbm(v, 1.3, 204))
        c = mix(c, rgb(0.24, 0.25, 0.25), scratch * 0.45)
        c = shade(c, (0.25, N2), (0.18, N3))
        lip = np.exp(-((y - lip_y(z)) / 0.055) ** 2) * sstep(3.3, 3.7, z)
        return mix(c, rgb(0.014, 0.016, 0.018), lip * 0.8)
    return fd, paint, parts, dict(tris=8200, bump=[(8.0, 0.016), (40.0, 0.004)])


# ══════════════════════════════════════════════════════════════════════════════
# 초롱아귀: 둥근 몸, 위로 치켜든 큰 입, 바늘 이빨, 이마의 낚싯대. 초롱의 빛은 게임에서 켠다.
# ══════════════════════════════════════════════════════════════════════════════
ANGLER = [(-0.50, 0.00, 0.010, 0.040, 0.040), (-0.42, 0.00, 0.030, 0.070, 0.065), (-0.25, 0.00, 0.085, 0.140, 0.140),
          (-0.05, 0.00, 0.160, 0.230, 0.225), (0.12, 0.00, 0.205, 0.265, 0.265), (0.28, 0.00, 0.205, 0.235, 0.265),
          (0.40, -0.01, 0.170, 0.170, 0.230), (0.48, -0.03, 0.110, 0.100, 0.160), (0.52, -0.05, 0.030, 0.030, 0.050)]
LURE = [(0.0, 0.205, 0.26), (0.0, 0.330, 0.33), (0.0, 0.415, 0.46), (0.0, 0.420, 0.60), (0.0, 0.365, 0.69)]


def build_angler(rng):
    fd = sc.Field((-0.40, -0.40, -0.78), (0.40, 0.50, 0.78), 0.0085)
    jaw = Jaw(-0.040, 0.235, 30.0, 0.30, 0.160, 0.290)
    cu, cl = ((0.03, 0.12), (0.130, 0.075, 0.170)), ((0.0, 0.11), (0.115, 0.050, 0.150))
    head_and_jaw(fd, trunk(ANGLER), jaw, cu, cl, 0.012)
    fd.chain(wl.smooth(LURE, [0.016] * 5)[0], wl.smooth(LURE, [0.016, 0.012, 0.010, 0.010, 0.012])[1], 0.02)
    fd.blob(LURE[-1], (0.034, 0.036, 0.034), 0.015)
    U, V = (0, 0, 1), (0, 1, 0)
    fin(fd, (0, 0, 0), U, V, [(-0.08, 0.17), (-0.18, 0.30), (-0.28, 0.33), (-0.30, 0.24), (-0.36, 0.15), (-0.28, 0.08)], 0.014, 0.05, 0.03, 0.02, 61)
    fin(fd, (0, 0, 0), U, V, [(-0.12, -0.15), (-0.22, -0.27), (-0.31, -0.29), (-0.32, -0.20), (-0.37, -0.13), (-0.28, -0.07)], 0.014, 0.05, 0.03, 0.02, 62)
    fin(fd, (0, 0, 0), U, V, [(-0.42, 0.050), (-0.52, 0.130), (-0.66, 0.185), (-0.72, 0.120), (-0.69, 0.0), (-0.72, -0.120), (-0.66, -0.175), (-0.52, -0.125), (-0.42, -0.050)], 0.014, 0.06, 0.03, 0.02, 63)
    both(lambda s: fin(fd, (s * 0.165, -0.05, -0.02), (s * 0.72, -0.10, -0.68), V, [(-0.03, 0.04), (0.07, 0.085), (0.16, 0.090), (0.185, 0.0), (0.15, -0.075), (0.06, -0.065), (-0.03, -0.035)], 0.011, 0.04, 0.03, 0.015, 64))
    both(lambda s: fd.blob((s * 0.150, 0.135, 0.285), (0.045, 0.045, 0.050), 0.03))
    both(lambda s: fd.blob((s * 0.182, 0.142, 0.300), (0.022, 0.022, 0.022), 0.010, carve=True))
    fd.scale_bump = (26.0, 0.0030, 7)
    parts = Parts()
    tooth_row(parts, jaw, False, 17, 1.20, 0.90, 0.088, 0.0085, 0.0070, 0.10, vary=0.45, rng=rng)
    tooth_row(parts, jaw, True, 15, 1.20, 0.90, 0.105, 0.0090, 0.0070, 0.10, vary=0.45, rng=rng)
    both(lambda s: parts.eye((s * 0.180, 0.142, 0.300), (s, 0.15, 0.35), 0.021, BLACK_EYE, 0.9))

    def paint(v, n):
        x, y, z = v.T
        N1, N2 = fbm(v, 5.0, 211), fbm(v, 24.0, 212)
        c = flat(v, rgb(0.085, 0.055, 0.045))
        c = mix(c, rgb(0.030, 0.022, 0.024), sstep(-0.3, 0.4, N1))
        c = mix(c, rgb(0.17, 0.12, 0.095), (1 - sstep(0.15, 0.32, worley(v, 15.0, 11))) * 0.6)
        c = shade(c, (0.3, N1), (0.25, N2))
        m, deep = mouth_mask(v, jaw, cu, cl, 0.30)
        c = mix(c, mix(flat(v, rgb(0.20, 0.05, 0.055)), rgb(0.02, 0.005, 0.006), deep), m * (z > jaw.z - 0.05))
        bulb = 1 - sstep(0.035, 0.055, np.linalg.norm(v - np.array(LURE[-1]), axis=1))
        return mix(c, rgb(0.55, 0.85, 0.80), bulb)
    return fd, paint, parts, dict(tris=5200, bump=[(60.0, 0.0016)], jaw=jaw)


BUILD = {"whale": build_whale, "angler": build_angler}

if __name__ == "__main__":
    for k in sys.argv[1:] or list(BUILD):
        wl.produce(k.replace("deep_", ""), "deep_", BUILD)
