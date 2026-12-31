#!/usr/bin/env python3
"""곰(bear_adult, bear_cub)의 모델과 그림을 만든다. 둘 다 처음부터 조형한다.

  python3 Tools/blender/units/bear_sculpt.py

성체는 목이 짧고 굵으며 어깨 혹이 등에서 가장 높다. 옛 모델은 앞다리가 몸 가운데에 있어 목이 1.2m나 뻗었고
옆에서 보면 수달처럼 보였다. 코끝(z 1.27)은 전투의 거리(HazardBrain, BearPressDistance)와 맞물리므로 그대로 두고
앞다리와 어깨를 앞으로 옮겼다.

성체와 새끼는 재질 하나를 나눠 쓰므로 한 그림(bear_albedo, bear_normal)에 함께 편다.
좌표 계약: 미터, +Y 위, +Z 정면, 발바닥 y = 0.
"""
import os
import sys

import bpy
import numpy as np
from PIL import Image
from scipy import ndimage

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import mgbuild as mg  # noqa: E402
import sculpt as sc  # noqa: E402
from sculpt import smax, smin, sstep  # noqa: E402

TEX = os.path.join(mg.PROJECT_ROOT, "Assets/_Project/Resources/Textures")
SIZE = int(os.environ.get("MG_TEX", "2048"))
EYE, EYE_CUB = 0.0124, 0.0170      # 눈알 반지름(머리 좌표)

# 이름, 코끝 위치, 머리가 돌아간 각(도), 머리 배율, 격자 간격, 삼각형 수
BEARS = [
    dict(name="bear_adult", nose=(0.045, 0.925, 1.265), yaw=6.0, s=1.24, step=0.0085, tris=11900, eye=(0.080, 0.084, -0.240)),
    dict(name="bear_cub", nose=(0.0, 0.500, 0.625), yaw=0.0, s=0.90, step=0.0058, tris=9000, cub=True),
]


class Head:
    """머리 좌표. r 오른쪽, u 위, f 앞(코끝이 0). 길이는 성체 기준 미터."""

    def __init__(self, b):
        a = np.radians(b["yaw"])
        self.n, self.s = np.array(b["nose"]), b["s"]
        self.m = np.array([[np.cos(a), 0, -np.sin(a)], [0, 1, 0], [np.sin(a), 0, np.cos(a)]])

    def local(self, p):
        return (p - self.n) @ self.m.T / self.s

    def world(self, q):
        return np.asarray(q, float) * self.s @ self.m + self.n


def cavity(q, cub=False):
    """입안(타원체)의 정규화 거리. 뒤로 갈수록 내려가야 입꼬리가 처져 웃는 얼굴로 보이지 않는다."""
    if cub:                 # 다문 입의 금. 짧은 주둥이를 따라 뒤로 갈수록 조금 내려간다
        t = q[..., 1] + 0.046 + 0.10 * (q[..., 2] + 0.05)
        return np.abs(t) / 0.004 + 30 * np.clip(-0.125 - q[..., 2], 0, None) / 0.03, t
    t = q - np.array([0, -0.063, -0.085])
    t = np.stack([t[..., 0], t[..., 1] - 0.20 * t[..., 2] + 1.1 * np.minimum(t[..., 2] + 0.05, 0) ** 2, t[..., 2]], -1)
    return np.linalg.norm(t / [0.072, 0.014, 0.118], axis=-1), t[..., 1]


class Local:
    """머리 좌표로 거리장을 더하고 깎는다."""

    def __init__(self, fd, head):
        self.fd, self.s = fd, head.s
        self.q = head.local(np.stack([g.ravel() for g in fd.grid()], 1).astype(float)).reshape(*fd.d.shape, 3)

    def put(self, e, k, carve=False):
        d = self.fd.d / self.s
        self.fd.d[:] = (smax(d, -e, k) if carve else smin(d, e, k)) * self.s

    def blob(self, c, semi, k, carve=False):
        semi = np.array(semi, float)
        self.put((np.linalg.norm((self.q - c) / semi, axis=-1) - 1) * semi.min(), k, carve)

    def chain(self, pts, radii, k, wide=1.0):
        best = None
        for a, b, ra, rb in zip(np.array(pts, float), np.array(pts[1:], float), radii, radii[1:]):
            e = b - a
            t = np.clip(((self.q - a) @ e) / (e @ e), 0, 1)
            o = (self.q - a - t[..., None] * e) / [wide, 1, 1]
            d = np.linalg.norm(o, axis=-1) - (ra + (rb - ra) * t)
            best = d if best is None else np.minimum(best, d)
        self.put(best, k)


