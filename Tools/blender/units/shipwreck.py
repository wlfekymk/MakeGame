#!/usr/bin/env python3
"""
deepwreck_* - 깊은 바다에 가라앉은 화물선. 안으로 헤엄쳐 들어갈 수 있다.

    python3 Tools/blender/units/shipwreck.py

deepwreck_hull.obj = 선체, 갑판, 격벽, 선실, 큰 기계. 이 메시를 그대로 충돌에도 쓰므로 모든 벽은 두께와 양면을 가진다.
deepwreck_rig.obj  = 난간, 관, 사슬, 돛대, 해초처럼 부딪히지 않는 것.
deepwreck_water.obj = 공기가 고인 두 방의 수면(재질 하나). 배가 기운 각(ROLL, PITCH)에서 수평이 되게 굽는다.
deepwreck_buoy.obj = 배가 가라앉은 자리를 물 위에서 알리는 구명튜브(o = 주황, w = 흰 띠).
재질 순서: h = wreck_hull(녹), p = wreck_paint(벗겨진 칠), g = 해초. DeepWreckSpawner.cs의 순서와 같아야 한다.

좌표는 Unity 로컬(+Z 뱃머리, 용골 y=0)이고 OBJ로 쓸 때만 x를 뒤집는다.
사람 캡슐은 반지름 0.5, 높이 2.0이고 배가 9도쯤 기울므로 문은 1.8 x 2.4, 바닥 구멍은 2.0 x 2.2 이상으로 둔다.
"""
import math
import os

import numpy as np

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", ".."))
OUT = os.path.join(ROOT, "Assets/_Project/Resources/Models")
TILE = 2.5
HALF, TOP, DECK, FLOOR = 3.9, 5.35, 4.6, 1.0
SKIN = 0.12
ROLL, PITCH = 5.0, -1.5         # DeepWreckSpawner.cs의 Roll, Pitch와 같아야 한다(오른쪽과 뱃머리가 들린다)
X, Y, Z = np.eye(3)
rng = np.random.default_rng(28)


class Mesh:
    def __init__(self):
        self.g = {}

    def tri(self, mat, P, N, T):
        P = [np.asarray(p, float) for p in P]
        c = np.cross(P[1] - P[0], P[2] - P[0])
        if np.linalg.norm(c) < 1e-8:
            return
        o = (0, 1, 2) if c @ np.sum(N, 0) > 0 else (0, 2, 1)
        self.g.setdefault(mat, []).append([(P[i], np.asarray(N[i], float), T[i]) for i in o])

    def quad(self, mat, P, n, T=None):
        n = np.asarray(n, float)
        N = [n] * 4 if n.ndim == 1 else n
        if T is None:
            T = [uvw(p, N[0]) for p in P]
        self.tri(mat, (P[0], P[1], P[2]), (N[0], N[1], N[2]), (T[0], T[1], T[2]))
        self.tri(mat, (P[0], P[2], P[3]), (N[0], N[2], N[3]), (T[0], T[2], T[3]))

    def count(self):
        return sum(len(v) for v in self.g.values())

    def save(self, name):
        V, VT, VN, F = {}, {}, {}, []
        for mat in sorted(self.g):
            F.append(f"usemtl {mat}")
            for t in self.g[mat]:
                k = []
                for p, n, u in (t[0], t[2], t[1]):          # x를 뒤집으므로 감는 방향도 뒤집는다
                    n = n / np.linalg.norm(n)
                    a = V.setdefault("%.4f %.4f %.4f" % (-p[0], p[1], p[2]), len(V) + 1)
                    b = VT.setdefault("%.4f %.4f" % u, len(VT) + 1)
                    c = VN.setdefault("%.3f %.3f %.3f" % (-n[0], n[1], n[2]), len(VN) + 1)
                    k.append(f"{a}/{b}/{c}")
                F.append("f " + " ".join(k))
        with open(os.path.join(OUT, name + ".obj"), "w") as f:
            f.write(f"# Tools/blender/units/shipwreck.py\no {name}\n")
            f.write("".join(f"v {k}\n" for k in V) + "".join(f"vt {k}\n" for k in VT) + "".join(f"vn {k}\n" for k in VN))
            f.write("\n".join(F) + "\n")
        print(name, "삼각형", self.count(), "재질", "".join(sorted(self.g)))


def uvw(p, n):
    """면의 방향에 맞춰 세 축 중 하나로 펴는 UV(2.5m마다 되풀이). 세로 녹물이 아래로 흐르게 v는 되도록 y다."""
    a = int(np.argmax(np.abs(n)))
    u, v = ((p[2], p[1]), (p[0], p[2]), (p[0], p[1]))[a]
    return (u / TILE, v / TILE)


