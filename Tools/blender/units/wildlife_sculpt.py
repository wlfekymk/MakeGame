#!/usr/bin/env python3
"""
wild_* - 섬에 사는 생물 (sculpt.py 음함수 조형판, 2026-12-31).

    python3 Tools/blender/units/wildlife_sculpt.py             # 전부
    python3 Tools/blender/units/wildlife_sculpt.py wild_boar   # 한 종만

산출물
  Resources/Models/wild_*.obj(+.mtl)          `o` 2개: body(구운 텍스처) -> fin(눈·이빨, 보스와 같은 boss_detail 아틀라스)
  Resources/Textures/wild_*.png / _n.png      색과 접선 공간 노멀

움직임은 뼈대가 아니라 MGWildlife.shader 의 정점 변형이 만든다. 셰이더는 **정점 위치로** 다리·목·꼬리·날개를
가려내므로, 다리는 곧게 선 자세로, 날개는 수평으로 편 자세로 만든다. 조형 좌표의 원점은 두 발 사이의 땅이고,
내보낼 때 옮겨진 만큼(WILD_RIG 의 offset)을 Wildlife 표의 offset 에 적으면 나머지 수치는 조형 좌표 그대로 쓴다.
"""

import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import mgbuild as mg  # noqa: E402
import sculpt as sc  # noqa: E402
from boss_sculpt import Jaw, Parts, fin, head_and_jaw, mix, rgb, tooth_row, trunk, worley, mouth_mask  # noqa: E402
from sculpt import curve, fbm, smax, smin, sstep, value_noise  # noqa: E402

TEX = os.path.join(mg.PROJECT_ROOT, "Assets/_Project/Resources/Textures")
BLACK_EYE, AMBER_EYE = (0.5, 0.0), (0.0, 0.5)


def add_trunk(fd, table, k):
    fd.d[:] = smin(fd.d, trunk(table)(*fd.grid()), k)


def both(fn):
    for sx in (-1.0, 1.0):
        fn(sx)


def smooth(path, radii, n=5):
    """성긴 관절점을 매끈한 곡선으로 잇는다. 꼬리와 뿔이 꺾인 막대로 보이지 않게 한다."""
    from scipy.interpolate import PchipInterpolator
    p = np.asarray(path, float)
    t = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(p, axis=0), axis=1))])
    q = np.linspace(0, t[-1], (len(p) - 1) * n + 1)
    return PchipInterpolator(t, p)(q), PchipInterpolator(t, np.asarray(radii, float))(q)


def limb(fd, path, radii, k=0.04):
    """좌우 한 쌍. path 는 오른쪽(+x) 다리의 관절이다."""
    pts, rad = smooth(path, radii)
    both(lambda sx: fd.chain(pts * np.array([sx, 1, 1]), rad, k))


def eye_socket(fd, c, r):
    """눈구멍을 파고 위에 눈꺼풀 두둑을 얹는다. 눈알만 박으면 단추처럼 보인다."""
    x, y, z = c
    both(lambda s: fd.blob((s * x * 0.98, y + r * 0.9, z), (r * 1.1, r * 0.55, r * 1.7), r * 1.2))
    both(lambda s: fd.blob((s * x, y, z), (r * 1.0, r * 0.95, r * 1.15), r * 0.4, carve=True))


def near_path(v, path, r):
    """점열에서 r 안쪽이면 1(칠하기용 마스크). 좌우 대칭."""
    q = np.abs(v[:, 0:1])
    p = np.concatenate([q, v[:, 1:]], 1)
    best = np.full(len(v), 9.0)
    pts = np.asarray(path, float)
    for a, b in zip(pts, pts[1:]):
        e = b - a
        t = np.clip(((p - a) @ e) / (e @ e), 0, 1)
        best = np.minimum(best, np.linalg.norm(p - a - t[:, None] * e, axis=1))
    return 1.0 - sstep(r * 0.7, r * 1.2, best)


def fur(v, seed, along=2):
    """몸 길이 방향으로 누운 털결. 색에 곱할 -1~1 값."""
    s = np.array([46.0, 40.0, 40.0])
    s[along] = 9.0
    return 0.65 * value_noise(v * s, 1.0, seed) + 0.35 * value_noise(v * s * 2.1, 1.0, seed + 1)


def shade(c, *terms):
    m = np.ones(len(c))
    for amp, n in terms:
        m = m * (1.0 + amp * n)
    return c * m[:, None]


