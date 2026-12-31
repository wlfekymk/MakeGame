#!/usr/bin/env python3
"""
boss_a~c - 엔드게임 보스 3종 (sculpt.py 음함수 조형판, 2026-12-31).

    python3 Tools/blender/units/boss_sculpt.py            # 3종 전부
    python3 Tools/blender/units/boss_sculpt.py boss_b     # 한 종만

산출물
  Resources/Models/boss_a~c.obj(+.mtl)      `o` 2개: body(구운 텍스처) -> fin(이빨·눈, 공용 아틀라스)
  Resources/Textures/boss_a~c.png / _n.png  색(c 는 A = 발광 마스크)과 접선 공간 노멀
  Resources/Textures/boss_detail.png        이빨·눈 아틀라스(2x2 칸, A = 발광)

  a 거대 상어 L 12m / b 대왕 곰치 L 7m / c 심해 괴수 W 9m. **크기와 몸통 중심(pivot)은 예전 모델과
  같다** - BossCreature.HitboxSizes(판정 상자)를 바꾸지 않기 위해서다.

움직임은 뼈대가 아니라 MGBossCreature.shader 의 정점 변형이 만든다. 그래서
  · 몸은 **곧게 편 자세**로 만든다(곰치의 S 자도 셰이더가 만든다).
  · 입은 턱 경첩을 중심으로 REST_OPEN 만큼 벌린 자세로 만든다. 셰이더는 위아래 턱 사이의
    이등분면 아래쪽을 돌리므로, 이빨 끝이 그 면을 넘으면 안 된다.
끝에 찍히는 BOSS_RIG 값(피벗 기준 m)이 BossVisual.cs 의 표와 같아야 한다.

트로피 3종은 boss.py 가 만든다.
"""

import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

import mgbuild as mg  # noqa: E402
import sculpt as sc  # noqa: E402
from sculpt import curve, fbm, poly_sdf, smax, smin, smooth_outline, sstep, value_noise  # noqa: E402

TEX = os.path.join(mg.PROJECT_ROOT, "Assets/_Project/Resources/Textures")


def rgb(*c):
    return np.array(c, dtype=float)


def mix(a, b, t):
    t = np.asarray(t)[:, None]
    return a * (1.0 - t) + b * t


def worley(p, freq, seed):
    """가장 가까운 점까지의 거리(0~1). 표범 무늬와 혹에 쓴다."""
    q = p * freq + 500.0
    i = np.floor(q).astype(np.int64)
    best = np.full(len(p), 9.0)
    for dx in (-1, 0, 1):
        for dy in (-1, 0, 1):
            for dz in (-1, 0, 1):
                c = i + np.array([dx, dy, dz])
                h = (c[:, 0] * 73856093) ^ (c[:, 1] * 19349663) ^ (c[:, 2] * 83492791) ^ (seed * 7919)
                h = (h ^ (h >> 13)) * 1274126177
                h ^= h >> 16
                o = np.stack([(h & 255), (h >> 8) & 255, (h >> 16) & 255], 1) / 255.0
                best = np.minimum(best, ((c + o - q) ** 2).sum(1))
    return np.sqrt(best)


# ── 몸통과 턱 ───────────────────────────────────────────────────────────────
class Jaw:
    """턱 경첩. 닫힌 머리 하나를 입 평면에서 갈라 아래쪽만 돌린다 - 위아래 턱이 정확히 맞물린다."""

    def __init__(self, y, z, open_deg, slope, half_w, reach):
        self.y, self.z, self.a = y, z, math.radians(open_deg)
        self.slope, self.half_w, self.reach = slope, half_w, reach

    def close(self, Y, Z):
        """벌린 자세의 좌표 -> 닫힌 자세의 (경첩 기준 dy, dz)."""
        dy, dz = Y - self.y, Z - self.z
        c, s = math.cos(self.a), math.sin(self.a)
        return dz * s + dy * c, dz * c - dy * s

    def opened(self, x, dy, dz):
        c, s = math.cos(self.a), math.sin(self.a)
        return np.array([x, self.y - dz * s + dy * c, self.z + dz * c + dy * s])

    def arc(self, a, k):
        """잇몸 호의 (x, dz). a=0 이 앞끝."""
        return self.half_w * k * math.sin(a), self.reach * k * math.cos(a)


def trunk(table):
    lo, hi = table[0][0], table[-1][0]

    def f(X, Y, Z):
        z1 = Z[0, 0, :] if Z.ndim == 3 and np.ptp(Z[:, :, 0]) == 0 else Z
        cy, rx, rt, rb = curve(z1, table)
        dy = Y - cy
        ry = np.where(dy > 0, rt, rb)
        q = np.sqrt((X / rx) ** 2 + (dy / ry) ** 2)
        d = (q - 1.0) * np.minimum(rx, ry) * 0.9
        return np.maximum(d, np.maximum(lo - Z, Z - hi)).astype(np.float32)
    return f


def head_and_jaw(fd, body, jaw, cav_up, cav_lo, k_lip):
    X, Y, Z = fd.grid()
    H = body(X, Y, Z)
    dy, dz = Y - jaw.y, Z - jaw.z
    up = smax(H, np.minimum(jaw.slope * dz - dy, dz), k_lip)
    s = fd.box((-9, -9, jaw.z - 1.2), (9, jaw.y + 0.6, 99))
    Xs, Ys, Zs = X[s], Y[s], Z[s]
    cy, cz = jaw.close(Ys, Zs)
    L = body(Xs, cy + jaw.y, cz + jaw.z)
    L = smax(L, cy - jaw.slope * cz, k_lip)
    front = (np.sqrt((Xs / jaw.half_w) ** 2 + (np.maximum(cz, 0) / jaw.reach) ** 2) - 1.0) * jaw.half_w
    L = smax(L, front, 0.12 * jaw.half_w)
    L = np.maximum(L, -cz - 0.25 * jaw.reach)

    def ell(x, y, z, c, r):
        return (np.sqrt((x / r[0]) ** 2 + ((y - c[0]) / r[1]) ** 2 + ((z - c[1]) / r[2]) ** 2) - 1.0) * min(r)
    up = smax(up, -ell(X, dy, dz, *cav_up), 0.06 * jaw.half_w)
    L = smax(L, -ell(Xs, cy, cz, *cav_lo), 0.06 * jaw.half_w)
    fd.d[:] = up
    fd.d[s] = smin(fd.d[s], L.astype(np.float32), 0.10 * jaw.half_w)