def cone(tip, base, r, seg=8):
    """이빨 하나. 끝이 살짝 둥근 뿔."""
    tip, base = np.array(tip, float), np.array(base, float)
    ax = tip - base
    a = np.cross(ax, [0, 0, 1.0])
    a /= np.linalg.norm(a)
    b = np.cross(ax / np.linalg.norm(ax), a)
    v, f = [], []
    for t, w in ((0, 1.0), (0.6, 0.62), (0.93, 0.22)):
        v += [base + ax * t + r * w * (a * np.cos(q) + b * np.sin(q)) for q in np.arange(seg) * 2 * np.pi / seg]
    v.append(tip)
    for k in range(seg):
        j = (k + 1) % seg
        for m in (0, seg):
            f += [(m + k, m + j, m + seg + j), (m + k, m + seg + j, m + seg + k)]
        f.append((2 * seg + k, 2 * seg + j, 3 * seg))
    return np.array(v), np.array(f)


def ball(c, r, seg=14, ring=9):
    v = [np.array([0, 0, 1.0])]
    for m in range(1, ring):
        th = np.pi * m / ring
        v += [np.array([np.sin(th) * np.cos(p), np.sin(th) * np.sin(p), np.cos(th)]) for p in np.arange(seg) * 2 * np.pi / seg]
    v.append(np.array([0, 0, -1.0]))
    f = []
    for k in range(seg):
        j = (k + 1) % seg
        f.append((0, 1 + k, 1 + j))
        for m in range(ring - 2):
            a, b = 1 + m * seg, 1 + (m + 1) * seg
            f += [(a + k, b + k, b + j), (a + k, b + j, a + j)]
        f.append((len(v) - 1, 1 + (ring - 2) * seg + j, 1 + (ring - 2) * seg + k))
    return np.array(v) * r + c, np.array(f)


def adult_field(b, head):
    """다 자란 곰의 몸과 머리통. 주둥이와 눈은 sculpt가 붙인다."""
    fd = sc.Field(np.array([-0.56, -0.05, -1.24]), np.array([0.56, 1.50, 1.36]), b["step"])
    fd.d[:] = 1.0
    body = Local(fd, Head(dict(nose=(0, 0, 0), yaw=0.0, s=1.0)))
    body.blob((0, 0.780, -0.620), (0.375, 0.400, 0.420), 0.01)          # 엉덩이
    body.blob((0, 0.765, -0.120), (0.400, 0.405, 0.580), 0.20)          # 배
    body.blob((0, 0.810, 0.330), (0.370, 0.420, 0.420), 0.16)           # 가슴
    body.blob((0, 1.075, 0.270), (0.225, 0.225, 0.340), 0.20)           # 어깨 혹
    body.chain([(0, 0.920, 0.420), (0, 0.850, 0.740)], [0.345, 0.225], 0.10)      # 짧고 굵은 목
    body.chain([(0, 0.900, -0.960), (0, 0.760, -1.060), (0, 0.660, -1.070)], [0.085, 0.080, 0.055], 0.05)      # 꼬리
    claws = []
    for sx, front, back in ((1, 0.110, -0.080), (-1, -0.070, 0.090)):
        z = 0.450 + front
        body.blob((sx * 0.225, 0.780, 0.360 + front * 0.4), (0.185, 0.300, 0.230), 0.09)       # 어깨 근육
        body.chain([(sx * 0.230, 0.680, 0.400 + front * 0.5), (sx * 0.245, 0.360, z - 0.020), (sx * 0.245, 0.140, z)], [0.195, 0.145, 0.122], 0.08)
        body.blob((sx * 0.250, 0.078, z + 0.070), (0.140, 0.088, 0.175), 0.05)
        w = -0.760 + back
        body.blob((sx * 0.235, 0.620, -0.660 + back * 0.5), (0.190, 0.320, 0.290), 0.09)       # 허벅지
        body.chain([(sx * 0.250, 0.450, w + 0.020), (sx * 0.255, 0.150, w - 0.030)], [0.170, 0.122], 0.07)
        body.blob((sx * 0.258, 0.076, w + 0.060), (0.135, 0.084, 0.205), 0.05)
        for foot, tip, long in ((sx * 0.250, z + 0.205, 1.0), (sx * 0.258, w + 0.225, 0.7)):
            for k in range(5):
                t = (k - 2) / 2
                x, front_z = foot + t * 0.096, tip - 0.035 * t * t
                body.blob((x, 0.050, front_z), (0.028, 0.044, 0.046), 0.016)
                claws.append(cone((x, 0.010, front_z + 0.030 + 0.062 * long), (x, 0.048, front_z + 0.024), 0.0125, 6))
    lo = Local(fd, head)
    lo.blob((0, 0.030, -0.385), (0.172, 0.158, 0.200), 0.080)           # 넓은 머리통
    for sx in (-1, 1):
        lo.blob((sx * 0.100, -0.055, -0.390), (0.098, 0.105, 0.140), 0.060)      # 턱 근육
        lo.blob((sx * 0.142, 0.168, -0.430), (0.060, 0.066, 0.034), 0.022)       # 귀
        lo.blob((sx * 0.144, 0.175, -0.393), (0.039, 0.042, 0.023), 0.012, carve=True)
    return fd, lo, claws


