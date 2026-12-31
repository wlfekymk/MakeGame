#!/usr/bin/env python3
"""
build_<부품>_<재료> - 재료를 골라 짓는 1단계 건축 부품. 널빤지와 야자잎 지붕(build_*_1)은 buildparts.py가 만든다.

    python3 Tools/blender/units/buildstyles.py               # 전부
    python3 Tools/blender/units/buildstyles.py roof          # 이름에 들어간 것만

규격, 원점, 문과 창의 구멍, 먼 모델 규칙은 buildparts.py와 같다. 콜라이더도 같은 것을 쓰므로 겉모습만 다르다.
재질 이름: w = build_wood, r = build_reed(대나무, 엮은 야자잎, 돛천). 서브메시는 이름 순서다.
끝나면 부품별 재질 순서를 출력한다(BuildPieceModels.cs의 StyleSlots와 같아야 한다). bpy는 필요 없다.
"""
import importlib.util
import math
import os
import sys

import numpy as np

_spec = importlib.util.spec_from_file_location("buildparts", os.path.join(os.path.dirname(os.path.abspath(__file__)), "buildparts.py"))
bp = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(bp)
L, X, Y, Z = bp.L, bp.X, bp.Y, bp.Z
DOOR, DOOR_H, SILL, HEAD, EAVE, TOP = bp.DOOR, bp.DOOR_H, bp.SILL, bp.HEAD, bp.EAVE, bp.TOP
slope, widths = bp.slope, bp.widths
DOWN = np.array((0, TOP - EAVE, 2.0)) / math.hypot(TOP - EAVE, 2.0)    # 처마에서 마루로 오르는 방향
UP = np.array((0, DOWN[2], -DOWN[1]))                                 # 지붕면의 바깥쪽
FULL = 2.0 / DOWN[2]


def at(x, s, h=0.0):
    """지붕면 위의 점. s는 처마에서 잰 길이, h는 면에서 뜬 높이."""
    return np.array((x, EAVE, -1.0)) + DOWN * s + UP * h


class Model(bp.Model):
    """노끈을 build_reed 쪽 그림으로 감을 수 있는 모델. 대나무와 거적 부품이 재질 하나로 끝난다."""
    reed_rope = True

    def rope(self, *args, **kw):
        if not self.reed_rope:
            return super().rope(*args, **kw)
        kept, strip = self.groups, L["rope"]
        self.groups, L["rope"] = {}, L["reed_rope"]
        super().rope(*args, **kw)
        made, self.groups, L["rope"] = self.groups, kept, strip
        if made:
            self.groups.setdefault("r", []).extend(made["w"])


# ── 부재 ─────────────────────────────────────────────────────────────────────
def culm(m, p0, p1, r, sides=8, knots=False, ends=True, far=4):
    """대나무 한 대. 그림의 마디 자리마다 살짝 부푼다. far는 먼 모델의 옆면 수(0이면 그리지 않는다)."""
    p0, p1 = np.asarray(p0, float), np.asarray(p1, float)
    ax = p1 - p0
    length = np.linalg.norm(ax)
    ax /= length
    a = np.cross(ax, Z if abs(ax[2]) < 0.9 else X)
    a /= np.linalg.norm(a)
    b = np.cross(ax, a)
    i = int(m.rng.integers(3))
    x0, y0, sw, sh = L["culms"][i]
    v0, turn, flip = m.rng.uniform(0, max(0.0, sh - 0.002 - length)), m.rng.uniform(0, math.tau), m.rng.random() < 0.5
    k = min(1.0, (sh - 0.002) / length)
    r1 = r * m.rng.uniform(0.93, 0.99)
    if m.lite:
        sides, knots, ends = far, False, False
        if not far:
            return
    fs = [(0.0, 1.0), (1.0, 1.0)]
    if knots:
        for n in bp.atlas.CULM_NODES[i]:
            f = (n - v0) / k / length
            if 0.03 < f < 0.97:
                fs += [(f, 1.09)]
        fs.sort()
        # 부푼 마디의 앞뒤를 잡아 줘야 대 전체가 물결치지 않는다
        out = [fs[0]]
        for f, g in fs[1:-1]:
            out += [(f - 0.014 / length, 1.0), (f, g), (f + 0.014 / length, 1.0)]
        fs = out + [fs[-1]]
    rings = []
    for f, g in fs:
        rad = (r + (r1 - r) * f) * g
        ring = []
        for j in range(sides + 1):
            t = turn + math.tau * j / sides
            d = a * math.cos(t) + b * math.sin(t)
            u = j / sides
            ring.append((p0 + ax * length * f + d * rad, d, (x0 + sw * ((1 - u) if flip else u), y0 + v0 + length * f * k)))
        rings.append(ring)
    for u, w in zip(rings, rings[1:]):
        for j in range(sides):
            m.quad("r", [u[j][0], u[j + 1][0], w[j + 1][0], w[j][0]], [u[j][2], u[j + 1][2], w[j + 1][2], w[j][2]],
                   [u[j][1], u[j + 1][1], w[j + 1][1], w[j][1]])
    if ends:
        e = L["culm_end"]
        for ring, n in ((rings[0], -ax), (rings[-1], ax)):
            c = np.mean([q[0] for q in ring[:-1]], 0)
            uv = [(e[0] + 0.05 + 0.047 * math.cos(math.tau * j / sides), e[1] + 0.05 + 0.047 * math.sin(math.tau * j / sides)) for j in range(sides + 1)]
            for j in range(sides):
                m.tri("r", [c, ring[j][0], ring[j + 1][0]], [n] * 3, [(e[0] + 0.05, e[1] + 0.05), uv[j], uv[j + 1]])