def fin(fd, origin, u, v, outline, t_max, edge, k, ragged=0.0, seed=1):
    """지느러미 한 장. outline 은 (u, v) 평면, 두께는 가장자리로 갈수록 얇아진다."""
    o = np.asarray(origin, float)
    u = np.asarray(u, float) / np.linalg.norm(u)
    v = np.asarray(v, float)
    v = v - u * (v @ u)
    v /= np.linalg.norm(v)
    w = np.cross(u, v)
    pts = smooth_outline(outline)
    world = o + pts[:, :1] * u + pts[:, 1:] * v
    s = fd.box(world.min(0) - 0.35, world.max(0) + 0.35)
    X, Y, Z = fd.grid(s)
    P = [X - o[0], Y - o[1], Z - o[2]]
    U, V, W = [sum(P[i] * a[i] for i in range(3)) for a in (u, v, w)]
    near = np.abs(W) < t_max + 0.3
    d2 = np.full(U.shape, 1.0, dtype=np.float32)
    d2[near] = poly_sdf(U[near], V[near], pts)
    if ragged:
        q = np.stack([U[near], V[near], np.zeros(near.sum())], 1)
        d2[near] += ragged * np.maximum(value_noise(q, 5.0, seed), 0.0) ** 2
    t = t_max * np.sqrt(np.clip(-d2 / edge, 0.0, 1.0)) + fd.step * 0.75
    f = np.maximum(d2, np.abs(W) - t).astype(np.float32)
    fd.d[s] = smin(fd.d[s], f, k)


# ── 이빨·눈 (fin 그룹) ─────────────────────────────────────────────────────
class Parts:
    def __init__(self):
        self.v, self.f, self.uv = [], [], []

    def tooth(self, base, up, fwd, h, w, t, curve_back=0.0):
        """납작한 이빨(삼각형 12개). up = 이빨 끝 방향, fwd = 입 바깥쪽."""
        up = np.asarray(up, float) / np.linalg.norm(up)
        fwd = np.asarray(fwd, float)
        fwd = fwd - up * (fwd @ up)
        fwd /= np.linalg.norm(fwd)
        side = np.cross(up, fwd)
        i = len(self.v)
        for lv, s in ((-0.25, 1.0), (0.45, 0.72)):
            c = np.asarray(base) + up * h * lv - fwd * curve_back * max(lv, 0.0) ** 2
            for d in (side * w, fwd * t, -side * w, -fwd * t):
                self.v.append(c + d * s)
        self.v.append(np.asarray(base) + up * h - fwd * curve_back)
        tris = []
        for k in range(4):
            j = (k + 1) % 4
            tris += [(i + k, i + 4 + j, i + j), (i + k, i + 4 + k, i + 4 + j), (i + 4 + k, i + 8, i + 4 + j)]
        V = lambda q: 0.04 if q < i + 4 else (0.24 if q < i + 8 else 0.46)
        U = lambda q: 0.25 + 0.2 * math.cos((q - i) * math.pi / 2) if q < i + 8 else 0.25
        self._add(tris, [[(U(q), V(q)) for q in t3] for t3 in tris])

    def eye(self, c, out, r, tile, bulge=1.0, seg=14, ring=8):
        """눈알. 바깥(out)에서 본 평면 투영으로 아틀라스 한 칸을 입힌다."""
        out = np.asarray(out, float) / np.linalg.norm(out)
        a = np.cross((0.0, 1.0, 0.0), out)
        a /= np.linalg.norm(a)
        b = np.cross(out, a)
        i = len(self.v)
        idx, uv = {}, {}
        for m in range(ring + 1):
            th = math.pi * 0.62 * m / ring
            for n in range(seg if m else 1):
                ph = math.tau * n / seg
                x, y = math.sin(th) * math.cos(ph), math.sin(th) * math.sin(ph)
                idx[m, n] = len(self.v)
                self.v.append(np.asarray(c) + r * (a * x + b * y + out * math.cos(th) * bulge))
                rad = 0.24 * th / (math.pi * 0.62)
                uv[idx[m, n]] = (tile[0] + 0.25 + rad * math.cos(ph), tile[1] + 0.25 + rad * math.sin(ph))
        tris = []
        for n in range(seg):
            tris.append((i, idx[1, n], idx[1, (n + 1) % seg]))
            for m in range(1, ring):
                p, q = idx[m, n], idx[m, (n + 1) % seg]
                r0, r1 = idx[m + 1, n], idx[m + 1, (n + 1) % seg]
                tris += [(p, r0, r1), (p, r1, q)]
        self._add(tris, [[uv[q] for q in t3] for t3 in tris])

    def _add(self, tris, uvs):
        self.f += tris
        self.uv += uvs

    def build(self):
        v = np.array(self.v)
        o = sc.to_object("fin", v, np.array(self.f))
        lay = o.data.uv_layers.new(name="UVMap")
        lay.data.foreach_set("uv", np.array(self.uv, dtype=np.float32).ravel())
        return o