# ══════════════════════════════════════════════════════════════════════════════
# 네발짐승
# ══════════════════════════════════════════════════════════════════════════════
def build_deer(rng):
    fd = sc.Field((-0.42, -0.02, -0.80), (0.42, 1.72, 1.12), 0.0125)
    add_trunk(fd, [(-0.66, 0.86, 0.03, 0.05, 0.05), (-0.58, 0.85, 0.125, 0.12, 0.15), (-0.38, 0.83, 0.175, 0.15, 0.19),
                   (-0.08, 0.81, 0.170, 0.14, 0.19), (0.22, 0.81, 0.165, 0.16, 0.21), (0.42, 0.84, 0.125, 0.16, 0.19),
                   (0.56, 0.88, 0.05, 0.08, 0.10)], 0.05)
    fd.chain([(0, 0.88, 0.38), (0, 1.06, 0.56), (0, 1.24, 0.66)], [0.135, 0.088, 0.066], 0.07)
    fd.chain([(0, 1.27, 0.65), (0, 1.255, 0.78), (0, 1.215, 0.90), (0, 1.20, 0.94)], [0.074, 0.064, 0.044, 0.034], 0.035)
    both(lambda s: fd.blob((s * 0.016, 1.212, 0.965), (0.007, 0.007, 0.012), 0.004, carve=True))
    eye_socket(fd, (0.050, 1.285, 0.735), 0.019)
    front = [(0.085, 0.76, 0.36), (0.100, 0.47, 0.37), (0.100, 0.26, 0.355), (0.100, 0.08, 0.365), (0.100, 0.030, 0.385)]
    rear = [(0.095, 0.80, -0.44), (0.115, 0.55, -0.36), (0.115, 0.33, -0.53), (0.115, 0.09, -0.49), (0.115, 0.030, -0.465)]
    limb(fd, front, [0.085, 0.046, 0.027, 0.023, 0.029])
    limb(fd, rear, [0.130, 0.080, 0.033, 0.025, 0.030])
    fd.chain([(0, 0.92, -0.62), (0, 0.84, -0.70), (0, 0.76, -0.72)], [0.035, 0.040, 0.016], 0.03)
    both(lambda s: fin(fd, (s * 0.055, 1.31, 0.63), (s * 0.80, 0.50, -0.12), (0, 0.35, 0.9),
                       [(0, 0.03), (0.07, 0.052), (0.15, 0.028), (0.185, 0), (0.14, -0.030), (0.06, -0.038), (0, -0.025)], 0.020, 0.05, 0.02))
    limb(fd, [(0.032, 1.33, 0.67), (0.07, 1.44, 0.62), (0.15, 1.56, 0.60), (0.13, 1.67, 0.68)], [0.019, 0.017, 0.014, 0.009], 0.012)
    both(lambda s: fd.chain([(s * 0.06, 1.42, 0.625), (s * 0.075, 1.48, 0.73)], [0.014, 0.008], 0.012))
    both(lambda s: fd.chain([(s * 0.15, 1.555, 0.60), (s * 0.21, 1.64, 0.56)], [0.013, 0.008], 0.012))
    parts = Parts()
    both(lambda s: parts.eye((s * 0.047, 1.284, 0.736), (s, 0.10, 0.30), 0.021, BLACK_EYE))

    def paint(v, n):
        x, y, z = v.T
        f, big = fur(v, 3), fbm(v, 3.0, 5)
        c = np.tile(rgb(0.235, 0.115, 0.050), (len(v), 1))
        c = mix(c, rgb(0.075, 0.040, 0.022), sstep(0.90, 1.0, y) * sstep(0.05, 0.0, np.abs(x)) * (z < 0.5))
        spots = (1.0 - sstep(0.20, 0.30, worley(v * np.array([1, 1, 0.8]), 11.0, 4))) * sstep(0.78, 0.86, y) * (1 - sstep(0.30, 0.42, z)) * (1 - sstep(0.99, 1.01, y))
        c = mix(c, rgb(0.72, 0.62, 0.48), spots * 0.9)
        belly = sstep(-0.35, -0.85, n[:, 1]) * sstep(0.55, 0.62, y) + near_path(v, [(0, 0.8, 0.62), (0, 1.1, 0.72)], 0.05)
        c = mix(c, rgb(0.62, 0.52, 0.40), np.clip(belly, 0, 1))
        c = mix(c, rgb(0.66, 0.58, 0.48), sstep(-0.60, -0.67, z) * (y > 0.7))
        c = mix(c, rgb(0.20, 0.11, 0.06), (1 - sstep(0.25, 0.55, y)) * 0.6)
        c = mix(c, rgb(0.55, 0.47, 0.37), near_path(v, [(0.030, 1.185, 0.90), (0.036, 1.200, 0.80)], 0.030) * 0.9)
        c = mix(c, rgb(0.50, 0.42, 0.32), near_path(v, [(0.050, 1.285, 0.720), (0.050, 1.285, 0.750)], 0.026) * 0.6)
        c = shade(c, (0.48, f), (0.24, big))
        c = mix(c, rgb(0.05, 0.03, 0.025), (1 - sstep(0.002, 0.005, np.abs(y - 1.192 - 0.22 * (0.93 - z)))) * sstep(0.86, 0.88, z) * 0.8)
        c = mix(c, rgb(0.025, 0.020, 0.018), 1 - sstep(0.045, 0.058, y))
        c = mix(c, rgb(0.022, 0.018, 0.016), sstep(0.925, 0.945, z))
        horn = sstep(1.345, 1.375, y) * (1 - near_path(v, [(0.055, 1.31, 0.63), (0.20, 1.40, 0.61)], 0.05))
        return mix(c, shade(np.tile(rgb(0.30, 0.22, 0.14), (len(v), 1)), (0.3, big)), horn)
    return fd, paint, parts, dict(tris=6500, bump=[(70.0, 0.0025)])


def build_boar(rng):
    fd = sc.Field((-0.40, -0.02, -0.82), (0.40, 1.02, 1.02), 0.0115)
    add_trunk(fd, [(-0.62, 0.56, 0.03, 0.05, 0.05), (-0.54, 0.57, 0.140, 0.13, 0.18), (-0.30, 0.57, 0.195, 0.17, 0.22),
                   (0.00, 0.58, 0.215, 0.20, 0.25), (0.26, 0.61, 0.215, 0.24, 0.27), (0.46, 0.60, 0.175, 0.20, 0.23),
                   (0.64, 0.575, 0.128, 0.150, 0.175), (0.78, 0.515, 0.088, 0.100, 0.125), (0.89, 0.470, 0.064, 0.068, 0.078),
                   (0.955, 0.450, 0.062, 0.058, 0.054), (0.972, 0.450, 0.050, 0.046, 0.044), (0.980, 0.450, 0.02, 0.02, 0.02)], 0.05)
    fd.blob((0, 0.80, 0.22), (0.055, 0.10, 0.36), 0.08)                         # 어깨 등마루
    front = [(0.115, 0.46, 0.34), (0.125, 0.28, 0.35), (0.125, 0.15, 0.335), (0.125, 0.06, 0.345), (0.125, 0.028, 0.365)]
    rear = [(0.115, 0.52, -0.38), (0.130, 0.33, -0.31), (0.130, 0.20, -0.43), (0.130, 0.065, -0.40), (0.130, 0.028, -0.375)]
    limb(fd, front, [0.105, 0.060, 0.040, 0.033, 0.036])
    limb(fd, rear, [0.150, 0.095, 0.044, 0.034, 0.037])
    fd.chain([(0, 0.64, -0.60), (0, 0.55, -0.68), (0.01, 0.42, -0.69), (0, 0.36, -0.68)], [0.022, 0.015, 0.012, 0.018], 0.02)
    both(lambda s: fin(fd, (s * 0.090, 0.70, 0.56), (s * 0.45, 0.85, 0.05), (0, 0, 1),
                       [(0, 0.045), (0.07, 0.045), (0.145, 0.0), (0.07, -0.050), (0, -0.045)], 0.022, 0.05, 0.03))
    both(lambda s: fd.blob((s * 0.085, 0.585, 0.665), (0.035, 0.022, 0.05), 0.03))
    both(lambda s: fd.blob((s * 0.022, 0.455, 0.982), (0.011, 0.014, 0.018), 0.006, carve=True))
    eye_socket(fd, (0.108, 0.605, 0.690), 0.016)
    parts = Parts()
    both(lambda s: parts.eye((s * 0.103, 0.604, 0.692), (s, 0.10, 0.40), 0.018, BLACK_EYE))
    # 엄니: 아래턱에서 위로 휘어 나온다.
    both(lambda s: [parts.tooth((s * 0.066, 0.440, 0.850), (s * 0.75, 0.75, 0.15), (s, 0, 0.3), 0.085, 0.012, 0.012, -0.02),
                    parts.tooth((s * 0.062, 0.465, 0.875), (s * 0.85, 0.35, 0.10), (s, 0, 0.3), 0.045, 0.011, 0.011, -0.01)])

    def paint(v, n):
        x, y, z = v.T
        f, big = fur(v, 13), fbm(v, 3.5, 15)
        c = np.tile(rgb(0.105, 0.070, 0.045), (len(v), 1))
        c = mix(c, rgb(0.22, 0.155, 0.095), sstep(0.0, 0.8, big) * 0.8)
        c = mix(c, rgb(0.030, 0.022, 0.018), sstep(0.76, 0.86, y) * (z < 0.62))
        c = mix(c, rgb(0.030, 0.024, 0.020), 1 - sstep(0.16, 0.34, y))
        c = mix(c, rgb(0.27, 0.21, 0.15), near_path(v, [(0.08, 0.52, 0.70), (0.11, 0.52, 0.55)], 0.055) * 0.7)
        c = shade(c, (0.75, f), (0.30, big))
        mouth = (1 - sstep(0.003, 0.007, np.abs(y - (0.405 + 0.25 * np.maximum(0.80 - z, 0))))) * sstep(0.74, 0.77, z)
        c = mix(c, rgb(0.012, 0.009, 0.008), mouth * 0.9)
        c = mix(c, rgb(0.17, 0.095, 0.080), sstep(0.90, 0.93, z))
        return mix(c, rgb(0.018, 0.015, 0.013), 1 - sstep(0.045, 0.058, y))
    return fd, paint, parts, dict(tris=6500, bump=[(60.0, 0.005), (24.0, 0.006)])