# ── 선체 곡면 ─────────────────────────────────────────────────────────────────
def half(z, y):
    """높이 y에서 선체 바깥면의 반폭."""
    w = 1.0
    if z > 3:
        w = max(0.0, 1 - ((z - 3) / 10.0) ** 2.4)
        w *= 1 + 0.10 * (y / TOP - 0.6) * (z - 3) / 10
    if z < -8:
        w = 1 - 0.50 * ((-8 - z) / 5.0) ** 2
    k = min(1.0, y / 1.7)
    bilge = math.sqrt(max(0.0, 1 - (1 - k) ** 2))
    fine = min(1.0, abs(z) / 13)                            # 양 끝은 아래가 더 날씬하다
    return HALF * w * (0.10 + 0.90 * bilge) * (1 - 0.35 * fine ** 3 * (1 - y / TOP))


def rake(z, y):
    """뱃머리는 위로 갈수록 앞으로 나온다."""
    return z + (0.30 * y * max(0.0, (z - 8) / 5.0) ** 2 if z > 8 else 0)


def hull_point(side, z, y, inset=0.0):
    return np.array((side * max(0.0, half(z, y) - inset), y, rake(z, y) - (inset if z > 12.4 else 0)))


HOLES = [  # 옆(+1 = 오른쪽), z, y, 반지름 z, 반지름 y
    (1, 6.7, 2.02, 2.05, 1.12),                             # 들어가는 구멍
    (-1, 1.0, 3.7, 0.55, 0.40), (1, -6.0, 2.5, 0.62, 0.42), (-1, 8.6, 3.9, 0.42, 0.34), (-1, -8.7, 2.9, 0.40, 0.5),
]


def jag(a, k):
    return 1 + 0.10 * math.sin(3 * a + k) + 0.08 * math.sin(7 * a + 2.1 * k) + 0.05 * math.sin(13 * a + k * 3)


def in_hole(side, z, y):
    for k, (s, cz, cy, rz, ry) in enumerate(HOLES):
        if s != side:
            continue
        a = math.atan2((y - cy) / ry, (z - cz) / rz)
        if math.hypot((y - cy) / ry, (z - cz) / rz) < jag(a, k):
            return k
    return -1


def shell(m):
    zs = np.unique(np.r_[np.linspace(-13, 4, 35), np.linspace(4, 9.2, 21), np.linspace(9.2, 13, 13)])
    ys = np.unique(np.r_[0, 0.12, 0.4, np.linspace(0.8, 3.9, 14), DECK, TOP])
    dent = {(s, i, j): 0.035 * math.sin(i * 1.3 + s) * math.sin(j * 1.1 + 2 * s) for s in (-1, 1) for i in range(len(zs)) for j in range(len(ys))}
    for s in (-1, 1):
        keep = {}
        for i in range(len(zs) - 1):
            for j in range(len(ys) - 1):
                cz, cy = (zs[i] + zs[i + 1]) / 2, (ys[j] + ys[j + 1]) / 2
                keep[i, j] = in_hole(s, cz, cy) < 0
        G = {}
        for i, z in enumerate(zs):
            for j, y in enumerate(ys):
                zz, yy = z, y
                around = [keep.get((i - a, j - b)) for a in (0, 1) for b in (0, 1)]
                if False in around and True in around:      # 구멍 둘레의 점은 찢어진 곡선 위로 옮긴다
                    k = min(range(len(HOLES)), key=lambda q: 9e9 if HOLES[q][0] != s else math.hypot((z - HOLES[q][1]) / HOLES[q][3], (y - HOLES[q][2]) / HOLES[q][4]))
                    _, hz, hy, rz, ry = HOLES[k]
                    a = math.atan2((y - hy) / ry, (z - hz) / rz)
                    zz, yy = hz + math.cos(a) * rz * jag(a, k), hy + math.sin(a) * ry * jag(a, k)
                G[i, j] = (zz, yy)

        def pt(i, j, inset):
            z, y = G[i, j]
            return hull_point(s, z, y, inset - dent[s, i, j])

        def nrm(i, j):
            z, y = G[i, j]
            e = 0.15
            dz = hull_point(s, min(13, z + e), y) - hull_point(s, max(-13, z - e), y)
            dy = hull_point(s, z, min(TOP, y + e)) - hull_point(s, z, max(0.0, y - e))
            n = np.cross(dy, dz)
            n /= np.linalg.norm(n) + 1e-9
            return n if n[0] * s > 0 or abs(n[0]) < 1e-3 and n[1] < 0 else -n

        def uv(i, j):
            z, y = G[i, j]
            return (z / TILE, y / TILE)
        for (i, j), k in keep.items():
            c = [(i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1)]
            if not k:
                continue
            N = np.array([nrm(*q) for q in c])
            T = [uv(*q) for q in c]
            m.quad("h", [pt(*q, 0) for q in c], N, T)
            m.quad("p" if ys[j] >= FLOOR - 0.3 else "h", [pt(*q, SKIN) for q in c], -N, T)
            for a, b, di, dj in ((0, 1, 0, -1), (1, 2, 1, 0), (2, 3, 0, 1), (3, 0, -1, 0)):
                other = keep.get((i + di, j + dj))
                if other is False or (other is None and dj == 1):       # 찢어진 두께와 뱃전 윗면
                    e = pt(*c[a], 0), pt(*c[b], 0), pt(*c[b], SKIN), pt(*c[a], SKIN)
                    n = Y if dj == 1 and other is None else np.array((0, dj, di), float)
                    m.quad("h", e, n)
    # 배꼬리를 막는 판
    for j in range(len(ys) - 1):
        for z, n in ((-13, -Z), (-13 + SKIN, Z)):
            a, b = half(-13, ys[j]) + 0.03, half(-13, ys[j + 1]) + 0.03
            m.quad("h", [(-a, ys[j], z), (a, ys[j], z), (b, ys[j + 1], z), (-b, ys[j + 1], z)], n)


