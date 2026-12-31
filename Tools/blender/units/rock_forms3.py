"""
rock_forms3.py - 육상 바위 24종의 모양을 새로 만든다(3단계 그래픽).

예전 바위는 구를 흔들거나 상자를 쌓은 모양이라 버섯, 상자, 도넛처럼 읽혔다. 여기서는 실제 바위가
생기는 순서를 따른다.
  1. 절리(갈라지는 면)로 잘린 덩어리를 만든다. 평평한 면과 날카로운 모서리가 여기서 나온다.
  2. 지층마다 단단함이 달라 띠 모양으로 들어가고 나온다.
  3. 틈을 파고, 모서리를 깨고, 잔 요철을 얹는다.
파일 이름, 바깥 크기, 밑면 높이는 예전과 같다. 충돌 헐(_col)이 있던 바위는 새 모양에서 헐을 다시 뽑는다.

UV 는 무늬 좌표가 아니다. MG/Rock 이 월드 좌표로 무늬를 찍으므로 U = 그늘짐(AO), V = 모서리 도드라짐
(0.5 가 평평함)을 싣는다.

    python3 Tools/blender/units/rock_forms3.py [이름 ...]     (pip: bpy scikit-image scipy)
"""

import hashlib
import math
import os
import re
import sys

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree
from scipy.ndimage import gaussian_filter
from scipy.spatial import ConvexHull
from skimage.measure import marching_cubes

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
from sculpt import fbm, keep_largest, smax, smin, sstep, value_noise  # noqa: E402

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", ".."))
MODELS = os.path.join(ROOT, "Assets", "_Project", "Resources", "Models")


# ── 조각 도구 ───────────────────────────────────────────────────────────────
def unit(v):
    v = np.asarray(v, float)
    return v / np.linalg.norm(v)


def block(P, center, size, seed, yaw=0.0, tilt=(0.0, 0.0), chips=9, jitter=0.16, k=0.05, taper=0.0):
    """절리로 잘린 덩어리 하나. 여섯 면이 조금씩 기울고, 모서리 몇 곳이 비스듬히 떨어져 나간다."""
    rng = np.random.default_rng(seed)
    half = np.asarray(size, float) / 2
    cy, sy = math.cos(math.radians(yaw)), math.sin(math.radians(yaw))
    q = P - np.asarray(center, float)
    q = np.stack([q[:, 0] * cy + q[:, 2] * sy, q[:, 1], -q[:, 0] * sy + q[:, 2] * cy], 1)
    tx, tz = math.radians(tilt[0]), math.radians(tilt[1])
    q = np.stack([q[:, 0], q[:, 1] * math.cos(tx) + q[:, 2] * math.sin(tx), -q[:, 1] * math.sin(tx) + q[:, 2] * math.cos(tx)], 1)
    q = np.stack([q[:, 0] * math.cos(tz) + q[:, 1] * math.sin(tz), -q[:, 0] * math.sin(tz) + q[:, 1] * math.cos(tz), q[:, 2]], 1)
    d = np.full(len(P), -1e3)
    for axis in range(3):
        for s in (-1, 1):
            n = np.zeros(3)
            n[axis] = s
            amount = jitter * (0.45 if axis == 1 else 1.0)
            n = n + rng.normal(0, amount, 3)
            if axis != 1:
                n[1] += taper
            n = unit(n)
            d = smax(d, q @ n - half[axis] * abs(n[axis]) * rng.uniform(0.90, 1.0), k)
    for _ in range(chips):
        n = unit(rng.normal(0, 1, 3) * (1, 0.8, 1) + (0, 0.25, 0))
        reach = float(np.abs(n) @ half)
        d = smax(d, q @ n - reach * rng.uniform(0.66, 0.90), k)
    return d


def strata(d, P, seed, thick=0.35, amp=0.10, dip=(0.10, 1.0, 0.06), groove=0.05):
    """지층. 층마다 들어간 정도가 다르고 층 사이에는 가는 홈이 있다."""
    rng = np.random.default_rng(seed)
    t = (P @ unit(dip)) / thick + fbm(P, 0.55, seed, 3) * 0.55 + 200.0
    edges = np.cumsum(rng.uniform(0.35, 1.8, 420))
    i = np.clip(np.searchsorted(edges, t), 1, 418)
    depth = rng.uniform(-1, 1, 420)
    lo, hi = edges[i - 1], edges[i]
    w = 0.16
    near = np.minimum(t - lo, hi - t)
    blend_lo = np.clip((t - lo) / w, 0, 1) * 0.5 + 0.5
    blend_hi = np.clip((hi - t) / w, 0, 1) * 0.5 + 0.5
    off = depth[i] * np.minimum(blend_lo, blend_hi) + depth[i - 1] * (1 - blend_lo) + depth[i + 1] * (1 - blend_hi)
    fade = 0.5 + 0.5 * sstep(-0.35, 0.35, value_noise(P, 0.7, seed + 5))
    return d + (off * amp + np.exp(-(near / 0.10) ** 2) * groove) * fade