def tooth_row(parts, jaw, lower, n, span, k, h, w, t, back, stagger=0.0, vary=0.18, rng=None):
    """턱 호를 따라 이빨 한 줄. 앞니가 크고 뒤로 갈수록 작다."""
    for i in range(n):
        a = -span + 2.0 * span * (i + 0.5 + stagger) / n
        x, dz = jaw.arc(a, k)
        s = (1.0 - 0.45 * (abs(a) / span) ** 1.6) * (1.0 + vary * (rng.random() - 0.5) * 2.0)
        out = np.array([math.sin(a), 0.0, math.cos(a)])
        dy = jaw.slope * dz
        if lower:
            base = jaw.opened(x, dy, dz)
            up = jaw.opened(0, 1, 0) - jaw.opened(0, 0, 0)
            o = jaw.opened(out[0], 0, out[2]) - jaw.opened(0, 0, 0)
        else:
            base = np.array([x, jaw.y + dy, jaw.z + dz])
            up, o = np.array([0.0, -1.0, 0.0]), out
        lean = (rng.random() - 0.5) * 0.25
        parts.tooth(base, up + np.cross(up, o) * lean, o, h * s, w * s, t * s, back * h * s)


def mouth_mask(v, jaw, cav_up, cav_lo, grow):
    """입 안쪽(파낸 자리)에 든 정점 0~1 과 목구멍 깊이."""
    dy, dz = v[:, 1] - jaw.y, v[:, 2] - jaw.z
    cy, cz = jaw.close(v[:, 1], v[:, 2])

    def q(x, y, z, c, r):
        return np.sqrt((x / r[0]) ** 2 + ((y - c[0]) / r[1]) ** 2 + ((z - c[1]) / r[2]) ** 2)
    a = q(v[:, 0], dy, dz, *cav_up)
    b = q(v[:, 0], cy, cz, *cav_lo)
    m = np.maximum(1.0 - sstep(1.0 + grow * 0.4, 1.0 + grow, a), 1.0 - sstep(1.0 + grow * 0.2, 1.0 + grow * 0.55, b))
    return m, 1.0 - sstep(0.0, jaw.reach * 0.8, dz)


# ══════════════════════════════════════════════════════════════════════════════
# a: 거대 상어
# ══════════════════════════════════════════════════════════════════════════════
SHARK = [  # z, 중심 y, 반폭, 위 반높이, 아래 반높이 (입을 다문 자세)
    (-5.60, 0.10, 0.08, 0.12, 0.10), (-5.10, 0.08, 0.24, 0.20, 0.17), (-4.60, 0.06, 0.33, 0.31, 0.26),
    (-3.70, 0.03, 0.50, 0.56, 0.48), (-2.40, 0.00, 0.78, 0.88, 0.78), (-0.90, 0.00, 1.04, 1.16, 1.06),
    (0.60, 0.00, 1.21, 1.32, 1.22), (1.80, 0.00, 1.25, 1.35, 1.25), (2.90, 0.03, 1.19, 1.24, 1.16),
    (3.70, 0.08, 1.06, 1.05, 1.06), (4.40, 0.15, 0.88, 0.80, 0.94), (5.00, 0.23, 0.64, 0.55, 0.74),
    (5.45, 0.29, 0.40, 0.34, 0.46), (5.70, 0.32, 0.17, 0.15, 0.20), (5.76, 0.32, 0.04, 0.04, 0.04)]
GILLS = (2.08, 2.32, 2.56, 2.80, 3.03)


def gill_s(y, z, zi):
    return z - (zi - 0.16 * (y + 0.1) - 0.10 * (y + 0.1) ** 2)