def cub_field(b, head):
    """새끼 곰. 머리와 귀와 발이 크고, 몸은 짧고 둥글며, 주둥이는 짧다. 입은 다물고 있다."""
    fd = sc.Field(np.array([-0.32, -0.04, -0.72]), np.array([0.32, 0.90, 0.70]), b["step"])
    fd.d[:] = 1.0
    body = Local(fd, Head(dict(nose=(0, 0, 0), yaw=0.0, s=1.0)))
    body.blob((0, 0.375, -0.280), (0.205, 0.205, 0.215), 0.01)          # 엉덩이
    body.blob((0, 0.385, -0.060), (0.212, 0.222, 0.270), 0.10)          # 배
    body.blob((0, 0.405, 0.130), (0.172, 0.190, 0.190), 0.08)           # 가슴과 어깨
    body.chain([(0, 0.440, 0.130), (0, 0.520, 0.300)], [0.150, 0.130], 0.06)
    body.chain([(0, 0.460, -0.455), (0, 0.375, -0.525), (0, 0.310, -0.535)], [0.050, 0.047, 0.034], 0.022)      # 털이 갈라지는 자리를 덮는 꼬리
    claws = []
    # 좌우 발을 조금 어긋나게 디뎌 걷다 선 자세로 둔다.
    for sx, front, back in ((1, 0.050, -0.035), (-1, -0.025, 0.045)):
        z = 0.165 + front
        body.chain([(sx * 0.108, 0.360, 0.150), (sx * 0.122, 0.180, z - 0.010), (sx * 0.124, 0.070, z)], [0.096, 0.077, 0.070], 0.045)
        body.blob((sx * 0.126, 0.044, z + 0.035), (0.084, 0.052, 0.102), 0.030)
        w = -0.350 + back
        body.blob((sx * 0.120, 0.300, -0.310 + back * 0.5), (0.098, 0.150, 0.150), 0.050)
        body.chain([(sx * 0.128, 0.220, w), (sx * 0.130, 0.075, w - 0.015)], [0.086, 0.070], 0.040)
        body.blob((sx * 0.132, 0.044, w + 0.035), (0.084, 0.052, 0.114), 0.030)
        for foot, tip in ((sx * 0.126, z + 0.112), (sx * 0.132, w + 0.126)):
            for k in range(4):
                t = (k - 1.5) / 1.5
                x, front_z = foot + t * 0.050, tip - 0.018 * t * t
                body.blob((x, 0.030, front_z), (0.0195, 0.027, 0.028), 0.010)
                claws.append(cone((x, 0.006, front_z + 0.046), (x, 0.026, front_z + 0.018), 0.0070, 6))
    lo = Local(fd, head)
    lo.blob((0, 0.050, -0.315), (0.186, 0.166, 0.178), 0.070)           # 둥근 머리통
    for sx in (-1, 1):
        lo.blob((sx * 0.095, -0.020, -0.250), (0.088, 0.085, 0.100), 0.050)      # 볼
        lo.blob((sx * 0.140, 0.185, -0.360), (0.066, 0.068, 0.034), 0.022)       # 귀
        lo.blob((sx * 0.142, 0.190, -0.322), (0.042, 0.043, 0.024), 0.014, carve=True)
    lo.chain([(0, 0.000, -0.210), (0, -0.004, -0.110), (0, -0.004, -0.058)], [0.086, 0.060, 0.047], 0.045, 1.12)
    lo.chain([(0, -0.062, -0.190), (0, -0.056, -0.085)], [0.046, 0.026], 0.020, 1.25)
    for sx in (-1, 1):
        lo.blob((sx * 0.024, -0.022, -0.052), (0.030, 0.027, 0.040), 0.018)
    lo.put(np.abs(lo.q[..., 0]) * 0.25 + (cavity(lo.q, True)[0] - 1) * 0.006, 0.006, carve=True)     # 입술 사이의 금
    lo.blob((0, 0.024, -0.024), (0.037, 0.026, 0.028), 0.008)
    for sx in (-1, 1):
        lo.blob((sx * 0.018, 0.019, 0.002), (0.0085, 0.0095, 0.016), 0.005, carve=True)
    return fd, lo, claws