def joints(d, P, seed, spacing=1.0, depth=0.10, width=0.035, yaw=20.0):
    """세로로 갈라진 틈 두 방향. 군데군데 끊긴다."""
    for a in (yaw, yaw + 78.0):
        m = np.array([math.cos(math.radians(a)), 0.12, math.sin(math.radians(a))])
        t = (P @ unit(m) + fbm(P, 0.8, seed + int(a), 3) * 0.22) / spacing + 0.37 * seed
        dist = np.abs(t - np.round(t)) * spacing
        on = sstep(-0.10, 0.35, value_noise(P, 0.45, seed + 40 + int(a)))
        d = d + np.exp(-(dist / width) ** 2) * depth * on
    return d


def rough(d, P, seed, big=0.10, mid=0.045, small=0.014):
    """큰 굽이, 깨진 면, 잔 알갱이."""
    ridge = 1.0 - 2.0 * np.abs(value_noise(P, 2.3, seed + 3))
    return d + fbm(P, 0.75, seed, 3) * big + ridge * mid * 0.6 + fbm(P, 3.6, seed + 9, 2) * mid + value_noise(P, 11.0, seed + 11) * small


def union(parts, k=0.05):
    d = parts[0]
    for p in parts[1:]:
        d = smin(d, p, k)
    return d


# ── 바위별 모양. (너비, 높이, 깊이), 밑면 y, 삼각형 상한, 만드는 함수 ────────────────
def weather(d, P, s, thick=0.35, amp=0.09, big=0.09, mid=0.04, spacing=1.1, depth=0.10, dip=(0.12, 1, 0.07)):
    return rough(joints(strata(d, P, s, thick, amp, dip), P, s + 1, spacing, depth), P, s + 2, big, mid)


def boulder(s, size, pieces, **kw):
    """덩어리 몇 개가 겹친 낮은 바위."""
    def make(P):
        return weather(union([block(P, c, z, s + i * 7, yaw=y, tilt=t, chips=11, k=0.07) for i, (c, z, y, t) in enumerate(pieces)], 0.03), P, s,
                       **dict(dict(thick=0.30, amp=0.045, big=0.10, mid=0.035, spacing=0.9, depth=0.06), **kw))
    return make


def mega_a(P):
    d = union([block(P, (0.05, 1.75, 0), (3.5, 4.3, 3.2), 311, 12, (3, -4), 13, 0.13, 0.10, 0.05),
               block(P, (-0.9, 0.9, 0.7), (1.9, 2.0, 1.7), 317, 35, (0, 8), 9)], 0.04)
    return weather(d, P, 310, 0.55, 0.10, 0.16, 0.05, 1.5, 0.16)


def mega_b(P):
    d = union([block(P, (0.1, 2.5, -0.05), (2.7, 5.3, 2.4), 331, 25, (-3, 5), 12, 0.12, 0.05, 0.04),
               block(P, (-0.75, 1.35, 0.55), (1.7, 2.9, 1.7), 334, 8, (4, 3), 9),
               block(P, (0.9, 0.8, 0.6), (1.4, 1.8, 1.5), 339, 50, (0, -6), 9)], 0.03)
    return weather(d, P, 330, 0.48, 0.12, 0.12, 0.05, 1.1, 0.16)


def stack_a(P):
    d = union([block(P, (0, 0.55, 0), (2.7, 1.3, 2.4), 351, 10, (2, 3), 8),
               block(P, (0.14, 1.52, 0.06), (2.25, 0.95, 2.05), 352, 32, (-3, -5), 9),
               block(P, (-0.12, 2.28, -0.08), (1.75, 0.85, 1.6), 353, 62, (4, 4), 9),
               block(P, (0.05, 2.95, 0.02), (1.15, 0.75, 1.1), 354, 15, (-5, 6), 10)], 0.02)
    return weather(d, P, 350, 0.30, 0.06, 0.08, 0.035, 0.8, 0.07)