def build_goat(rng):
    fd = sc.Field((-0.36, -0.02, -0.72), (0.36, 1.26, 0.92), 0.0115)
    add_trunk(fd, [(-0.56, 0.66, 0.03, 0.05, 0.05), (-0.48, 0.66, 0.120, 0.11, 0.14), (-0.28, 0.65, 0.175, 0.13, 0.21),
                   (-0.02, 0.63, 0.190, 0.14, 0.23), (0.22, 0.65, 0.165, 0.15, 0.21), (0.40, 0.68, 0.120, 0.14, 0.17),
                   (0.50, 0.70, 0.05, 0.08, 0.09)], 0.05)
    fd.chain([(0, 0.70, 0.34), (0, 0.86, 0.46), (0, 0.97, 0.53)], [0.130, 0.090, 0.070], 0.06)
    fd.chain([(0, 1.00, 0.52), (0, 0.965, 0.64), (0, 0.905, 0.745), (0, 0.890, 0.775)], [0.072, 0.058, 0.040, 0.034], 0.03)
    both(lambda s: fd.blob((s * 0.016, 0.898, 0.803), (0.006, 0.007, 0.012), 0.004, carve=True))
    eye_socket(fd, (0.052, 1.000, 0.605), 0.016)
    fd.chain([(0, 0.865, 0.725), (0, 0.80, 0.715), (0, 0.735, 0.70)], [0.030, 0.026, 0.009], 0.02)   # 수염
    front = [(0.085, 0.58, 0.31), (0.095, 0.36, 0.32), (0.095, 0.20, 0.305), (0.095, 0.07, 0.315), (0.095, 0.028, 0.332)]
    rear = [(0.095, 0.62, -0.36), (0.110, 0.41, -0.30), (0.110, 0.25, -0.43), (0.110, 0.075, -0.40), (0.110, 0.028, -0.378)]
    limb(fd, front, [0.085, 0.048, 0.031, 0.026, 0.032])
    limb(fd, rear, [0.120, 0.072, 0.034, 0.027, 0.032])
    fd.chain([(0, 0.76, -0.54), (0, 0.85, -0.59), (0, 0.87, -0.63)], [0.030, 0.026, 0.012], 0.02)
    both(lambda s: fin(fd, (s * 0.055, 1.00, 0.50), (s * 0.93, -0.18, -0.12), (0, 0.4, 0.9),
                       [(0, 0.025), (0.06, 0.036), (0.13, 0.016), (0.155, 0), (0.12, -0.020), (0.05, -0.030), (0, -0.022)], 0.018, 0.045, 0.02))
    horn = [(0.032, 1.05, 0.52), (0.050, 1.14, 0.485), (0.080, 1.185, 0.40), (0.115, 1.155, 0.30), (0.135, 1.08, 0.25)]
    limb(fd, horn, [0.028, 0.026, 0.021, 0.015, 0.008], 0.012)
    parts = Parts()
    both(lambda s: parts.eye((s * 0.049, 0.999, 0.606), (s, 0.10, 0.30), 0.018, AMBER_EYE))

    def paint(v, n):
        x, y, z = v.T
        f, big = fur(v, 23, 1), fbm(v, 2.6, 25)
        c = np.tile(rgb(0.66, 0.60, 0.50), (len(v), 1))
        patch = sstep(0.02, 0.12, fbm(v + 3.7, 1.7, 29) + 0.10 * sstep(0.1, 0.4, z))
        c = mix(c, rgb(0.215, 0.115, 0.060), patch * sstep(0.28, 0.42, y))
        c = mix(c, rgb(0.09, 0.055, 0.035), sstep(0.76, 0.80, y) * sstep(0.045, 0.02, np.abs(x)) * (z < 0.35))
        c = shade(c, (0.42, f), (0.22, big))
        c = mix(c, rgb(0.05, 0.03, 0.025), (1 - sstep(0.002, 0.005, np.abs(y - 0.878 - 0.25 * (0.78 - z)))) * sstep(0.72, 0.74, z) * 0.8)
        c = mix(c, rgb(0.030, 0.024, 0.020), 1 - sstep(0.042, 0.055, y))
        c = mix(c, rgb(0.10, 0.07, 0.06), sstep(0.785, 0.80, z))
        h = near_path(v, horn, 0.036) * sstep(1.04, 1.07, y + 0.5 * sstep(0.44, 0.38, z))
        ring = 0.5 + 0.5 * np.sin(np.arctan2(y - 1.05, z - 0.38) * 34.0)
        return mix(c, shade(np.tile(rgb(0.20, 0.155, 0.105), (len(v), 1)), (0.5, ring - 0.5)), h)
    return fd, paint, parts, dict(tris=6500, bump=[(65.0, 0.004), (26.0, 0.004)])


