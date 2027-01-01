#!/usr/bin/env python3
"""
station_* - 시설 모델: 제작대, 용광로, 베틀, 훈연기, 물증류기, 밭, 쉼터(1~3단계)와 쉼터 문, 침상, 밭 작물.

    python3 Tools/blender/units/stations.py            # 전부
    python3 Tools/blender/units/stations.py furnace    # 이름에 들어간 것만

재질 이름: w = build_wood, a = build_stone_a, s = build_station(Tools/textures/make_station_atlas.py), e = 숯불(빛남), o = 물,
c = crops(Tools/textures/crops.py, 옥수수와 토마토).
좌표는 Unity 로컬이고 원점은 바닥 가운데다. 쉼터만 지붕 높이(ROOF)가 원점이라 바닥이 y = -2.2다.
크기는 코드의 콜라이더(EnsureCollider)와 옛 도형을 따른다. 끝나면 재질 순서를 출력한다(StationModels.cs가 이름으로 읽는다).
"""
import importlib.util
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import buildparts as B  # noqa: E402
from buildparts import L, X, Y, Z, Model, widths  # noqa: E402

sys.path.insert(0, os.path.join(B.ROOT, "Tools/textures"))
_n = B.atlas.N
import make_station_atlas as SA  # noqa: E402

SA.A.N = _n
SL = SA.LAYOUT
import crops as CR  # noqa: E402
ROOF = 2.2


def su(region, u, v):
    """시설 그림의 자리 안 좌표(m) → 저장할 때 2.5로 나누는 UV."""
    r = SL[region] if isinstance(region, str) else region
    return ((r[0] + min(max(u, 0.003), r[2] - 0.003)) * 2, (r[1] + min(max(v, 0.003), r[3] - 0.003)) * 2)


def sheet(m, mat, P, T, out, close=False, both=False, skip=None):
    """점 격자 P[i][j]를 매끈한 면으로 잇는다. out(p) = 바깥 방향(전체 합으로 앞뒤를 정한다). close면 j 방향이 이어진다."""
    P = np.asarray(P, float)
    du = np.gradient(P, axis=0)
    if close:
        dv = np.roll(P[:, :-1], -1, 1) - np.roll(P[:, :-1], 1, 1)
        dv = np.concatenate([dv, dv[:, :1]], 1)
    else:
        dv = np.gradient(P, axis=1)
    N = np.cross(du, dv)
    N /= np.linalg.norm(N, axis=2, keepdims=True) + 1e-9
    vote = sum(N[i, j] @ np.asarray(out(P[i, j]), float) for i in range(P.shape[0]) for j in range(P.shape[1]))
    if vote < 0:            # 점마다 뒤집으면 휜 곳에서 면이 뒤집히므로 한꺼번에 정한다
        N = -N
    for i in range(P.shape[0] - 1):
        for j in range(P.shape[1] - 1):
            if skip and skip(i, j):
                continue
            k = [(i, j), (i, j + 1), (i + 1, j + 1), (i + 1, j)]
            m.quad(mat, [P[a] for a in k], [T[a[0]][a[1]] for a in k], [N[a] for a in k])
            if both:
                m.quad(mat, [P[a] - N[a] * 0.003 for a in k], [T[a[0]][a[1]] for a in k], [-N[a] for a in k])


def lathe(m, mat, c, prof, uv, sides=20, inward=False, wob=0.0, skip=None):
    """세로축 회전체. prof = [(반지름, y)], uv(k, f) = 단면 순번과 둘레 비율의 UV."""
    c = np.asarray(c, float)
    lump = 1 + m.rng.normal(0, wob, sides) if wob else np.ones(sides)
    P, T = [], []
    for k, (r, y) in enumerate(prof):
        P.append([c + (math.cos(math.tau * j / sides) * r * lump[j % sides], y, math.sin(math.tau * j / sides) * r * lump[j % sides]) for j in range(sides + 1)])
        T.append([uv(k, j / sides) for j in range(sides + 1)])

    def out(p):
        d = p - c
        d = np.array((d[0], 0, d[2])) + 1e-6
        return -d if inward else d
    sheet(m, mat, P, T, out, True, skip=skip)


def disc(m, mat, c, r, uv, sides=20, lump=0.0, n=Y):
    """위를 보는 울퉁불퉁한 원판(숯, 물, 바닥)."""
    c = np.asarray(c, float)
    rings = 4
    P = [[c + (math.cos(math.tau * j / sides) * r * i / rings, m.rng.normal(0, lump) if 0 < i < rings else 0, math.sin(math.tau * j / sides) * r * i / rings)
          for j in range(sides)] for i in range(rings + 1)]
    for i in range(rings):
        for j in range(sides):
            q = [P[i][j], P[i][(j + 1) % sides], P[i + 1][(j + 1) % sides], P[i + 1][j]]
            m.quad(mat, q, [uv(p - c) for p in q], n)


def stone(m, c, ax, up, size, soot=0.0):
    """모서리가 닳은 돌 하나. ax = 긴 쪽, up = 위. 면마다 부풀고 모서리는 둥글다."""
    c, ax, up = (np.asarray(v, float) for v in (c, ax, up))
    dp = np.cross(ax, up)
    r = L["plain"]
    v0 = r[1] + m.rng.uniform(0.02, 2.4 - size[0])
    s = np.asarray(size) / 2
    G = [-1, -0.62, 0.62, 1]
    skew = m.rng.normal(0, 0.05, (3, 3))
    cor = m.rng.normal(0, 0.10, (2, 2, 2))

    def at(a, b, d):
        v = np.array((a, b, d), float)
        k = np.sum(np.abs(v) > 0.9)
        v = v * (1.0, 1.0, 0.90, 0.80)[int(k)] if k else v
        v = v + skew @ v * 0.6
        v = v * (1 + cor[int(a > 0), int(b > 0), int(d > 0)])
        return c + ax * v[0] * s[0] + up * v[1] * s[1] + dp * v[2] * s[2]
    for axis in range(3):
        for sg in (-1, 1):
            if axis == 2 and sg * (dp @ c) < 0:             # 안쪽으로 묻히는 면
                continue
            for i in range(3):
                for j in range(3):
                    if axis != 2 and j == (0 if dp @ c > 0 else 2):   # 옆면의 깊은 쪽도 묻힌다
                        continue
                    q, t, n = [], [], []
                    for a, b in ((i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1)):
                        e = [G[a], G[b]]
                        e.insert(axis, sg)
                        q.append(at(*e))
                        loc = np.array(e) * s
                        g = [loc[0], loc[1] if axis != 1 else loc[2]] if axis else [loc[2], loc[1]]
                        t.append((r[0] + 0.08 + np.clip(g[1], -0.075, 0.075), v0 + size[0] / 2 + g[0]))
                        nn = np.array([(abs(x) > 0.9) * np.sign(x) * (1.0 if k == axis else 0.55) for k, x in enumerate(e)])
                        n.append(ax * nn[0] + up * nn[1] + dp * nn[2])
                    m.quad("a", q, t, [x / np.linalg.norm(x) for x in n])


def ring(m, y, h, r, n, depth, skip=None, phase=0.0, jit=0.008):
    """돌을 둥글게 한 켜 쌓는다. skip(각도)가 참이면 비운다. 각도 0이 앞(+Z)이다."""
    w = m.rng.uniform(0.82, 1.18, n)
    e = np.r_[0, np.cumsum(w / w.sum())] * math.tau + phase
    for i in range(n):
        t = (e[i] + e[i + 1]) / 2
        t = (t + math.pi) % math.tau - math.pi
        if skip and skip(t):
            continue
        o = np.array((math.sin(t), 0, math.cos(t)))
        a = np.array((math.cos(t), 0, -math.sin(t)))
        L_ = 2 * r * math.sin((e[i + 1] - e[i]) / 2) * 1.02
        stone(m, o * (r - depth / 2 + m.rng.normal(0, jit)) + Y * (y + h / 2), a, Y, (L_, h * 1.03, depth))


def lumps(m, mat, c, r, n, size, uvreg, squash=0.7):
    """숯이나 흙덩이. 찌그러진 여덟 면체."""
    for _ in range(n):
        t, d = m.rng.uniform(0, math.tau), r * math.sqrt(m.rng.uniform(0, 1))
        p = np.asarray(c, float) + (math.cos(t) * d, m.rng.uniform(0, size * 0.4), math.sin(t) * d)
        s = size * m.rng.uniform(0.6, 1.25)
        V = [v * s * m.rng.uniform(0.7, 1.15) * (1, squash, 1) for v in (X, Z, -X, -Z)]
        V = [v @ rot(m.rng.uniform(0, 6)) for v in V]
        top, u0, v0 = Y * s * squash, m.rng.uniform(0.03, 0.22), m.rng.uniform(0.03, 0.22)
        for i in range(4):
            q = [p + V[i], p + V[(i + 1) % 4], p + top + V[i] * 0.45, p + top + V[(i + 1) % 4] * 0.45]
            n = V[i] + V[(i + 1) % 4] + Y * s * 0.5
            uv = [su(uvreg, u0 + x, v0 + y) for x, y in ((0, 0), (0.05, 0), (0.05, 0.05), (0, 0.05))]
            m.quad(mat, [q[0], q[1], q[3], q[2]], uv, n / np.linalg.norm(n))
        m.quad(mat, [p + top + v * 0.45 for v in V], [su(uvreg, u0 + x, v0 + y) for x, y in ((0, 0), (0.04, 0), (0.04, 0.04), (0, 0.04))], Y)


def rot(t):
    c, s = math.cos(t), math.sin(t)
    return np.array(((c, 0, s), (0, 1, 0), (-s, 0, c)))


def bar(m, p0, p1, w, t=None, wdir=None, bevel=0.003):
    """쇠막대."""
    d = np.asarray(p1, float) - np.asarray(p0, float)
    if wdir is None:
        wdir = np.cross(d, Y if abs(d[1]) < 0.9 * np.linalg.norm(d) else X)
        wdir = wdir / np.linalg.norm(wdir)
    m.beam("w", p0, p1, wdir, w, t or w, L["iron"], bevel, ends="iron_end")


_cap = Model.cap


def cap(self, mat, pts, n, a, b, size, strip, ends):
    """쇠막대의 끝은 쇠 그림을 쓴다. 나머지는 원래대로."""
    if ends != "iron_end":
        return _cap(self, mat, pts, n, a, b, size, strip, ends)
    c = np.mean(pts, 0)
    r = L["iron"]
    uv = [(r[0] + 0.12 + (p - c) @ a, r[1] + 0.3 + (p - c) @ b) for p in pts]
    for i in range(len(pts)):
        j = (i + 1) % len(pts)
        self.tri(mat, [c, pts[i], pts[j]], np.repeat(np.asarray(n, float)[None], 3, 0), [(r[0] + 0.12, r[1] + 0.3), uv[i], uv[j]])