def cliff(s, curve):
    """단애. 앞(+Z)은 층층이 끊긴 수직면, 뒤는 흙에 묻히는 비탈이다."""
    def make(P):
        half = 4.25 if curve == 0 else 4.75
        rng = np.random.default_rng(s)
        parts = []
        x = -half + 0.5
        i = 0
        while x < half - 0.2:
            w = rng.uniform(1.3, 2.3)
            u = (x + w / 2) / half
            top = (5.5 if curve == 0 else 6.3) * (1 - 0.42 * abs(u) ** 2.2) * rng.uniform(0.80, 1.0)
            front = 0.55 + curve * u * u + rng.uniform(-0.35, 0.35)
            parts.append(block(P, (x + w / 2, top / 2 - 0.6, front - 0.9), (w * 1.35, top + 1.6, 3.0), s + i, rng.uniform(-14, 14), (rng.uniform(-3, 3), rng.uniform(-3, 3)), 7, 0.10, 0.05, 0.05))
            if rng.random() < 0.75:
                h = rng.uniform(0.7, 1.9)
                parts.append(block(P, (x + w / 2 + rng.uniform(-0.4, 0.4), h / 2 - 0.5, front + 0.75), (w * 0.9, h + 0.9, 1.3), s + 50 + i, rng.uniform(-35, 35), (rng.uniform(-8, 8), 0), 9))
            x += w * 0.86
            i += 1
        d = union(parts, 0.04)
        back = P[:, 2] * -0.80 + P[:, 1] * 0.42 - 2.35 + fbm(P, 0.6, s + 3, 3) * 0.3
        d = smax(d, back, 0.25)
        return weather(d, P, s, 0.62, 0.15, 0.13, 0.05, 1.5, 0.20, (0.10, 1, 0.05))
    return make


def rubble(s, n, spread, size, heap):
    """깨져 나온 돌조각 무더기."""
    def make(P):
        rng = np.random.default_rng(s)
        parts = []
        for i in range(n):
            a, r = rng.uniform(0, 6.283), math.sqrt(rng.uniform(0, 1))
            z = rng.uniform(*size) * (1.15 - 0.55 * r)
            c = (math.cos(a) * r * spread[0], z * 0.18 + heap * (1 - r) * rng.uniform(0.3, 1.0), math.sin(a) * r * spread[1])
            parts.append(block(P, c, (z * rng.uniform(0.8, 1.25), z * rng.uniform(0.45, 0.8), z * rng.uniform(0.7, 1.1)), s + i * 3, rng.uniform(0, 180), (rng.uniform(-22, 22), rng.uniform(-22, 22)), 6, 0.18, 0.02))
        return rough(union(parts, 0.012), P, s, 0.03, 0.02, 0.008)
    return make


def arch(P):
    x, y, z = P.T
    legs = [block(P, (-2.35, 1.3, 0.05), (1.65, 3.2, 1.95), 401, 8, (0, -5), 8, 0.12, 0.05, 0.05),
            block(P, (2.30, 1.2, -0.05), (1.75, 3.0, 1.85), 402, -14, (2, 6), 8, 0.12, 0.05, 0.05),
            block(P, (-2.75, 0.5, 0.25), (1.2, 1.3, 1.5), 403, 30, (0, 0), 9),
            block(P, (2.75, 0.45, 0.2), (1.1, 1.1, 1.5), 404, 50, (0, 0), 9)]
    top = [block(P, (-1.35, 3.25, 0), (2.9, 1.75, 1.75), 405, 5, (0, -10), 9, 0.12, 0.05),
           block(P, (0.35, 3.45, -0.02), (2.4, 1.35, 1.55), 406, -6, (3, 2), 9, 0.12, 0.05),
           block(P, (1.75, 3.05, 0), (2.3, 1.7, 1.7), 407, 10, (0, 13), 9, 0.12, 0.05)]
    d = union(legs + top, 0.10)
    # 사람이 지나가는 구멍. 위쪽은 좁고 한쪽으로 치우친다.
    hole = np.sqrt(((x + 0.08) / 1.42) ** 2 + (np.maximum(y - 1.0, 0) / 1.62) ** 2) - 1.0
    d = smax(d, -(hole * 1.2), 0.12)
    return weather(d, P, 400, 0.42, 0.10, 0.09, 0.045, 1.2, 0.12)


def spire(P):
    q = P - np.stack([0.16 * np.sin(P[:, 1] * 0.55), 0 * P[:, 1], 0.10 * np.cos(P[:, 1] * 0.7)], 1)
    d = union([block(q, (0, 1.2, 0), (2.2, 2.9, 1.9), 421, 10, (0, 0), 9, 0.12, 0.05, 0.12),
               block(q, (0.05, 3.1, 0), (1.65, 2.7, 1.45), 422, 38, (2, -2), 9, 0.10, 0.04, 0.06),
               block(q, (-0.08, 4.9, 0.02), (1.25, 2.2, 1.12), 423, 12, (-2, 3), 9, 0.10, 0.04, 0.07),
               block(q, (0.0, 6.3, 0.0), (0.85, 1.6, 0.78), 424, 48, (3, 4), 10, 0.14, 0.03, 0.14),
               block(q, (0.65, 0.6, 0.35), (1.1, 1.7, 1.0), 425, 60, (0, -8), 8)], 0.05)
    return weather(d, P, 420, 0.46, 0.12, 0.07, 0.04, 1.0, 0.12, (0.16, 1, 0.05))