def build_a(rng, step):
    fd = sc.Field((-2.95, -2.3, -6.55), (2.95, 3.15, 5.95), step)
    body = trunk(SHARK)
    jaw = Jaw(-0.34, 3.50, 27.0, 0.06, 0.80, 1.62)
    cu, cl = ((0.02, 0.60), (0.56, 0.38, 0.88)), ((0.0, 0.58), (0.49, 0.16, 0.76))
    head_and_jaw(fd, body, jaw, cu, cl, 0.05)
    fd.blob((0, -0.36, 3.45), (0.42, 0.25, 0.62), 0.1, carve=True)

    # 잇몸 두둑 - 이빨이 여기 박힌다.
    arcs = np.linspace(-1.38, 1.38, 15)
    up = [(x, jaw.y + jaw.slope * dz + 0.03, jaw.z + dz) for x, dz in (jaw.arc(a, 0.86) for a in arcs)]
    lo = [jaw.opened(x, jaw.slope * dz - 0.03, dz) for x, dz in (jaw.arc(a, 0.84) for a in arcs)]
    fd.chain(up, [0.085] * 15, 0.06)
    fd.chain(lo, [0.080] * 15, 0.06)
    for sx in (-1, 1):
        fd.blob((sx * 0.70, 0.62, 4.42), (0.20, 0.13, 0.34), 0.16)          # 눈두덩
        fd.blob((sx * 0.80, 0.40, 4.52), (0.13, 0.13, 0.15), 0.05, carve=True)
        fd.blob((sx * 0.30, 0.02, 5.32), (0.045, 0.06, 0.10), 0.04, carve=True)  # 콧구멍
        fd.blob((sx * 0.86, -0.42, 3.50), (0.20, 0.34, 0.42), 0.20)         # 턱 근육

    # 지느러미
    Y, Z = (0, 1, 0), (0, 0, 1)
    fin(fd, (0, 0, 0), Z, Y, [(2.25, 0.95), (1.75, 1.72), (1.22, 2.45), (0.72, 2.92), (0.40, 3.00), (0.26, 2.78),
        (0.36, 2.30), (0.20, 1.85), (-0.15, 1.50), (-0.62, 1.32), (-0.55, 1.05), (0.8, 0.75)], 0.17, 0.75, 0.30, 0.10, 3)
    fin(fd, (0, 0, 0), Z, Y, [(-2.85, 0.65), (-3.15, 1.02), (-3.42, 1.12), (-3.46, 0.92), (-3.85, 0.72), (-3.6, 0.40)], 0.06, 0.25, 0.12)
    fin(fd, (0, 0, 0), Z, Y, [(-3.10, -0.50), (-3.40, -0.82), (-3.66, -0.90), (-3.68, -0.72), (-4.02, -0.55), (-3.8, -0.28)], 0.06, 0.25, 0.12)
    fin(fd, (0, 0, 0), Z, Y, [(-4.55, 0.20), (-5.05, 0.85), (-5.55, 1.72), (-6.00, 2.42), (-6.34, 2.68), (-6.34, 2.38),
        (-6.02, 1.62), (-5.78, 0.86), (-5.70, 0.18), (-5.80, -0.46), (-6.04, -1.10), (-6.12, -1.62), (-5.92, -1.62),
        (-5.46, -1.05), (-5.02, -0.48), (-4.55, -0.12)], 0.12, 0.45, 0.22, 0.07, 5)
    for sx in (-1, 1):
        fin(fd, (sx * 0.88, -0.62, 2.10), (sx * 0.84, -0.44, -0.30), Z,
            [(-0.35, 0.62), (0.45, 0.60), (1.15, 0.34), (1.80, -0.10), (2.18, -0.62), (2.20, -0.86), (1.98, -0.86),
             (1.45, -0.62), (0.85, -0.56), (0.35, -0.70), (-0.35, -0.60)], 0.13, 0.45, 0.26, 0.06, 7 + sx)
        fin(fd, (sx * 0.42, -0.70, -2.00), (sx * 0.62, -0.70, -0.35), Z,
            [(-0.2, 0.30), (0.30, 0.26), (0.66, -0.05), (0.80, -0.34), (0.62, -0.36), (0.30, -0.30), (-0.2, -0.34)], 0.06, 0.22, 0.14)

    # 아가미: 뒤가 들린 덮개 다섯 장. 옆구리에서만 판다.
    s = fd.box((-1.5, -1.0, 1.6), (1.5, 1.0, 3.5))
    X, Yg, Zg = fd.grid(s)
    side = sstep(0.55, 0.85, np.abs(X)) * sstep(-0.95, -0.70, Yg) * (1.0 - sstep(0.50, 0.78, Yg))
    disp = np.zeros_like(X)
    for zi in GILLS:
        q = gill_s(Yg, Zg, zi)
        disp += 0.085 * np.exp(-(q / 0.040) ** 2) - 0.045 * np.exp(-((q - 0.085) / 0.065) ** 2)
    fd.d[s] += (disp * side).astype(np.float32)

    # 흉터: 옆구리를 가로지르는 평행한 홈.
    scars = []
    for sx, z0, y0, dz, dy, n in ((1, 0.9, 0.75, -1.5, -0.75, 4), (-1, -0.4, 0.55, -1.3, 0.35, 3), (-1, 4.0, 0.85, -0.7, -0.45, 2)):
        for i in range(n):
            scars.append((sx, z0 - 0.17 * i + 0.05 * rng.random(), y0 - 0.06 * i, dz * (0.7 + 0.5 * rng.random()), dy))

    def scar_mask(x, y, z):
        m = np.zeros(x.shape, dtype=np.float32)
        for sx, z0, y0, dz, dy in scars:
            t = np.clip(((z - z0) * dz + (y - y0) * dy) / (dz * dz + dy * dy), 0, 1)
            d = np.hypot(z - z0 - dz * t, y - y0 - dy * t - 0.05 * np.sin(t * 5.0))
            m = np.maximum(m, np.exp(-(d / (0.030 * (0.35 + np.sin(np.pi * t)))) ** 2) * (x * sx > 0.15))
        return m
    s = fd.box((-1.5, -1.2, -2.5), (1.5, 1.4, 4.6))
    fd.d[s] += 0.035 * scar_mask(*fd.grid(s))

    parts = Parts()
    tooth_row(parts, jaw, False, 24, 1.30, 0.90, 0.30, 0.095, 0.034, 0.18, rng=rng)
    tooth_row(parts, jaw, False, 19, 1.18, 0.76, 0.20, 0.075, 0.028, 0.35, rng=rng)
    tooth_row(parts, jaw, True, 22, 1.30, 0.87, 0.27, 0.070, 0.036, 0.22, rng=rng)
    tooth_row(parts, jaw, True, 17, 1.18, 0.74, 0.17, 0.055, 0.028, 0.35, rng=rng)
    for sx in (-1, 1):
        parts.eye((sx * 0.735, 0.40, 4.52), (sx * 0.93, 0.10, 0.30), 0.135, (0.5, 0.0), 0.9)

    def paint(v, n):
        x, y, z = v.T
        N1, N2 = fbm(v, 0.9, 11, 5), fbm(v, 5.0, 12, 4)
        back, mid, belly = rgb(0.030, 0.044, 0.058), rgb(0.075, 0.098, 0.115), rgb(0.58, 0.60, 0.57)
        cy = curve(z, SHARK)[0]
        line = (y - cy) + 0.24 + 0.16 * N1 + 0.05 * N2 - 0.22 * sstep(3.3, 5.0, z) + 0.12 * sstep(-3.0, -5.0, z)
        c = mix(np.tile(mid, (len(v), 1)), back, sstep(0.10, 0.95, line + 0.15 * N2))
        c *= (1.0 + 0.30 * N1 + 0.22 * N2)[:, None]
        under = (1.0 - sstep(-0.05, 0.07, line)) * sstep(0.35, -0.10, n[:, 1] * 0.6 + 0.05 * N2)
        c = mix(c, belly * (0.86 + 0.20 * N2)[:, None], under)
        spot = 1.0 - sstep(0.16, 0.30, worley(v, 3.2, 5))
        c = mix(c, c * 0.62, spot * sstep(0.1, 0.4, value_noise(v, 1.3, 9)))
        tip = sstep(1.9, 2.7, np.abs(x)) + sstep(2.35, 2.95, y) + sstep(1.8, 2.6, y) * (z < -5.0)
        c = mix(c, rgb(0.020, 0.026, 0.032), np.clip(tip, 0, 1) * 0.75)
        g = np.zeros(len(v))
        for zi in GILLS:
            g = np.maximum(g, np.exp(-(gill_s(y, z, zi) / 0.035) ** 2))
        g *= sstep(0.55, 0.85, np.abs(x)) * sstep(-0.95, -0.7, y) * (1 - sstep(0.5, 0.78, y)) * (np.abs(x) < 1.5)
        c = mix(c, rgb(0.055, 0.012, 0.012), g * 0.9)
        c = mix(c, rgb(0.42, 0.33, 0.30), scar_mask(x, y, z) * 0.55 * (np.abs(x) < 1.4))
        m, deep = mouth_mask(v, jaw, cu, cl, 0.32)
        flesh = mix(np.tile(rgb(0.40, 0.115, 0.095), (len(v), 1)), rgb(0.030, 0.006, 0.006), deep) * (1 + 0.25 * N2)[:, None]
        c = mix(c, flesh, m * (z > jaw.z - 0.6))
        return np.clip(c, 0.004, 0.9), np.zeros(len(v))

    return fd, paint, parts, dict(pivot=(0.0, -0.05, 0.20), jaw=jaw, bump=[(9.0, 0.010), (60.0, 0.0016)], tris=10500)