def skin(m, region, P, uv, n, both=True):
    """거적이나 천 한 장. 재질이 뒷면을 그리지 않으므로 앞뒤를 따로 붙인다."""
    r = L[region]
    T = [(r[0] + u, r[1] + v) for u, v in uv]
    n = np.asarray(n, float)
    if not both:
        return m.quad("r", P, T, n)
    for s in (1, -1):                                       # 두 겹이 정확히 겹치면 그림자가 얼룩진다
        m.quad("r", [np.asarray(q, float) + n * 0.004 * s for q in P], T, n * s)


def mat_panel(m, x0, x1, y0, y1, z=0.016):
    """엮은 야자잎 거적. 폭이 0.8m를 넘으면 여러 장을 이어 붙인다. 앞뒤가 z만큼 떨어진 두 겹이다."""
    n = max(1, math.ceil((x1 - x0) / 0.92))
    e = np.linspace(x0, x1, n + 1)
    for a, b in zip(e, e[1:]):
        k = min(0.80, b - a)
        u = m.rng.uniform(0, 0.80 - k)
        for s in (-1, 1):
            skin(m, "weave", [(a, y0, z * s), (b, y0, z * s), (b, y1, z * s), (a, y1, z * s)], [(u, y0), (u + k, y0), (u + k, y1), (u, y1)], Z * s, both=False)


def sheet(m, f, nu, nv, uv, both=True):
    """휘는 천. f(u, v)는 자리, uv(u, v)는 그림 안의 자리(m)다."""
    U, V = np.linspace(0, 1, nu + 1), np.linspace(0, 1, nv + 1)
    P = np.array([[f(u, v) for u in U] for v in V], float)
    du, dv = np.gradient(P, axis=1), np.gradient(P, axis=0)
    N = np.cross(du, dv)
    N /= np.linalg.norm(N, axis=-1, keepdims=True) + 1e-12
    side = {1: P + N * 0.004, -1: P - N * 0.004}
    r = L["cloth"]
    T = [[(r[0] + min(r[2], max(0, uv(u, v)[0])), r[1] + uv(u, v)[1]) for u in U] for v in V]
    for j in range(nv):
        for i in range(nu):
            c = ((j, i), (j, i + 1), (j + 1, i + 1), (j + 1, i))
            for s in (1, -1) if both else (1,):
                m.quad("r", [side[s][q] for q in c], [T[a][b] for a, b in c], [N[q] * s for q in c])


def bind(m, x, ys, r=0.058, h=0.07, z=0.0):
    for y in ys:
        m.rope((x, y, z), Y, r, h, 8)


# ── 대나무 ───────────────────────────────────────────────────────────────────
def bamboo_fill(m, x0, x1, y0, y1, z=0.0):
    """세운 대나무를 빈틈없이 늘어놓는다."""
    n = max(1, round((x1 - x0) / 0.112))
    w = (x1 - x0) / n
    for i in range(n):
        culm(m, (x0 + w * (i + 0.5), y0, z + m.rng.normal(0, 0.003)), (x0 + w * (i + 0.5), y1, z + m.rng.normal(0, 0.003)), w * 0.525, 7, far=3)


def bamboo_posts(m, ys=(0.45, 1.25, 2.05)):
    for s in (-1, 1):
        culm(m, (0.942 * s, 0, 0), (0.942 * s, 2.5, 0), 0.056, 8, knots=True, far=5)
        bind(m, 0.942 * s, ys)
    for z in (-0.030, 0.030):                               # 대나무 윗끝과 천장 사이를 막는 도리
        culm(m, (-1, 2.462, z), (1, 2.462, z), 0.037, 7, far=3)


def bamboo_rails(m, x0, x1, ys):
    """앞뒤에서 벽을 끼워 묶은 가로대."""
    for y in ys:
        for z in (-0.068, 0.068):
            culm(m, (x0, y, z), (x1, y + m.rng.normal(0, 0.006), z), 0.019, 5, knots=False, far=0)
        n = max(2, round((x1 - x0) / 0.6))
        for i in range(n):
            x = x0 + (x1 - x0) * (i + 0.5) / n
            m.rope((x, y, 0), X, 0.026, 0.045, 6, (1.0, 3.3))