Model.cap = cap


def stick(m, p0, p1, r=0.012, sides=6, segs=2):
    m.log(p0, p1, r, r * 0.88, sides, segs, 0.002)


def cord(m, p0, p1, r=0.004, sag=0.0, segs=1):
    """가는 끈 한 가닥(세모 단면)."""
    p0, p1 = np.asarray(p0, float), np.asarray(p1, float)
    ax = (p1 - p0) / np.linalg.norm(p1 - p0)
    a = np.cross(ax, Z if abs(ax[2]) < 0.9 else X)
    a /= np.linalg.norm(a)
    b = np.cross(ax, a)
    x0, y0, _, _ = L["rope"]
    v = y0 + 0.0125 * m.rng.integers(2, 150)
    pt = [p0 + (p1 - p0) * i / segs - Y * sag * 4 * (i / segs) * (1 - i / segs) for i in range(segs + 1)]
    le = np.linalg.norm(p1 - p0) / segs
    for q0, q1 in zip(pt, pt[1:]):
        for j in range(3):
            d = [a * math.cos(math.tau * k / 3) + b * math.sin(math.tau * k / 3) for k in (j, j + 1)]
            k = min(le, 0.095)
            m.quad("w", [q0 + d[0] * r, q0 + d[1] * r, q1 + d[1] * r, q1 + d[0] * r],
                   [(x0, v), (x0, v + 0.0125), (x0 + k, v + 0.0125), (x0 + k, v)], [d[0], d[1], d[1], d[0]])