# ── 구멍 뚫린 판 ──────────────────────────────────────────────────────────────
def slab(m, at, U, V, rows, lim, holes, t, front, back, rim="h"):
    """at + U*u + V*v 평면의 판. rows = v 눈금, lim(v) = u의 양끝, holes = (u0, u1, v0, v1). 앞면 법선은 U x V다."""
    at, n = np.asarray(at, float), np.cross(U, V)
    rows = np.unique(np.r_[rows, [h[2] for h in holes], [h[3] for h in holes]])
    rows = rows[(rows >= rows[0]) & (rows <= rows[-1])]

    def P(u, v, d):
        return at + U * u + V * v + n * d
    for v0, v1 in zip(rows, rows[1:]):
        mid = (v0 + v1) / 2
        cut = sorted((h[0], h[1]) for h in holes if h[2] < mid < h[3])
        a0, b0 = lim(v0)
        a1, b1 = lim(v1)
        left = [(a0, a1)] + [(c[1], c[1]) for c in cut]
        right = [(c[0], c[0]) for c in cut] + [(b0, b1)]
        for (l0, l1), (r0, r1) in zip(left, right):
            if r0 - l0 < 0.01 and r1 - l1 < 0.01:
                continue
            k = max(1, int(math.ceil((r0 - l0) / 1.6)))
            for q in range(k):
                f, g = q / k, (q + 1) / k
                c = [(l0 + (r0 - l0) * f, v0), (l0 + (r0 - l0) * g, v0), (l1 + (r1 - l1) * g, v1), (l1 + (r1 - l1) * f, v1)]
                m.quad(front, [P(*e, t / 2) for e in c], n)
                m.quad(back, [P(*e, -t / 2) for e in c], -n)
    for u0, u1, v0, v1 in holes:
        for p, q, d in (((u0, v0), (u0, v1), U), ((u1, v0), (u1, v1), -U), ((u0, v0), (u1, v0), V), ((u0, v1), (u1, v1), -V)):
            m.quad(rim, [P(*p, -t / 2), P(*q, -t / 2), P(*q, t / 2), P(*p, t / 2)], d)
    for v, d in ((rows[0], -V), (rows[-1], V)):
        a, b = lim(v)
        m.quad(rim, [P(a, v, -t / 2), P(b, v, -t / 2), P(b, v, t / 2), P(a, v, t / 2)], d)
    for e, d in ((0, -U), (1, U)):
        for v0, v1 in zip(rows, rows[1:]):
            m.quad(rim, [P(lim(v0)[e], v0, -t / 2), P(lim(v1)[e], v1, -t / 2), P(lim(v1)[e], v1, t / 2), P(lim(v0)[e], v0, t / 2)], d)


def frame(m, at, U, V, hole, t=0.24, w=0.10, sill=True, mat="h"):
    """문과 창 둘레의 두꺼운 테."""
    u0, u1, v0, v1 = hole
    at = np.asarray(at, float)
    n = np.cross(U, V)
    bars = [((u0 - w / 2, (v0 + v1) / 2), (w, v1 - v0 + 2 * w)), ((u1 + w / 2, (v0 + v1) / 2), (w, v1 - v0 + 2 * w)), (((u0 + u1) / 2, v1 + w / 2), (u1 - u0, w))]
    if sill:
        bars.append((((u0 + u1) / 2, v0 - w / 2), (u1 - u0, w)))
    for (u, v), (su, sv) in bars:
        box(m, mat, at + U * u + V * v, (su, sv, t), (U, V, n))