def columns(P):
    """주상절리. 육각에 가까운 기둥이 서로 다른 높이에서 부러져 있다."""
    rng = np.random.default_rng(441)
    x, y, z = P.T
    pts = []
    for i in range(-5, 6):
        for j in range(-5, 6):
            c = np.array([(i + 0.5 * (j % 2)) * 0.64, j * 0.56]) + rng.uniform(-0.08, 0.08, 2)
            if (c[0] / 1.95) ** 2 + (c[1] / 1.62) ** 2 < 1.0:
                pts.append(c)
    pts = np.array(pts)
    lean_x, lean_z = x - y * 0.06, z + y * 0.03
    D = np.stack([(lean_x - c[0]) ** 2 + (lean_z - c[1]) ** 2 for c in pts], 0)
    order = np.argsort(D, 0)[:2]
    a = np.take_along_axis(D, order[:1], 0)[0]
    b = np.take_along_axis(D, order[1:2], 0)[0]
    gap = np.sqrt(b) - np.sqrt(a)
    r = np.hypot(pts[:, 0] / 1.95, pts[:, 1] / 1.62)
    h = 5.05 * (1 - 0.72 * r ** 1.7) * rng.uniform(0.80, 1.0, len(pts))
    h[np.argmin(r)] = 5.05
    sl = rng.uniform(-0.22, 0.22, (len(pts), 2))
    k = order[0]
    top = y - h[k] - sl[k, 0] * (lean_x - pts[k, 0]) - sl[k, 1] * (lean_z - pts[k, 1])
    side = 0.055 - gap * 0.75
    outer = np.sqrt(a) - 0.40
    seg = (y + rng.uniform(0, 1, len(pts))[k]) / 0.85
    d = np.maximum(np.maximum(top * 0.9, side), outer)
    d = d + np.exp(-((np.abs(seg - np.round(seg)) * 0.85) / 0.03) ** 2) * 0.03
    return rough(d, P, 440, 0.03, 0.022, 0.008)


def undercut(P):
    """예전 버섯바위 자리. 파도와 바람에 아래쪽이 살짝 파인 육중한 바위로 바꿨다."""
    x, y, z = P.T
    d = union([block(P, (0.0, 1.45, 0.0), (3.35, 3.3, 3.1), 461, 15, (3, -5), 12, 0.12, 0.06, 0.05),
               block(P, (0.8, 2.15, -0.35), (1.8, 1.7, 2.0), 462, 40, (0, 6), 9),
               block(P, (-0.95, 0.55, 0.65), (1.7, 1.3, 1.6), 463, 28, (0, 0), 9)], 0.05)
    side = sstep(-0.4, 0.8, x * 0.6 + z * 0.8 + fbm(P, 0.7, 466, 2) * 0.6)
    d = d + np.exp(-((y - 0.75) / 0.42) ** 2) * 0.42 * side
    return weather(d, P, 460, 0.40, 0.11, 0.12, 0.05, 1.2, 0.14)


def bedded(P):
    d = union([block(P, (0.0, 0.40, 0.0), (3.9, 0.95, 3.1), 481, 4, (5, -7), 7),
               block(P, (0.18, 1.02, -0.12), (3.4, 0.62, 2.8), 482, 14, (6, -8), 8),
               block(P, (-0.12, 1.52, -0.25), (3.0, 0.60, 2.4), 483, -6, (6, -8), 8),
               block(P, (0.22, 2.05, -0.35), (2.5, 0.62, 2.1), 484, 20, (7, -9), 8),
               block(P, (0.02, 2.60, -0.45), (1.8, 0.62, 1.6), 485, 0, (7, -9), 9)], 0.015)
    return rough(joints(strata(d, P, 480, 0.20, 0.04, (0.14, 1, 0.09), 0.03), P, 486, 1.0, 0.07), P, 487, 0.05, 0.03)


def cracked(P):
    x, y, z = P.T
    d = union([block(P, (-0.72, 2.2, 0.0), (1.75, 4.7, 2.7), 501, 6, (0, 4), 10, 0.10, 0.05, 0.05),
               block(P, (0.78, 1.95, 0.05), (1.65, 4.1, 2.6), 502, -8, (2, -5), 10, 0.10, 0.05, 0.05),
               block(P, (0.95, 0.6, 0.85), (1.2, 1.3, 1.1), 503, 40, (0, -10), 9)], 0.02)
    split = np.abs(x - 0.03 - (y - 2.0) * 0.035 + fbm(P, 0.9, 505, 3) * 0.20)
    d = np.maximum(d, 0.16 + 0.05 * np.clip(y, 0, 5) - split - sstep(0.9, 0.1, y) * 0.4)
    return weather(d, P, 500, 0.55, 0.09, 0.10, 0.045, 1.2, 0.12)