def build_monkey(rng):
    fd = sc.Field((-0.22, -0.02, -0.62), (0.22, 0.86, 0.46), 0.0075)
    add_trunk(fd, [(-0.26, 0.385, 0.02, 0.03, 0.03), (-0.21, 0.385, 0.075, 0.065, 0.08), (-0.08, 0.385, 0.090, 0.07, 0.10),
                   (0.06, 0.40, 0.092, 0.075, 0.10), (0.17, 0.42, 0.080, 0.075, 0.085), (0.23, 0.44, 0.03, 0.04, 0.04)], 0.03)
    fd.chain([(0, 0.45, 0.17), (0, 0.51, 0.23)], [0.062, 0.052], 0.03)
    fd.blob((0, 0.555, 0.255), (0.068, 0.072, 0.072), 0.03)
    fd.blob((0, 0.532, 0.315), (0.040, 0.034, 0.034), 0.022)                     # 주둥이
    fd.blob((0, 0.580, 0.312), (0.050, 0.012, 0.016), 0.014)                     # 눈두덩
    both(lambda s: fd.blob((s * 0.026, 0.562, 0.322), (0.012, 0.010, 0.012), 0.006, carve=True))
    both(lambda s: fd.blob((s * 0.072, 0.560, 0.245), (0.010, 0.022, 0.018), 0.008))
    front = [(0.066, 0.41, 0.155), (0.090, 0.235, 0.090), (0.078, 0.060, 0.158), (0.076, 0.016, 0.170), (0.076, 0.013, 0.215)]
    rear = [(0.062, 0.36, -0.165), (0.094, 0.235, -0.062), (0.080, 0.080, -0.225), (0.080, 0.018, -0.205), (0.080, 0.013, -0.125)]
    limb(fd, front, [0.042, 0.026, 0.018, 0.017, 0.011], 0.02)
    limb(fd, rear, [0.060, 0.036, 0.020, 0.018, 0.012], 0.02)
    tail = [(0, 0.41, -0.24), (0, 0.46, -0.34), (0, 0.58, -0.41), (0, 0.71, -0.42), (0, 0.80, -0.47), (0, 0.80, -0.54), (0, 0.75, -0.56)]
    fd.chain(*smooth(tail, [0.024, 0.019, 0.0155, 0.0125, 0.010, 0.0085, 0.0065]), 0.012)
    parts = Parts()
    both(lambda s: parts.eye((s * 0.025, 0.563, 0.318), (s * 0.18, 0.0, 1.0), 0.0095, BLACK_EYE))

    def paint(v, n):
        x, y, z = v.T
        f, big = fur(v * 1.6, 33), fbm(v, 6.0, 35)
        c = np.tile(rgb(0.175, 0.120, 0.066), (len(v), 1))
        c = mix(c, rgb(0.13, 0.095, 0.060), sstep(0.40, 0.46, y) * sstep(0.3, 0.9, n[:, 1]))
        c = mix(c, rgb(0.48, 0.41, 0.31), sstep(-0.1, -0.7, n[:, 1]) * sstep(0.25, 0.32, y))
        c = mix(c, rgb(0.50, 0.43, 0.33), near_path(v, [(0.045, 0.52, 0.27), (0.052, 0.56, 0.275)], 0.025) * 0.8)
        c = shade(c, (0.62, f), (0.26, big))
        face = 1 - sstep(0.75, 1.0, np.sqrt((x / 0.050) ** 2 + ((y - 0.548) / 0.047) ** 2)) * 1.0
        face = face * sstep(0.283, 0.297, z)
        skin = shade(np.tile(rgb(0.42, 0.215, 0.165), (len(v), 1)), (0.2, big))
        c = mix(c, skin, face)
        c = mix(c, skin * 0.75, sstep(0.066, 0.074, np.abs(x)) * (y > 0.53) * (z > 0.2))
        nose = near_path(v, [(0.006, 0.541, 0.348), (0.012, 0.539, 0.346)], 0.007)
        lips = (1 - sstep(0.002, 0.005, np.abs(y - 0.519 - 6.0 * x * x))) * (z > 0.325)
        c = mix(c, rgb(0.05, 0.02, 0.018), np.clip(nose + lips, 0, 1) * 0.85)
        return mix(c, rgb(0.060, 0.042, 0.036), 1 - sstep(0.030, 0.052, y))
    return fd, paint, parts, dict(tris=6500, bump=[(110.0, 0.0022)])


# ══════════════════════════════════════════════════════════════════════════════
# 파충류
# ══════════════════════════════════════════════════════════════════════════════
def scales(v, freq, seed):
    """비늘 경계 0(골)~1(가운데)."""
    return 1.0 - sstep(0.35, 0.75, worley(v, freq, seed))


def build_lizard(rng):
    T = [(-1.05, 0.070, 0.008, 0.010, 0.010), (-0.80, 0.085, 0.020, 0.024, 0.022), (-0.50, 0.120, 0.038, 0.045, 0.040),
         (-0.30, 0.160, 0.066, 0.062, 0.062), (-0.12, 0.175, 0.105, 0.075, 0.085), (0.10, 0.180, 0.115, 0.080, 0.090),
         (0.28, 0.190, 0.090, 0.070, 0.078), (0.42, 0.215, 0.058, 0.055, 0.058), (0.54, 0.235, 0.055, 0.050, 0.046),
         (0.66, 0.230, 0.045, 0.036, 0.034), (0.75, 0.222, 0.026, 0.022, 0.021), (0.775, 0.220, 0.008, 0.008, 0.008)]
    fd = sc.Field((-0.34, -0.015, -1.10), (0.34, 0.36, 0.82), 0.0095)
    add_trunk(fd, T, 0.03)
    front = [(0.055, 0.155, 0.250), (0.175, 0.132, 0.225), (0.205, 0.075, 0.275), (0.210, 0.046, 0.290), (0.235, 0.041, 0.350)]  # 이 종의 땅은 y=0.03(WildlifeVisual의 ground)
    rear = [(0.050, 0.150, -0.160), (0.180, 0.134, -0.115), (0.220, 0.080, -0.190), (0.225, 0.046, -0.190), (0.255, 0.041, -0.110)]
    limb(fd, front, [0.040, 0.031, 0.024, 0.022, 0.012], 0.025)
    limb(fd, rear, [0.050, 0.037, 0.027, 0.024, 0.012], 0.025)
    for path in (front, rear):
        a = np.array(path[3])
        for dx, dz in ((0.05, 0.035), (0.0, 0.065), (-0.03, 0.055)):
            limb(fd, [tuple(a), (a[0] + dx, 0.039, a[2] + dz + 0.01)], [0.015, 0.009], 0.008)
    both(lambda s: fd.blob((s * 0.040, 0.268, 0.600), (0.018, 0.012, 0.030), 0.015))
    parts = Parts()
    both(lambda s: parts.eye((s * 0.046, 0.252, 0.605), (s, 0.20, 0.25), 0.0115, AMBER_EYE))

    def paint(v, n):
        x, y, z = v.T
        big, sc1 = fbm(v, 5.0, 45), scales(v, 34.0, 41)
        c = np.tile(rgb(0.075, 0.075, 0.050), (len(v), 1))
        band = sstep(0.15, 0.75, np.sin(z * 34.0 + 1.4 * big) * 0.5 + 0.5)
        dots = 1 - sstep(0.24, 0.42, worley(v * np.array([1, 1, 1.1]), 21.0, 47))
        c = mix(c, rgb(0.36, 0.32, 0.13), np.clip(dots * (0.35 + 0.65 * band), 0, 1) * 0.9)
        c = mix(c, rgb(0.44, 0.38, 0.24), sstep(-0.25, -0.80, n[:, 1]))
        c = shade(c, (0.42, sc1 - 0.5), (0.22, big))
        mouth = (1 - sstep(0.002, 0.006, np.abs(y - (0.214 + 0.02 * sstep(0.75, 0.55, z))))) * sstep(0.56, 0.60, z)
        return mix(c, rgb(0.022, 0.016, 0.012), mouth)
    fd.scale_bump = (34.0, 0.0035, 41)
    return fd, paint, parts, dict(tris=6500, bump=[(120.0, 0.0012)])