def sculpt_cub(b):
    head = Head(b)
    fd, lo, claws = cub_field(b, head)
    fd.d[:] = np.maximum(fd.d, -fd.grid()[1])
    eyes = []
    at = lambda q: ndimage.map_coordinates(fd.d, ((head.world(q) - fd.lo) / fd.step)[:, None], order=1)[0] / b["s"]
    for sx in (-1, 1):
        hit = next(z for z in np.arange(0.0, -0.30, -0.001) if at((sx * 0.082, 0.062, z)) < -0.004)
        c = np.array([sx * 0.082, 0.062, hit])
        lo.blob(c + [sx * 0.002, 0, 0.008], (0.0185, 0.0165, 0.016), 0.008, carve=True)
        lo.blob(c + [0, 0.023, -0.006], (0.024, 0.008, 0.016), 0.016)
        eyes.append(c)
    print(b["name"], "눈", np.round(eyes, 3).tolist(), flush=True)
    v, faces = sc.keep_largest(*fd.mesh())
    ev, ef, n = [], [], 0
    for q, g in [(head.world(p), g) for p, g in (ball(c, EYE_CUB) for c in eyes)] + claws:
        ev.append(q)
        ef.append(g + n)
        n += len(q)
    return head, v.astype(float), faces, np.concatenate(ev), np.concatenate(ef), eyes


def sculpt(b):
    if b.get("cub"):
        return sculpt_cub(b)
    head = Head(b)
    fd, lo, claws = adult_field(b, head)
    fd.d[:] = np.maximum(fd.d, -fd.grid()[1])       # 땅 아래로는 내려가지 않는다
    lo.chain([(0, 0.010, -0.290), (0, 0.018, -0.190), (0, 0.004, -0.110), (0, -0.006, -0.056)], [0.092, 0.070, 0.053, 0.046], 0.055, 1.12)
    lo.chain([(0, -0.090, -0.290), (0, -0.112, -0.190), (0, -0.108, -0.105), (0, -0.099, -0.066)], [0.064, 0.042, 0.027, 0.017], 0.018, 1.30)
    for sx in (-1, 1):       # 윗입술이 아래로 늘어진 볼살
        lo.blob((sx * 0.050, -0.052, -0.150), (0.022, 0.030, 0.060), 0.030)
    lo.put((cavity(lo.q)[0] - 1) * 0.014, 0.010, carve=True)
    # 혀
    lo.blob((0, -0.089, -0.150), (0.026, 0.011, 0.070), 0.006)
    # 윗입술 옆살과 코
    for sx in (-1, 1):
        lo.blob((sx * 0.026, -0.022, -0.052), (0.030, 0.028, 0.040), 0.018)
    lo.blob((0, 0.022, -0.026), (0.035, 0.025, 0.027), 0.008)
    for sx in (-1, 1):
        lo.blob((sx * 0.018, 0.018, -0.002), (0.0085, 0.0095, 0.016), 0.005, carve=True)
        lo.blob((sx * 0.033, 0.014, -0.018), (0.012, 0.005, 0.014), 0.004, carve=True)
    # 눈: 표면을 찾아 눈구멍을 파고 눈알을 넣는다.
    eyes = []
    at = lambda q: ndimage.map_coordinates(fd.d, ((head.world(q) - fd.lo) / fd.step)[:, None], order=1)[0] / b["s"]
    ex, ey, ez = b["eye"]
    for sx in (-1, 1):
        lo.blob((sx * 0.050, ey - 0.014, ez - 0.030), (0.040, 0.042, 0.070), 0.030)
    for sx in (-1, 1):
        hit = next(x for x in np.arange(0.20, 0.02, -0.001) if at((sx * x, ey, ez)) < -0.006)
        c = np.array([sx * hit, ey, ez])
        lo.blob(c + [-sx * 0.014, 0.022, 0.002], (0.024, 0.012, 0.038), 0.026)      # 눈썹뼈
        lo.blob(c + [sx * 0.008, -0.001, 0.004], (0.015, 0.0095, 0.016), 0.008, carve=True)
        lo.blob(c + [sx * 0.004, 0.0105, 0.004], (0.0125, 0.0050, 0.017), 0.004)     # 윗눈꺼풀
        eyes.append(c)
    print(b["name"], "눈", np.round(eyes, 3).tolist(), flush=True)
    v, faces = sc.keep_largest(*fd.mesh())
    v = v.astype(float)

    extra = [ball(c, EYE) for c in eyes]
    for sx in (-1, 1):
        extra.append(cone((sx * 0.031, -0.077, -0.066), (sx * 0.031, -0.036, -0.066), 0.0080))
        extra.append(cone((sx * 0.024, -0.066, -0.076), (sx * 0.026, -0.098, -0.086), 0.0070))
        for k in range(3):
            x = sx * (0.004 + 0.0075 * k)
            extra.append(cone((x, -0.056, -0.040 - 0.003 * k), (x, -0.038, -0.044 - 0.003 * k), 0.0050, 6))
            extra.append(cone((x, -0.082, -0.066 - 0.003 * k), (x, -0.098, -0.070 - 0.003 * k), 0.0045, 6))
    ev, ef, n = [], [], 0
    for q, g in [(head.world(p), g) for p, g in extra] + claws:
        ev.append(q)
        ef.append(g + n)
        n += len(q)
    return head, v, faces, np.concatenate(ev), np.concatenate(ef), eyes