# ══════════════════════════════════════════════════════════════════════════════
# b: 대왕 곰치
# ══════════════════════════════════════════════════════════════════════════════
MORAY = [
    (-3.50, 0.02, 0.012, 0.04, 0.04), (-3.10, 0.02, 0.050, 0.12, 0.12), (-2.20, 0.01, 0.115, 0.20, 0.19),
    (-1.00, 0.00, 0.200, 0.32, 0.30), (0.20, 0.00, 0.262, 0.44, 0.40), (1.10, 0.00, 0.292, 0.475, 0.43),
    (1.75, 0.01, 0.325, 0.53, 0.47), (2.25, 0.02, 0.338, 0.545, 0.46), (2.70, 0.02, 0.292, 0.43, 0.38),
    (3.05, 0.02, 0.215, 0.285, 0.29), (3.32, 0.02, 0.145, 0.185, 0.21), (3.47, 0.02, 0.07, 0.09, 0.10), (3.50, 0.02, 0.02, 0.03, 0.03)]


def build_b(rng, step):
    step *= 0.45
    fd = sc.Field((-0.52, -1.05, -3.62), (0.52, 1.05, 3.62), step)
    body = trunk(MORAY)
    jaw = Jaw(-0.06, 2.32, 31.0, 0.05, 0.27, 1.17)
    cu, cl = ((0.0, 0.38), (0.170, 0.12, 0.68)), ((0.0, 0.36), (0.150, 0.075, 0.62))
    head_and_jaw(fd, body, jaw, cu, cl, 0.022)
    fd.blob((0, -0.08, 2.30), (0.15, 0.13, 0.42), 0.04, carve=True)
    for sx in (-1, 1):
        fd.blob((sx * 0.175, 0.23, 2.93), (0.065, 0.05, 0.12), 0.06)
        fd.blob((sx * 0.215, 0.165, 2.95), (0.05, 0.05, 0.055), 0.02, carve=True)
        fd.blob((sx * 0.24, 0.05, 2.20), (0.10, 0.26, 0.30), 0.10)                      # 턱 근육
        fd.blob((sx * 0.335, -0.10, 1.52), (0.05, 0.075, 0.105), 0.03, carve=True)      # 아가미구멍
        fd.chain([(sx * 0.070, 0.10, 3.40), (sx * 0.080, 0.135, 3.45), (sx * 0.086, 0.165, 3.50)], [0.026, 0.021, 0.018], 0.03)

    # 등에서 꼬리를 돌아 배까지 한 장으로 이어지는 지느러미.
    top = [(z, float(curve(np.array([z]), MORAY)[2][0]) + h) for z, h in
           ((1.55, 0.02), (1.15, 0.13), (0.6, 0.20), (0.0, 0.22), (-0.7, 0.23), (-1.4, 0.24), (-2.1, 0.25), (-2.8, 0.25), (-3.25, 0.19))]
    bot = [(z, -float(curve(np.array([z]), MORAY)[3][0]) - h) for z, h in
           ((-3.25, 0.17), (-2.8, 0.20), (-2.1, 0.19), (-1.4, 0.17), (-0.7, 0.14), (-0.2, 0.08), (0.1, 0.0))]
    fin(fd, (0, 0, 0), (0, 0, 1), (0, 1, 0), top + [(-3.55, 0.03)] + bot + [(-0.4, -0.05), (0.8, 0.10)], 0.040, 0.22, 0.05, 0.05, 21)
    X, Y, Z = fd.grid()
    ry = np.where(Y > 0, curve(Z[0, 0, :], MORAY)[2], curve(Z[0, 0, :], MORAY)[3])
    web = sstep(0.0, 0.10, np.abs(Y) - ry) * (Z < 1.5)
    fd.d += (0.0055 * np.sin(Z * 62.0 + np.abs(Y) * 26.0) * web).astype(np.float32)      # 지느러미살
    neck = sstep(1.0, 1.7, Z) * (1 - sstep(2.3, 2.6, Z)) * (1 - web)
    fd.d += (0.0065 * np.sin(Z * 34.0 + 3.0 * np.sin(Y * 7.0) + X * 6.0) * neck).astype(np.float32)  # 목주름

    parts = Parts()
    tooth_row(parts, jaw, False, 22, 1.36, 0.80, 0.150, 0.0165, 0.0165, 0.30, vary=0.35, rng=rng)
    tooth_row(parts, jaw, True, 20, 1.36, 0.80, 0.135, 0.0155, 0.0155, 0.30, vary=0.35, rng=rng)
    for i in range(4):   # 입천장 가운데의 긴 송곳니
        parts.tooth((0.0, jaw.y + 0.10, jaw.z + 0.98 - 0.15 * i), (0, -1, 0), (0, 0, 1), 0.26 - 0.02 * i, 0.017, 0.019, 0.07)
    for sx in (-1, 1):
        parts.eye((sx * 0.192, 0.165, 2.95), (sx * 0.95, 0.10, 0.28), 0.052, (0.0, 0.5), 0.9)

    def paint(v, n):
        x, y, z = v.T
        N1, N2 = fbm(v, 1.6, 31, 4), fbm(v, 11.0, 32, 4)
        w = v + 0.05 * np.stack([value_noise(v, 5, 41), value_noise(v, 5, 42), value_noise(v, 5, 43)], 1)
        base = mix(np.tile(rgb(0.150, 0.105, 0.038), (len(v), 1)), rgb(0.085, 0.080, 0.030), sstep(-0.4, 0.4, N1))
        big, small = worley(w, 4.2, 6), worley(w, 11.0, 8)
        c = mix(base * 1.5, base * 0.23, 1 - sstep(0.44, 0.56, big))            # 표범 무늬
        c = mix(c, base * 0.35, (1 - sstep(0.30, 0.42, small)) * sstep(0.45, 0.62, big) * 0.7)
        c = mix(c, rgb(0.34, 0.27, 0.13), sstep(0.05, -0.42, y) * (np.abs(x) > 0.03) * 0.45 * sstep(-1.8, 0.8, z))
        r_y = np.where(y > 0, curve(z, MORAY)[2], curve(z, MORAY)[3])
        web_v = sstep(0.0, 0.10, np.abs(y) - r_y) * (z < 1.5)
        c = mix(c, c * 0.65, web_v)
        c = mix(c, rgb(0.42, 0.40, 0.18), web_v * sstep(0.17, 0.30, np.abs(y) - r_y) * 0.7)
        c *= (1.0 + 0.35 * N2)[:, None]
        for sx in (-1, 1):
            d = np.sqrt(((x - sx * 0.33) / 0.09) ** 2 + ((y + 0.10) / 0.10) ** 2 + ((z - 1.52) / 0.13) ** 2)
            c = mix(c, rgb(0.012, 0.008, 0.005), 1 - sstep(0.75, 1.3, d))
        m, deep = mouth_mask(v, jaw, cu, cl, 0.22)
        flesh = mix(np.tile(rgb(0.46, 0.25, 0.17), (len(v), 1)), rgb(0.035, 0.008, 0.008), deep) * (1 + 0.3 * N2)[:, None]
        c = mix(c, flesh, m * (z > jaw.z - 0.4))
        return np.clip(c, 0.004, 0.9), np.zeros(len(v))

    return fd, paint, parts, dict(pivot=(0.0, 0.0, 0.0), jaw=jaw, bump=[(26.0, 0.004), (110.0, 0.0009)], tris=8500)