def build_croc(rng):
    T = [(-2.10, 0.30, 0.012, 0.03, 0.03), (-1.70, 0.30, 0.050, 0.10, 0.085), (-1.15, 0.31, 0.120, 0.15, 0.125),
         (-0.70, 0.33, 0.215, 0.18, 0.175), (-0.25, 0.34, 0.330, 0.19, 0.225), (0.25, 0.34, 0.345, 0.19, 0.230),
         (0.65, 0.35, 0.270, 0.18, 0.200), (0.92, 0.37, 0.205, 0.155, 0.165), (1.15, 0.375, 0.215, 0.135, 0.145),
         (1.38, 0.355, 0.165, 0.085, 0.105), (1.62, 0.345, 0.112, 0.060, 0.080), (1.86, 0.345, 0.106, 0.062, 0.070),
         (1.98, 0.345, 0.070, 0.045, 0.050), (2.03, 0.345, 0.02, 0.015, 0.015)]
    fd = sc.Field((-0.72, -0.62, -2.15), (0.72, 0.72, 2.10), 0.019)
    jaw = Jaw(0.335, 1.08, 24.0, 0.0, 0.23, 0.96)
    head_and_jaw(fd, trunk(T), jaw, ((0.0, 0.42), (0.13, 0.045, 0.46)), ((0.0, 0.42), (0.12, 0.045, 0.44)), 0.014)
    front = [(0.20, 0.265, 0.62), (0.42, 0.225, 0.58), (0.47, 0.150, 0.66), (0.48, 0.114, 0.70), (0.52, 0.106, 0.82)]  # 배가 땅에 닿을 듯 낮다. 이 종의 땅은 y=0.08(WildlifeVisual의 ground)
    rear = [(0.18, 0.260, -0.58), (0.44, 0.235, -0.47), (0.50, 0.155, -0.60), (0.51, 0.114, -0.60), (0.56, 0.106, -0.44)]
    limb(fd, front, [0.105, 0.075, 0.058, 0.050, 0.026], 0.06)
    limb(fd, rear, [0.130, 0.092, 0.064, 0.054, 0.026], 0.06)
    for path in (front, rear):
        a = np.array(path[3])
        for dx, dz in ((0.09, 0.08), (0.0, 0.14), (-0.06, 0.11)):
            limb(fd, [tuple(a), (a[0] + dx, 0.102, a[2] + dz)], [0.036, 0.020], 0.02)
    both(lambda s: fd.blob((s * 0.105, 0.500, 1.200), (0.052, 0.042, 0.075), 0.04))      # 눈두덩
    fd.blob((0, 0.400, 1.900), (0.050, 0.030, 0.050), 0.03)                               # 코끝
    both(lambda s: fd.blob((s * 0.020, 0.432, 1.915), (0.010, 0.012, 0.014), 0.006, carve=True))
    # 등 비늘판: 앞뒤 줄이 어긋난 용골. 꼬리에서는 한 줄로 모여 톱니가 된다.
    for i, z in enumerate(np.arange(0.86, -0.75, -0.115)):
        _, rx, rt, _ = [float(q[0]) for q in curve(np.array([z]), T)]
        cy = float(curve(np.array([z]), T)[0][0])
        for x in ((0.045, 0.135, 0.225) if rx > 0.25 else (0.045, 0.12)):
            top = cy + rt * math.sqrt(max(1 - (x / rx) ** 2, 0.05))
            both(lambda s: fd.blob((s * x, top - 0.004, z), (0.024, 0.032, 0.050), 0.016))
    for z in np.arange(-0.80, -2.0, -0.092):
        cy, rx, rt, _ = [float(q[0]) for q in curve(np.array([z]), T)]
        h = 0.055 * (1 - 0.35 * abs(z + 1.4) / 0.6)
        off = max(0.0, 0.075 * (z + 1.35) / 0.55)
        both(lambda s: fd.blob((s * off, cy + rt * 0.95 + h * 0.35, z), (0.013, h, 0.044), 0.012))
    parts = Parts()
    both(lambda s: parts.eye((s * 0.137, 0.508, 1.215), (s, 0.18, 0.30), 0.026, AMBER_EYE))
    # 긴 주둥이라 턱 호 대신 턱선을 따라 직접 박는다.
    for lower in (False, True):
        for i in range(15):
            dz = 0.24 + i * 0.047 + (0.022 if lower else 0.0)
            w = float(curve(np.array([1.08 + dz]), T)[1][0]) * 0.86
            h = 0.045 * (1 + 0.55 * math.sin(i * 2.1) ** 2) * (1.35 if i in (3, 11) else 1.0)
            for s in (-1.0, 1.0):
                if lower:
                    b = jaw.opened(s * w, -0.004, dz)
                    up = jaw.opened(s * 0.12, 1, 0) - jaw.opened(0, 0, 0)
                else:
                    b, up = np.array([s * w, jaw.y + 0.004, jaw.z + dz]), np.array([s * 0.12, -1.0, 0.0])
                parts.tooth(b, up, (s, 0, 0.1), h, 0.012, 0.011, 0.004)

    def paint(v, n):
        x, y, z = v.T
        big, sc1 = fbm(v, 2.4, 55), scales(v, 15.0, 51)
        c = np.tile(rgb(0.085, 0.080, 0.045), (len(v), 1))
        c = mix(c, rgb(0.035, 0.036, 0.024), sstep(0.05, 0.40, fbm(v * np.array([0.8, 0.8, 1.6]), 3.0, 57)) * 0.85)
        c = mix(c, rgb(0.205, 0.175, 0.095), sstep(0.35, -0.1, n[:, 1]) * 0.6)
        c = mix(c, rgb(0.46, 0.41, 0.27), sstep(-0.35, -0.85, n[:, 1]))
        c = shade(c, (0.40, sc1 - 0.5), (0.25, big))
        m, deep = mouth_mask(v, jaw, ((0.0, 0.42), (0.13, 0.045, 0.46)), ((0.0, 0.42), (0.12, 0.045, 0.44)), 0.22)
        flesh = mix(np.tile(rgb(0.52, 0.27, 0.20), (len(v), 1)), rgb(0.12, 0.03, 0.025), deep)
        return mix(c, flesh, m * (z > 1.05))
    fd.scale_bump = (15.0, 0.007, 51)
    return fd, paint, parts, dict(tris=8500, bump=[(45.0, 0.003)], jaw=jaw)