def erratics(P):
    return weather(union([block(P, (-1.7, 0.95, 0.25), (2.4, 2.2, 2.1), 521, 20, (0, 5), 13, 0.14, 0.09),
                          block(P, (0.55, 0.72, 0.85), (1.9, 1.6, 1.8), 522, 55, (4, 0), 13, 0.14, 0.09),
                          block(P, (1.9, 0.55, -0.55), (1.8, 1.25, 1.6), 523, 10, (0, -6), 12, 0.14, 0.08),
                          block(P, (-0.1, 0.45, -1.2), (1.35, 1.0, 1.25), 524, 35, (0, 0), 11, 0.14, 0.07),
                          block(P, (2.35, 0.3, 0.95), (0.9, 0.7, 0.85), 525, 70, (0, 0), 10),
                          block(P, (-0.55, 0.28, 1.75), (0.85, 0.62, 0.8), 526, 5, (0, 0), 10)], 0.02), P, 520, 0.4, 0.05, 0.10, 0.035, 1.3, 0.07)


def tilted(P):
    d = union([block(P, (0.15, 1.55, 0.0), (1.15, 3.9, 2.0), 541, 12, (0, 20), 8, 0.09, 0.04),
               block(P, (0.95, 0.95, 0.1), (0.75, 2.4, 1.7), 542, 6, (0, 22), 8, 0.09, 0.04),
               block(P, (-0.55, 0.45, 0.1), (1.35, 1.1, 1.9), 543, 25, (0, 0), 9)], 0.03)
    return weather(d, P, 540, 0.24, 0.06, 0.07, 0.035, 1.0, 0.08, (1, 0.42, 0.05))


def honeycomb(P):
    d = weather(block(P, (0, 0.9, 0), (2.6, 2.4, 2.5), 561, 18, (3, -4), 14, 0.13, 0.10, 0.05), P, 560, 0.35, 0.05, 0.11, 0.03, 1.4, 0.05)
    rng = np.random.default_rng(566)
    for _ in range(46):
        a, h = rng.uniform(0, 6.283), rng.uniform(0.35, 1.75)
        c = np.array([math.cos(a) * 1.12, h, math.sin(a) * 1.10])
        r = rng.uniform(0.09, 0.20)
        e = np.sqrt((((P - c) / (1.0, 0.72, 1.0)) ** 2).sum(1)) - r
        d = smax(d, -e, 0.05)
    return d


def steps(P):
    """계단 노두. 단 높이 0.5m는 예전과 같아 그대로 걸어 오를 수 있다."""
    parts = []
    for i, (cx, cz, w, dd) in enumerate(((0, 0, 5.0, 4.2), (0.35, -0.38, 4.0, 3.3), (0.62, -0.72, 3.0, 2.5), (0.85, -1.0, 2.0, 1.75))):
        h = 0.5 * (i + 1)
        parts.append(block(P, (cx, h / 2 - 0.2, cz), (w * 1.06, h + 0.42, dd * 1.06), 581 + i, (3, -6, 8, -4)[i], (0, 0), 6, 0.05, 0.03))
    d = union(parts, 0.015)
    return rough(joints(d, P, 586, 1.25, 0.09, 0.04), P, 587, 0.035, 0.022, 0.008)


def wedge(P):
    d = union([block(P, (-1.38, 1.15, 0), (1.35, 2.9, 1.8), 601, 10, (0, -9), 10, 0.10, 0.05, 0.04),
               block(P, (1.40, 1.05, 0), (1.35, 2.6, 1.75), 602, -12, (0, 10), 10, 0.10, 0.05, 0.04),
               block(P, (0.02, 2.40, 0.02), (1.9, 1.05, 1.45), 603, 14, (4, -7), 11, 0.13, 0.05)], 0.02)
    x, y, _ = P.T
    gate = np.maximum(np.abs(x) - 0.80 - fbm(P, 0.9, 606, 2) * 0.08, y - 1.80)
    d = smax(d, -gate, 0.06)
    return weather(d, P, 600, 0.45, 0.08, 0.07, 0.04, 1.1, 0.09)