def box(m, mat, c, size, axes=(X, Y, Z), skip=()):
    c, A = np.asarray(c, float), [np.asarray(a, float) for a in axes]
    h = np.asarray(size, float) / 2
    for k in range(3):
        a, b = A[(k + 1) % 3] * h[(k + 1) % 3], A[(k + 2) % 3] * h[(k + 2) % 3]
        for s in (-1, 1):
            if (k, s) in skip:
                continue
            o = c + A[k] * h[k] * s
            m.quad(mat, [o - a - b, o + a - b, o + a + b, o - a + b], A[k] * s)


def turn(yaw=0.0, pitch=0.0, roll=0.0):
    y, p, r = (math.radians(v) for v in (yaw, pitch, roll))
    Ry = np.array([[math.cos(y), 0, math.sin(y)], [0, 1, 0], [-math.sin(y), 0, math.cos(y)]])
    Rx = np.array([[1, 0, 0], [0, math.cos(p), -math.sin(p)], [0, math.sin(p), math.cos(p)]])
    Rz = np.array([[math.cos(r), -math.sin(r), 0], [math.sin(r), math.cos(r), 0], [0, 0, 1]])
    return (Ry @ Rx @ Rz).T


def tube(m, mat, pts, r, sides=8, caps=True, inward=False):
    pts = [np.asarray(p, float) for p in pts]
    rad = r if hasattr(r, "__len__") else [r] * len(pts)
    rings, run = [], 0.0
    for i, p in enumerate(pts):
        d = pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]
        d /= np.linalg.norm(d)
        a = np.cross(d, X if abs(d[0]) < 0.8 else Y)
        a /= np.linalg.norm(a)
        b = np.cross(d, a)
        if i:
            run += np.linalg.norm(p - pts[i - 1])
        rings.append([(p + (a * math.cos(q) + b * math.sin(q)) * rad[i], a * math.cos(q) + b * math.sin(q), (j / sides * max(1, round(math.tau * max(rad) / TILE * 2)) / 2, run / TILE))
                      for j, q in enumerate(np.linspace(0, math.tau, sides + 1))])
    s = -1 if inward else 1
    for A, B in zip(rings, rings[1:]):
        for j in range(sides):
            c = [A[j], A[j + 1], B[j + 1], B[j]]
            m.quad(mat, [k[0] for k in c], np.array([k[1] * s for k in c]), [k[2] for k in c])
    if caps:
        for R, p, d in ((rings[0], pts[0], pts[0] - pts[1]), (rings[-1], pts[-1], pts[-1] - pts[-2])):
            for j in range(sides):
                m.tri(mat, [p, R[j][0], R[j + 1][0]], [d] * 3, [uvw(q, d) for q in (p, R[j][0], R[j + 1][0])])