def scutes(x, z):
    """등딱지 판 경계까지의 거리. 가운데 줄과 옆줄의 큰 판을 가장자리의 작은 판 스물여섯 장이 두른다."""
    ax = np.abs(x)
    e = np.sqrt((x / 0.355) ** 2 + (z / 0.47) ** 2)
    side = 0.105 + 0.040 * np.cos(z * 38.0)
    row = (ax > side) * 0.0827
    zz = z + row
    inner = np.minimum(np.abs(ax - side), np.abs(zz - np.round(zz / 0.1653) * 0.1653))
    a = np.arctan2(x / 0.355, z / 0.47) / (2 * np.pi) * 26
    rim = np.abs(a - np.round(a)) / 26 * 2 * np.pi * 0.40
    ring = np.abs(e - 0.80) * 0.40
    return np.where(e > 0.80, np.minimum(rim, ring), np.minimum(inner, ring))


def build_turtle(rng):
    fd = sc.Field((-0.72, -0.01, -0.62), (0.72, 0.42, 0.72), 0.0105)
    # 등딱지: 앞이 넓고 뒤가 뾰족한 돔.
    X, Y, Z = fd.grid()
    w = 0.355 * (1 - 0.22 * sstep(0.0, -0.55, Z)) * (1 - 0.06 * sstep(0.2, 0.45, Z))
    top = (np.sqrt((X / w) ** 2 + (np.maximum(Y - 0.115, 0) / 0.215) ** 2 + (Z / 0.47) ** 2) - 1) * 0.20
    fd.d[:] = np.maximum(top, (0.095 - Y)).astype(np.float32)
    plates = scutes(X, Z)
    fd.d += (0.006 * np.exp(-(plates / 0.011) ** 2) * (Y > 0.13)).astype(np.float32)
    fd.d[:] = smin(fd.d, ((np.sqrt((X / (w * 0.93)) ** 2 + ((Y - 0.10) / 0.075) ** 2 + (Z / 0.435) ** 2) - 1) * 0.07).astype(np.float32), 0.02)
    fd.chain([(0, 0.125, 0.36), (0, 0.155, 0.48), (0, 0.175, 0.56)], [0.085, 0.066, 0.066], 0.03)
    fd.blob((0, 0.180, 0.580), (0.066, 0.062, 0.090), 0.03)
    fd.blob((0, 0.160, 0.655), (0.030, 0.034, 0.034), 0.025)
    both(lambda s: fin(fd, (s * 0.22, 0.115, 0.27), (s * 0.90, -0.16, 0.20), (0, 0, 1),
                       [(-0.05, 0.085), (0.12, 0.110), (0.28, 0.060), (0.42, -0.080), (0.46, -0.170), (0.41, -0.165), (0.26, -0.070), (0.10, -0.060), (-0.05, -0.075)], 0.030, 0.07, 0.03))
    both(lambda s: fin(fd, (s * 0.17, 0.095, -0.34), (s * 0.70, -0.16, -0.62), (0, 0, 1),
                       [(-0.04, 0.060), (0.10, 0.070), (0.21, 0.040), (0.23, -0.02), (0.18, -0.065), (0.05, -0.060), (-0.04, -0.045)], 0.026, 0.06, 0.03))
    fd.chain([(0, 0.10, -0.42), (0, 0.075, -0.52)], [0.028, 0.010], 0.02)
    parts = Parts()
    both(lambda s: parts.eye((s * 0.055, 0.192, 0.605), (s, 0.15, 0.40), 0.0145, BLACK_EYE))

    def paint(v, n):
        x, y, z = v.T
        big = fbm(v, 6.0, 65)
        shell = (y > 0.108) * (np.sqrt((x / 0.36) ** 2 + (z / 0.475) ** 2) < 1.03)
        cell = worley(v * np.array([1, 0.4, 1]), 6.2, 61)
        c1 = mix(np.tile(rgb(0.060, 0.050, 0.026), (len(v), 1)), rgb(0.285, 0.165, 0.055), np.clip(1.15 - cell * 1.5 + 0.45 * big, 0, 1))
        pl = scutes(x, z)
        c1 = mix(c1, rgb(0.42, 0.34, 0.19), (1 - sstep(0.003, 0.009, pl)) * 0.55)
        net = 1 - sstep(0.52, 0.66, worley(v, 19.0, 63))
        c2 = mix(np.tile(rgb(0.52, 0.49, 0.33), (len(v), 1)), rgb(0.115, 0.125, 0.070), net)
        c2 = mix(c2, rgb(0.60, 0.55, 0.38), sstep(-0.2, -0.7, n[:, 1]))
        return shade(mix(c2, c1, shell.astype(float)), (0.18, big))
    return fd, paint, parts, dict(tris=5500, bump=[(80.0, 0.0015)])


# ══════════════════════════════════════════════════════════════════════════════
# 새. *_fly = 날개를 수평으로 편 몸, *_sit = 날개를 접고 선 몸.
# ══════════════════════════════════════════════════════════════════════════════
def feather(v, seed, span_axis=0):
    """깃 가닥 무늬. 날개는 앞뒤(z), 몸은 비늘처럼."""
    s = np.array([60.0, 60.0, 60.0])
    s[2] = 14.0
    return value_noise(v * s, 1.0, seed)


def bird_fly(body, wing, tail, wy, head, back=-0.62):
    fd = sc.Field((-0.86, -0.13, back), (0.86, 0.16, 0.40), 0.0085)
    add_trunk(fd, body, 0.02)
    for c, r in head:
        fd.blob(c, r, 0.02)
    both(lambda s: fin(fd, (s * 0.02, wy, 0.0), (s, 0.0, 0.0), (0, 0, 1), wing, 0.017, 0.055, 0.022))
    fin(fd, (0, 0.012, 0), (0, 0, 1), (1, 0, 0), tail, 0.010, 0.05, 0.02)
    return fd