def bamboo_wall(m):
    bamboo_posts(m)
    bamboo_fill(m, -0.886, 0.886, 0, 2.5)
    bamboo_rails(m, -0.90, 0.90, (0.45, 1.25, 2.05))


def bamboo_hole(m, y0, y1):
    """문과 창의 옆 기둥과 위 보. 구멍 폭 1.4m를 지킨다."""
    for s in (-1, 1):
        culm(m, (0.746 * s, 0, 0), (0.746 * s, 2.5 if y0 > 0 else y1 + 0.02, 0), 0.046, 8, far=4)
        bamboo_fill(m, min(0.792 * s, 0.886 * s), max(0.792 * s, 0.886 * s), 0, 2.5 if y0 > 0 else y1 + 0.02)
        bind(m, 0.746 * s, (y1 - 0.05,), 0.048)
    for z in (-0.045, 0.045):
        culm(m, (-0.97, y1 + 0.050, z), (0.97, y1 + 0.050, z), 0.047, 8, far=4)
    for s in (-1, 1):
        m.rope((0.86 * s, y1 + 0.050, 0), X, 0.052, 0.08, 8, (1.0, 1.85))


def bamboo_doorway(m):
    bamboo_posts(m)
    bamboo_hole(m, 0, DOOR_H)
    bamboo_fill(m, -0.886, 0.886, DOOR_H + 0.09, 2.5)
    culm(m, (-0.70, 0.016, 0), (0.70, 0.016, 0), 0.030, 7, far=0)
    # 대나무 토막 발: 위에만 짧게 늘어져 드나드는 데 걸리지 않는다
    for i in range(0 if m.lite else 18):
        x = -0.66 + 1.32 * i / 17
        ln = 0.20 + 0.10 * abs(math.cos(i * 0.37)) + m.rng.uniform(-0.03, 0.03)
        culm(m, (x, DOOR_H - 0.01, 0), (x + m.rng.normal(0, 0.006), DOOR_H - ln, 0), 0.011, 5, knots=False)


def bamboo_window(m):
    bamboo_posts(m)
    bamboo_hole(m, SILL, HEAD)
    bamboo_fill(m, -0.70, 0.70, 0, SILL - 0.05)
    bamboo_fill(m, -0.70, 0.70, HEAD + 0.09, 2.5)
    for z in (-0.045, 0.045):
        culm(m, (-0.90, SILL - 0.046, z), (0.90, SILL - 0.046, z), 0.046, 8, far=4)
    bamboo_rails(m, -0.88, 0.88, (0.45,))
    for i in range(5):                                      # 창살
        x = -0.70 + 1.4 * (i + 1) / 6
        culm(m, (x, SILL - 0.01, 0), (x, HEAD + 0.01, 0), 0.015, 6, knots=False, far=3)


def bamboo_floor(m):
    n = 30
    w = 2.0 / n
    for i in range(n):
        z = -1 + w * (i + 0.5)
        culm(m, (-1, -0.036, z), (1, -0.036, z), 0.0355, 6, knots=False, far=3)
    for x in (-0.80, 0, 0.80):
        culm(m, (x, -0.122, -0.995), (x, -0.122, 0.995), 0.052, 7, far=4)
        for z in np.linspace(-0.86, 0.86, 5):
            m.rope((x, -0.080, z), Z, 0.058, 0.05, 7, (1.0, 1.55))


def bamboo_stair(m):
    for i in range(bp.STEPS):
        top, z = bp.RISE * (i + 1), bp.RUN * i
        for j in range(3):
            culm(m, (-0.90, top - 0.038, z + bp.RUN * (j + 0.5) / 3), (0.90, top - 0.038, z + bp.RUN * (j + 0.5) / 3), 0.038, 6, knots=False, far=3)
        for s in (-1, 1):
            m.rope((0.78 * s, top - 0.045, z + bp.RUN * 0.5), X, 0.055, 0.05, 8, (1.0, 1.9))
    d = np.array((0, bp.RISE, bp.RUN))
    for s in (-1, 1):
        a = np.array((0.78 * s, 0.10, 0.05))
        culm(m, a, a + d * 8.42, 0.055, 8, far=4)
        culm(m, (0.78 * s, 0, 1.92), (0.78 * s, 2.40, 1.92), 0.050, 8, far=4)
        culm(m, (0.78 * s, 0, 0.98), (0.78 * s, 1.14, 0.98), 0.045, 8, far=4)
        bind(m, 0.78 * s, (2.20,), 0.052, z=1.92)
        bind(m, 0.78 * s, (1.05,), 0.048, z=0.98)
    for a, b in ((-1, 1), (1, -1)):
        culm(m, (0.78 * a, 0.12, 1.92 + 0.04 * a), (0.78 * b, 2.10, 1.92 + 0.04 * a), 0.026, 6, far=3)