# ══════════════════════════════════════════════════════════════════════════════
# c: 심해 괴수
# ══════════════════════════════════════════════════════════════════════════════
CROWN = np.array([0.0, 1.72, 0.95])     # 팔이 갈라지는 중심


def arm_y(r):
    """팔 중심선의 높이(팔마다 같은 부분). 물갈퀴도 이 곡선에 걸린다."""
    t = np.clip(r / 4.5, 0.0, 1.2)
    return 1.86 - 1.50 * np.sin(np.clip(t * 1.25, 0, 1.0) * math.pi * 0.5) ** 1.5


def build_c(rng, step):
    fd = sc.Field((-4.85, -0.35, -3.75), (4.85, 3.85, 5.85), step)
    fd.blob((0, 2.36, -0.75), (1.06, 1.10, 1.55), 0.2)          # 외투막
    fd.blob((0, 2.44, -1.85), (0.70, 0.72, 0.95), 0.5)
    fd.blob((0, 2.10, 1.00), (0.92, 0.80, 0.88), 0.45)          # 머리
    fd.blob((0, 1.55, 1.05), (0.95, 0.45, 0.95), 0.35)          # 팔 뿌리
    for sx in (-1, 1):
        fd.blob((sx * 0.72, 2.42, 1.20), (0.40, 0.38, 0.42), 0.22)      # 눈두덩
        fd.blob((sx * 0.62, 2.80, 1.28), (0.34, 0.13, 0.42), 0.16)      # 처진 눈썹뼈
        fd.blob((sx * 1.02, 2.40, 1.36), (0.27, 0.25, 0.27), 0.05, carve=True)
        fin(fd, (sx * 0.50, 2.55, -1.90), (sx * 0.90, 0.30, -0.35), (0, 0, 1),
            [(-0.2, 0.75), (0.45, 0.62), (1.00, 0.18), (1.32, -0.42), (1.10, -0.62), (0.70, -0.60), (0.30, -0.78), (-0.2, -0.7)],
            0.075, 0.4, 0.22, 0.16, 50 + sx)
        fd.chain([(sx * 0.45, 1.78, 0.55), (sx * 0.72, 1.62, 0.25), (sx * 0.86, 1.52, -0.05)], [0.20, 0.17, 0.13], 0.12)  # 물 뿜는 관

    # 팔 8개. 안쪽 2m 는 높이가 같고(물갈퀴), 바깥은 저마다 다르게 말린다.
    NA, NK = 8, 30
    arms = []
    for i in range(NA):
        a = math.tau * (i + 0.5) / NA
        # 좌우 대칭이라 몸통 중심의 x 가 0 이다(Unity 는 OBJ 의 X 를 뒤집어 읽으므로 치우치면 안 된다).
        # 살아 있는 듯한 어긋남은 셰이더의 팔마다 다른 위상이 만든다.
        side = 1 if math.cos(a) > 0 else -1
        j = i if side > 0 else (3 - i) % NA
        reach = 4.72 + 0.35 * math.sin(j * 1.7)
        bend, lift = side * 0.42 * math.sin(j * 2.4 + 0.6), 0.75 + 0.45 * math.cos(j * 2.3)
        path, rad = [], []
        for k in range(NK):
            t = k / (NK - 1.0)
            r = reach * math.sin(min(t * 1.18, 1.0) * math.pi * 0.5) ** 1.05 if t < 0.85 else reach * (1.0 - 1.35 * (t - 0.85) ** 1.5)
            aa = a + bend * t ** 2
            y = float(arm_y(r)) + lift * max(t - 0.45, 0) ** 1.6 * 2.1
            path.append((math.cos(aa) * r, y, CROWN[2] + math.sin(aa) * r * 0.96))
            rad.append(0.43 * (1 - t) ** 0.85 + 0.035)
        arms.append((np.array(path), np.array(rad)))
        fd.chain(path, rad, 0.10)

    # 물갈퀴: 팔 사이에 걸린 얇은 막. 가장자리는 팔 사이에서 안으로 파인다.
    s = fd.box((-2.9, 0.1, -2.0), (2.9, 2.1, 3.9))
    X, Y, Z = fd.grid(s)
    dx, dz = X, (Z - CROWN[2]) / 0.96
    r = np.sqrt(dx * dx + dz * dz)
    gap = 0.5 - 0.5 * np.cos(NA * np.arctan2(dz, dx) )            # 팔에서 0, 사이에서 1
    gap = 1.0 - gap
    yw = arm_y(r) + 0.16 * gap * sstep(0.5, 1.6, r) + 0.02 * np.sin(r * 14.0)
    sheet = smax(np.abs(Y - yw) * 0.75 - 0.042, r - (2.75 - 0.95 * gap), 0.05)
    fd.d[s] = smin(fd.d[s], sheet.astype(np.float32), 0.14)

    # 빨판: 팔 아랫면 두 줄. 가운데를 파 고리로 만든다.
    suckers = []
    for path, rad in arms:
        seg = np.r_[0, np.cumsum(np.linalg.norm(np.diff(path, axis=0), axis=1))]
        q = 0.75
        while q < seg[-1] * 0.97:
            c = np.array([np.interp(q, seg, path[:, k]) for k in range(3)])
            c2 = np.array([np.interp(q + 0.05, seg, path[:, k]) for k in range(3)])
            R = float(np.interp(q, seg, rad))
            tan = (c2 - c) / np.linalg.norm(c2 - c)
            side = np.cross(tan, (0, 1, 0))
            side /= np.linalg.norm(side)
            down = np.cross(side, tan)
            down *= -np.sign(down[1]) if abs(down[1]) > 1e-6 else 1.0
            rs = R * 0.36
            for sg in (-1, 1):
                d = down * 0.86 + side * sg * 0.50
                p = c + d * R * 0.98
                suckers.append((p, rs))
                fd.blob(p, (rs, rs, rs), rs * 0.35)
                if rs > 0.05:
                    fd.blob(p + d * rs * 0.95, (rs * 0.62,) * 3, rs * 0.2, carve=True)
            q += max(R * 0.80, 0.07)
    sp = np.array([p for p, _ in suckers])
    sr = np.array([x for _, x in suckers])

    # 살갗의 혹.
    s = fd.box((-2.2, 1.2, -3.6), (2.2, 3.8, 2.3))
    G = fd.grid(s)
    near = np.abs(fd.d[s]) < 0.12
    P = np.stack([g[near] for g in G], 1)
    wart = 1 - sstep(0.10, 0.55, worley(P, 3.4, 61))
    fd.d[s][near] -= (0.055 * wart * sstep(1.75, 2.2, P[:, 1])).astype(np.float32)

    parts = Parts()
    for sx in (-1, 1):
        parts.eye((sx * 0.93, 2.40, 1.33), (sx * 0.90, 0.02, 0.44), 0.300, (0.5, 0.5), 0.85, 20, 10)

    lights = []         # 발광점: 팔 윗면과 외투막 옆줄
    for path, rad in arms:
        for k in range(5, NK - 1):
            lights.append((path[k] + (0, rad[k], 0), 0.034 + 0.05 * rad[k]))
    for sx in (-1, 1):
        for k in range(9):
            t = k / 8.0
            z = 0.35 - 2.7 * t
            lights.append((np.array([sx * (1.02 * math.sin(math.pi * (0.40 + 0.42 * t))), 2.62 + 0.10 * math.sin(t * 9), z]), 0.060))
    lp = np.array([p for p, _ in lights])
    lr = np.array([x for _, x in lights])

    def paint(v, n):
        from scipy.spatial import cKDTree
        x, y, z = v.T
        N1, N2 = fbm(v, 1.1, 71, 5), fbm(v, 6.0, 72, 4)
        dark, red = rgb(0.030, 0.012, 0.028), rgb(0.210, 0.034, 0.040)
        c = mix(np.tile(dark, (len(v), 1)), red, sstep(-0.35, 0.45, N1 + 0.35 * N2))
        c = mix(c, rgb(0.33, 0.10, 0.075), (1 - sstep(0.08, 0.35, worley(v, 3.4, 61))) * sstep(1.75, 2.2, y) * 0.55)
        c = mix(c, rgb(0.36, 0.17, 0.155), sstep(0.15, -0.65, n[:, 1]) * 0.60 * (y < 2.0))
        r = np.hypot(x, z - CROWN[2])
        c = mix(c, dark * 0.6, sstep(3.4, 4.8, r) * 0.5)
        c *= (1.0 + 0.35 * N2)[:, None]
        d, i = cKDTree(sp).query(v)
        q = d / sr[i]
        rim = sstep(1.35, 1.0, q) * (n[:, 1] < 0.6)
        c = mix(c, rgb(0.52, 0.31, 0.26), rim * 0.85)
        c = mix(c, rgb(0.10, 0.025, 0.03), rim * sstep(0.85, 0.55, q))
        d = np.min(np.stack([dd / lr[ii] for dd, ii in [cKDTree(lp).query(v)]]), 0)
        glow = sstep(1.25, 0.55, d)
        c = mix(c, rgb(0.20, 0.62, 0.66), glow * 0.8)
        return np.clip(c, 0.004, 0.9), glow

    return fd, paint, parts, dict(pivot=(0.0, 2.26, -0.35), jaw=None, bump=[(8.0, 0.014), (42.0, 0.0030)], tris=15500)