GULL_WING = [(0, 0.085), (0.18, 0.125), (0.32, 0.120), (0.50, 0.060), (0.68, -0.040), (0.76, -0.105), (0.70, -0.115), (0.55, -0.090), (0.36, -0.045), (0.18, -0.070), (0, -0.095)]


def gull_paint(sit):
    def paint(v, n):
        x, y, z = v.T
        f, big = feather(v, 71), fbm(v, 9.0, 73)
        white, grey, dark = rgb(0.80, 0.80, 0.78), rgb(0.34, 0.37, 0.41), rgb(0.022, 0.022, 0.024)
        c = np.tile(white, (len(v), 1))
        if sit:
            wing = near_path(v, [(0.062, 0.235, 0.05), (0.052, 0.200, -0.12), (0.030, 0.175, -0.22)], 0.052) * (np.abs(x) > 0.022)
            c = mix(c, grey, wing)
            c = mix(c, dark, sstep(-0.165, -0.185, z) * sstep(0.150, 0.165, y) * wing)
            beak = sstep(0.198, 0.206, z)
            legs = 1 - sstep(0.105, 0.115, y)
        else:
            wing = sstep(0.065, 0.10, np.abs(x)) * (n[:, 1] > -0.2)
            c = mix(c, grey, wing)
            c = mix(c, white, sstep(0.10, 0.12, np.abs(x)) * sstep(-0.045, -0.06, z + 0.12 * sstep(0.45, 0.75, np.abs(x))) * (np.abs(x) < 0.55) * 0.8)
            c = mix(c, dark, sstep(0.60, 0.66, np.abs(x)))
            beak = sstep(0.262, 0.270, z)
            legs = np.zeros(len(v))
        c = shade(c, (0.10, f), (0.06, big))
        c = mix(c, rgb(0.78, 0.42, 0.04), beak)
        return mix(c, rgb(0.70, 0.40, 0.10), legs)
    return paint


def build_gull_fly(rng):
    fd = bird_fly([(-0.20, 0.0, 0.012, 0.012, 0.012), (-0.12, 0.0, 0.045, 0.034, 0.038), (0.0, 0.0, 0.066, 0.052, 0.062),
                   (0.10, 0.004, 0.056, 0.048, 0.056), (0.17, 0.012, 0.040, 0.038, 0.040), (0.21, 0.014, 0.02, 0.02, 0.02)],
                  GULL_WING, [(-0.10, 0.03), (-0.24, 0.075), (-0.265, 0.0), (-0.24, -0.075), (-0.10, -0.03)], 0.022,
                  [((0, 0.020, 0.215), (0.036, 0.036, 0.044))])
    fd.chain([(0, 0.016, 0.24), (0, 0.010, 0.285), (0, 0.000, 0.305)], [0.014, 0.011, 0.007], 0.01)
    parts = Parts()
    both(lambda s: parts.eye((s * 0.028, 0.028, 0.232), (s, 0.1, 0.3), 0.0075, BLACK_EYE))
    return fd, gull_paint(False), parts, dict(tris=3600, bump=[(90.0, 0.001)])


def sit_body(fd, legs_r=0.0085):
    limb(fd, [(0.032, 0.150, 0.0), (0.034, 0.075, 0.004), (0.034, 0.012, 0.0)], [0.020, legs_r, legs_r], 0.012)
    for dx, dz in ((0.022, 0.050), (0.0, 0.058), (-0.020, 0.048)):
        limb(fd, [(0.034, 0.010, 0.0), (0.034 + dx, 0.008, dz)], [0.0085, 0.0065], 0.004)


def build_gull_sit(rng):
    fd = sc.Field((-0.13, -0.012, -0.32), (0.13, 0.41, 0.28), 0.006)
    fd.chain([(0, 0.215, 0.055), (0, 0.205, -0.03), (0, 0.185, -0.12), (0, 0.170, -0.19)], [0.066, 0.068, 0.046, 0.016], 0.03)
    fd.chain([(0, 0.235, 0.075), (0, 0.300, 0.115), (0, 0.335, 0.130)], [0.052, 0.036, 0.036], 0.03)
    fd.blob((0, 0.340, 0.145), (0.034, 0.034, 0.042), 0.015)
    fd.chain([(0, 0.336, 0.178), (0, 0.330, 0.222), (0, 0.318, 0.240)], [0.013, 0.010, 0.006], 0.008)
    both(lambda s: fd.chain([(s * 0.058, 0.232, 0.055), (s * 0.058, 0.205, -0.08), (s * 0.022, 0.176, -0.24)], [0.030, 0.034, 0.010], 0.012))
    sit_body(fd)
    parts = Parts()
    both(lambda s: parts.eye((s * 0.027, 0.348, 0.160), (s, 0.1, 0.3), 0.0072, BLACK_EYE))
    return fd, gull_paint(True), parts, dict(tris=3600, bump=[(90.0, 0.001)])


def macaw_paint(sit):
    red, blue, yellow = rgb(0.62, 0.022, 0.018), rgb(0.018, 0.085, 0.36), rgb(0.80, 0.50, 0.025)

    def paint(v, n):
        x, y, z = v.T
        f, big = feather(v, 81), fbm(v, 9.0, 83)
        c = np.tile(red, (len(v), 1))
        if sit:
            wing = (np.abs(x) > 0.036) * near_path(v, [(0.058, 0.235, 0.0), (0.052, 0.120, -0.055), (0.030, 0.030, -0.105)], 0.050)
            t = 0.245 - y + 0.02 * f
            tail_z, head, beak = 1 - sstep(-0.02, 0.02, y), (0.0, 0.318, 0.052), (z > 0.082) * (y < 0.335) * (np.abs(x) < 0.022)
        else:
            wing = sstep(0.060, 0.085, np.abs(x))
            t = 0.075 - z + 0.05 * sstep(0.3, 0.6, np.abs(x)) + 0.02 * f + 0.05
            tail_z, head, beak = sstep(-0.24, -0.34, z), (0.0, 0.018, 0.180), z > 0.225
        c = mix(c, yellow, wing * sstep(0.070, 0.085, t))
        c = mix(c, blue, wing * sstep(0.115, 0.135, t))
        c = mix(c, blue, np.clip(tail_z, 0, 1) * 0.9)
        cheek = 1 - sstep(0.75, 1.0, np.sqrt(((y - head[1]) / 0.022) ** 2 + ((z - head[2] - 0.008) / 0.024) ** 2))
        c = shade(c, (0.26, f), (0.10, big))
        c = mix(c, rgb(0.78, 0.72, 0.66), cheek * (np.abs(x) > 0.018))
        low = beak * ((y < head[1] - 0.018) if not sit else (y < 0.306))
        c = mix(c, rgb(0.62, 0.55, 0.42), np.asarray(beak, float))
        c = mix(c, rgb(0.02, 0.018, 0.018), np.asarray(low, float))
        if sit:
            c = mix(c, rgb(0.09, 0.085, 0.08), near_path(v, [(0.028, 0.10, 0.030), (0.028, 0.055, 0.055)], 0.018))
        return c
    return paint