def build_hull():
    m = Mesh()
    shell(m)
    zr = np.arange(-12.9, 12.3, 0.6)

    def across(y, ext=0.0):
        return lambda z: (-half(z, y) + SKIN * 0.5 - ext, half(z, y) - SKIN * 0.5 + ext)

    def up(z):
        return lambda y: (-half(z, y) + SKIN * 0.5, half(z, y) - SKIN * 0.5)
    # 바닥, 갑판(U x V = X x Z = -Y 이므로 앞면이 아래다)
    slab(m, (0, FLOOR - 0.06, 0), X, Z, np.arange(-12.4, 9.9, 0.6), across(FLOOR), [], 0.12, "h", "p")
    slab(m, (0, DECK + 0.06, 0), X, Z, zr, across(DECK), [HATCH, STAIR], 0.12, "p", "h")
    # 격벽
    yr = np.arange(0.95, DECK + 0.02, 0.45)
    yr[-1] = DECK + 0.02
    for z, door in BULK:
        slab(m, (0, 0, z), X, Y, yr, up(z), [door] if door else [], 0.10, "p", "p")
        if door:
            frame(m, (0, 0, z), X, Y, door, sill=False)
            d = door                                         # 떨어져 나가 기대 선 문짝
            box(m, "h", (d[1] + 0.85, FLOOR + 1.05, z + 0.32), (1.5, 2.1, 0.07), turn(4, -11, 3))
    # 화물 해치 테와 부서져 걸친 덮개
    for (x0, x1, z0, z1), y0, y1 in ((HATCH, DECK - 0.15, DECK + 0.62), (STAIR, DECK - 1.10, DECK + 0.30)):
        for c, s in (((x0 - 0.05, z0, z1), 0), ((x1 + 0.05, z0, z1), 0), ((z0 - 0.05, x0, x1), 1), ((z1 + 0.05, x0, x1), 1)):
            e = (c[1] + c[2]) / 2
            L = c[2] - c[1] + 0.2
            box(m, "h", (c[0], (y0 + y1) / 2, e) if s == 0 else (e, (y0 + y1) / 2, c[0]), (0.10, y1 - y0, L) if s == 0 else (L, y1 - y0, 0.10))
    box(m, "h", (2.75, DECK + 0.55, 0.6), (2.3, 0.08, 1.6), turn(9, 3, -24))
    box(m, "h", (-2.6, DECK + 0.62, -0.7), (2.2, 0.08, 1.5), turn(-6, -2, 26))
    # 선실(1층)과 조타실
    hx, z0, z1, y0, y1 = 2.7, -11.0, -3.2, DECK + 0.10, 7.4
    walls = [((0, 0, z1), X, (-hx, hx), CABIN_DOORS[0], [(-2.1, -1.2, 5.9, 6.6)]), ((0, 0, z0), X, (-hx, hx), CABIN_DOORS[1], []),
             ((0, 0, -6.2), X, (-hx, hx), CABIN_DOORS[2], []),
             ((hx, 0, 0), Z, (z0, z1), None, [(-5.4, -4.4, 5.9, 6.6), (-9.6, -8.6, 5.9, 6.6)]),
             ((-hx, 0, 0), Z, (z0, z1), None, [(-5.4, -4.4, 5.9, 6.6), (-9.6, -8.6, 5.9, 6.6)])]
    for at, U, lim, door, wins in walls:
        hs = ([door] if door else []) + wins
        slab(m, at, U, Y, np.linspace(y0, y1, 5), lambda v, l=lim: l, hs, 0.10, "p", "p")
        for h in hs:
            frame(m, at, U, Y, h, sill=h is not door, t=0.18, w=0.08)
    slab(m, (0, y1 + 0.05, 0), X, Z, np.linspace(z0 - 0.5, z1 + 0.6, 8), lambda v: (-hx - 0.5, hx + 0.5), [], 0.10, "p", "h")
    bx, b0, b1, w0, w1 = 2.2, -7.8, -3.7, y1 + 0.1, 9.85
    win = (8.55, 9.35)
    for at, U, lim, hs in (((0, 0, b1), X, (-bx, bx), [(-1.9, -0.75, *win), (-0.55, 0.55, *win), (0.75, 1.9, *win)]),
                           ((0, 0, b0), X, (-bx, bx), [WHEEL_DOOR]),
                           ((bx, 0, 0), Z, (b0, b1), [(-5.3, -4.1, *win)]), ((-bx, 0, 0), Z, (b0, b1), [(-5.3, -4.1, *win)])):
        slab(m, at, U, Y, np.linspace(w0, w1, 4), lambda v, l=lim: l, hs, 0.09, "p", "p")
        for h in hs:
            frame(m, at, U, Y, h, sill=h is not WHEEL_DOOR, t=0.16, w=0.07)
    slab(m, (0, w1 + 0.05, 0), X, Z, np.linspace(b0 - 0.3, b1 + 0.5, 6), lambda v: (-bx - 0.35, bx + 0.35), [], 0.10, "p", "h")
    # 굴뚝
    f0, f1 = np.array((0, 7.45, -9.6)), np.array((0.25, 10.9, -10.3))
    tube(m, "h", [f0, f0 + (f1 - f0) * 0.25, f0 + (f1 - f0) * 0.8, f1], [0.86, 0.80, 0.78, 0.84], 18, caps=False)
    tube(m, "h", [f0, f1], [0.74, 0.74], 18, caps=False, inward=True)
    for k in range(18):
        a, b = k / 18 * math.tau, (k + 1) / 18 * math.tau
        m.quad("h", [f1 + np.array((math.cos(q) * r, 0, math.sin(q) * r)) for q, r in ((a, 0.72), (b, 0.72), (b, 0.86), (a, 0.86))], Y)
    # 기관과 보일러(오른쪽 벽), 받침
    box(m, "h", (2.05, FLOOR + 0.25, -6.7), (1.5, 0.5, 4.2))
    box(m, "h", (2.05, FLOOR + 1.0, -6.7), (1.05, 1.1, 3.8))
    for k in range(5):
        tube(m, "h", [(2.05, FLOOR + 1.5, -8.2 + 0.75 * k), (2.05, FLOOR + 2.05, -8.2 + 0.75 * k)], [0.30, 0.26], 12)
    tube(m, "h", [(2.05, FLOOR + 0.7, -9.6), (2.05, FLOOR + 0.7, -8.6)], [0.62, 0.62], 18)
    tube(m, "p", [(-2.75, FLOOR + 1.0, -9.3), (-2.75, FLOOR + 1.0, -9.2), (-2.75, FLOOR + 1.0, -6.6), (-2.75, FLOOR + 1.0, -6.5)], [0.70, 0.85, 0.85, 0.70], 18)
    # 화물칸의 궤짝과 드럼통 자리(강판 묶음)
    for k in range(7):
        box(m, "h", (2.35 + rng.normal(0, 0.03), FLOOR + 0.05 + 0.085 * k, 0.2 + rng.normal(0, 0.06)), (1.5, 0.07, 2.5), turn(rng.normal(0, 2.0)))
    # 뱃머리 창고 선반
    for s in (0.75, 1.55):
        box(m, "p", (-2.45, FLOOR + s, 6.6), (0.75, 0.05, 3.2))
    for z in (5.05, 6.6, 8.15):
        for x in (-2.80, -2.10):
            box(m, "h", (x, FLOOR + 0.85, z), (0.05, 1.7, 0.05))
    # 선장실: 침상, 책상, 금고
    cy = DECK + 0.12
    box(m, "p", (-2.15, cy + 0.30, -4.75), (0.95, 0.60, 2.2))
    box(m, "h", (-2.15, cy + 0.65, -4.75), (0.90, 0.12, 2.1))
    box(m, "h", (2.15, cy + 0.42, -5.60), (0.80, 0.84, 0.80))
    box(m, "h", (1.735, cy + 0.42, -5.60), (0.05, 0.70, 0.66))
    tube(m, "p", [(1.72, cy + 0.42, -5.60), (1.64, cy + 0.42, -5.60)], 0.13, 10)
    # 조타실: 계기대와 타륜
    by = w0
    box(m, "p", (0, by + 0.45, -4.15), (3.2, 0.9, 0.55))
    box(m, "h", (0, by + 0.95, -4.18), (3.3, 0.06, 0.62), turn(0, -8))
    tube(m, "h", [(0, by, -5.0), (0, by + 0.95, -5.0)], [0.16, 0.12], 10)
    # 뱃머리 양묘기
    tube(m, "h", [(-0.75, DECK + 0.62, 9.6), (0.75, DECK + 0.62, 9.6)], [0.30, 0.30], 14)
    for x in (-0.85, 0.85):
        box(m, "h", (x, DECK + 0.45, 9.6), (0.14, 0.70, 0.8))
    # 돛대 밑동
    tube(m, "h", [(0, DECK + 0.1, 3.0), (0, DECK + 3.1, 3.1), (0.06, DECK + 3.4, 3.15)], [0.20, 0.17, 0.10], 12)
    # 키와 스크루
    box(m, "h", (0, 1.5, -13.75), (0.12, 2.6, 1.05), turn(14))
    tube(m, "h", [(0, 1.25, -12.9), (0, 1.25, -13.35)], [0.22, 0.12], 12)
    return m