def decimate(o, tris, head, focus=0.72):
    """머리에 삼각형을 몰아준다. 가까이서 보는 곳은 얼굴이다."""
    bpy.context.view_layer.objects.active = o
    co = np.empty(len(o.data.vertices) * 3, dtype=np.float32)
    o.data.vertices.foreach_get("co", co)
    q = head.local(co.reshape(-1, 3).astype(float))
    w = 1 - focus * sstep(-0.80, -0.62, q[:, 2]) * sstep(-0.32, -0.22, q[:, 1])
    vg = o.vertex_groups.new(name="w")
    for lvl in np.unique(np.round(w, 2)):
        vg.add(np.nonzero(np.round(w, 2) == lvl)[0].tolist(), float(lvl), "REPLACE")
    for _ in range(4):
        have = len(o.data.polygons)
        if have <= tris:
            break
        mod = o.modifiers.new("d", "DECIMATE")
        mod.use_collapse_triangulate = True
        mod.ratio = tris / have * 0.998
        mod.vertex_group, mod.vertex_group_factor = "w", 1.0
        bpy.ops.object.modifier_apply(modifier="d")
    o.vertex_groups.clear()
    mg.decimate_to_budget(o, tris)


def lie(p, n, head, height):
    """털이 눕는 방향(단위 벡터). 얼굴은 코에서 뒤로, 몸통은 뒤와 아래로, 다리는 아래로 흐르고 언제나 살갗에 붙는다."""
    q = head.local(p)
    y = p[..., 1] / height
    face = sstep(-0.55, -0.25, q[..., 2]) * sstep(-0.32, -0.22, q[..., 1])
    leg = (1 - sstep(0.30, 0.55, y)) * (1 - face)
    d = np.array([0, -0.42, -0.90]) + leg[..., None] * np.array([0, -1.6, 0.6]) + face[..., None] * np.array([0, 0.42, -0.2])
    u = p / head.s
    d = d + 0.30 * np.stack([np.sin(u @ w) for w in ([7.0, 9.0, 5.0], [-6.0, 5.0, 9.0], [8.0, -7.0, 6.0])], -1)
    d = d - n * (d * n).sum(-1, keepdims=True)
    return d / np.maximum(np.linalg.norm(d, axis=-1, keepdims=True), 1e-6)


def strands(p, way, scales, seed):
    """누운 방향을 따라 잡티를 문질러 만든 털 가닥 무늬(평균 0, 표준편차 1)."""
    rng = np.random.default_rng(seed)
    total = 0
    for width, length, weight in scales:
        grid = rng.standard_normal((64, 64, 64)).astype(np.float32)
        steps = np.linspace(-0.5, 0.5, max(int(length / width), 4)) * length
        a = sum(ndimage.map_coordinates(grid, ((p + way * t) / width).T, order=1, mode="grid-wrap") for t in steps)
        total = total + weight * a / a.std()
    return total / total.std()


def noise(p, freq, seed):
    s = p.shape[:-1]
    return sc.fbm(p.reshape(-1, 3), freq, seed, 3).reshape(s)


# 색(sRGB 0~1). 열대 섬의 햇빛에서 까맣게 뭉치지 않도록 실제 갈색곰보다 조금 밝게 잡았다.
SHADOW = np.array([0.120, 0.080, 0.055])
COAT = np.array([0.375, 0.258, 0.170])
TIP = np.array([0.620, 0.475, 0.325])
LEG = np.array([0.215, 0.140, 0.092])
MUZZLE = np.array([0.540, 0.405, 0.275])