# ══════════════════════════════════════════════════════════════════════════════
def detail_atlas(path, px=512):
    """이빨 / 상어 눈 / 곰치 눈 / 괴수 눈. UV 원점은 왼쪽 아래다."""
    from PIL import Image
    h = px // 2
    yy, xx = np.mgrid[0:h, 0:h]
    u, v = (xx + 0.5) / h, (yy + 0.5) / h
    p = np.stack([u.ravel(), v.ravel(), np.zeros(h * h)], 1)
    n = fbm(p, 14.0, 91, 4).reshape(h, h)
    out = np.zeros((px, px, 4))

    def put(tx, ty, col, a):
        out[ty * h:(ty + 1) * h, tx * h:(tx + 1) * h] = np.dstack([col, a])

    t = v[..., None]
    ivory = rgb(0.86, 0.82, 0.70) * np.clip(0.55 + 0.55 * t, 0, 1.05)
    root = rgb(0.42, 0.20, 0.13)
    k = sstep(0.10, 0.40, v + 0.10 * n)[..., None]
    streak = 1.0 - 0.10 * (value_noise(p * [1, 0.15, 1], 40.0, 92).reshape(h, h) > 0.2)[..., None]
    put(0, 0, np.clip((root * (1 - k) + ivory * k) * streak, 0, 1), np.zeros((h, h)))

    r = np.hypot(u - 0.5, v - 0.5) * 2.08
    ang = np.arctan2(v - 0.5, u - 0.5)
    ray = value_noise(np.stack([np.cos(ang).ravel() * 9, np.sin(ang).ravel() * 9, r.ravel() * 1.5], 1), 1.0, 93).reshape(h, h)

    def ball(iris_in, iris_out, r_iris, pupil, white):
        q = sstep(0.0, r_iris, r)[..., None]
        c = (iris_in * (1 - q) + iris_out * q) * (1.0 + 0.40 * ray)[..., None]
        c = c * sstep(0.0, 0.08, pupil)[..., None] + 0.008
        w = sstep(r_iris - 0.02, r_iris + 0.05, r)[..., None]
        return np.clip(c * (1 - w * 0.999) + white * w, 0, 1)
    put(1, 0, ball(rgb(0.10, 0.11, 0.13), rgb(0.02, 0.02, 0.03), 0.62, r - 0.30, rgb(0.07, 0.08, 0.09)), np.zeros((h, h)))
    put(0, 1, ball(rgb(0.95, 0.72, 0.20), rgb(0.62, 0.34, 0.06), 0.58, r - 0.20, rgb(0.20, 0.13, 0.05)), np.zeros((h, h)))
    slit = np.maximum(np.abs(v - 0.5) * 2.08 - 0.10 - 0.05 * np.cos(ang * 2), r - 0.46)
    iris = (1 - sstep(0.60, 0.72, r)) * sstep(0.0, 0.10, slit)
    put(1, 1, ball(rgb(1.0, 0.80, 0.30), rgb(0.75, 0.22, 0.05), 0.66, slit, rgb(0.10, 0.03, 0.04)), iris * 0.55)
    Image.fromarray((out[::-1] * 255 + 0.5).astype(np.uint8)).save(path, optimize=True)