HATCH = (-1.5, 1.5, -1.5, 2.0)
STAIR = (-1.5, 0.5, -9.5, -7.3)
BULK = ((9.5, None), (4.0, (-0.9, 0.9, FLOOR, 3.4)), (-3.0, (-1.4, 0.4, FLOOR, 3.4)), (-10.0, None))
CABIN_DOORS = ((-0.6, 1.2, DECK + 0.10, 7.05), (-1.2, 0.6, DECK + 0.10, 7.05), (-0.9, 0.9, DECK + 0.10, 7.05))
WHEEL_DOOR = (-0.9, 0.9, 7.5, 9.75)


def blade(m, p, h, w, lean, yaw):
    """해초 한 장. 끝으로 갈수록 좁아지고 휜다."""
    p = np.asarray(p, float)
    a = np.array((math.cos(yaw), 0, math.sin(yaw)))
    d = np.array((-math.sin(yaw), 0, math.cos(yaw)))
    L = [(p + Y * h * f + d * lean * f * f * h, w * (1 - f) ** 0.6 / 2) for f in (0, 0.4, 0.75, 1)]
    for (p0, w0), (p1, w1) in zip(L, L[1:]):
        c = [p0 - a * w0, p0 + a * w0, p1 + a * w1, p1 - a * w1]
        n = d + Y * 0.3
        m.quad("g", c, n)
        m.quad("g", [q - d * 0.004 for q in c], -n)