def paint(p, n, head, height, eyes, kind, cub=False):
    """텍셀 위치에서 색(sRGB)과 털의 높이(m)를 정한다. kind: 0 몸, 1 눈, 2 이빨."""
    q = head.local(p)
    r, u, f = q[..., 0], q[..., 1], q[..., 2]
    unit = p / head.s
    y = p[..., 1] / height
    up = sstep(-0.32, -0.22, u)
    face = sstep(-0.36, -0.20, f) * up         # 얼굴의 털은 짧다
    snout = sstep(-0.15, -0.06, f) * up
    way = lie(p, n, head, height)
    big = strands(p, way, ((0.016, 0.13, 0.6), (0.0085, 0.085, 1.0)), 3)
    thin = strands(p, way, ((0.0055, 0.060, 1.0), (0.0036, 0.040, 0.8)), 5)
    short = strands(p, way, ((0.0040, 0.018, 1.0), (0.0062, 0.026, 0.6)), 9)      # 얼굴과 주둥이의 짧은 털
    patch = noise(unit, 3.2, 7) * 2.0
    close = np.clip(face * 0.55 + snout * 0.45, 0, 1)
    hair = np.clip((0.42 * big + 0.72 * thin) * (1 - close) + 0.85 * short * close, -2.2, 2.2)
    length = 1 - 0.25 * face - 0.10 * snout

    def lerp(c, to, m):
        return c + (np.asarray(to) - c) * np.clip(m, 0, 1)[..., None]

    c = np.broadcast_to(COAT, p.shape).copy()
    c = lerp(c, TIP, sstep(0.62, 0.98, y + patch * 0.03) * sstep(-0.42, -0.60, f) * 0.20)
    c = lerp(c, SHADOW, sstep(0.80, 0.98, y + patch * 0.03) * sstep(-0.50, -0.75, f) * 0.34)     # 어깨 혹과 등
    c = lerp(c, LEG, 1 - sstep(0.16, 0.50, y + patch * 0.03))
    c = lerp(c, MUZZLE, sstep(-0.24, -0.10, f) * up * 0.62)
    c *= (1 + 0.09 * patch)[..., None]
    c = lerp(c, TIP, np.clip(hair, 0, 3) * 0.22 * length)
    c = lerp(c, SHADOW, np.clip(-hair, 0, 3) * 0.25 * length)
    # 눈가, 입술, 입안, 코, 발톱
    es = EYE_CUB / EYE if cub else 1.0
    if cub:                 # 새끼는 앞가슴에 옅은 무늬가 있다
        bib = np.linalg.norm((p - [0, 0.36, 0.33]) / [0.150, 0.075, 0.16], axis=-1)
        c = lerp(c, TIP, (1 - sstep(0.65, 1.15, bib + 0.12 * patch)) * 0.55)
        for sx in (-1, 1):
            c = lerp(c, SHADOW, (1 - sstep(0.030, 0.046, np.linalg.norm((q - [sx * 0.142, 0.190, -0.335]) / [1, 1, 0.8], axis=-1))) * 0.6)
    for e in eyes:
        d = np.linalg.norm((q - e) / [es, 0.85 * es, 1.25 * es], axis=-1)
        brow = np.linalg.norm((q - e - [0, 0.012, 0.004]) / [1.0, 0.75, 1.5], axis=-1)
        if cub:             # 둥글고 옅게. 안쪽으로 기울면 화난 얼굴이 된다
            brow = np.linalg.norm((q - e)[..., :2], axis=-1) + 0.4 * np.abs(q[..., 2] - e[2])
        c = lerp(c, SHADOW, (1 - sstep(0.018, 0.042, brow)) * (0.22 if cub else 0.60))
        c = lerp(c, (0.085, 0.060, 0.048), 1 - sstep(0.014, 0.024, d))
    cav, off = cavity(q, cub)
    inside = (1 - sstep(1.06, 1.25, cav)) * (f < -0.012) * (not cub)
    # 입술: 입 둘레의 검은 살. 아래위로 1cm 남짓씩, 입꼬리에서 조금 더 뒤로 간다.
    wide = 0.0235 * np.sqrt(np.clip(1 - ((f + 0.105) / 0.120) ** 2, 0, 1))        # 양 끝으로 갈수록 가늘어진다
    if cub:
        wide = 0.0085 * np.sqrt(np.clip(1 - ((f + 0.060) / 0.075) ** 2, 0, 1))
    lip = (1 - sstep(-0.004, 0.004, np.abs(off) - wide + 0.004 * noise(unit, 45.0, 13))) * (wide > 0.003) * up
    c = lerp(c, (0.060, 0.044, 0.040), lip)
    c = lerp(c, (0.290, 0.110, 0.100), inside * sstep(0.055, 0.035, np.abs(r)))
    c = lerp(c, (0.470, 0.215, 0.205), inside * (off < 0) * (1 - sstep(0.022, 0.030, np.abs(r))))
    nose = 1 - sstep(1.05, 1.30, np.linalg.norm((q - [0, 0.020, -0.018]) / [0.038, 0.026, 0.030], axis=-1))
    c = lerp(c, (0.075, 0.062, 0.060), nose)
    c = lerp(c, (0.075, 0.062, 0.060), (1 - sstep(0.002, 0.005, np.abs(r))) * (f > -0.05) * (u < 0.01) * (u > -0.045))
    bare = np.clip(nose + inside + lip * 0.85, 0, 1)
    h = ((0.0015 * np.clip(big, -2, 2) + 0.0010 * np.clip(thin, -2, 2)) * (1 - close) + 0.0008 * np.clip(short, -2, 2) * close) * length * (1 - bare) * head.s
    h = h + 0.0004 * nose * noise(unit, 260.0, 11) * head.s
    for e in eyes:
        d = np.linalg.norm(q - e, axis=-1) / es
        look = e + np.array([np.sign(e[0]) * 0.0102, 0.0, 0.0071]) * es
        if cub:             # 새끼의 눈은 더 앞을 본다
            look = e + np.array([np.sign(e[0]) * 0.0058, 0.0, 0.0110]) * es
        iris = np.linalg.norm(q - look, axis=-1) / es
        near = (kind == 1) & (d < 0.03)
        eye = np.broadcast_to([0.050, 0.030, 0.022], p.shape).copy()
        eye = lerp(eye, (0.085, 0.048, 0.030), 1 - sstep(0.0065, 0.0085, iris))
        eye = lerp(eye, (0.012, 0.010, 0.010), 1 - sstep(0.0036, 0.0048, iris))
        glint = np.linalg.norm(q - look - np.array([0, 0.0030, 0.003]) * es, axis=-1) / es
        eye = lerp(eye, (0.85, 0.87, 0.90), 1 - sstep(0.0012, 0.0022, glint))
        c = np.where(near[..., None], eye, c)
    c = np.where((kind == 2)[..., None], np.where((np.abs(u + 0.066) > 0.022)[..., None], [0.55, 0.42, 0.28], [0.80, 0.74, 0.60]), c)
    c = np.where(((kind == 2) & (p[..., 1] < 0.12))[..., None], [0.150, 0.120, 0.100] if cub else [0.330, 0.265, 0.200], c)       # 발톱
    h = np.where(kind > 0, 0.0, h)
    return np.clip(c, 0, 1), h