# ── 제작대 ───────────────────────────────────────────────────────────────────
def workbench(m):
    for sx in (-1, 1):
        for sz in (-1, 1):
            m.log((0.58 * sx, 0, 0.32 * sz), (0.54 * sx, 0.735, 0.29 * sz), 0.058, 0.052, 9, 3, 0.004)
            m.rope((0.555 * sx, 0.60, 0.302 * sz), Y, 0.055, 0.075)
            m.rope((0.570 * sx, 0.19, 0.314 * sz), Y, 0.057, 0.055)
        m.log((0.555 * sx, 0.60, -0.40), (0.555 * sx, 0.60, 0.40), 0.036, 0.033, 7, 3, 0.003)
        m.log((0.572 * sx, 0.19, -0.38), (0.572 * sx, 0.19, 0.38), 0.030, 0.028, 7, 3, 0.003)
    m.log((-0.66, 0.695, -0.27), (0.66, 0.695, -0.27), 0.040, 0.037, 7, 3, 0.003)
    m.log((-0.66, 0.695, 0.27), (0.66, 0.695, 0.27), 0.040, 0.037, 7, 3, 0.003)
    # 두꺼운 상판: 길이가 조금씩 다른 널 다섯 장
    sp = widths(m, 0.80, 5, 0.006)
    m.planks([((-0.675 + m.rng.uniform(0, 0.03), 0.775 + m.rng.normal(0, 0.002), z), (0.675 - m.rng.uniform(0, 0.03), 0.775 + m.rng.normal(0, 0.002), z), w) for z, w in sp], Z, 0.070, bevel=0.010, segs=3, jitter=0.0015)
    for z, w in sp:
        for sx in (-1, 1):
            for o in (-0.035, 0.035):
                m.nail((0.555 * sx + o, 0.811, z + m.rng.normal(0, 0.01)), Y, 0.009)
    # 아래 선반과 얹어 둔 재료
    m.planks([((-0.60, 0.232, z), (0.60, 0.232, z), w) for z, w in widths(m, 0.60, 4, 0.02)], Z, 0.024)
    for i, (z, y, r) in enumerate(((-0.17, 0.290, 0.042), (-0.075, 0.286, 0.038), (-0.12, 0.360, 0.040))):
        m.log((-0.50 + 0.03 * i, y, z), (0.05 + 0.04 * i, y, z + 0.01), r, r * 0.9, 9, 2, 0.003)
    m.planks([((0.14, 0.258 + 0.026 * i, 0.03 + 0.012 * i), (0.55 - 0.02 * i, 0.258 + 0.026 * i, 0.05 - 0.01 * i), 0.15) for i in range(3)], Z, 0.022)
    # 모루: 통나무 받침 대신 상판에 박은 쇠붙이. 허리가 잘록하고 뿔이 나 있다.
    c = np.array((0.36, 0.81, 0.06))
    for y0, y1, w0, w1, d0, d1 in ((0.0, 0.030, 0.25, 0.25, 0.19, 0.19), (0.030, 0.055, 0.25, 0.15, 0.19, 0.11), (0.055, 0.095, 0.15, 0.15, 0.11, 0.10), (0.095, 0.115, 0.15, 0.27, 0.10, 0.125), (0.115, 0.165, 0.27, 0.27, 0.125, 0.125)):
        for s, (u, v, a0, a1, b0, b1) in enumerate(((X, Z, w0, w1, d0, d1), (X, -Z, w0, w1, d0, d1), (Z, X, d0, d1, w0, w1), (Z, -X, d0, d1, w0, w1))):
            P = [c + Y * y0 - u * a0 / 2 + v * b0 / 2, c + Y * y0 + u * a0 / 2 + v * b0 / 2, c + Y * y1 + u * a1 / 2 + v * b1 / 2, c + Y * y1 - u * a1 / 2 + v * b1 / 2]
            n = np.cross(P[1] - P[0], P[3] - P[0])
            n = n / np.linalg.norm(n) * np.sign(n @ v if abs(n @ v) > 1e-6 else 1)
            r = L["iron"]
            m.quad("w", P, [(r[0] + 0.125 + (p - c) @ u * 0.8, r[1] + 0.2 + 0.3 * s + p[1] - c[1]) for p in P], n)
    r = L["iron"]
    q = [c + Y * 0.165 + X * a * 0.135 + Z * b * 0.0625 for a, b in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
    m.quad("w", q, [(r[0] + 0.125 + (p - c)[2], r[1] + 0.9 + (p - c)[0]) for p in q], Y)
    P = [[c + X * (0.135 + 0.15 * f) + Y * (0.135 + 0.022 * f + math.cos(t) * 0.028 * (1 - f) ** 0.6) + Z * math.sin(t) * 0.055 * (1 - f) ** 0.6 for t in np.linspace(0, math.tau, 9)] for f in (0, 0.35, 0.7, 0.9, 1.0)]
    sheet(m, "w", P, [[(r[0] + 0.02 + 0.02 * j, r[1] + 1.2 + 0.035 * i) for j in range(9)] for i in range(5)], lambda p: (0, p[1] - c[1] - 0.14, p[2] - c[2]), True)
    # 공구 걸이
    m.log((-0.60, 0.56, -0.345), (-0.60, 1.30, -0.345), 0.034, 0.030, 8, 3, 0.003)
    m.log((0.18, 0.56, -0.345), (0.18, 1.30, -0.345), 0.034, 0.030, 8, 3, 0.003)
    m.log((-0.69, 1.235, -0.315), (0.27, 1.245, -0.315), 0.026, 0.024, 8, 3, 0.003)
    m.planks([((-0.62, 0.96, -0.318), (0.20, 0.96, -0.318), 0.12)], Y, 0.020)
    for x in (-0.60, 0.18):
        m.rope((x, 1.24, -0.330), Z, 0.042, 0.05)
        m.rope((x, 0.70, -0.345), Y, 0.034, 0.06)
    # 걸린 공구: 톱, 망치, 집게
    r = L["iron"]
    saw = [(-0.52, 1.185), (-0.20, 1.150), (-0.20, 1.075), (-0.52, 1.105)]
    for z, n in ((-0.284, Z), (-0.287, -Z)):
        m.quad("w", [np.array((x, y, z)) for x, y in saw], [(r[0] + 0.02 + (1.19 - y), r[1] + 0.4 + (x + 0.52)) for x, y in saw], n)
    for i in range(16):
        x = -0.51 + 0.019 * i
        y = 1.105 - (x + 0.52) * 0.094
        for z, n in ((-0.284, Z), (-0.287, -Z)):
            m.tri("w", [(x, y + 0.001, z), (x + 0.019, y - 0.001, z), (x + 0.011, y - 0.014, z)], [n] * 3, [(r[0] + 0.1, r[1] + 0.5), (r[0] + 0.11, r[1] + 0.5), (r[0] + 0.105, r[1] + 0.51)])
    m.beam("w", (-0.21, 1.08, -0.285), (-0.10, 1.10, -0.285), Y, 0.085, 0.024, L["planks"][3], 0.010)
    stick(m, (0.045, 1.225, -0.275), (0.045, 0.93, -0.272), 0.014, 7)
    bar(m, (-0.02, 1.205, -0.275), (0.115, 1.205, -0.275), 0.042, 0.042, Y, 0.006)
    for s in (-1, 1):
        bar(m, (-0.02 * s + 0.115 - 0.01, 0.99, -0.292 + 0.004 * s), (0.028 * s + 0.105, 0.78, -0.292 + 0.004 * s), 0.010)
    # 상판 위: 망치, 정, 노끈 타래, 대팻밥 대신 깎다 만 자루
    stick(m, (-0.47, 0.826, 0.20), (-0.18, 0.826, 0.09), 0.015, 7)
    d = np.array((0.11, 0, 0.29)) / np.hypot(0.11, 0.29)
    h = np.array((-0.20, 0.834, 0.098))
    bar(m, h - d * 0.065, h + d * 0.065, 0.044, 0.044, Y, 0.006)
    bar(m, (-0.02, 0.819, 0.25), (0.09, 0.819, 0.14), 0.016)
    m.rope((-0.46, 0.838, -0.10), Y, 0.055, 0.05, 12)
    m.rope((-0.46, 0.838, -0.10), Y, 0.030, 0.045, 10)
    m.log((-0.33, 0.838, -0.20), (0.16, 0.838, -0.14), 0.028, 0.021, 8, 3, 0.002)


# ── 용광로 ───────────────────────────────────────────────────────────────────
def furnace(m):
    mouth = lambda half: (lambda t: abs(t) < half)
    ring(m, 0.0, 0.15, 0.590, 13, 0.20)
    ring(m, 0.145, 0.13, 0.560, 13, 0.19, phase=0.25)
    ys = [0.27, 0.39, 0.51, 0.63, 0.75, 0.865, 0.975]
    for i, y in enumerate(ys):
        r = 0.505 - 0.075 * ((y - 0.27) / 0.7) ** 1.6
        ring(m, y, 0.118, r, 13 if i < 4 else 11, 0.17, mouth(0.52) if 0.38 < y < 0.70 else None, phase=0.37 * i)
    ring(m, 1.08, 0.09, 0.355, 10, 0.18, phase=0.1)
    for i, y in enumerate((1.165, 1.27, 1.375)):
        ring(m, y, 0.105, 0.225 - 0.006 * i, 7, 0.105, phase=0.45 * i, jit=0.005)
    lathe(m, "s", (0, 0, 0), [(0.51, 0.02), (0.49, 0.28), (0.465, 0.30), (0.45, 0.70), (0.40, 0.95), (0.30, 1.10), (0.175, 1.17), (0.165, 1.475)],
          lambda k, f: su("clay", f * 0.61, (0.0, 0.05, 0.06, 0.13, 0.18, 0.22, 0.25, 0.295)[k]), 26,
          skip=lambda i, j: i == 2 and abs((j + 0.5) / 26 * math.tau - math.pi / 2) < 0.46)      # 불구멍 자리는 비운다
    lathe(m, "s", (0, 0, 0), [(0.125, 1.46), (0.115, 1.0)], lambda k, f: su("clay", 0.10 * f + 0.02, 0.12 + 0.1 * k), 10, True)
    # 불구멍: 흙으로 바른 아치와 달아오른 속
    A = [(-0.170, 0.385)] + [(-0.170 * math.cos(t), 0.545 + 0.150 * math.sin(t)) for t in np.linspace(0, math.pi, 9)] + [(0.170, 0.385)]
    for k, ((x0, y0), (x1, y1)) in enumerate(zip(A, A[1:])):
        n0 = np.array((x0, y0 - 0.50, 0)) / math.hypot(x0, y0 - 0.50)
        n1 = np.array((x1, y1 - 0.50, 0)) / math.hypot(x1, y1 - 0.50)
        o0, o1 = np.array((x0, y0, 0)), np.array((x1, y1, 0))
        z1, z0 = 0.530, 0.12
        u = [su("clay", 0.05 + 0.045 * (k + j), v) for j, v in ((0, 0.02), (1, 0.02), (1, 0.08), (0, 0.08))]
        m.quad("s", [o0 + Z * z1, o1 + Z * z1, o1 + n1 * 0.062 + Z * (z1 - 0.018), o0 + n0 * 0.062 + Z * (z1 - 0.018)], u, [Z, Z, Z * 0.6 + n1, Z * 0.6 + n0])
        m.quad("s", [o0 + n0 * 0.062 + Z * (z1 - 0.018), o1 + n1 * 0.062 + Z * (z1 - 0.018), o1 + n1 * 0.075 + Z * 0.38, o0 + n0 * 0.075 + Z * 0.38], u, [n0, n1, n1, n0])
        m.quad("s", [o0 + Z * z1, o1 + Z * z1, o1 + Z * z0, o0 + Z * z0], [su("clay", 0.14 + 0.012 * (k + j), v) for j, v in ((0, 0.10), (1, 0.10), (1, 0.28), (0, 0.28))], [-n0, -n1, -n1, -n0])
        m.tri("e", [o0 + Z * z0, o1 + Z * z0, (0, 0.50, z0)], [Z] * 3, [su("ember", 0.15 + x * 0.7, 0.15 + (y - 0.5) * 0.7) for x, y in ((x0, y0), (x1, y1), (0, 0.5))])
    q = [(-0.17, 0.386, 0.53), (0.17, 0.386, 0.53), (0.17, 0.386, 0.12), (-0.17, 0.386, 0.12)]
    m.quad("e", q, [su("ember", 0.05 + (x + 0.17) * 0.6, 0.03 + (0.53 - z) * 0.6) for x, y, z in q], Y)
    lumps(m, "e", (0, 0.39, 0.31), 0.135, 26, 0.040, "ember")
    lumps(m, "s", (0, 0.39, 0.46), 0.075, 9, 0.026, "ember")
    stone(m, (0, 0.335, 0.535), X, Y, (0.46, 0.085, 0.16))
    # 쇠테 둘: 못으로 조인 이음 고리
    for y, r in ((0.965, 0.452), (0.345, 0.522)):
        R = L["iron"]
        lathe(m, "w", (0, 0, 0), [(r - 0.02, y - 0.024), (r + 0.004, y - 0.022), (r + 0.004, y + 0.022), (r - 0.02, y + 0.024)] if y > 0.5 else [(0.01, 0.02), (0.011, 0.02)],
              lambda k, f: (R[0] + 0.02 + 0.016 * k, R[1] + 1.4 * f), 26)
    bar(m, (0.03, 0.965, 0.462), (-0.03, 0.965, 0.462), 0.075, 0.02, Y)
    # 풀무 구멍(왼쪽)과 기대 둔 부지깽이, 옆에 흘린 쇳물 찌꺼기
    P = [[np.array((-0.45 - 0.14 * f, 0.40 - 0.035 * f, 0.10)) + (0, math.cos(t) * (0.045 + 0.018 * f), math.sin(t) * (0.045 + 0.018 * f)) for t in np.linspace(0, math.tau, 11)] for f in (0, 0.5, 1)]
    sheet(m, "s", P, [[su("clay", 0.3 + 0.028 * j, 0.05 + 0.07 * i) for j in range(11)] for i in range(3)], lambda p: (0, p[1] - 0.39, p[2] - 0.10), True, True)
    bar(m, (0.36, 0.01, 0.52), (0.30, 0.98, 0.405), 0.016)
    bar(m, (0.36, 0.01, 0.52), (0.33, 0.02, 0.575), 0.016)
    lumps(m, "s", (-0.30, 0.0, 0.53), 0.09, 9, 0.035, "ember", 0.6)
    lumps(m, "s", (0.10, 0.0, 0.575), 0.06, 7, 0.028, "ember", 0.6)


# ── 베틀 ─────────────────────────────────────────────────────────────────────
def loom(m):
    for s in (-1, 1):
        m.log((0.60 * s, 0, 0), (0.58 * s, 1.27, 0), 0.047, 0.040, 9, 4, 0.004)
        m.log((0.60 * s, 0.035, -0.27), (0.60 * s, 0.035, 0.27), 0.038, 0.036, 8, 3, 0.003)
        for z in (-1, 1):
            m.log((0.60 * s, 0.05, 0.24 * z), (0.592 * s, 0.50, 0.035 * z), 0.022, 0.020, 7, 2, 0.002)
        m.rope((0.592 * s, 0.50, 0), Y, 0.052, 0.07)
        for y in (1.18, 0.30):
            m.rope((0.585 * s, y, 0.0), Y, 0.052, 0.085)
    m.log((-0.69, 1.18, 0.052), (0.69, 1.185, 0.052), 0.036, 0.034, 9, 4, 0.002)
    m.log((-0.67, 0.30, 0.052), (0.67, 0.30, 0.052), 0.036, 0.034, 9, 4, 0.002)
    # 날실: 앞뒤 두 겹. 가운데 잉아대가 앞 겹을 당겨 북이 지날 틈을 만든다.
    n = 30
    for i in range(n):
        x = -0.43 + 0.86 * i / (n - 1) + m.rng.normal(0, 0.001)
        z = 0.092 if i % 2 else 0.088
        k = 0.122 if i % 2 else 0.074
        cord(m, (x, 1.185, z), (x, 0.86, k), 0.0028)
        cord(m, (x, 0.86, k), (x, 0.605, 0.092), 0.0028)
    stick(m, (-0.52, 0.86, 0.098), (0.52, 0.862, 0.098), 0.013, 7, 3)
    stick(m, (-0.52, 0.94, 0.094), (0.52, 0.938, 0.094), 0.010, 7, 3)
    for s in (-1, 1):
        cord(m, (0.49 * s, 1.17, 0.08), (0.49 * s, 0.86, 0.098), 0.005)
    # 짜다 만 천: 윗단은 물결지고 아래 도투마리에 감긴다
    P, T = [], []
    for i, v in enumerate(np.linspace(0, 1, 9)):
        row, tr = [], []
        for j, u in enumerate(np.linspace(-1, 1, 15)):
            top = 0.612 + 0.012 * math.sin(u * 5 + 0.6)
            row.append((u * 0.44 * (1 - 0.018 * math.sin(v * math.pi)), 0.31 + (top - 0.31) * v, 0.0925 + 0.005 * math.sin(u * 7 + v * 3) * math.sin(v * math.pi)))
            tr.append(su("cloth", 0.145 + u * 0.142, 0.04 + 0.30 * v))
        P.append(row)
        T.append(tr)
    sheet(m, "s", P, T, lambda p: Z, both=True)
    P = [[(x, 0.30 + math.cos(t) * r, 0.052 + math.sin(t) * r) for x, r in ((-0.44, 0.050), (-0.2, 0.053), (0.0, 0.052), (0.2, 0.053), (0.44, 0.050))] for t in np.linspace(0, math.tau, 15)]
    sheet(m, "s", P, [[su("cloth", 0.004 + 0.07 * j, 0.30 + 0.022 * i) for j in range(5)] for i in range(15)], lambda p: (0, p[1] - 0.30, p[2] - 0.052))
    # 북, 바디, 걸쳐 둔 실타래
    m.beam("w", (0.05, 0.640, 0.105), (0.29, 0.652, 0.105), Y, 0.032, 0.022, L["planks"][1], 0.009)
    m.beam("w", (-0.47, 0.735, 0.120), (0.47, 0.735, 0.120), Y, 0.055, 0.012, L["planks"][3], 0.004)
    for i in range(4):
        cord(m, (0.29, 0.652, 0.105), (0.40 + 0.01 * i, 0.625, 0.10), 0.002)
    for i in range(3):
        m.rope((0.655, 1.09 - 0.012 * i, 0.075 + 0.014 * i), Z, 0.040 + 0.004 * i, 0.022, 12, (2.4 + 0.15 * i, 0.9))


# ── 훈연기 ───────────────────────────────────────────────────────────────────
def smoker(m):
    ring(m, 0.0, 0.13, 0.455, 12, 0.17, jit=0.014)
    ring(m, 0.115, 0.09, 0.430, 11, 0.13, skip=lambda t: abs(t) < 0.35, phase=0.3, jit=0.012)
    disc(m, "s", (0, 0.09, 0), 0.32, lambda p: su("ember", 0.15 + p[0] * 0.44, 0.15 + p[2] * 0.44), 16, 0.012)
    lumps(m, "s", (0, 0.10, 0), 0.24, 34, 0.036, "ember")
    for t, l in ((0.5, 0.27), (1.7, 0.25), (2.6, 0.27)):
        d = np.array((math.cos(t), 0, math.sin(t))) * l
        m.log(-d + Y * 0.125, d + Y * 0.165, 0.032, 0.028, 8, 2, 0.003)
    for sx in (-1, 1):
        for sz in (-1, 1):
            m.log((0.55 * sx, 0, 0.37 * sz), (0.48 * sx, 1.50, 0.29 * sz), 0.040, 0.034, 9, 4, 0.004)
            m.rope((0.488 * sx, 1.33, 0.299 * sz), Y, 0.044, 0.085)
            m.rope((0.518 * sx, 0.66, 0.337 * sz), Y, 0.044, 0.055)
        m.log((0.500 * sx, 1.355, -0.40), (0.500 * sx, 1.355, 0.40), 0.028, 0.026, 8, 3, 0.003)
        m.log((0.522 * sx, 0.66, -0.41), (0.522 * sx, 0.66, 0.41), 0.022, 0.020, 7, 2, 0.003)
    for sz in (-1, 1):
        m.log((-0.60, 1.305, 0.302 * sz), (0.60, 1.305, 0.302 * sz), 0.030, 0.027, 8, 4, 0.004)
    # 고기를 건 막대 셋과 말리는 고기
    for k, z in enumerate((-0.17, 0.0, 0.17)):
        y = 1.345
        stick(m, (-0.54, y + 0.045, z), (0.54, y + 0.045, z + 0.01), 0.013, 7, 3)
        for x in np.linspace(-0.40, 0.40, 5) + m.rng.normal(0, 0.012, 5) + (0.04 if k == 1 else 0):
            w, h = m.rng.uniform(0.085, 0.125), m.rng.uniform(0.30, 0.46)
            yaw, tw = m.rng.normal(0, 0.35), m.rng.normal(0, 0.5)
            P, T, u0, v0 = [], [], m.rng.uniform(0.01, 0.17), m.rng.uniform(0.0, 0.05)
            edge = m.rng.normal(0, 0.009, (13, 2))
            curl = m.rng.normal(0, 0.05)
            for i, v in enumerate(np.linspace(0, 1, 13)):
                a = yaw + tw * v
                wd = w * (0.55 + 0.75 * math.sin(min(1, v * 1.15 + 0.18) * math.pi * 0.62)) * (1.0, 1.0, 0.92, 0.70, 0.34)[max(0, i - 8)]     # 끝은 말라서 좁아지며 말린다
                row, tr = [], []
                for j, t in enumerate(np.linspace(0, math.tau, 9)):
                    lx = math.cos(t) * (wd / 2 + edge[i][int(math.cos(t) > 0)])
                    lz = math.sin(t) * (0.011 + 0.006 * math.sin(v * 9 + x * 20))
                    bend = 0.03 * math.sin(v * 2.2 + x * 9) + curl * max(0, v - 0.6) ** 1.5 * 4 + 0.012 * math.cos(t) ** 2 * math.sin(v * 7 + x * 13)
                    row.append((x + lx * math.cos(a), y + 0.028 - h * v, z + bend * v + lz + lx * math.sin(a)))
                    tr.append(su("meat", u0 + 0.055 + lx * 0.85, v0 + 0.24 * v))
                P.append(row)
                T.append(tr)
            c = np.array((x, 0, z))
            sheet(m, "s", P, T, lambda p, c=c: ((p - c)[0] * 0.2, 0, (p - c)[2] + 1e-6), True)
            m.quad("s", [P[-1][0], P[-1][2], P[-1][4], P[-1][6]], [T[-1][0], T[-1][2], T[-1][4], T[-1][6]], -Y)
            cord(m, (x, y + 0.062, z), (x, y + 0.018, z), 0.007)
    # 이엉 덮개: 낮은 맞배
    m.log((-0.62, 1.565, 0), (0.62, 1.565, 0), 0.024, 0.022, 7, 3, 0.003)
    eaves(m, 0.64, 0.45, 1.475, 1.60, 3, 14, 0.030)


def eaves(m, hx, hz, y0, y1, courses, cols, lip=0.045):
    """양쪽으로 흘러내린 이엉 지붕. 켜마다 끝이 들쭉날쭉하고 아랫면도 이엉이다."""
    r = L["thatch"]
    for s in (-1, 1):
        d = np.array((0, y1 - y0, -hz * s))
        full = np.linalg.norm(d)
        d /= full
        n = np.array((0, abs(d[2]), d[1] * s))
        n /= np.linalg.norm(n)
        o = np.array((0, y0, hz * s))
        for c in range(courses):
            s0, s1 = full * c / courses - 0.03, full * (c + 1) / courses + (0.07 if c < courses - 1 else 0.0)
            v0 = m.rng.uniform(0.5, 2.0)
            xs = np.linspace(-hx, hx, cols + 1)
            rag, puff = m.rng.uniform(-0.045, 0.025, cols + 1), m.rng.uniform(-0.006, 0.010, cols + 1)
            for i in range(cols):
                u, du = r[0] + m.rng.uniform(0, r[2] - 2 * hx / cols - 0.005), 2 * hx / cols
                ln = s1 - s0
                q = []
                for j in (i, i + 1):
                    a, L_ = o + X * xs[j] + d * (s0 + rag[j]), lip + puff[j]
                    e = o + X * xs[j] + d * s1
                    q.append((a - n * 0.004, a + d * 0.012 + n * L_, (a + e) / 2 + n * (L_ * 0.75 + 0.006), e + n * 0.012))
                nl = n * 0.45 - d
                nl /= np.linalg.norm(nl)
                nm = (n - d * 0.5) / np.linalg.norm(n - d * 0.5)
                for k, (na, nb) in enumerate(((nl, nm), (nm, n), (n, n))):
                    v = (v0, v0 - 0.045, v0 - 0.045 - ln / 2, v0 - 0.045 - ln)
                    m.quad("w", [q[0][k], q[1][k], q[1][k + 1], q[0][k + 1]], [(u, v[k]), (u + du, v[k]), (u + du, v[k + 1]), (u, v[k + 1])], [na, na, nb, nb])
            for e in (-1, 1):
                q = [o + X * hx * e + d * s0 - n * 0.004, o + X * hx * e + d * s0 + n * lip, o + X * hx * e + d * s1 + n * 0.012, o + X * hx * e + d * s1 - n * 0.004]
                q = [p + X * e * 0.002 * c for p in q]
                m.quad("w", q, [(r[0] + 0.02, v0), (r[0] + 0.07, v0), (r[0] + 0.05, v0 - ln), (r[0] + 0.02, v0 - ln)], X * e)
        for i in range(cols):                       # 아랫면
            xs = np.linspace(-hx, hx, cols + 1)
            u, rows = r[0] + m.rng.uniform(0, r[2] - 2 * hx / cols - 0.005), max(1, math.ceil(full / 1.2))
            for k in range(rows):
                f0, f1 = full * k / rows, full * (k + 1) / rows
                q = [o + X * xs[i] + d * f0 - n * 0.006, o + X * xs[i + 1] + d * f0 - n * 0.006, o + X * xs[i + 1] + d * f1 - n * 0.006, o + X * xs[i] + d * f1 - n * 0.006]
                m.quad("w", q, [(u, 2.3), (u + 2 * hx / cols, 2.3), (u + 2 * hx / cols, 2.3 - f1 + f0), (u, 2.3 - f1 + f0)], -n)
    # 용마루를 눌러 묶은 띠
    P = [[(x, y1 + 0.040 + (0.005 if i % 2 else 0) - abs(z) * ((y1 - y0) / hz + 0.10), z) for z in (-0.13, -0.07, -0.02, 0.02, 0.07, 0.13)] for i, x in enumerate(np.linspace(-hx - 0.01, hx + 0.01, cols + 1))]
    sheet(m, "w", P, [[(r[0] + 0.02 + (0.25 * i / cols * 2 * hx) % 0.4, 0.8 + 0.05 * j) for j in range(6)] for i in range(cols + 1)], lambda p: Y, both=True)


# ── 물증류기 ─────────────────────────────────────────────────────────────────
def waterstill(m):
    ring(m, 0.0, 0.10, 0.50, 11, 0.15, jit=0.02)
    lathe(m, "s", (0, 0, 0), [(0.420, 0.085), (0.436, 0.10), (0.430, 0.115), (0.430, 0.28), (0.442, 0.30), (0.430, 0.32), (0.430, 0.485), (0.442, 0.505), (0.424, 0.520)],
          lambda k, f: su("drum", f * 0.614, (0, 0.004, 0.02, 0.125, 0.145, 0.165, 0.265, 0.278, 0.287)[k]), 24)
    lathe(m, "s", (0, 0, 0), [(0.424, 0.520), (0.416, 0.505), (0.414, 0.38)], lambda k, f: su("drum", f * 0.614, 0.28 - 0.06 * k), 24, True)
    disc(m, "o", (0, 0.40, 0), 0.415, lambda p: (p[0], p[2]), 24)      # 물(재질은 코드가 준다)
    # 세 발 받침대
    top = np.array((0, 1.42, 0))
    for k in range(3):
        t = math.tau * k / 3 + 0.5
        d = np.array((math.sin(t), 0, math.cos(t)))
        m.log(d * 0.60, top - d * 0.10 + Y * 0.05, 0.026, 0.020, 8, 4, 0.004)
    m.rope(top - Y * 0.055, Y, 0.045, 0.09)
    # 방수천: 받침대 안쪽에 걸친 원뿔. 묶은 자리에서 주름이 퍼져 내려온다.
    P, T = [], []
    side = 48
    for i, v in enumerate(np.linspace(0, 1, 13)):
        row, tr = [], []
        for j in range(side + 1):
            t = math.tau * j / side
            r = 0.030 + 0.45 * v ** 0.80
            r += (0.020 * math.sin(t * 9 + 0.7) + 0.012 * math.sin(t * 5 + 1.9)) * min(1, v * 3) * (0.55 + 0.45 * v)
            tri = 0.035 * math.cos(3 * (t - 0.5)) * v
            row.append((math.sin(t) * (r + tri), 1.385 - 0.83 * v - 0.020 * math.cos(3 * (t - 0.5) + math.pi) * v ** 2 + 0.012 * math.sin(t * 9) * (v > 0.99), math.cos(t) * (r + tri)))
            x = t / math.tau * 2
            x = x if x <= 1 else 2 - x
            tr.append(su("tarp", 0.004 + 0.592 * x, 0.355 - 0.35 * v))
        P.append(row)
        T.append(tr)
    sheet(m, "s", P, T, lambda p: (p[0], 0.2, p[2]), True, True)
    P = [[(math.sin(t) * r, 1.385 + h, math.cos(t) * r) for t in np.linspace(0, math.tau, 13)] for r, h in ((0.032, 0), (0.026, 0.03), (0.05, 0.075))]
    sheet(m, "s", P, [[su("tarp", 0.02 + 0.02 * j, 0.1 + 0.03 * i) for j in range(13)] for i in range(3)], lambda p: (p[0], 0, p[2]), True, True)
    m.rope((0, 1.40, 0), Y, 0.032, 0.035)
    # 테두리를 묶은 끈, 물이 흘러내리는 대롱과 받는 통
    m.rope((0, 0.565, 0), Y, 0.485, 0.026, 28)
    m.log((0.36, 0.44, 0.22), (0.60, 0.29, 0.37), 0.019, 0.018, 8, 2, 0.001)
    c = (0.60, 0, 0.37)
    lathe(m, "s", c, [(0.085, 0.0), (0.098, 0.012), (0.098, 0.20), (0.103, 0.212), (0.092, 0.216)], lambda k, f: su("drum", 0.05 + 0.4 * f, (0.29, 0.28, 0.17, 0.15, 0.14)[k]), 14)
    lathe(m, "s", c, [(0.092, 0.216), (0.090, 0.10)], lambda k, f: su("drum", 0.05 + 0.4 * f, 0.14 + 0.1 * k), 14, True)
    disc(m, "o", (0.60, 0.15, 0.37), 0.090, lambda p: (p[0], p[2]), 14)


# ── 밭 ───────────────────────────────────────────────────────────────────────
def ground(x, z, bump=0.0):
    """밭 흙 높이. 두둑은 z = -0.56, 0, 0.56에 있고 테두리에서 낮아진다."""
    y = 0.205 + 0.115 * math.exp(-((((z + 0.28) % 0.56) - 0.28) / 0.135) ** 2 * 0.9)
    e = min(0.90 - abs(x), 0.90 - abs(z))
    return y * (0.80 + 0.20 * min(1, max(0, e) / 0.16)) + bump


def farmplot_far(m):
    """먼 거리용 밭: 두둑의 높낮이와 통나무 테두리만 남긴다."""
    m.lite = True
    zs = [-0.915, -0.70, -0.56, -0.42, -0.28, -0.14, 0.0, 0.14, 0.28, 0.42, 0.56, 0.70, 0.915]
    P = [[(x, ground(x * 0.9, z * 0.97), z) for x in (-0.915, -0.305, 0.305, 0.915)] for z in zs]
    T = [[su("soil", 0.61 * (j % 2), abs((z + 0.915) / 0.61 % 2 - 1) * 0.61) for j in range(4)] for z in zs]
    sheet(m, "s", P, T, lambda p: Y)
    for s in (-1, 1):
        for y in (0.075, 0.200):
            m.log((-1.03, y, 0.955 * s), (1.03, y + 0.004, 0.955 * s), 0.066, 0.060, 9, 1, far_cap=y > 0.1)
            m.log((0.955 * s, y + 0.050, -1.03), (0.955 * s, y + 0.046, 1.03), 0.060, 0.066, 9, 1, far_cap=y > 0.1)


def farmplot(m):
    n = 44
    g = np.linspace(-0.915, 0.915, n + 1)
    f = m.rng.normal(0, 1, (n + 1, n + 1))
    f = (f + np.roll(f, 1, 0) + np.roll(f, 1, 1) + np.roll(f, (1, 1), (0, 1))) / 2
    P = [[(x + m.rng.normal(0, 0.006), ground(x, z, 0.0095 * f[i][j]), z + m.rng.normal(0, 0.006)) for j, x in enumerate(g)] for i, z in enumerate(g)]

    def tile(x):
        x = (x + 0.915) / 0.61
        k = int(x)
        q = x - k
        return 0.61 * (q if k % 2 == 0 else 1 - q)
    T = [[su("soil", tile(x) if abs(x) < 0.9149 or x < 0 else 0.61, tile(z) if abs(z) < 0.9149 or z < 0 else 0.61) for x in g] for z in g]
    sheet(m, "s", P, T, lambda p: Y)
    for _ in range(46):         # 흙덩이와 잔돌
        x, z = m.rng.uniform(-0.84, 0.84, 2)
        lumps(m, "s", (x, ground(x, z) - 0.008, z), 0.02, 1, m.rng.uniform(0.014, 0.034), "soil", 0.75)
    # 통나무 테두리: 귀에서 엇갈려 포갠다
    for s in (-1, 1):
        for i, y in enumerate((0.075, 0.200)):
            m.log((-1.03, y, 0.955 * s), (1.03, y + 0.004, 0.955 * s), 0.066, 0.060, 9, 5, 0.006)
            m.log((0.955 * s, y + 0.050, -1.03), (0.955 * s, y + 0.046, 1.03), 0.060, 0.066, 9, 5, 0.006)
    for sx in (-1, 1):
        for sz in (-1, 1):
            m.log((1.035 * sx, 0, 0.87 * sz), (1.035 * sx, 0.40, 0.865 * sz), 0.030, 0.025, 8, 2, 0.003)
            m.rope((1.000 * sx, 0.225, 0.868 * sz), Y, 0.072, 0.045, 12, (1.0, 0.62))
            m.log((0.87 * sx, 0, 1.040 * sz), (0.865 * sx, 0.37, 1.040 * sz), 0.030, 0.025, 8, 2, 0.003)
    # 덮어 둔 마른 풀
    r = L["thatch"]
    for _ in range(150):
        z = m.rng.choice((-0.28, 0.28, -0.84, 0.84)) + m.rng.normal(0, 0.06)
        x = m.rng.uniform(-0.82, 0.82)
        if abs(z) > 0.86:
            continue
        a, l = m.rng.uniform(0, math.pi), m.rng.uniform(0.05, 0.13)
        d, w = np.array((math.cos(a), 0, math.sin(a))) * l, np.array((-math.sin(a), 0, math.cos(a))) * 0.004
        p0, p1 = np.array((x, 0, z)) - d, np.array((x, 0, z)) + d
        if max(abs(p0[0]), abs(p1[0]), abs(p0[2]), abs(p1[2])) > 0.88:
            continue
        p0[1], p1[1] = ground(p0[0], p0[2]) + 0.014, ground(p1[0], p1[2]) + 0.016
        u, v = r[0] + m.rng.uniform(0.02, 0.45), m.rng.uniform(0.3, 1.8)
        m.quad("w", [p0 - w, p0 + w, p1 + w * 0.3, p1 - w * 0.3], [(u, v), (u + 0.012, v), (u + 0.012, v + 2 * l), (u, v + 2 * l)], Y)


# ── 밭 작물. 원점은 줄기가 흙에서 나오는 자리이고 다 자란 키가 1이다(코드가 키만큼 늘린다). ─────
def blade(m, base, d, length, width, which, droop, fold=0.25, segs=5, up=0.9, tip=0.05):
    """휘어지는 잎 한 장. d = 뻗는 방향(수평), up = 처음 솟는 정도."""
    r = SL["leaves"][which]
    side = np.cross(Y, d)
    p, dirv = np.asarray(base, float), np.asarray(d, float) * (1 - up) + Y * up
    dirv /= np.linalg.norm(dirv)
    P, T = [], []
    for i in range(segs + 1):
        f = i / segs
        w = width * (math.sin(math.pi * min(1, 0.12 + f * 0.88)) ** 0.75) / 2 + tip * width * (f < 1) * 0.3
        nrm = np.cross(dirv, side)
        P.append([p - side * w + nrm * w * -fold, p, p + side * w + nrm * w * -fold])
        T.append([su(r, 0.0725 - 0.068 * (w / (width / 2)), 0.006 + 0.222 * f), su(r, 0.0725, 0.006 + 0.222 * f), su(r, 0.0725 + 0.068 * (w / (width / 2)), 0.006 + 0.222 * f)])
        dirv = dirv + (d * 0.5 - Y) * droop / segs
        dirv /= np.linalg.norm(dirv)
        p = p + dirv * length / segs
    sheet(m, "s", P, T, lambda q: Y * 0.8 - d * 0.6, both=True)


def around(m, n, start=0.0, wob=0.25):
    for i in range(n):
        t = start + math.tau * i / n + m.rng.normal(0, wob)
        yield np.array((math.sin(t), 0, math.cos(t)))


def stem(m, p0, p1, r, which, sides=6):
    reg = SL["leaves"][which]
    p0, p1 = np.asarray(p0, float), np.asarray(p1, float)
    P = [[p0 + (p1 - p0) * f + np.array((math.cos(t), 0, math.sin(t))) * r * (1 - 0.35 * f) for t in np.linspace(0, math.tau, sides + 1)] for f in (0, 0.5, 1)]
    sheet(m, "s", P, [[su(reg, 0.02 + 0.10 * j / sides, 0.01 + 0.10 * i) for j in range(sides + 1)] for i in range(3)], lambda q: (q - p0) * (1, 0, 1), True)


def crop_sprout(m):
    """새싹(공용)."""
    stem(m, (0, -0.10, 0), (0.02, 0.55, 0), 0.035, 1, 5)
    for i, d in enumerate(around(m, 4, 0.3)):
        blade(m, (0.02, 0.50 + 0.03 * (i // 2), 0), d, 0.62, 0.34, 1, 0.9, segs=4, up=0.55)


def crop_palm(m):
    """어린 야자. 깃꼴로 갈라진 잎 일곱 장."""
    stem(m, (0, -0.06, 0), (0, 0.17, 0), 0.055, 3, 8)
    stem(m, (0, 0.10, 0), (0, 0.26, 0), 0.036, 0, 7)
    for k, d in enumerate(around(m, 8, 0.2, 0.15)):
        up = 0.93 if k % 2 else 0.78
        ln = 0.80 if k % 2 else 0.68
        p, v = np.array((0, 0.22, 0)) + d * 0.015, d * (1 - up) + Y * up
        v /= np.linalg.norm(v)
        side = np.cross(Y, d)
        seg = 9
        for i in range(seg):
            q = p + v * ln / seg
            w = 0.007 * (1 - i / seg) + 0.002
            a = np.cross(v, side)
            m.quad("s", [p - side * w, p + side * w, q + side * w * 0.9, q - side * w * 0.9], [su(SL["leaves"][0], 0.06 + x, y) for x, y in ((0, 0.02), (0.02, 0.02), (0.02, 0.1), (0, 0.1))], a if a[1] > 0 else -a)
            if i >= 2:
                f = (i - 2) / (seg - 3)
                L_ = 0.24 * math.sin(math.pi * (0.22 + 0.70 * f))
                for s in (-1, 1):
                    e = side * s * 0.80 + v * 0.60
                    e /= np.linalg.norm(e)
                    blade(m, q, e / 1.0, L_, 0.040, 0, 0.75, 0.35, 2, 0.12)
            p, v = q, v + (d * 0.55 - Y) * 0.17
            v /= np.linalg.norm(v)
        blade(m, p, d, 0.15, 0.040, 0, 0.6, 0.3, 2, 0.0)


def crop_seaweed(m):
    """해조류: 물결치며 솟은 넓은 띠."""
    for k, d in enumerate(around(m, 9, 0.0, 0.3)):
        ln, w = m.rng.uniform(0.62, 1.02), m.rng.uniform(0.13, 0.20)
        side = np.cross(Y, d)
        P, T, ph = [], [], m.rng.uniform(0, 6)
        r = SL["leaves"][2]
        for i in range(9):
            f = i / 8
            ww = w * (0.30 + 0.70 * math.sin(math.pi * (0.10 + 0.86 * f))) / 2
            c = d * (0.03 + 0.30 * f ** 2 + 0.05 * math.sin(f * 7 + ph)) + Y * (-0.05 + ln * f * (1 - 0.13 * f))
            ru = 0.030 * math.sin(f * 15 + ph)
            P.append([c - side * ww + d * ru, c, c + side * ww - d * ru])
            T.append([su(r, 0.004, 0.01 + 0.215 * f), su(r, 0.0725, 0.01 + 0.215 * f), su(r, 0.141, 0.01 + 0.215 * f)])
        sheet(m, "s", P, T, lambda q: -d + Y * 0.3, both=True)


def crop_herb(m):
    """약초: 넓은 잎이 층층이 난 포기."""
    for k, d in enumerate(around(m, 4, 0.4, 0.2)):
        top = d * 0.16 + Y * m.rng.uniform(0.66, 0.84)
        stem(m, d * 0.02 - Y * 0.08, top, 0.022, 1, 5)
        for j, f in enumerate((0.30, 0.52, 0.74, 0.96)):
            for i, e in enumerate(around(m, 3, k + j * 1.1, 0.2)):
                blade(m, d * 0.02 + (top - d * 0.02) * f, e, 0.40 - 0.07 * j, 0.21 - 0.03 * j, 1, 1.0, segs=3, up=0.45)


def crop_palm_fruit(m):
    """익은 야자 열매 셋(밑동)."""
    for d in around(m, 3, 0.9, 0.1):
        ball(m, d * 0.12 + Y * 0.10, 0.070, 3, 0.0)


def ball(m, c, r, which, v0, sides=9, rings=6, long=1.2):
    reg = SL["leaves"][which]
    P = [[np.asarray(c) + r * np.array((math.sin(a) * math.cos(t), math.cos(a) * long, math.sin(a) * math.sin(t))) for t in np.linspace(0, math.tau, sides + 1)] for a in np.linspace(0.05, math.pi - 0.05, rings)]
    sheet(m, "s", P, [[su(reg, 0.005 + 0.135 * j / sides, v0 + 0.004 + 0.10 * i / (rings - 1)) for j in range(sides + 1)] for i in range(rings)], lambda q: q - np.asarray(c), True)


def crop_herb_fruit(m):
    """약초 꽃: 작은 흰 꽃송이."""
    for k, d in enumerate(around(m, 7, 0.4, 0.3)):
        p = d * m.rng.uniform(0.10, 0.24) + Y * m.rng.uniform(0.84, 1.0)
        stem(m, d * 0.12 + Y * 0.62, p, 0.008, 1, 4)
        reg = SL["leaves"][3]
        for e in around(m, 5, k, 0.05):
            s = np.cross(Y, e)
            q = [p, p + e * 0.035 + s * 0.028 + Y * 0.012, p + e * 0.075 + Y * 0.010, p + e * 0.035 - s * 0.028 + Y * 0.012]
            t = [su(reg, 0.06 + a, 0.13 + b) for a, b in ((0, 0), (0.03, 0.03), (0, 0.08), (-0.03, 0.03))]
            m.quad("s", q, t, Y)
            m.quad("s", [x - Y * 0.002 for x in q], t, -Y)
        ball(m, p + Y * 0.012, 0.016, 3, 0.0, 6, 4, 0.7)


def crop_seaweed_fruit(m):
    """해조류 포자 주머니."""
    for d in around(m, 9, 0.1, 0.3):
        ball(m, d * m.rng.uniform(0.10, 0.24) + Y * m.rng.uniform(0.35, 0.85), 0.032, 2, 0.05, 7, 5)


def cu(cell, u, v):
    """작물 그림의 칸 안 비율(u 둘레, v 꼭지에서 끝)을 저장할 때 2.5로 나누는 UV로."""
    x0, y0, x1, y1 = CR.CELLS[cell]
    return ((x0 + 3 + u * (x1 - x0 - 6)) / CR.SIZE * 2.5, (1 - (y0 + 3 + v * (y1 - y0 - 6)) / CR.SIZE) * 2.5)


def pod(m, cell, top, axis, length, r, prof, sides=9):
    """꼭지 top에서 axis로 뻗는 회전체. prof = [(길이 비, 반지름 비)]."""
    top, axis = np.asarray(top, float), np.asarray(axis, float)
    axis = axis / np.linalg.norm(axis)
    a = np.cross(axis, X if abs(axis[0]) < 0.8 else Z)
    a /= np.linalg.norm(a)
    b = np.cross(axis, a)
    P = [[top + axis * length * f + (a * math.cos(t) + b * math.sin(t)) * max(0.002, r * k) for t in np.linspace(0, math.tau, sides + 1)] for f, k in prof]
    mid = top + axis * length / 2
    sheet(m, "c", P, [[cu(cell, j / sides, f) for j in range(sides + 1)] for f, _ in prof], lambda q: (q - mid) - axis * ((q - mid) @ axis), True)


CORN_EARS = ((0.40, 0.6), (0.53, 0.6 + 2.6))      # 이삭이 달리는 높이와 방향


def crop_corn(m):
    """옥수수: 곧은 줄기에 두 줄로 어긋나게 휘어지는 긴 잎, 꼭대기의 수꽃."""
    stem(m, (0, -0.05, 0), (0, 0.86, 0), 0.020, 1, 7)
    for i in range(9):
        t = 0.6 + (i % 2) * math.pi + m.rng.normal(0, 0.22)
        d = np.array((math.sin(t), 0, math.cos(t)))
        f = i / 8
        blade(m, (0, 0.10 + 0.70 * f, 0), d, 0.52 - 0.20 * abs(f - 0.40), 0.082, 0, 1.5, 0.35, 6, 0.80)
    for i, d in enumerate(around(m, 7, 0.0, 0.2)):   # 수꽃
        e = d * (0.35 if i else 0.0) + Y
        pod(m, "silk", (0, 0.82, 0), e, 0.18, 0.008, [(0, 0.6), (0.5, 1), (1, 0.2)], 4)


def crop_corn_fruit(m):
    """껍질이 벌어져 노란 알이 보이는 이삭 둘."""
    for y, t in CORN_EARS:
        d = np.array((math.sin(t), 0, math.cos(t)))
        ax = d * 0.42 + Y
        base = np.array((0, y, 0)) + d * 0.022
        u = ax / np.linalg.norm(ax)
        pod(m, "kernel", base + u * 0.03, ax, 0.205, 0.037, [(0, 0.8), (0.25, 1), (0.6, 0.95), (0.88, 0.6), (1, 0.1)], 12)
        pod(m, "husk", base, ax, 0.135, 0.044, [(0, 0.35), (0.25, 0.95), (0.7, 1.06), (1, 1.12)], 11)
        for k, e in enumerate(around(m, 4, t, 0.15)):       # 벌어진 껍질 끝
            blade(m, base + u * 0.11 + e * 0.034, e, 0.13, 0.055, 1, 1.1, 0.3, 3, 0.70)
        for e in around(m, 5, 0.3, 0.2):
            pod(m, "silk", base + u * 0.225, u + e * 0.5 - Y * 0.1, 0.055, 0.004, [(0, 1), (1, 0.4)], 3)


def tomato_spots(m):
    """토마토가 달리는 자리. 잎과 열매 모델이 함께 쓴다."""
    r = np.random.default_rng(41)
    return [(np.array((math.sin(t), 0, math.cos(t))) * r.uniform(0.17, 0.25), r.uniform(0.24, 0.80)) for t in np.arange(11) * 2.4]


def crop_tomato(m):
    """토마토: 지지대에 묶은 덩굴과 갈라진 잎."""
    pod(m, "stake", (0.03, 1.02, 0.02), -Y, 1.10, 0.016, [(0, 0.8), (0.5, 1), (1, 1)], 7)
    stem(m, (0, -0.05, 0), (0.01, 0.88, 0.01), 0.018, 1, 6)
    for y in (0.34, 0.66):
        pod(m, "silk", (0.02, y - 0.014, 0.01), Y, 0.028, 0.034, [(0, 1), (0.5, 1.12), (1, 1)], 8)
    for i in range(15):
        t = i * 2.4 + m.rng.normal(0, 0.2)
        d = np.array((math.sin(t), 0, math.cos(t)))
        side = np.cross(Y, d)
        f = i / 14
        root = np.array((0.005, 0.12 + 0.76 * f, 0.005))
        ln = 0.27 - 0.11 * f
        tip = root + d * ln + Y * (0.06 - 0.03 * f)
        stem(m, root, tip, 0.007, 1, 4)
        for k in (0.45, 0.75):
            for s in (-1, 1):
                blade(m, root + (tip - root) * k, d * 0.5 + side * s * 0.85, 0.135, 0.080, 1, 1.0, 0.3, 2, 0.25)
        blade(m, tip, d, 0.16, 0.092, 1, 1.1, 0.3, 2, 0.25)


def crop_tomato_fruit(m):
    """붉게 익은 토마토."""
    for d, y in tomato_spots(m):
        r = m.rng.uniform(0.038, 0.050)
        p = d + Y * y
        pod(m, "tomato", p + Y * r * 0.86, -Y, r * 1.72, r, [(0, 0.10), (0.08, 0.58), (0.45, 1), (0.82, 0.70), (1, 0.02)], 8)
        stem(m, p + Y * r * 0.84, d * 0.45 + Y * (y + 0.09), 0.0045, 1, 4)
        for e in around(m, 5, 0.0, 0.1):
            blade(m, p + Y * r * 0.88, e, r * 0.95, r * 0.42, 1, 1.0, 0.1, 1, 0.05)


# ── 쉼터. 원점은 지붕 높이, 바닥은 -ROOF. ────────────────────────────────────
def shelter_frame(m, level):
    F = -ROOF
    for sx in (-1, 1):
        for sz in (-1, 1):
            m.log((1.62 * sx, F, 1.62 * sz), (1.60 * sx, 0.02, 1.60 * sz), 0.078, 0.068, 10, 5, 0.007)
            m.rope((1.60 * sx, -0.11, 1.60 * sz), Y, 0.076, 0.13)
            if level == 1:                              # 벽이 없을 때는 빗대 버팀목이 뼈대를 잡는다
                m.log((1.60 * sx, -0.62, 1.60 * sz), (1.12 * sx, -0.12, 1.61 * sz), 0.035, 0.030, 7, 2, 0.003)
                m.log((1.60 * sx, -0.62, 1.60 * sz), (1.61 * sx, -0.12, 1.12 * sz), 0.035, 0.030, 7, 2, 0.003)
                m.rope((1.60 * sx, -0.62, 1.60 * sz), Y, 0.080, 0.07)
    for s in (-1, 1):
        m.log((-1.95, -0.085, 1.60 * s), (1.95, -0.085, 1.60 * s), 0.062, 0.056, 9, 6, 0.006)
        m.log((1.60 * s, 0.005, -1.95), (1.60 * s, 0.005, 1.95), 0.056, 0.052, 9, 6, 0.006)
    # 바닥에 깐 자리: 엮은 이엉 두 장
    r = L["thatch"]
    for x0 in (-1.45, 0.01):
        for i in range(6):
            z0, z1 = -1.45 + 2.9 * i / 6, -1.45 + 2.9 * (i + 1) / 6
            for k in range(3):
                a, b = x0 + 1.44 * k / 3, x0 + 1.44 * (k + 1) / 3
                y = F + 0.022 + 0.004 * ((i + k) % 2)
                q = [(a, y, z0), (b, y, z0), (b, y, z1), (a, y, z1)]
                v = 0.3 + 0.48 * ((i * 2 + k) % 4)
                m.quad("w", q, [(r[0] + 0.01, v), (r[0] + 0.01, v + 0.47), (r[0] + 0.50, v + 0.47), (r[0] + 0.50, v)] if (i + k) % 2 else [(r[0] + 0.01, v), (r[0] + 0.49, v), (r[0] + 0.49, v + 0.48), (r[0] + 0.01, v + 0.48)], Y)


def shelter_roof(m):
    """서까래 위에 이엉을 얹은 낮은 맞배지붕."""
    for x in np.linspace(-1.80, 1.80, 7):
        for s in (-1, 1):
            m.log((x, -0.005, 1.96 * s), (x + 0.01, 0.475, 0.0), 0.034, 0.030, 7, 3, 0.004)
    m.log((-1.97, 0.455, 0), (1.97, 0.455, 0), 0.048, 0.044, 8, 5, 0.005)
    for s in (-1, 1):
        for z, y in ((1.45, 0.165), (0.75, 0.335)):
            m.log((-1.95, y, z * s), (1.95, y, z * s), 0.020, 0.018, 6, 4, 0.004)
        m.log((1.90 * s, 0.01, 0), (1.90 * s, 0.45, 0), 0.034, 0.030, 7, 2, 0.003)
    eaves(m, 2.06, 2.10, 0.045, 0.545, 6, 22, 0.060)


def shelter_walls(m):
    """널벽 세 면. 바깥에 통나무 가로대를 대고 못을 박았다. 앞(+Z)은 문 자리라 비운다."""
    y0, y1 = -ROOF, -0.13
    for wall in range(3):
        o, u = ((0, 0, -1.60), X) if wall == 0 else ((-1.60 if wall == 1 else 1.60, 0, 0), Z)
        n = -Z if wall == 0 else X * (-1 if wall == 1 else 1)
        o = np.array(o, float)
        sp = widths(m, 3.06, 17, 0.004)
        m.planks([(o + u * x + Y * (y0 + m.rng.uniform(0, 0.01)) + n * m.rng.normal(0, 0.003), o + u * x + Y * (y1 - m.rng.uniform(0, 0.03)) + n * m.rng.normal(0, 0.003), w) for x, w in sp], u, 0.030, v0=0.1)
        for y in (-1.85, -1.05, -0.25):         # 널 그림의 못 자국(0.45, 1.25, 2.05)에서 v0를 뺀 높이
            c = o + n * 0.046
            m.log(c - u * 1.62 + Y * y, c + u * 1.62 + Y * (y + 0.01), 0.032, 0.028, 7, 4, 0.004)
            for x, w in sp:
                m.nail(o - n * 0.017 + u * (x + m.rng.normal(0, 0.012)) + Y * (y + m.rng.normal(0, 0.008)), -n)
    # 앞 양옆 벽
    for s in (-1, 1):
        sp = widths(m, 0.72, 4, 0.004)
        m.planks([((1.19 * s + x, y0 + m.rng.uniform(0, 0.01), 1.60), (1.19 * s + x, y1 - m.rng.uniform(0, 0.03), 1.60), w) for x, w in sp], X, 0.030, v0=0.1)
        for y in (-1.85, -1.05, -0.25):
            m.log(((0.80 if y < -0.5 else 0.96) * s, y, 1.646), (1.62 * s, y, 1.646), 0.030, 0.027, 7, 2, 0.003)
    for s in (-1, 1):       # 문틀
        m.beam("w", (0.76 * s, y0, 1.60), (0.76 * s, y1, 1.60), X, 0.12, 0.14, L["planks"][1 + s], 0.012, segs=4, jitter=0.002)
    m.beam("w", (-0.92, -0.20, 1.60), (0.92, -0.20, 1.60), Y, 0.14, 0.155, L["planks"][3], 0.012, segs=4, jitter=0.002)
    m.beam("w", (-0.70, y0 + 0.022, 1.60), (0.70, y0 + 0.022, 1.60), Z, 0.15, 0.044, L["planks"][4], 0.010, segs=3)


def shelter_deck(m):
    """3단계 지붕 위 전망 마루와 난간. 옛 도형과 같은 자리(윗면 0.41)."""
    for x in np.linspace(-1.80, 1.80, 7):
        m.log((x, 0.085, -1.97), (x, 0.085, 1.97), 0.045, 0.042, 8, 5, 0.005)
    m.planks([((-1.98 + m.rng.uniform(0, 0.03), 0.148, z), (1.98 - m.rng.uniform(0, 0.03), 0.148, z), w) for z, w in widths(m, 3.96, 21, 0.006)], Z, 0.036, segs=3)
    for x in (-1.15, 0, 1.15):
        m.log((x, 0.255, -1.30), (x, 0.255, 1.30), 0.085, 0.080, 9, 4, 0.005)
    m.planks([((-1.32 + m.rng.uniform(0, 0.03), 0.362, z), (1.32 - m.rng.uniform(0, 0.03), 0.362, z), w) for z, w in widths(m, 2.62, 14, 0.006)], Z, 0.045, segs=2)
    for i, (x, z) in enumerate(((-1.25, -1.25), (0, -1.25), (1.25, -1.25), (-1.25, 0), (-1.25, 1.25))):
        m.log((x, 0.38, z), (x, 0.90, z), 0.042, 0.037, 8, 2, 0.003)
        for y in (0.80, 0.60):
            m.rope((x, y, z), Y, 0.044, 0.06)
    for y, r in ((0.80, 0.034), (0.60, 0.026)):
        m.log((-1.36, y, -1.25), (1.36, y, -1.25), r, r * 0.92, 8, 4, 0.005)
        m.log((-1.25, y + 0.01, -1.36), (-1.25, y + 0.01, 1.36), r, r * 0.92, 8, 4, 0.005)
    r = L["thatch"]                                     # 난간에 걸어 둔 방수천
    P = [[(x, 0.845 - 0.40 * abs(f) - (0 if f else 0), -1.25 + (0.045 if f > 0 else -0.045 if f < 0 else 0) + 0.010 * math.sin(x * 23 + f * 4)) for x in np.linspace(0.35, 0.95, 9)] for f in (-1, -0.5, -0.12, 0, 0.12, 0.5, 0.8)]
    sheet(m, "s", P, [[su("tarp", 0.002 + 0.074 * j, 0.05 * i) for j in range(9)] for i in range(7)], lambda p: (0, 0.3, p[2] + 1.25 + 1e-4), both=True)


def shelter_1(m):
    shelter_frame(m, 1)
    shelter_roof(m)


def shelter_2(m):
    shelter_frame(m, 2)
    shelter_walls(m)
    shelter_roof(m)


def shelter_3(m):
    shelter_frame(m, 3)
    shelter_walls(m)
    shelter_deck(m)


def shelter_door(m):
    """문짝. 원점은 문 아래 가운데, 앞이 +Z."""
    m.planks([((x, 0.055, 0), (x, 1.86 - m.rng.uniform(0, 0.012), 0), w) for x, w in widths(m, 1.36, 8, 0.004)], X, 0.034, v0=0.185)
    m.beam("w", (-0.64, 1.12, -0.032), (0.64, 1.12, -0.032), Y, 0.10, 0.030, L["planks"][1], 0.006, segs=2)
    for x, w in widths(m, 1.36, 8, 0.004):
        m.nail((x, 1.12, 0.018), Z, 0.008)
    for y in (0.32, 1.55):
        m.beam("w", (-0.64, y, -0.032), (0.64, y, -0.032), Y, 0.12, 0.030, L["planks"][2], 0.006, segs=2)
        bar(m, (-0.70, y, 0.021), (-0.10, y, 0.021), 0.045, 0.008, Y)
        for x in (-0.60, -0.40, -0.20):
            m.nail((x, y, 0.025), Z, 0.010)
    m.beam("w", (-0.58, 0.40, -0.032), (0.58, 1.47, -0.032), Y, 0.11, 0.028, L["planks"][4], 0.006, segs=2)
    m.rope((0.52, 0.93, 0.028), Z, 0.040, 0.03, 12)


def shelter_bed(m):
    """통나무 틀 침상. 원점은 바닥 가운데, 긴 쪽이 X(1.5m), 머리가 -X."""
    for s in (-1, 1):
        for z in (-1, 1):
            m.log((0.70 * s, 0, 0.40 * z), (0.70 * s, 0.34 if s > 0 else 0.62, 0.40 * z), 0.042, 0.038, 8, 2, 0.003)
            m.rope((0.70 * s, 0.215, 0.40 * z), Y, 0.045, 0.07)
        m.log((-0.78, 0.215, 0.40 * s), (0.78, 0.215, 0.40 * s), 0.038, 0.035, 8, 4, 0.004)
        m.log((0.70 * s, 0.200, -0.47), (0.70 * s, 0.200, 0.47), 0.034, 0.032, 8, 3, 0.003)
    m.log((-0.70, 0.55, -0.46), (-0.70, 0.55, 0.46), 0.028, 0.026, 8, 3, 0.003)
    m.planks([((x, 0.245, -0.38), (x, 0.245, 0.38), w) for x, w in widths(m, 1.32, 9, 0.03)], X, 0.022, segs=1)
    r = L["thatch"]                                    # 마른 풀 매트
    P = [[(x, 0.258 + 0.078 * (1 - abs(z / 0.375) ** 4) * (1 - abs(x / 0.70) ** 8) + m.rng.normal(0, 0.004), z) for z in np.linspace(-0.375, 0.375, 13)] for x in np.linspace(-0.70, 0.70, 21)]
    sheet(m, "w", P, [[(r[0] + 0.01 + 0.041 * j, 0.6 + 0.07 * i) for j in range(13)] for i in range(21)], lambda p: Y)
    # 담요: 발치에 접어 덮었다
    P = [[(x, 0.268 + 0.092 * (1 - max(0, abs(z) - 0.30) ** 2 * 60) * (abs(z) < 0.43) + 0.010 * math.sin(x * 11 + z * 5) + (0.0 if x > 0.02 else 0.012), z) for z in np.linspace(-0.425, 0.425, 17)] for x in np.linspace(0.0, 0.66, 11)]
    sheet(m, "s", P, [[su("cloth", 0.004 + 0.0176 * j, 0.02 + 0.055 * i) for j in range(17)] for i in range(11)], lambda p: Y, both=True)
    P = [[(-0.52 + 0.105 * math.cos(t) * (1 - 0.35 * abs(z / 0.29) ** 3), 0.375 + 0.052 * math.sin(t) * (1 - 0.6 * abs(z / 0.29) ** 3), z) for t in np.linspace(0, math.tau, 13)] for z in np.linspace(-0.29, 0.29, 9)]
    sheet(m, "s", P, [[su("cloth", 0.005 + 0.023 * j, 0.45 + 0.018 * i) for j in range(13)] for i in range(9)], lambda p: (p[0] + 0.52, p[1] - 0.375, 0), True)


# ── 들에 놓는 것: 통발, 찌, 새덫, 궤짝의 끌개, 꾸러미 ─────────────────────────
def hoop(m, c, r, axis, t=0.007, n=14):
    """가지를 둥글게 휘어 묶은 테."""
    c, axis = np.asarray(c, float), np.asarray(axis, float)
    a = np.cross(axis, Y if abs(axis[1]) < 0.9 else X)
    a /= np.linalg.norm(a)
    b = np.cross(axis, a)
    p = [c + (a * math.cos(math.tau * i / n) + b * math.sin(math.tau * i / n)) * r for i in range(n)]
    for i in range(n):
        stick(m, p[i], p[(i + 1) % n], t, 5, 1)


def fishtrap(m):
    """대나무 살로 엮은 통발. 원점은 매다는 고리, 몸통은 그 아래에 가로로 눕는다(길이 1.0m). 입이 +X."""
    y = -0.30
    prof = [(-0.50, 0.07), (-0.34, 0.17), (-0.10, 0.225), (0.18, 0.235), (0.48, 0.215)]
    for x, r in prof:
        hoop(m, (x, y, 0), r, X, 0.008)
    n = 22
    for j in range(n):
        t = math.tau * j / n + m.rng.normal(0, 0.02)
        for (x0, r0), (x1, r1) in zip(prof, prof[1:]):
            stick(m, (x0, y + r0 * math.cos(t), r0 * math.sin(t)), (x1, y + r1 * math.cos(t), r1 * math.sin(t)), 0.0055, 5, 1)
    # 안으로 오므라드는 입. 들어간 물고기가 되돌아 나오지 못한다.
    for j in range(14):
        t = math.tau * j / 14
        stick(m, (0.48, y + 0.21 * math.cos(t), 0.21 * math.sin(t)), (0.14, y + 0.06 * math.cos(t), 0.06 * math.sin(t)), 0.005, 5, 1)
    hoop(m, (0.15, y, 0), 0.062, X, 0.005, 10)
    m.rope((-0.50, y, 0), X, 0.06, 0.07)
    for x in (-0.30, 0.34):
        cord(m, (0, 0.0, 0), (x, y + 0.20, 0), 0.006)
    m.rope((0, -0.02, 0), Y, 0.014, 0.05, 8)
    for z in (-0.10, 0.10):                            # 가라앉히는 돌
        stone(m, (0.02, y - 0.235, z), X, Y, (0.17, 0.09, 0.11))


def trapfloat(m):
    """통발의 찌. 짧은 통나무 둘을 묶었다. 원점이 수면이다."""
    for z in (-0.085, 0.085):
        m.log((-0.30, 0.03, z), (0.30, 0.035, z * 1.05), 0.085, 0.080, 10, 3, 0.004)
    for x in (-0.17, 0.17):
        m.rope((x, 0.032, 0), X, 0.088, 0.06, 14, (1.0, 1.95))
    stick(m, (0, 0.05, 0), (0.02, 0.62, 0.01), 0.014, 7, 3)
    for i in range(3):
        m.rope((0.018, 0.50 + 0.035 * i, 0.008), Y, 0.016, 0.03, 8)


def birdsnare(m):
    """휘어 놓은 생가지에 올가미를 건 새덫. 원점은 바닥 가운데."""
    bend = [(-0.42, 0.0, -0.10), (-0.43, 0.30, -0.10), (-0.36, 0.56, -0.07), (-0.20, 0.72, -0.03), (-0.01, 0.74, 0.0)]
    for i, (a, b) in enumerate(zip(bend, bend[1:])):
        m.log(a, b, 0.021 - 0.003 * i, 0.018 - 0.003 * i, 7, 2, 0.002)
    for x in (-0.13, 0.13):                            # 걸쇠 기둥
        m.log((x, 0, 0), (x * 1.02, 0.25, 0), 0.016, 0.013, 7, 2, 0.002)
    stick(m, (-0.17, 0.225, 0.014), (0.17, 0.225, 0.014), 0.010, 6)
    for x in (-0.13, 0.13):
        m.rope((x, 0.225, 0.005), Y, 0.018, 0.035, 8)
    cord(m, (-0.01, 0.74, 0), (0.0, 0.225, 0.03), 0.005)
    c, n = np.array((0.0, 0.03, 0.17)), 14             # 바닥에 펼친 올가미
    p = [c + (math.cos(math.tau * i / n) * 0.17, 0.006 * math.sin(i * 2.0), math.sin(math.tau * i / n) * 0.15) for i in range(n)]
    for i in range(n):
        cord(m, p[i], p[(i + 1) % n], 0.005)
    cord(m, (0.0, 0.225, 0.03), p[11], 0.005)
    m.rope((-0.42, 0.10, -0.10), Y, 0.024, 0.05, 8)
    for i in range(9):                                 # 올가미를 받치는 잔가지와 미끼 열매
        t = math.tau * i / 9 + 0.2
        stick(m, c + np.array((math.cos(t) * 0.20, -0.02, math.sin(t) * 0.18)), c + np.array((math.cos(t) * 0.19, 0.045, math.sin(t) * 0.17)), 0.005, 5, 1)
    lumps(m, "s", (0, 0.01, 0.17), 0.05, 6, 0.022, "meat")


def cratesled(m):
    """궤짝 밑에 대는 끌개와 끈 매듭. 원점은 바닥 가운데, 끄는 쪽이 +Z."""
    for x in (-0.36, 0.36):
        m.log((x, 0.035, -0.46), (x, 0.035, 0.40), 0.036, 0.034, 8, 3, 0.003)
        m.log((x, 0.035, 0.40), (x * 0.98, 0.10, 0.56), 0.034, 0.026, 8, 2, 0.002)
        m.rope((x, 0.04, 0.33), Z, 0.038, 0.05, 9)
    m.log((-0.44, 0.095, 0.52), (0.44, 0.095, 0.52), 0.022, 0.020, 7, 3, 0.002)
    for x in (-0.355, 0.355):
        m.rope((x, 0.095, 0.53), X, 0.030, 0.05, 9)
    # 끈을 묶은 매듭. 끄는 끈(DragCrate.TowKnot)이 여기서 시작한다. 땅에 묻히지 않게 가로대에 감는다.
    for x in (-0.030, 0.0, 0.030):
        m.rope((x, 0.095, 0.52), X, 0.031, 0.028, 10)
    m.rope((0, 0.122, 0.545), Z, 0.024, 0.032, 9)


def bundle(m):
    """버린 물건을 싼 천 꾸러미. 원점은 바닥 가운데, 지름 0.5m."""
    n, rows = 22, 9
    P, T = [], []
    for i in range(rows):
        v = i / (rows - 1)
        r = 0.245 * math.sin(math.pi * (0.12 + 0.80 * v)) ** 0.62
        row, tr = [], []
        for j in range(n + 1):
            t = math.tau * (j % n) / n
            fold = 1 + 0.045 * math.sin(t * 7 + v * 2.0) * (0.3 + v) + 0.05 * math.sin(t * 3 + 1.0)
            row.append((r * fold * math.cos(t), 0.005 + 0.27 * v ** 0.85 + 0.008 * math.sin(t * 5), r * fold * 0.92 * math.sin(t)))
            tr.append(su("cloth", 0.005 + 0.28 * j / n, 0.02 + 0.045 * i))
        P.append(row)
        T.append(tr)
    sheet(m, "s", P, T, lambda p: (p[0], p[1] - 0.12, p[2]), True)
    m.rope((0, 0.275, 0), Y, 0.085, 0.045, 12)
    ears = []
    for i, (r, y) in enumerate(((0.085, 0.27), (0.055, 0.30), (0.10, 0.36), (0.135, 0.385))):       # 묶은 자락
        ears.append([(r * (1 + (0.35 * math.sin(4 * t + 0.5) if i > 1 else 0)) * math.cos(t), y + (0.02 * math.sin(4 * t) if i > 1 else 0), r * (1 + (0.35 * math.sin(4 * t + 0.5) if i > 1 else 0)) * math.sin(t)) for t in np.linspace(0, math.tau, 17)])
    sheet(m, "s", ears, [[su("cloth", 0.01 + 0.016 * j, 0.45 + 0.04 * i) for j in range(17)] for i in range(4)], lambda p: (p[0], 0.1, p[2]), True, both=True)


UNITS = [workbench, furnace, loom, smoker, waterstill, farmplot, crop_sprout, crop_palm, crop_seaweed, crop_herb, crop_palm_fruit, crop_seaweed_fruit,
         crop_herb_fruit, shelter_1, shelter_2, shelter_3, shelter_door, shelter_bed, farmplot_far,
         crop_corn, crop_corn_fruit, crop_tomato, crop_tomato_fruit, fishtrap, trapfloat, birdsnare, cratesled, bundle]      # 씨앗이 순번이므로 새 모델은 끝에 더할 것

if __name__ == "__main__":
    want = sys.argv[1:]
    for i, fn in enumerate(UNITS):
        if want and not any(w in fn.__name__ for w in want):
            continue
        m = Model(700 + i)
        fn(m)
        m.write("station_" + fn.__name__)
        P = np.array([p for g in m.groups.values() for t in g for p, _, _ in t])
        print("STATION", fn.__name__, "".join(sorted(m.groups)), m.count(), np.round(P.min(0), 2), np.round(P.max(0), 2))