def shelf(P):
    rng = np.random.default_rng(621)
    parts = [block(P, (rng.uniform(-2.2, 2.2), rng.uniform(0.2, 0.42), rng.uniform(-1.6, 1.6)), (rng.uniform(2.0, 3.4), rng.uniform(0.75, 1.25), rng.uniform(1.7, 2.8)), 622 + i,
                   rng.uniform(-25, 25), (rng.uniform(-6, 6), rng.uniform(-6, 6)), 8, 0.10, 0.04) for i in range(10)]
    return weather(union(parts, 0.03), P, 620, 0.26, 0.06, 0.07, 0.03, 1.1, 0.12)


FORMS = {
    # 이름: (너비, 높이, 깊이, 밑면 y, 삼각형 상한, 만드는 함수)
    "rock_a": (1.84, 1.20, 1.60, 0, 1800, boulder(101, 0, [((0, 0.5, 0), (1.85, 1.3, 1.6), 10, (3, -4)), ((0.45, 0.32, 0.3), (1.0, 0.8, 0.9), 40, (0, 0))])),
    "rock_b": (None, None, None, 0, 1800, boulder(121, 0, [((0, 0.8, 0), (1.9, 2.0, 1.7), 24, (-3, 5)), ((-0.5, 0.4, 0.35), (1.0, 1.0, 1.0), 60, (0, 6))])),
    "rock_c": (None, None, None, 0, 1800, boulder(141, 0, [((-0.35, 0.95, 0), (2.15, 2.6, 2.2), 5, (2, 6)), ((0.8, 0.6, 0.1), (1.7, 1.75, 1.9), 35, (0, -5))])),
    "rock_d": (None, None, None, 0, 1600, boulder(161, 0, [((0, 0.35, 0), (2.6, 0.95, 2.1), 8, (2, -4)), ((0.3, 0.7, -0.1), (1.9, 0.6, 1.5), 22, (3, -5))], thick=0.2, amp=0.05)),
    "rock_e": (None, None, None, 0, 1600, boulder(181, 0, [((0, 1.3, 0), (1.6, 3.5, 1.5), 18, (3, 6)), ((0.45, 0.5, 0.3), (1.15, 1.6, 1.15), 50, (0, 0))])),
    "rock_mega_a": (None, None, None, 0, 4200, mega_a),
    "rock_mega_b": (None, None, None, 0, 4200, mega_b),
    "rock_stack_a": (None, None, None, 0, 3400, stack_a),
    "rock_cliff_a": (None, None, None, -0.5, 6800, cliff(701, 0.0)),
    "rock_cliff_b": (None, None, None, -0.5, 6800, cliff(751, 0.55)),
    "rock_rubble_a": (None, None, None, 0, 2000, rubble(801, 26, (1.25, 1.05), (0.25, 0.75), 0.0)),
    "rock_rubble_b": (None, None, None, 0, 2000, rubble(841, 30, (0.95, 0.85), (0.25, 0.80), 0.42)),
    "rockform_a": (None, None, None, 0, 4800, arch),
    "rockform_b": (None, None, None, 0, 3400, spire),
    "rockform_c": (None, None, None, 0, 4200, columns),
    "rockform_d": (None, None, None, 0, 3200, undercut),
    "rockform_e": (None, None, None, 0, 2400, bedded),
    "rockform_f": (None, None, None, 0, 4200, cracked),
    "rockform_g": (None, None, None, 0, 3000, erratics),
    "rockform_h": (None, None, None, 0, 2600, tilted),
    "rockform_i": (None, None, None, 0, 2400, honeycomb),
    "rockform_j": (None, None, None, 0, 1800, steps),
    "rockform_k": (None, None, None, 0, 3600, wedge),
    "rockform_l": (None, None, None, 0, 2000, shelf),
}


# ── 만들기 ──────────────────────────────────────────────────────────────────
def old_bounds(name, folder):
    v = np.array([[float(x) for x in l.split()[1:4]] for l in open(os.path.join(folder, name + ".obj")) if l.startswith("v ")])
    return v.min(0), v.max(0)


BOUNDS = {}
_table = os.path.join(os.path.dirname(os.path.abspath(__file__)), "rock_forms3_bounds.txt")
if os.path.exists(_table):
    for _l in open(_table):
        _p = _l.split()
        BOUNDS[_p[0]] = (np.array(_p[1:4], float), np.array(_p[4:7], float))