def mat_ceiling(m):
    """지붕 밑면. 엮은 거적 위로 서까래가 지난다."""
    for a, b in ((-1, -1 / 3), (-1 / 3, 1 / 3), (1 / 3, 1)):
        skin(m, "weave", [(a, 0.004, -1), (b, 0.004, -1), (b, 0.004, 1), (a, 0.004, 1)], [(0.02, 0.3), (0.687, 0.3), (0.687, 2.3), (0.02, 2.3)], -Y)


def mat_gable(m):
    """지붕 옆 삼각과 높은 쪽 벽을 거적으로 막는다."""
    for s in (-1, 1):
        for i in range(3):
            z0, z1 = -1 + 2 * i / 3, -1 + 2 * (i + 1) / 3
            skin(m, "weave", [(0.985 * s, 0, z0), (0.985 * s, 0, z1), (0.985 * s, slope(z1), z1), (0.985 * s, slope(z0), z0)],
                 [(0.05, 1), (0.717, 1), (0.717, 1 + slope(z1)), (0.05, 1 + slope(z0))], X * s)
    for i in range(3):
        a, b = -1 + 2 * i / 3, -1 + 2 * (i + 1) / 3
        skin(m, "weave", [(a, 0, 0.985), (b, 0, 0.985), (b, TOP, 0.985), (a, TOP, 0.985)], [(0.05, 1.2), (0.717, 1.2), (0.717, 1.2 + TOP), (0.05, 1.2 + TOP)], Z)


def bamboo_roof(m):
    mat_ceiling(m)
    mat_gable(m)
    n = 16
    w = 2.0 / n
    for i in range(n):                                      # 처마 끝이 들쭉날쭉한 대나무를 물 흐르는 쪽으로 눕힌다
        x = -1 + w * (i + 0.5)
        culm(m, at(x, -0.085 + m.rng.uniform(-0.02, 0.02), 0.010), at(x, FULL + 0.015, 0.010), w * 0.52, 8, far=3)
    for s in (0.28, 1.08, 1.86):                            # 눌러 묶은 가로대
        culm(m, at(-1, s, 0.082), at(1, s, 0.082), 0.024, 6, knots=False, far=0)
        for x in np.linspace(-0.75, 0.75, 4):
            m.rope(at(x, s, 0.062), X, 0.034, 0.05, 6, (1.0, 1.35))
    culm(m, (-1, 0.050, -0.960), (1, 0.050, -0.960), 0.052, 8, far=4)
    culm(m, (-1, 0.118, -0.930), (1, 0.118, -0.930), 0.040, 7, far=0)
    culm(m, (-1, TOP + 0.050, 0.985), (1, TOP + 0.050, 0.985), 0.056, 8, far=4)


# ── 통나무 ───────────────────────────────────────────────────────────────────
def log_courses(m, x0, x1, y0, y1):
    """가로로 눕혀 쌓은 통나무."""
    n = max(1, round((y1 - y0) / 0.157))
    h = (y1 - y0) / n
    for i in range(n):
        y = y0 + h * (i + 0.5)
        a, b = (x0, x1) if i % 2 else (x1, x0)              # 굵은 쪽을 번갈아 둔다
        m.log((a, y, m.rng.normal(0, 0.004)), (b, y, m.rng.normal(0, 0.004)), h * 0.61, h * 0.585, 8, 3 if x1 - x0 > 1 else 1, 0.003)


def log_posts(m):
    for s in (-1, 1):
        m.beam("w", (0.938 * s, 0, 0), (0.938 * s, 2.5, 0), X, 0.124, 0.182, L["planks"][m.rng.integers(5)], 0.014, segs=3, jitter=0.0015)


def log_plate(m):
    """맨 위 통나무와 천장 사이를 막는 깎은 도리."""
    m.beam("w", (-0.89, 2.445, 0), (0.89, 2.445, 0), Y, 0.11, 0.17, L["planks"][2], 0.012, segs=3, jitter=0.0015)


def log_wall(m):
    log_posts(m)
    log_courses(m, -0.89, 0.89, 0, 2.41)
    log_plate(m)


def log_jambs(m, y0, y1):
    for s in (-1, 1):
        m.beam("w", (0.789 * s, y0, 0), (0.789 * s, y1, 0), X, 0.178, 0.196, L["planks"][m.rng.integers(5)], 0.014, segs=3, jitter=0.0015)