def build_rig():
    m = Mesh()
    # 난간: 군데군데 빠지고 휘었다
    def rail(pts, h=0.95, gap=0.22):
        prev = None
        for p in pts:
            p = np.asarray(p, float)
            t = p + Y * h + rng.normal(0, 0.05, 3) * (1, 0.6, 1)
            lost = rng.random() < gap
            if not lost:
                tube(m, "h", [p, t], 0.028, 6)
                if prev is not None:
                    for f in (0.5, 1.0):
                        a, b = prev[0] + (prev[1] - prev[0]) * f, p + (t - p) * f
                        tube(m, "h", [a, (a + b) / 2 - Y * rng.uniform(0, 0.09), b], 0.022, 6, caps=False)
            prev = None if lost else (p, t)
    zz = np.arange(-12.4, 11.6, 1.2)
    for s in (-1, 1):
        rail([(s * (half(z, TOP) - 0.06), TOP, rake(z, TOP)) for z in zz], 0.55)
        rail([(s * 3.1, 7.5, z) for z in np.arange(-11.3, -2.7, 1.1)])
    # 부러져 옆으로 걸친 돛대와 밧줄
    tube(m, "h", [(0.2, 8.0, 3.2), (-2.6, 6.0, 3.9), (-5.6, 1.4, 4.6)], [0.13, 0.12, 0.07], 10)
    tube(m, "h", [(0, DECK + 1.0, 2.9), (0.9, DECK + 1.9, 0.2), (1.7, DECK + 1.2, -2.6)], [0.10, 0.09, 0.07], 8)
    for a, b in (((0, 7.9, 3.1), (3.2, TOP, 6.0)), ((-2.6, 6.0, 3.9), (-3.4, TOP, 7.0)), ((1.7, 5.8, -2.6), (2.2, 7.5, -3.3))):
        a, b = np.array(a), np.array(b)
        tube(m, "h", [a + (b - a) * f - Y * 0.9 * f * (1 - f) for f in np.linspace(0, 1, 7)], 0.018, 5, caps=False)
    # 닻과 사슬
    ch = [np.array((1.15, 5.0, 11.2)) + (np.array((2.6, 0.95, 12.4)) - (1.15, 5.0, 11.2)) * f - Y * 0.2 * math.sin(f * math.pi) for f in np.linspace(0, 1, 26)]
    for k, (a, b) in enumerate(zip(ch, ch[1:])):
        d = b - a
        w = np.cross(d, Y if k % 2 else X)
        w = w / np.linalg.norm(w) * 0.055
        for s in (-1, 1):
            tube(m, "h", [a - d * 0.15 + w * s * 0.4, (a + b) / 2 + w * s, b + d * 0.15 + w * s * 0.4], 0.018, 5, caps=False)
    # 관: 기관실과 화물칸 천장
    for x, y, a, b in ((-1.9, 4.25, -9.8, -3.1), (-2.15, 4.10, -9.8, -3.1), (3.2, 3.9, -9.0, 3.9), (-3.3, 3.95, -2.9, 9.2)):
        n = max(2, int((b - a) / 2))
        tube(m, "h", [(x * (half(z, y) / HALF if abs(x) > 2.5 else 1), y - rng.uniform(0, 0.10), z) for z in np.linspace(a, b, n + 1)], 0.055, 8)
    for z in (-9.0, -7.4, -5.8):
        tube(m, "h", [(2.05, 3.0, z), (2.3, 3.6, z), (2.0, 4.5, z)], 0.07, 8, caps=False)
    # 타륜
    c = np.array((0, 8.55, -5.16))
    for q in range(8):
        a = q * math.tau / 8
        e = np.array((math.cos(a), math.sin(a), 0))
        tube(m, "h", [c, c + e * 0.52], 0.018, 6)
    tube(m, "h", [c + np.array((math.cos(a), math.sin(a), 0)) * 0.38 for a in np.linspace(0, math.tau, 21)], 0.030, 8, caps=False)
    # 스크루 날개
    for q in range(4):
        R = turn(0, 0, 90 * q + 20)
        up, out = R[1], R[0]
        c = np.array((0, 1.25, -13.2))
        p = [c + up * 0.1 - out * 0.10, c + up * 0.55 - out * 0.30 - Z * 0.12, c + up * 0.92, c + up * 0.55 + out * 0.30 + Z * 0.12, c + up * 0.1 + out * 0.10]
        for a, b in ((1, 2), (2, 3), (3, 4), (4, 1)):
            for s in (-1, 1):
                n = np.cross(p[a] - p[0], p[b] - p[0])
                n = n * (1 if n[2] > 0 else -1) * s if np.linalg.norm(n) > 1e-6 else Z * s
                m.tri("h", [q_ + Z * 0.012 * s for q_ in (p[0], p[a], p[b])], [n] * 3, [uvw(q_, Z) for q_ in (p[0], p[a], p[b])])
    # 구멍 둘레로 말려 나온 철판
    s, hz, hy, rz, ry = HOLES[0]
    for k in range(15):
        a = k / 15 * math.tau + rng.uniform(-0.1, 0.1)
        if math.sin(a) < -0.75:
            continue
        w = 0.17 + rng.uniform(0, 0.10)
        e = [hull_point(s, hz + math.cos(q) * rz * jag(q, 0), hy + math.sin(q) * ry * jag(q, 0), 0.03) for q in (a - w / 2, a + w / 2)]
        inn = np.array((0, -math.sin(a), -math.cos(a)))
        L = rng.uniform(0.12, 0.34)
        mid = (e[0] + e[1]) / 2 + X * s * L * 0.55 + inn * L * 0.25
        tip = (e[0] + e[1]) / 2 + X * s * L + inn * L * 0.05
        e2 = [mid + (e[0] - e[1]) * 0.38, mid - (e[0] - e[1]) * 0.38]
        for g in (-1, 1):
            n = np.cross(e[1] - e[0], mid - e[0]) * g
            m.quad("h", [e[0], e[1], e2[1], e2[0]], n)
            m.tri("h", [e2[0], e2[1], tip], [n] * 3, [uvw(q, X) for q in (e2[0], e2[1], tip)])
    # 해초: 갑판과 뱃전, 선실 지붕에서 자란다
    spots = []
    for _ in range(46):
        z = rng.uniform(-12, 11)
        s = rng.choice((-1, 1))
        spots.append((s * (half(z, TOP) - 0.06), TOP, rake(z, TOP)))
    for _ in range(26):
        z = rng.uniform(4.0, 11)
        spots.append((rng.uniform(-0.8, 0.8) * half(z, DECK), DECK + 0.12, z))
    for _ in range(22):
        spots.append((rng.uniform(-3.1, 3.1), 7.5, rng.uniform(-11.3, -8.2)))
    for _ in range(12):
        spots.append((rng.uniform(-2.4, 2.4), 9.95, rng.uniform(-7.9, -3.4)))
    for p in spots:
        for _ in range(rng.integers(4, 8)):
            q = np.array(p) + rng.normal(0, 0.07, 3) * (1, 0, 1)
            blade(m, q, rng.uniform(0.35, 1.15), rng.uniform(0.05, 0.10), rng.uniform(0.1, 0.6), rng.uniform(0, math.tau))
    return m