def raster(v, uv, kinds, size):
    """삼각형마다 텍셀의 3차원 위치를 적는다."""
    pos, hit, kind = np.zeros((size, size, 3)), np.zeros((size, size), bool), np.zeros((size, size), int)
    for p, t, kd in zip(v, uv * [size, -size] + [0, size], kinds):
        lo = np.maximum(np.floor(t.min(0)).astype(int), 0)
        hi = np.minimum(np.ceil(t.max(0)).astype(int) + 1, size)
        a, b, c = t
        d = (b[0] - a[0]) * (c[1] - a[1]) - (c[0] - a[0]) * (b[1] - a[1])
        if abs(d) < 1e-9 or (hi <= lo).any():
            continue
        x, y = np.meshgrid(np.arange(lo[0], hi[0]) + 0.5, np.arange(lo[1], hi[1]) + 0.5)
        w1 = ((x - a[0]) * (c[1] - a[1]) - (c[0] - a[0]) * (y - a[1])) / d
        w2 = ((b[0] - a[0]) * (y - a[1]) - (x - a[0]) * (b[1] - a[1])) / d
        m = (w1 > -1e-6) & (w2 > -1e-6) & (w1 + w2 < 1 + 1e-6)
        s = np.s_[lo[1]:hi[1], lo[0]:hi[0]]
        pos[s][m] = (p[0] + w1[..., None] * (p[1] - p[0]) + w2[..., None] * (p[2] - p[0]))[m]
        hit[s][m] = True
        kind[s][m] = kd
    return pos, hit, kind


def arrays(o):
    co = np.empty(len(o.data.vertices) * 3, dtype=np.float32)
    o.data.vertices.foreach_get("co", co)
    fv = np.empty(len(o.data.polygons) * 3, dtype=np.int32)
    o.data.polygons.foreach_get("vertices", fv)
    uv = np.empty(len(o.data.polygons) * 6, dtype=np.float32)
    o.data.uv_layers.active.data.foreach_get("uv", uv)
    fv = fv.reshape(-1, 3)
    return co.reshape(-1, 3).astype(float)[fv], uv.reshape(-1, 3, 2).astype(float), fv