def log_doorway(m):
    log_posts(m)
    log_jambs(m, 0, DOOR_H)
    m.beam("w", (-0.99, DOOR_H + 0.085, 0), (0.99, DOOR_H + 0.085, 0), Y, 0.17, 0.215, L["planks"][3], 0.018, segs=4, jitter=0.002)
    log_courses(m, -0.89, 0.89, DOOR_H + 0.17, 2.41)
    log_plate(m)
    m.beam("w", (-0.70, 0.022, 0), (0.70, 0.022, 0), Z, 0.17, 0.044, L["planks"][1], 0.010, segs=3, jitter=0.0015)
    for s in (-1, 1):
        for y in (0.25, 1.05, 1.85):
            m.nail((0.789 * s, y, 0.098), Z, 0.013)


def log_window(m):
    log_posts(m)
    log_jambs(m, SILL, HEAD)
    log_courses(m, -0.89, 0.89, 0, SILL - 0.07)
    log_courses(m, -0.89, 0.89, HEAD + 0.13, 2.41)
    log_plate(m)
    m.beam("w", (-0.89, SILL - 0.035, 0.012), (0.89, SILL - 0.035, 0.012), Z, 0.235, 0.07, L["planks"][2], 0.012, segs=3, jitter=0.0015)
    m.beam("w", (-0.89, HEAD + 0.065, 0), (0.89, HEAD + 0.065, 0), Y, 0.13, 0.205, L["planks"][0], 0.014, segs=3, jitter=0.0015)
    m.beam("w", (0, SILL, 0), (0, HEAD, 0), X, 0.055, 0.06, L["planks"][4], 0.006)
    m.beam("w", (-0.70, 1.40, 0), (0.70, 1.40, 0), Y, 0.055, 0.05, L["planks"][4], 0.006)


def log_floor(m):
    n = 12
    w = 2.0 / n
    for i in range(n):
        r = 0.097 + m.rng.uniform(-0.002, 0.003)
        a, b = (-1, 1) if i % 2 else (1, -1)
        m.log((a, -0.0545, -1 + w * (i + 0.5)), (b, -0.0545, -1 + w * (i + 0.5)), r, r * 0.97, 10, 3, 0.0015, flat=Y, far_cap=True)


def log_stair(m):
    for i in range(bp.STEPS):
        top, z = bp.RISE * (i + 1), bp.RUN * i
        r = 0.128
        m.log((-0.90, top - 0.071, z + bp.RUN * 0.5), (0.90, top - 0.071, z + bp.RUN * 0.5), r, r * 0.98, 11, 3, 0.002, flat=Y, far_cap=True)
        for s in (-1, 1):
            m.nail((0.70 * s, top, z + bp.RUN * 0.5), Y, 0.012)
    d = np.array((0, bp.RISE, bp.RUN))
    n = np.cross(X, d / np.linalg.norm(d))
    for s in (-1, 1):                                       # 비스듬한 귀틀과 뒤 기둥
        a = np.array((0.70 * s, -0.02, 0.17))
        m.beam("w", a + d * 0.35, a + d * 8.10, n, 0.20, 0.13, L["planks"][m.rng.integers(5)], 0.014, segs=3, jitter=0.002)
        m.log((0.70 * s, 0, 1.91), (0.70 * s, 2.34, 1.91), 0.070, 0.066, 9, 3, 0.004)
        m.log((0.70 * s, 0, 1.02), (0.70 * s, 1.10, 1.02), 0.066, 0.062, 9, 2, 0.004)
    m.log((-0.86, 1.25, 1.93), (0.86, 1.25, 1.93), 0.045, 0.042, 7, 3, 0.004)


# ── 엮은 야자잎 ──────────────────────────────────────────────────────────────
def leaf_frame(m, mid=True):
    for s in (-1, 1):
        culm(m, (0.942 * s, 0, 0), (0.942 * s, 2.5, 0), 0.056, 8, knots=True, far=5)
    if mid:
        culm(m, (0, 0, 0), (0, 2.5, 0), 0.036, 8, far=4)
    for y in (0.046, 2.456):
        culm(m, (-0.96, y, 0), (0.96, y, 0), 0.049, 8, far=4)
    for s in (-1, 1):
        bind(m, 0.942 * s, (0.10, 2.40), 0.058, 0.09)


def lath(m, x0, x1, y):
    """거적을 누르는 가는 대. 앞뒤에서 끼워 묶는다."""
    for z in (-0.032, 0.032):
        culm(m, (x0, y, z), (x1, y + m.rng.normal(0, 0.008), z), 0.015, 5, knots=False, far=0)
    for x in np.linspace(x0, x1, max(2, round((x1 - x0) / 0.62)) + 1)[1:-1]:
        m.rope((x, y, 0), X, 0.020, 0.035, 6, (1.0, 2.2))


def leaf_wall(m):
    leaf_frame(m)
    mat_panel(m, -0.90, 0.90, 0.03, 2.47)
    for y in (0.68, 1.28, 1.88):
        lath(m, -0.94, 0.94, y)
        bind(m, 0.942, (y,), 0.057, 0.055)
        bind(m, -0.942, (y,), 0.057, 0.055)