SPECS = {"boss_a": (build_a, 81001, "z", 12.0), "boss_b": (build_b, 81002, "z", 7.0), "boss_c": (build_c, 81003, "x", 9.0)}


def produce(name, step, tex):
    builder, seed, axis, target = SPECS[name]
    mg.reset_scene()
    fd, paint, parts, info = builder(np.random.default_rng(seed), step)
    v, f = sc.keep_largest(*fd.mesh())
    del fd
    v = v.astype(np.float64)
    high = sc.to_object("high", v, f)
    nrm = sc.vertex_normals(high)
    col, glow = paint(v, nrm)
    at = high.data.color_attributes.new("Col", "FLOAT_COLOR", "POINT")
    at.data.foreach_set("color", np.concatenate([col, glow[:, None]], 1).astype(np.float32).ravel())

    body = sc.to_object("body", v, f)
    mg.decimate_to_budget(body, info["tris"])
    body.data.polygons.foreach_set("use_smooth", np.ones(len(body.data.polygons), dtype=bool))
    sc.unwrap(body)
    sc.bake(high, body, tex, os.path.join(TEX, name), info["bump"], 0.08 if name != "boss_b" else 0.035, alpha=name == "boss_c")
    import bpy
    bpy.data.objects.remove(high)
    body.data.materials.clear()
    for at in list(body.data.color_attributes):
        body.data.color_attributes.remove(at)

    fin_o = parts.build()
    objs = [body, fin_o]                         # 순서 계약: body 먼저
    lo, hi = mg.union_bbox(objs)
    s = target / (hi - lo)["xyz".index(axis)]
    from mathutils import Matrix
    for o in objs:
        o.data.transform(Matrix.Scale(s, 4))
    before = objs[0].data.vertices[0].co.copy()
    stats = mg.enforce_contract_group(objs, tri_budget=mg.TRI_BUDGET["hero"], tri_floor=2000, name=name, align="bbox")
    off = np.array(objs[0].data.vertices[0].co - before)
    out = os.path.join(mg.MODELS_DIR, name + ".obj")
    mg.export_obj(objs, out)
    mg.verify_obj_file(out, stats)
    mg.inject_usemtl(out)

    pv = np.array(info["pivot"]) * s + off
    line = f"BOSS_RIG {name} tris={stats['tris']} size=({', '.join('%.3f' % q for q in stats['size'])}) scale={s:.4f} pivot=({', '.join('%.4f' % q for q in pv)})"
    if info["jaw"]:
        j = info["jaw"]
        line += f" jawY={(j.y - info['pivot'][1]) * s:.3f} jawZ={(j.z - info['pivot'][2]) * s:.3f} open={math.degrees(j.a):.0f}"
    print(line, flush=True)


def main():
    step = float(os.environ.get("MG_STEP", "0.026"))    # 격자 간격(m). 시험할 때만 키운다
    tex = int(os.environ.get("MG_TEX", "2048"))
    only = sys.argv[1:] or list(SPECS)
    detail_atlas(os.path.join(TEX, "boss_detail.png"))
    for name in only:
        produce(name, step, tex)


if __name__ == "__main__":
    main()