def build(name):
    """바위 하나를 가까운 판부터 먼 판까지 [(정점, 삼각형, 모서리별 법선, UV), ...] 로 돌려준다."""
    _, _, _, floor, budget, make = FORMS[name]
    lo, hi = BOUNDS[name]
    size = hi - lo
    pad = 0.35 + 0.16 * float(size.max())
    step = max(0.022, float((np.prod(size + 2 * pad) / 1.9e6) ** (1 / 3)))
    ax = [np.arange(lo[k] - pad, hi[k] + pad + step, step) for k in range(3)]
    G = np.stack(np.meshgrid(*ax, indexing="ij"), -1).reshape(-1, 3)
    d = np.concatenate([make(c) for c in np.array_split(G, 8)])
    d = np.maximum(d, floor - G[:, 1])
    d = d.reshape([len(a) for a in ax]).astype(np.float32)
    for k in range(3):  # 격자 끝에 닿은 바위가 뚫린 채로 남지 않게 한다
        edge_slice = [slice(None)] * 3
        for e in (0, -1):
            edge_slice[k] = e
            d[tuple(edge_slice)] = np.maximum(d[tuple(edge_slice)], step)
    v, f, _, _ = marching_cubes(d, 0.0, spacing=(step,) * 3)
    v = v + [a[0] for a in ax]
    if "rubble" not in name and name != "rockform_g":
        v, f = keep_largest(v, f)
    # 도드라짐: 부드럽게 한 거리장과의 차이. 튀어나온 모서리는 양수, 파인 틈은 음수다.
    soft = gaussian_filter(d, 0.11 / step)
    grid_uv = lambda field, p: _sample(field, (p - [a[0] for a in ax]) / step)

    me = bpy.data.meshes.new(name)
    me.from_pydata(v.tolist(), [], f.tolist())
    o = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(o)
    bpy.context.view_layer.objects.active = o
    m = o.modifiers.new("d", "DECIMATE")
    m.ratio = min(1.0, budget * 0.985 / len(f))
    bpy.ops.object.modifier_apply(modifier="d")
    me = o.data
    p = np.empty(len(me.vertices) * 3)
    me.vertices.foreach_get("co", p)
    p = p.reshape(-1, 3)
    edge = np.clip(0.5 + grid_uv(soft, p) / 0.10, 0, 1)
    # 바깥 크기를 예전과 정확히 맞춘다(배치 코드가 이 크기로 묻는 깊이를 정한다).
    a, b = p.min(0), p.max(0)
    p = lo + (p - a) / (b - a) * (hi - lo)
    me.vertices.foreach_set("co", p.ravel())
    me.update()
    tri = np.array([t.vertices[:] for t in me.polygons])
    uv = np.stack([bake_ao(p, tri, floor), edge], 1)
    parts = [(p, tri, corner_normals(me, 34), uv)]

    # 먼 판. 가까운 판을 줄이고 그늘짐과 도드라짐은 가장 가까운 정점에서 옮긴다.
    from scipy.spatial import cKDTree
    near = cKDTree(p)
    for goal in FAR[budget >= 2300]:
        m = o.modifiers.new("d", "DECIMATE")
        m.ratio = goal / len(o.data.polygons)
        bpy.ops.object.modifier_apply(modifier="d")
        me = o.data
        q = np.empty(len(me.vertices) * 3)
        me.vertices.foreach_get("co", q)
        q = q.reshape(-1, 3)
        _, which = near.query(q, k=4)
        parts.append((q, np.array([t.vertices[:] for t in me.polygons]), corner_normals(me, 50), uv[which].mean(1)))
    return parts, (a, b)


# 먼 판의 삼각형 수. 작은 바위는 한 장, 큰 바위는 두 장이다(gfx/PERF.md 7절의 거리별 한도).
FAR = {False: (360,), True: (1300, 300)}


def corner_normals(me, angle):
    """각진 모서리는 살리고 나머지는 부드럽게 이은 법선."""
    me.polygons.foreach_set("use_smooth", np.ones(len(me.polygons), dtype=bool))
    me.set_sharp_from_angle(angle=math.radians(angle))
    me.update()
    return np.array([n.vector[:] for n in me.corner_normals]).reshape(-1, 3, 3)


def _sample(field, q):
    from scipy.ndimage import map_coordinates
    return map_coordinates(field, q.T, order=1, mode="nearest")