def leaf_doorway(m):
    leaf_frame(m, mid=False)
    for s in (-1, 1):
        culm(m, (0.742 * s, 0, 0), (0.742 * s, 2.47, 0), 0.042, 8, far=4)
        mat_panel(m, min(0.77 * s, 0.90 * s), max(0.77 * s, 0.90 * s), 0.03, 2.47)
        for y in (0.68, 1.28, 1.88):
            bind(m, 0.942 * s, (y,), 0.057, 0.055)
    mat_panel(m, -0.72, 0.72, DOOR_H + 0.05, 2.47)
    culm(m, (-0.96, DOOR_H + 0.045, 0), (0.96, DOOR_H + 0.045, 0), 0.044, 8, far=4)
    # 말아 올린 거적 문
    culm(m, (-0.67, DOOR_H + 0.03, 0.095), (0.67, DOOR_H + 0.03, 0.095), 0.018, 6, far=0)
    r, n = 0.070, 5 if m.lite else 12
    for i in range(n):
        a, b = math.tau * i / n, math.tau * (i + 1) / n
        for x0, x1 in ((-0.66, 0.0), (0.0, 0.66)):
            q = [(x, DOOR_H + 0.03 + math.sin(t) * r, 0.095 + math.cos(t) * r) for x, t in ((x0, a), (x1, a), (x1, b), (x0, b))]
            k = [np.array((0, math.sin(t), math.cos(t))) for t in (a, a, b, b)]
            w = L["weave"]
            m.quad("r", q, [(w[0] + 0.05 + u, w[1] + 0.8 + v * r) for u, v in ((0, a), (0.66, a), (0.66, b), (0, b))], k)
    for x in (-0.42, 0.42):
        m.rope((x, DOOR_H + 0.03, 0.095), X, 0.072, 0.03, 8)


def leaf_window(m):
    leaf_frame(m, mid=False)
    for s in (-1, 1):
        culm(m, (0.742 * s, 0, 0), (0.742 * s, 2.47, 0), 0.042, 8, far=4)
        mat_panel(m, min(0.77 * s, 0.90 * s), max(0.77 * s, 0.90 * s), 0.03, 2.47)
        for y in (0.55, 1.40):
            bind(m, 0.942 * s, (y,), 0.057, 0.055)
    mat_panel(m, -0.72, 0.72, 0.03, SILL - 0.03)
    mat_panel(m, -0.72, 0.72, HEAD + 0.04, 2.47)
    lath(m, -0.94, 0.94, 0.55)
    culm(m, (-0.94, SILL - 0.043, 0), (0.94, SILL - 0.043, 0), 0.043, 8, far=4)
    culm(m, (-0.94, HEAD + 0.043, 0), (0.94, HEAD + 0.043, 0), 0.043, 8, far=4)
    # 위를 매달아 바깥(+z)으로 받쳐 든 덧창
    a, b = np.array((0, HEAD + 0.03, 0.055)), np.array((0, HEAD - 0.13, 0.60))
    d = (b - a) / np.linalg.norm(b - a)
    n = np.cross(d, X)
    n = n if n[1] > 0 else -n
    for x0, x1 in ((-0.72, 0.0), (0.0, 0.72)):
        for k in (1, -1):
            skin(m, "weave", [a + X * x0 + n * 0.008 * k, a + X * x1 + n * 0.008 * k, b + X * x1 + n * 0.008 * k, b + X * x0 + n * 0.008 * k],
                 [(0.04, 1.6), (0.76, 1.6), (0.76, 1.03), (0.04, 1.03)], n * k, both=False)
    for x in (-0.72, 0.72):
        culm(m, a + X * x, b + X * x, 0.016, 6, far=0)
    culm(m, b - X * 0.75, b + X * 0.75, 0.018, 6, far=0)
    for s in (-1, 1):
        culm(m, (0.66 * s, SILL - 0.03, 0.045), b + X * 0.66 * s, 0.013, 6, far=3)
        m.rope(b + X * 0.66 * s, X, 0.022, 0.05, 8)