def build_macaw_fly(rng):
    fd = bird_fly([(-0.20, 0.0, 0.014, 0.014, 0.014), (-0.10, 0.0, 0.040, 0.034, 0.038), (0.02, 0.0, 0.058, 0.048, 0.056),
                   (0.12, 0.006, 0.046, 0.042, 0.046), (0.17, 0.012, 0.030, 0.030, 0.030)],
                  [(0, 0.075), (0.16, 0.105), (0.30, 0.095), (0.42, 0.045), (0.50, -0.040), (0.47, -0.105), (0.36, -0.125), (0.20, -0.105), (0, -0.085)],
                  [(-0.10, 0.030), (-0.28, 0.046), (-0.50, 0.032), (-0.70, 0.016), (-0.84, 0.0), (-0.70, -0.016), (-0.50, -0.032), (-0.28, -0.046), (-0.10, -0.030)], 0.020,
                  [((0, 0.020, 0.182), (0.040, 0.042, 0.048))], back=-0.88)
    fd.chain([(0, 0.022, 0.215), (0, 0.012, 0.243), (0, -0.018, 0.250)], [0.022, 0.017, 0.007], 0.01)
    parts = Parts()
    both(lambda s: parts.eye((s * 0.034, 0.028, 0.192), (s, 0.05, 0.25), 0.0070, AMBER_EYE))
    return fd, macaw_paint(False), parts, dict(tris=3600, bump=[(90.0, 0.0012)])


def build_macaw_sit(rng):
    fd = sc.Field((-0.12, -0.52, -0.34), (0.12, 0.40, 0.17), 0.006)
    fd.chain([(0, 0.245, 0.018), (0, 0.170, -0.005), (0, 0.085, -0.045)], [0.050, 0.062, 0.036], 0.03)
    fd.blob((0, 0.320, 0.040), (0.040, 0.044, 0.048), 0.03)
    fd.chain([(0, 0.324, 0.078), (0, 0.310, 0.104), (0, 0.280, 0.104)], [0.022, 0.016, 0.006], 0.008)
    both(lambda s: fd.chain([(s * 0.046, 0.235, 0.0), (s * 0.052, 0.135, -0.045), (s * 0.026, 0.020, -0.110)], [0.026, 0.032, 0.010], 0.012))
    fd.chain([(0, 0.070, -0.060), (0, -0.10, -0.130), (0, -0.30, -0.205), (0, -0.48, -0.270)], [0.028, 0.026, 0.017, 0.0075], 0.02, )
    limb(fd, [(0.028, 0.105, 0.012), (0.028, 0.060, 0.040), (0.030, 0.056, 0.062)], [0.018, 0.011, 0.009], 0.01)
    parts = Parts()
    both(lambda s: parts.eye((s * 0.0365, 0.332, 0.054), (s, 0.05, 0.25), 0.0068, AMBER_EYE))
    return fd, macaw_paint(True), parts, dict(tris=3600, bump=[(90.0, 0.0012)], tex=512)


BUILD = {n[6:]: f for n, f in list(globals().items()) if n.startswith("build_")}


def produce(key, prefix="wild_", builders=None):
    """한 종을 조형하고 굽고 내보낸다. hazard_sculpt.py도 이 함수를 쓴다."""
    import bpy
    name = prefix + key
    mg.reset_scene()
    fd, paint, parts, info = (builders or BUILD)[key](np.random.default_rng(sum(map(ord, key))))
    if hasattr(fd, "scale_bump"):
        freq, height, seed = fd.scale_bump
        m = np.abs(fd.d) < fd.step * 2.5
        G = np.stack([g[m] for g in fd.grid()], 1).astype(float)
        fd.d[m] += (height * (0.5 - scales(G, freq, seed))).astype(np.float32)
    v, f = sc.keep_largest(*fd.mesh())
    v = v.astype(np.float64)
    high = sc.to_object("high", v, f)
    col = np.clip(paint(v, sc.vertex_normals(high)), 0.004, 0.9)
    at = high.data.color_attributes.new("Col", "FLOAT_COLOR", "POINT")
    at.data.foreach_set("color", np.concatenate([col, np.ones((len(v), 1))], 1).astype(np.float32).ravel())

    body = sc.to_object("body", v, f)
    mg.decimate_to_budget(body, info["tris"])
    if "clean" in info:      # 몸이 작은 종은 감면 뒤에 넓이가 0에 가까운 면이 남는다
        import bmesh
        bm = bmesh.new()
        bm.from_mesh(body.data)
        bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=info["clean"])
        bmesh.ops.dissolve_degenerate(bm, dist=info["clean"], edges=bm.edges[:])
        bmesh.ops.triangulate(bm, faces=bm.faces[:])
        bm.to_mesh(body.data)
        bm.free()
    body.data.polygons.foreach_set("use_smooth", np.ones(len(body.data.polygons), dtype=bool))
    sc.unwrap(body, 0.004)
    size = int(os.environ.get("MG_TEX", "1024"))
    sc.bake(high, body, size, os.path.join(TEX, name), info["bump"], fd.step * 2.2)
    bpy.data.objects.remove(high)
    body.data.materials.clear()
    for at in list(body.data.color_attributes):
        body.data.color_attributes.remove(at)

    objs = [body, parts.build()]                 # 순서 계약: body 먼저
    before = objs[0].data.vertices[0].co.copy()
    stats = mg.enforce_contract_group(objs, tri_budget=mg.TRI_BUDGET["creature"], tri_floor=500, name=name, align="bbox")
    off = np.array(objs[0].data.vertices[0].co - before)
    out = os.path.join(mg.MODELS_DIR, name + ".obj")
    mg.export_obj(objs, out)
    mg.verify_obj_file(out, stats)
    mg.inject_usemtl(out)
    line = f"WILD_RIG {name} tris={stats['tris']} size=({', '.join('%.3f' % q for q in stats['size'])}) offset=({', '.join('%.4f' % q for q in off)})"
    print(line, flush=True)


if __name__ == "__main__":
    for k in ([a.replace("wild_", "") for a in sys.argv[1:]] or list(BUILD)):
        produce(k)