def build_water():
    """기울어진 배 안에서 수평인 면. (y0 = x 0, 방 가운데에서의 높이)"""
    m = Mesh()
    up = np.linalg.inv(turn(0, PITCH, ROLL).T) @ Y              # 배 좌표로 본 위쪽
    for z0, z1, y0 in POCKETS:
        zc = (z0 + z1) / 2

        def at(x, z):
            return np.array((x, y0 - (up[0] * x + up[2] * (z - zc)) / up[1], z))
        zs = np.linspace(z0, z1, 7)
        xs = np.linspace(-1, 1, 9)
        G = []
        for z in zs:
            w = half(z, 3.6) - SKIN
            lo = max(-w, (y0 - up[2] * (z - zc) / up[1] - (DECK - 0.02)) * up[1] / up[0])      # 천장보다 높아지는 왼쪽은 자른다
            G.append([at(lo + (w - lo) * (f + 1) / 2, z) for f in xs])
        for a, b in zip(G, G[1:]):
            for j in range(len(xs) - 1):
                for s in (-1, 1):
                    m.quad("o", [a[j], a[j + 1], b[j + 1], b[j]], up * s)
    return m


def build_buoy():
    m = Mesh()
    n = 32
    for k in range(n):
        a, b = k / n * math.tau, (k + 1) / n * math.tau
        mat = "w" if k % 8 < 2 else "o"
        for j in range(12):
            c = []
            for q, t in ((a, j), (b, j), (b, j + 1), (a, j + 1)):
                t = t / 12 * math.tau
                d = np.array((math.cos(q), 0, math.sin(q)))
                nn = d * math.cos(t) + Y * math.sin(t)
                c.append((d * 0.36 + nn * 0.095, nn, (q * 0.4, t * 0.1)))
            m.quad(mat, [v[0] for v in c], np.array([v[1] for v in c]), [v[2] for v in c])
    return m


POCKETS = ((4.06, 9.44, 3.62), (-9.94, -3.06, 3.62))


def meta(name, readable):
    import uuid
    path = os.path.join(OUT, name + ".obj.meta")
    if os.path.exists(path):
        return
    with open(os.path.join(OUT, "station_furnace.obj.meta"), encoding="utf-8") as f:
        text = f.read().split("\n")
    text[1] = "guid: " + uuid.uuid5(uuid.NAMESPACE_URL, "makegame/" + name + ".obj").hex
    text = "\n".join(text)
    if readable:                                            # 충돌에 쓰는 메시는 빌드에서도 읽을 수 있어야 한다
        assert "isReadable: 0" in text
        text = text.replace("isReadable: 0", "isReadable: 1")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)


if __name__ == "__main__":
    build_hull().save("deepwreck_hull")
    build_rig().save("deepwreck_rig")
    build_water().save("deepwreck_water")
    build_buoy().save("deepwreck_buoy")
    for k in ("hull", "rig", "water", "buoy"):
        meta("deepwreck_" + k, k == "hull")