# ── 돛천 ─────────────────────────────────────────────────────────────────────
def cloth_doorway(m):
    """널로 짠 문틀에 돛천을 좌우로 걷어 묶었다."""
    bp.wood_doorway(m)
    culm(m, (-0.76, DOOR_H - 0.045, 0.085), (0.76, DOOR_H - 0.045, 0.085), 0.017, 6, far=0)
    top = DOOR_H - 0.030
    for s in (-1, 1):
        m.rng.random()

        def drape(u, v, s=s):
            """v=0 아래, v=1 위. 허리(y 1.05)에서 묶여 좁아진다."""
            y = 0.10 + (top - 0.10) * v
            tie = math.exp(-((y - 1.05) / 0.28) ** 2)
            wide = (0.17 + 0.33 * max(0.0, (y - 1.05) / 1.05) ** 1.3) if y > 1.05 else 0.17 + 0.05 * (1.05 - y)
            wide = wide * (1 - 0.45 * tie)
            wave = math.sin(u * math.tau * 3 + 0.6) * (0.034 * (1 - 0.5 * tie))
            return (s * (0.735 - wide * u), y, 0.088 + wave)
        sheet(m, drape, 4 if m.lite else 13, 3 if m.lite else 10, lambda u, v: (u * 0.60, 0.05 + v * 2.0))
        m.rope((0.690 * s, 1.05, 0.088), Y, 0.042, 0.045, 10, (1.25, 1.0))

    def valance(u, v):
        x = -0.72 + 1.44 * u
        drop = 0.17 + 0.035 * abs(math.sin(u * math.pi * 5))
        return (x, top + 0.005 - drop * (1 - v), 0.128 + 0.010 * math.sin(u * math.tau * 4) * (1 - v))
    sheet(m, valance, 6 if m.lite else 20, 1 if m.lite else 2, lambda u, v: (0.60 * abs(((u * 2.2) % 2) - 1), 1.70 + v * 0.17))


def cloth_roof(m):
    """장대에 걸쳐 묶은 돛천. 장대 사이가 처지고 안에서는 천의 뒷면이 보인다."""
    rafters = (-0.94, 0.0, 0.94)
    m.log((-1, 0.070, -0.950), (1, 0.070, -0.950), 0.060, 0.056, 9, 4, 0.004)
    m.log((-1, TOP - 0.055, 0.960), (1, TOP - 0.055, 0.960), 0.058, 0.060, 9, 4, 0.004)
    m.log((-1, 0.055, 0.955), (1, 0.055, 0.955), 0.055, 0.052, 8, 3, 0.004)
    for x in rafters:
        m.log(at(x, 0.02, -0.055), at(x, FULL - 0.02, -0.055), 0.038, 0.034, 8, 3, 0.004)
        m.log((x, 0.10, 0.955), (x, TOP - 0.10, 0.955), 0.042, 0.040, 8, 2, 0.003)
        m.rope(at(x, 0.09, -0.040), X, 0.050, 0.06, 8)
        m.rope(at(x, FULL - 0.10, -0.040), X, 0.050, 0.06, 8)

    def canvas(u, v):
        x, s = -1 + 2 * u, -0.06 + (FULL + 0.06) * v
        near = min(abs(x - r) for r in rafters)
        sag = 0.060 * math.sin(math.pi * min(1.0, near / 0.94)) ** 1.0 * math.sin(math.pi * min(1, max(0, v))) ** 0.7
        return at(x, s, 0.006 - sag + 0.004 * math.sin(u * 40) * math.sin(v * 9) * (0 < u < 1))
    # 천 폭 0.62m 세 장을 이은 것처럼 그림을 접어 쓴다
    tri = lambda t: 0.61 * abs((t % 2) - 1)
    sheet(m, canvas, 12 if m.lite else 24, 3 if m.lite else 12, lambda u, v: (tri(u * 3), 0.15 + v * 2.1))

    def flap(u, v):                                         # 처마 밑으로 늘어진 자락
        x = -1 + 2 * u
        return (x, EAVE - 0.022 - (1 - v) * (0.10 + 0.022 * math.sin(u * math.pi * 4) ** 2), -1.052 - 0.014 * (1 - v) * math.sin(u * math.pi * 12))
    sheet(m, flap, 6 if m.lite else 36, 1 if m.lite else 2, lambda u, v: (tri(u * 3), 0.05 + v * 0.10))
    r = L["cloth"]
    for s in (-1, 1):                                       # 옆과 뒤의 천 벽
        for i in range(3):
            z0, z1 = -1 + 2 * i / 3, -1 + 2 * (i + 1) / 3
            skin(m, "cloth", [(0.992 * s, 0, z0), (0.992 * s, 0, z1), (0.992 * s, slope(z1), z1), (0.992 * s, slope(z0), z0)],
                 [(0.005, 0.3), (0.615, 0.3), (0.615, 0.3 + slope(z1)), (0.005, 0.3 + slope(z0))], X * s)
    for i in range(3):
        a, b = -1 + 2 * i / 3, -1 + 2 * (i + 1) / 3
        skin(m, "cloth", [(a, 0, 0.992), (b, 0, 0.992), (b, TOP, 0.992), (a, TOP, 0.992)], [(0.005, 1.4), (0.615, 1.4), (0.615, 1.4 + TOP), (0.005, 1.4 + TOP)], Z)