def main():
    mg.reset_scene()
    made = []
    for b in BEARS:
        head, v, f, ev, ef, eyes = sculpt(b)
        low = sc.to_object(b["name"], v, f)
        decimate(low, b["tris"] - len(ef), head, 0.45 if b.get("cub") else 0.72)
        co = np.empty(len(low.data.vertices) * 3, dtype=np.float32)
        low.data.vertices.foreach_get("co", co)
        fv = np.array([p.vertices[:] for p in low.data.polygons])
        co, nb = co.reshape(-1, 3), len(low.data.polygons)
        bpy.data.objects.remove(low)
        low = sc.to_object(b["name"], np.concatenate([co, ev]), np.concatenate([fv, ef + len(co)]))
        high = sc.to_object(b["name"] + "_high", np.concatenate([v, ev]), np.concatenate([f, ef + len(v)]))
        high.data.color_attributes.new("Col", "FLOAT_COLOR", "POINT").data.foreach_set("color", np.ones((len(v) + len(ev)) * 4, np.float32))
        kinds = np.zeros(nb + len(ef), int)
        kinds[nb:nb + 2 * 14 * 2 * 8] = 1        # 눈알 두 개(ball: 면 2*seg*(ring-1))
        kinds[nb + 2 * 2 * 14 * 8:] = 2
        made.append(dict(b, head=head, low=low, high=high, kinds=kinds, eyes=eyes, height=v[:, 1].max()))

    # 두 마리를 합쳐 한 번에 편 뒤 UV를 나눠 준다.
    V, F, n = [], [], 0
    for m in made:
        co = np.empty(len(m["low"].data.vertices) * 3, dtype=np.float32)
        m["low"].data.vertices.foreach_get("co", co)
        V.append(co.reshape(-1, 3))
        F.append(np.array([p.vertices[:] for p in m["low"].data.polygons]) + n)
        n += len(V[-1])
    both = sc.to_object("both", np.concatenate(V), np.concatenate(F))
    sc.unwrap(both, 0.0025)
    uv = arrays(both)[1]
    bpy.data.objects.remove(both)
    k = 0
    color, normal = np.zeros((SIZE, SIZE, 3)), np.zeros((SIZE, SIZE, 3))
    cover = np.zeros((SIZE, SIZE), bool)
    for m in made:
        low, cnt = m["low"], len(m["low"].data.polygons)
        low.data.uv_layers.new(name="UVMap").data.foreach_set("uv", uv[k:k + cnt].astype(np.float32).ravel())
        k += cnt
        tri, tuv, _ = arrays(low)
        pos, hit, kind = raster(tri, tuv, m["kinds"], SIZE)
        tmp = os.path.join("/tmp", m["name"])
        for o in (m["high"], low):
            for other in bpy.context.scene.objects:
                other.hide_render = other not in (m["high"], low)
        sc.bake(m["high"], low, SIZE, tmp, [], m["step"] * 1.5)
        base = np.asarray(Image.open(tmp + "_n.png")).astype(float) / 127.5 - 1
        near = ndimage.distance_transform_edt(~hit, return_distances=False, return_indices=True)
        nv = sc.vertex_normals(low).astype(float)[arrays(low)[2]]
        nrm = raster(nv, tuv, m["kinds"], SIZE)[0][hit]
        nrm /= np.maximum(np.linalg.norm(nrm, axis=-1, keepdims=True), 1e-6)
        c, h = np.zeros((SIZE, SIZE, 3)), np.zeros((SIZE, SIZE))
        c[hit], h[hit] = paint(pos[hit], nrm, m["head"], m["height"], m["eyes"], kind[hit], m.get("cub", False))
        c, h = c[near[0], near[1]], h[near[0], near[1]]
        # 텍셀 하나가 몸에서 몇 미터인지로 높이의 기울기를 재서 법선에 얹는다.
        e1 = np.linalg.norm(np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0]), axis=1).sum()
        d1, d2 = tuv[:, 1] - tuv[:, 0], tuv[:, 2] - tuv[:, 0]
        e2 = np.abs(d1[:, 0] * d2[:, 1] - d1[:, 1] * d2[:, 0]).sum()
        texel = np.sqrt(e1 / e2) / SIZE
        edge = ndimage.binary_erosion(hit, iterations=2)
        gy, gx = np.gradient(h)
        n3 = base.copy()
        n3[..., 0] -= np.where(edge, gx / texel, 0)
        n3[..., 1] += np.where(edge, gy / texel, 0)
        n3 /= np.linalg.norm(n3, axis=-1, keepdims=True)
        own = ndimage.distance_transform_edt(~hit) <= 14
        take = hit | (own & ~cover)
        color[take], normal[take] = c[take], n3[near[0], near[1]][take]
        cover |= hit
        m["texel"] = texel
        print("%s 텍셀 %.2fmm, 삼각형 %d, 몸 평균색 %s" % (m["name"], texel * 1000, cnt, (c[hit].mean(0) * 255).round()), flush=True)
    empty = color.sum(-1) == 0
    near = ndimage.distance_transform_edt(empty, return_distances=False, return_indices=True)
    color, normal = color[near[0], near[1]], normal[near[0], near[1]]
    Image.fromarray((color * 255 + 0.5).astype(np.uint8)).save(os.path.join(TEX, "bear_albedo.png"), optimize=True)
    Image.fromarray(((normal * 0.5 + 0.5) * 255 + 0.5).astype(np.uint8)).save(os.path.join(TEX, "bear_normal.png"), optimize=True)
    print("그림 채움 %.2f" % cover.mean())
    for m in made:
        m["low"].data.materials.clear()
        mg.export_obj(m["low"], os.path.join(mg.MODELS_DIR, m["name"] + ".obj"))


if __name__ == "__main__":
    main()