def bake_ao(p, tri, floor, rays=48, reach=1.4):
    """정점마다 반구로 광선을 쏘아 얼마나 가려졌는지 잰다. 밑동은 땅에도 가린다."""
    bvh = BVHTree.FromPolygons([Vector(x) for x in p], tri.tolist())
    n = np.zeros_like(p)
    fn = np.cross(p[tri[:, 1]] - p[tri[:, 0]], p[tri[:, 2]] - p[tri[:, 0]])
    for k in range(3):
        np.add.at(n, tri[:, k], fn)
    n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-9)
    i = np.arange(rays) + 0.5
    phi, z = i * 2.399963, 1 - i / rays
    base = np.stack([np.sqrt(1 - z * z) * np.cos(phi), np.sqrt(1 - z * z) * np.sin(phi), z], 1)
    out = np.empty(len(p))
    for j, (c, m) in enumerate(zip(p, n)):
        if not np.isfinite(m).all() or np.linalg.norm(m) < 0.5:
            out[j] = 1.0
            continue
        t = unit(np.cross(m, (0, 1, 0) if abs(m[1]) < 0.9 else (1, 0, 0)))
        dirs = base[:, :1] * t + base[:, 1:2] * np.cross(m, t) + base[:, 2:] * m
        start = Vector(c + m * 0.012)
        open_, total = 0.0, 0.0
        for r in dirs:
            w = float(r @ m)
            total += w
            hit = bvh.ray_cast(start, Vector(r), reach)[3]
            if hit is None:
                ground = (c[1] - floor) / -r[1] if r[1] < -1e-3 else 1e9
                hit = ground if ground < reach else None
            open_ += w if hit is None else w * (hit / reach) ** 1.0 * 0.8
        out[j] = open_ / total
    return np.clip(out, 0, 1)


def write(base, level, p, tri, normals, uv):
    """OBJ 저장. 예전 파일과 같은 오브젝트 이름과 재질 줄을 쓰고, 처음 만드는 파일에는 임포트 설정을 붙인다."""
    name = base if level == 0 else "%s_lod%d" % (base, level)
    path = os.path.join(MODELS, name + ".obj")
    if not os.path.exists(path + ".meta"):
        meta = open(os.path.join(MODELS, base + ".obj.meta"), newline="").read()
        guid = hashlib.md5(("makegame-" + name).encode()).hexdigest()
        with open(path + ".meta", "w", newline="") as f:
            f.write(re.sub(r"guid: \w+", "guid: " + guid, meta, count=1))
    form = level == 0 and name.startswith("rockform")
    flat = np.round(normals.reshape(-1, 3), 3)
    keys, idx = np.unique(flat, axis=0, return_inverse=True)
    idx = idx.reshape(-1, 3)
    with open(path, "w", newline="\n") as f:
        f.write("# Tools/blender/units/rock_forms3.py\n")
        if form:
            f.write("mtllib %s.mtl\n" % name)
        f.write("o %s\n" % (name + "_rock" if form else name))
        f.writelines("v %.4f %.4f %.4f\n" % tuple(x) for x in p)
        f.writelines("vn %.3f %.3f %.3f\n" % tuple(x) for x in keys)
        f.writelines("vt %.3f %.3f\n" % tuple(x) for x in uv)
        if form:
            f.write("usemtl %s_rock\n" % name)
        for t, n in zip(tri + 1, idx + 1):
            f.write("f %d/%d/%d %d/%d/%d %d/%d/%d\n" % (t[0], t[0], n[0], t[1], t[1], n[1], t[2], t[2], n[2]))
    return path


def write_hull(name, p):
    """볼록 충돌 헐. 여러 방향으로 가장 멀리 있는 정점만 골라 PhysX 상한(256면)보다 훨씬 작게 만든다."""
    path = os.path.join(MODELS, name + "_col.obj")
    if not os.path.exists(path):
        return
    i = np.arange(90) + 0.5
    y, phi = 1 - 2 * i / 90, i * 2.399963
    dirs = np.stack([np.sqrt(1 - y * y) * np.cos(phi), y, np.sqrt(1 - y * y) * np.sin(phi)], 1)
    v = p[np.unique(np.argmax(p @ dirs.T, axis=0))]
    hull = ConvexHull(v)
    used = np.unique(hull.simplices)
    index = {int(k): n + 1 for n, k in enumerate(used)}
    with open(path, "w", newline="\n") as f:
        f.write("# Tools/blender/units/rock_forms3.py (충돌 헐)\no %s_col\n" % name)
        f.writelines("v %.4f %.4f %.4f\n" % tuple(v[k]) for k in used)
        for t, eq in zip(hull.simplices, hull.equations):
            if np.dot(np.cross(v[t[1]] - v[t[0]], v[t[2]] - v[t[0]]), eq[:3]) < 0:
                t = t[::-1]
            f.write("f %d %d %d\n" % tuple(index[int(k)] for k in t))


def main():
    names = [a for a in sys.argv[1:] if a in FORMS] or list(FORMS)
    for name in names:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        parts, raw = build(name)
        for level, part in enumerate(parts):
            write(name, level, *part)
        p, uv = parts[0][0], parts[0][3]
        write_hull(name, p)
        print("%-14s 삼각형 %s  크기 %s  맞추기 전 %s  AO %.2f~%.2f" % (
            name, "/".join(str(len(x[1])) for x in parts), np.round(p.max(0) - p.min(0), 2), np.round(raw[1] - raw[0], 2),
            uv[:, 0].min(), uv[:, 0].max()), flush=True)


if __name__ == "__main__":
    main()