# ── 널지붕 ───────────────────────────────────────────────────────────────────
def board_roof(m):
    """쪼갠 널을 어긋나게 겹쳐 인 지붕."""
    bp.wood_ceiling(m)
    for s in (-1, 1):
        m.planks([((0.985 * s, 0.02, z), (0.985 * s, slope(z) - 0.02, z), w) for z, w in widths(m, 1.96, 10, 0.006)], Z, 0.024, v0=0.0, segs=1, skew=0)
    m.planks([((x, 0.02, 0.985), (x, TOP - 0.02, 0.985), w) for x, w in widths(m, 1.96, 10, 0.006)], X, 0.024, v0=0.3, segs=1)
    rows = 5 if m.lite else 8
    for r in range(rows):
        s0, s1 = FULL * r / rows - 0.045, FULL * (r + 1) / rows + 0.05
        e = [-1.0]
        while e[-1] < 0.90:
            e.append(min(1.0, e[-1] + (m.rng.uniform(0.33, 0.45) if m.lite else m.rng.uniform(0.11, 0.21))))
        e[-1] = 1.0
        for x0, x1 in zip(e, e[1:]):
            a, h, t = s0 + m.rng.uniform(-0.025, 0.012), 0.034 + m.rng.uniform(-0.004, 0.010), m.rng.uniform(-0.005, 0.005)
            g = 0.0 if m.lite else 0.0025
            P = [at(x0 + g, a, h + t), at(x1 - g, a, h - t), at(x1 - g, s1, 0.004), at(x0 + g, s1, 0.004)]
            q = L["planks"][m.rng.integers(5)]
            k = min(1.0, 0.196 / (x1 - x0))
            u, v = q[0] + 0.002 + m.rng.uniform(0, max(0.0, 0.196 - (x1 - x0) * k)), m.rng.uniform(0.35, 2.05)
            U = [(u, v), (u + (x1 - x0) * k, v), (u + (x1 - x0) * k, v + s1 - a), (u, v + s1 - a)]
            m.quad("w", P, U, UP + m.rng.normal(0, 0.025, 3))
            if m.lite:
                continue
            m.quad("w", [P[0], P[1], P[1] - UP * 0.022, P[0] - UP * 0.022], [U[0], U[1], (U[1][0], U[1][1] + 0.022), (U[0][0], U[0][1] + 0.022)], -DOWN)
            for i, sx in ((0, -1), (1, 1)):
                m.quad("w", [P[i], P[3 - i], P[3 - i] - UP * 0.018, P[i] - UP * 0.018], [U[i], U[3 - i], (U[3 - i][0] - sx * 0.01, U[3 - i][1]), (U[i][0] - sx * 0.01, U[i][1])], X * sx)
            if r % 2 == 0:
                m.nail((P[0] + P[1]) / 2 + DOWN * 0.10 - UP * 0.010, UP, 0.007)
    m.beam("w", (-1, 0.070, -0.985), (1, 0.070, -0.985), Y, 0.14, 0.10, L["planks"][1], 0.012, segs=3, jitter=0.002)
    m.beam("w", (-1, TOP + 0.018, 0.955), (1, TOP + 0.018, 0.955), Z, 0.17, 0.036, L["planks"][3], 0.008, segs=3, jitter=0.002)


STYLES = {
    ("floor", "bamboo"): bamboo_floor, ("floor", "log"): log_floor,
    ("wall", "bamboo"): bamboo_wall, ("wall", "log"): log_wall, ("wall", "leaf"): leaf_wall,
    ("doorway", "bamboo"): bamboo_doorway, ("doorway", "log"): log_doorway, ("doorway", "leaf"): leaf_doorway, ("doorway", "cloth"): cloth_doorway,
    ("window", "bamboo"): bamboo_window, ("window", "log"): log_window, ("window", "leaf"): leaf_window,
    ("stair", "bamboo"): bamboo_stair, ("stair", "log"): log_stair,
    ("roof", "bamboo"): bamboo_roof, ("roof", "board"): board_roof, ("roof", "cloth"): cloth_roof,
}


def main(only):
    for i, ((piece, style), build) in enumerate(STYLES.items()):     # 새 모양은 끝에만 더할 것. 난수가 순서로 정해진다
        name = f"build_{piece}_{style}"
        if only and not any(o in name for o in only):
            continue
        near = None
        for far in (False, True):
            m = Model(2000 + i)
            m.lite = far
            m.reed_rope = style != "cloth"
            build(m)
            if far:
                assert sorted(m.groups) == sorted(near.groups), name
            near = near or m
            m.write(name + "_far" * far)
            P = np.array([v[0] for g in m.groups.values() for t in g for v in t])
            print("PART %-24s %-3s %5d  %s %s" % (name + "_far" * far, "".join(sorted(m.groups)), m.count(), P.min(0).round(3), P.max(0).round(3)))


if __name__ == "__main__":
    main(sys.argv[1:])
