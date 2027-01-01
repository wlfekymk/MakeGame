#!/usr/bin/env python3
"""
airliner_intact_a - 오프닝(불시착)에서 날아가는 온전한 여객기.

    python3 Tools/blender/units/airliner_intact.py

해변 잔해(airliner.py)와 같은 기체로 보여야 하므로 동체 지름, 기수·꼬리 위치, 흰 바탕에 빨간 띠를
그대로 맞춘다. 좌표도 잔해와 같다(+Z = 기수, +Y = 위). 다만 원점은 지면이 아니라 **동체 중심축**이다.
날아다니는 물체라 접지 정렬을 하면 회전축이 배 밑으로 내려가 기울 때 어색해진다.
그래서 접지를 강제하는 mg.enforce_contract_group은 쓰지 않고, 여기서 삼각형 수와 크기를 따로 검사한다.

오브젝트 7개 = 런타임 머티리얼 7개 (순서가 곧 서브메시 순서, OpeningSequence.PlaneParts와 같다):
  intact_hull / intact_metal / intact_dark / intact_window / intact_red / intact_green / intact_white
겉면(hull)은 그림 한 장(Tools/textures/make_airliner_clean.py)을 쓰며 그 자리표를 그대로 가져온다.
난수를 쓰지 않으므로 다시 구워도 같은 파일이 나온다. 좌우 대칭이라 임포터의 X 반전에도 안전하다.
"""

import math
import os
import sys

_UNITS_DIR = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(_UNITS_DIR))
sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(_UNITS_DIR)), "textures"))

import mgbuild as mg  # noqa: E402
import bmesh  # noqa: E402
import bpy  # noqa: E402
from mathutils import Vector  # noqa: E402
import make_airliner_clean as skin  # noqa: E402

R = 1.95           # 동체 반지름(잔해와 같다)
TRI_LIMIT = 45000  # 시작 화면과 오프닝에 한 대만 나온다

# (z, 중심 y, 반지름) - 꼬리 끝에서 기수 끝까지
FUSE = [
    (-17.2, 0.95, 0.10), (-16.6, 0.88, 0.36), (-15.0, 0.66, 0.78), (-13.0, 0.40, 1.22),
    (-10.8, 0.16, 1.62), (-8.4, 0.03, 1.87), (-6.0, 0.0, R), (0.0, 0.0, R), (6.0, 0.0, R),
    (12.0, 0.0, R), (14.6, 0.0, R),
    (15.60, -0.008, 1.927), (16.60, -0.034, 1.856), (17.40, -0.071, 1.756), (18.10, -0.115, 1.633),
    (18.70, -0.162, 1.493), (19.20, -0.208, 1.345), (19.65, -0.254, 1.180), (20.00, -0.294, 1.020),
    (20.30, -0.331, 0.851), (20.55, -0.364, 0.670), (20.75, -0.391, 0.475), (20.88, -0.409, 0.283),
    (20.95, -0.419, 0.069),
]


# 조종석 창(한쪽 셋, 뒤에서 앞으로). 네 귀퉁이의 (z, +X에서 위쪽으로 잰 도): 뒤 아래, 뒤 위, 앞 위, 앞 아래.
COCKPIT = [
    ((17.02, 27), (17.10, 42), (17.52, 46), (17.52, 25)),
    ((17.60, 25), (17.60, 47), (18.02, 55), (18.32, 25)),
    ((18.42, 26), (18.12, 57), (18.24, 86), (18.86, 86)),
]


def cockpit_grid(pane, side, lift, us=4, vs=5):
    """조종석 창 하나를 기수 곡면에 붙인 점들. side가 180이면 반대쪽."""
    (z0, a0), (z1, a1), (z2, a2), (z3, a3) = pane
    rows = []
    for i in range(us + 1):
        u = i / us
        row = []
        for j in range(vs + 1):
            v = j / vs
            z = (z0 + (z3 - z0) * u) * (1 - v) + (z1 + (z2 - z1) * u) * v
            a = (a0 + (a3 - a0) * u) * (1 - v) + (a1 + (a2 - a1) * u) * v
            cy, r = fuse_at(z)
            a = math.radians(a if side == 0 else 180 - a)
            row.append(Vector((math.cos(a) * (r + lift), cy + math.sin(a) * (r + lift), z)))
        rows.append(row)
    return rows


def fuse_at(z):
    """동체의 z 위치에서 중심 높이와 반지름."""
    for (z0, y0, r0), (z1, y1, r1) in zip(FUSE, FUSE[1:]):
        if z0 <= z <= z1:
            k = (z - z0) / (z1 - z0)
            return y0 + (y1 - y0) * k, r0 + (r1 - r0) * k
    raise ValueError(z)


class Part:
    """bmesh 하나와 UV. sheet로 면을 깔고, 기준점에서 바깥을 보게 한꺼번에 뒤집는다."""

    def __init__(self, name):
        self.name = name
        self.bm = bmesh.new()
        self.uv = self.bm.loops.layers.uv.new("UVMap")

    def sheet(self, rows, uv, out, ring=False, smooth=True, split=35.0):
        """점들의 격자에 면을 깐다. uv(i, j) = 그림 자리(0~1), out(점) = 바깥 방향. ring이면 줄의 끝과 처음을 잇는다."""
        vs = [[self.bm.verts.new(p) for p in row] for row in rows]
        n = len(rows[0])
        faces = []
        for i in range(len(rows) - 1):
            for j in range(n if ring else n - 1):
                k = (j + 1) % n
                corner = [(vs[i][j], uv(i, j)), (vs[i][k], uv(i, j + 1)), (vs[i + 1][k], uv(i + 1, j + 1)), (vs[i + 1][j], uv(i + 1, j))]
                keep = [c for a, c in enumerate(corner) if (c[0].co - corner[a - 1][0].co).length > 1e-5]
                if len(keep) < 3:
                    continue
                f = self.bm.faces.new([v for v, _ in keep])
                for loop, (_, t) in zip(f.loops, keep):
                    loop[self.uv].uv = t
                f.smooth = smooth
                f.normal_update()
                faces.append(f)
        if sum(f.normal.dot(out(f.calc_center_median())) * f.calc_area() for f in faces) < 0:
            for f in faces:
                f.normal_flip()
        if smooth and split:
            self.bm.normal_update()
            edges = {e for f in faces for e in f.edges}
            bmesh.ops.split_edges(self.bm, edges=[e for e in edges if len(e.link_faces) == 2
                                                  and e.calc_face_angle(0.0) > math.radians(split)])

    def cap(self, loop, out, uv=(0.9, 0.05)):
        f = self.bm.faces.new([self.bm.verts.new(p) for p in loop])
        f.normal_update()
        if f.normal.dot(out) < 0:
            f.normal_flip()
        for c in f.loops:
            c[self.uv].uv = uv


def atlas(box, u, v):
    """그림의 칸 안 자리(0~1)를 UV로. 밉맵이 옆 칸을 물지 않게 2픽셀 들여 쓴다."""
    x, y, w, h = box
    return (x + 2 + (w - 4) * min(1, max(0, u))) / skin.W, 1 - (y + 2 + (h - 4) * min(1, max(0, v))) / skin.H


def smooth_at(z):
    """FUSE를 부드럽게 이은 중심 높이와 반지름. fuse_at(곧게 이음)과는 2cm 안에서만 다르다."""
    k = next(i for i in range(len(FUSE) - 1) if z <= FUSE[i + 1][0] + 1e-9)
    a, b = FUSE[k], FUSE[k + 1]
    t, d = (z - a[0]) / (b[0] - a[0]), b[0] - a[0]

    def slope(i, c):
        if i == 0 or i == len(FUSE) - 1:
            j = min(i, len(FUSE) - 2)
            return (FUSE[j + 1][c] - FUSE[j][c]) / (FUSE[j + 1][0] - FUSE[j][0])
        l = (FUSE[i][c] - FUSE[i - 1][c]) / (FUSE[i][0] - FUSE[i - 1][0])
        r = (FUSE[i + 1][c] - FUSE[i][c]) / (FUSE[i + 1][0] - FUSE[i][0])
        return 0.0 if l * r <= 0 else 2 * l * r / (l + r)
    out = []
    for c in (1, 2):
        m0, m1 = slope(k, c) * d, slope(k + 1, c) * d
        out.append((2 * t ** 3 - 3 * t ** 2 + 1) * a[c] + (t ** 3 - 2 * t ** 2 + t) * m0 + (3 * t ** 2 - 2 * t ** 3) * b[c] + (t ** 3 - t ** 2) * m1)
    return out


def on_skin(z, deg, lift=0.0):
    cy, r = smooth_at(z)
    a = math.radians(deg)
    return Vector((math.cos(a) * (r + lift), cy + math.sin(a) * (r + lift), z))


# 두께 1, 시위 1의 날개 단면 반쪽(앞전 0 → 뒷전 1)
CHORD = [0.0, 0.008, 0.03, 0.07, 0.14, 0.24, 0.36, 0.50, 0.64, 0.78, 0.90, 1.0]
UPPER = [0.0, 0.14, 0.27, 0.38, 0.48, 0.54, 0.55, 0.49, 0.38, 0.24, 0.11, 0.015]
LOWER = [0.0, -0.10, -0.18, -0.25, -0.31, -0.35, -0.36, -0.30, -0.20, -0.10, -0.045, -0.015]


def foil(part, stations, top, low, upright=False, tip=True):
    """날개를 잇는다. stations = (옆, 높이, 앞전 z, 시위, 두께, 세운 각도). top, low(i, 시위 자리) = 그림 자리."""
    rows = []
    for x, y, lead, chord, thick, cant in stations:
        side = -1 if x < 0 else 1
        a = math.radians(90 if upright else cant)
        up = Vector((-math.sin(a) * side, math.cos(a), 0)) if not upright else Vector((1, 0, 0))
        base = Vector((x, y, lead))
        row = [base + up * (t * thick) - Vector((0, 0, c * chord)) for c, t in reversed(list(zip(CHORD, UPPER)))]
        row += [base + up * ((t if not upright else -UPPER[k + 1]) * thick) - Vector((0, 0, c * chord))
                for k, (c, t) in enumerate(list(zip(CHORD, LOWER))[1:])]
        rows.append(row)
    n = len(CHORD)
    core = [sum(r, Vector()) / len(r) for r in rows]
    part.sheet([r[:n] for r in rows], lambda i, j: top(i, CHORD[n - 1 - j]), lambda p: up_of(rows, p, 1), split=0)
    part.sheet([r[n - 1:] for r in rows], lambda i, j: low(i, CHORD[j]), lambda p: up_of(rows, p, -1), split=0)
    weld_lead(part, rows, n)
    part.sheet([[r[0] for r in rows], [r[-1] for r in rows]], lambda i, j: top(j, 1.0), lambda p: Vector((0, 0, -1)), split=0)
    if tip:
        part.cap(rows[-1], core[-1] - core[-2], top(len(rows) - 1, 0.5))


def up_of(rows, p, sign):
    """가까운 단면에서 위쪽(윗면 가운데에서 아랫면 가운데를 뺀 방향)."""
    r = min(rows, key=lambda q: (q[6] - p).length_squared)
    return (r[5] - r[-6]) * sign


def weld_lead(part, rows, n):
    """앞전에서 위아래 면의 정점을 합쳐 둥글게 이어지게 한다."""
    part.bm.verts.ensure_lookup_table()
    lead = {tuple(round(c, 5) for c in r[n - 1]) for r in rows}
    vs = [v for v in part.bm.verts if tuple(round(c, 5) for c in v.co) in lead]
    bmesh.ops.remove_doubles(part.bm, verts=vs, dist=1e-5)


ENGINE_X, ENGINE_Y, ENGINE_Z = 5.9, -1.85, 6.4   # 엔진 중심(왼쪽은 -X). OpeningEffects의 불 위치와 같은 값이다.


def wing_stations(side):
    """뿌리에서 윙렛 끝까지. 날개는 완만히 위로 휘고 윙렛으로 둥글게 이어진다."""
    st = []
    for x, y, lead, chord, thick in ((1.1, -0.98, 8.75, 7.6, 0.98), (2.2, -0.90, 7.85, 6.75, 0.86), (3.6, -0.79, 6.92, 5.90, 0.74),
                                     (5.6, -0.62, 5.6, 4.9, 0.62), (7.6, -0.47, 4.31, 4.34, 0.53), (9.6, -0.32, 3.02, 3.78, 0.45),
                                     (11.5, -0.16, 1.80, 3.25, 0.38), (13.4, 0.03, 0.58, 2.72, 0.31), (15.1, 0.23, -0.52, 2.24, 0.25)):
        st.append((side * x, y, lead, chord, thick, 5))
    for deg in (12, 24, 38, 52, 64, 74):                       # 윙렛으로 말려 올라가는 둥근 이음
        a = math.radians(deg)
        k = (deg - 6) / 68
        st.append((side * (15.62 + 1.10 * math.sin(a)), 0.28 + 1.10 * (1 - math.cos(a)) + 0.10 * k, -0.86 - 1.30 * k, 2.08 - 0.50 * k, 0.22 - 0.08 * k, deg))
    st.append((side * 17.02, 1.72, -2.85, 1.20, 0.10, 78))
    st.append((side * 17.17, 2.36, -3.45, 0.74, 0.06, 78))
    st.append((side * 17.20, 2.46, -3.62, 0.48, 0.03, 78))
    return st


def along(st):
    """뻗은 길이를 0~1로."""
    d = [0.0]
    for p, q in zip(st, st[1:]):
        d.append(d[-1] + math.hypot(q[0] - p[0], q[1] - p[1]))
    return [v / d[-1] for v in d]


def strut(part, lo, hi, width, box):
    """위아래 두 단면((높이, 앞전 z, 시위))을 잇는 얇은 기둥. 엔진 기둥과 안테나에 쓴다."""
    x, rows = lo[0], []
    for _, y, lead, chord in (lo, hi):
        half = [(0, 0), (0.06, 0.55), (0.2, 0.9), (0.4, 1.0), (0.7, 0.7), (1.0, 0.04)]
        rows.append([Vector((x + t * width / 2, y, lead - c * chord)) for c, t in half] + [Vector((x - t * width / 2, y, lead - c * chord)) for c, t in half[-1:0:-1]])
    part.sheet(rows, lambda i, j: atlas(box, 0.1 + 0.8 * abs(j % 11 - 5.5) / 5.5, 0.3 + 0.3 * i), lambda p: Vector((p.x - x, 0, 0)), ring=True, split=50)
    part.cap(rows[1], Vector((0, rows[1][0].y - rows[0][0].y, 0)), atlas(box, 0.1, 0.1))
    part.cap(rows[0], Vector((0, rows[0][0].y - rows[1][0].y, 0)), atlas(box, 0.1, 0.1))


def pod(part, rings, box, sides=16):
    """(x, y, z, 반폭, 반높이) 고리를 잇는 매끈한 덮개."""
    rows = [[Vector((x + math.cos(math.tau * i / sides) * w, y + math.sin(math.tau * i / sides) * h, z)) for i in range(sides)] for x, y, z, w, h in rings]
    lo, hi = rings[0][2], rings[-1][2]
    part.sheet(rows, lambda i, j: atlas(box, (rings[i][2] - lo) / (hi - lo), j / sides),
               lambda p: p - Vector(min(rings, key=lambda r: abs(r[2] - p.z))[:3]), ring=True, split=60)


def turned(part, x, y, rings, box=None, sides=44, inward=False, split=35.0):
    """Z축 둘레의 회전체. rings = (z, 반지름). box가 있으면 꼭대기에서 아래까지 반 바퀴씩 접어 그림을 입힌다."""
    rows = [[Vector((x + math.sin(math.tau * i / sides) * r, y + math.cos(math.tau * i / sides) * r, z)) for i in range(sides)] for z, r in rings]
    z0, z1 = rings[0][0], rings[-1][0]

    def uv(i, j):
        fold = abs((j / sides * 2 + 1) % 2 - 1)
        return atlas(box, (rings[i][0] - z0) / (z1 - z0), fold) if box else (j / 8, rings[i][0])
    # 바깥: 축에서 멀어지는 쪽. 원판에 가까운 면은 앞(+Z)이 바깥이다.
    part.sheet(rows, uv, lambda p: Vector((p.x - x, p.y - y, 0)) * (-1 if inward else 1) + Vector((0, 0, 0.05)), ring=True, split=split)


def build():
    hull, metal, dark, window, red, green, white = (
        Part("intact_" + n) for n in ("hull", "metal", "dark", "window", "red", "green", "white"))

    # ── 동체 ─────────────────────────────────────────────────────────────────
    zs = [-17.2, -17.05, -16.85, -16.6, -16.2]
    zs += [-15.8 + 0.5 * i for i in range(20)] + [-5.0 + 1.5 * i for i in range(13)] + [14.0 + 0.35 * i for i in range(13)]
    zs += [18.5 + 0.2 * i for i in range(8)] + [20.0, 20.15, 20.3, 20.43, 20.55, 20.66, 20.75, 20.82, 20.88, 20.92, 20.95]
    zs = sorted({round(z, 3) for z in zs})
    sides = 72
    half = sides // 2
    for s in (1, -1):                                          # 그림을 좌우로 접으므로 반쪽씩. 꼭대기와 배의 이음은 아래에서 합친다
        rows = [[on_skin(z, 90 - s * 180 * j / half) for j in range(half + 1)] for z in zs]
        hull.sheet(rows, lambda i, j: ((skin.FUSE[0] + (zs[i] - skin.FUSE_Z0) * skin.FUSE_PX) / skin.W,
                                       1 - (1 + (skin.FUSE[3] - 2) * j / half) / skin.H),
                   lambda p: Vector((p.x, p.y - fuse_at(p.z)[0], 0)), split=0)
    bmesh.ops.remove_doubles(hull.bm, verts=hull.bm.verts[:], dist=1e-5)
    for z, out in ((zs[0], -1), (zs[-1], 1)):
        part = dark if out < 0 else hull
        part.cap([on_skin(z, 360 * i / 24) for i in range(24)], Vector((0, 0, out)), atlas(skin.FUSE, 0.995, 0.3))

    # ── 날개, 꼬리날개 ─────────────────────────────────────────────────────────
    for s in (1, -1):
        st = wing_stations(s)
        u = along(st)
        foil(hull, st, lambda i, c: atlas(skin.WING_TOP, u[i], c), lambda i, c: atlas(skin.WING_LOW, u[i], c))
        st = [(s * 0.3, 0.93, -12.50, 3.70, 0.42, 4), (s * 2.3, 1.07, -13.55, 3.02, 0.33, 4), (s * 4.4, 1.21, -14.60, 2.32, 0.25, 4),
              (s * 6.2, 1.34, -15.50, 1.70, 0.18, 4), (s * 6.5, 1.36, -15.75, 1.35, 0.11, 4), (s * 6.62, 1.37, -16.05, 0.90, 0.04, 4)]
        v = along(st)
        foil(hull, st, lambda i, c: atlas(skin.STAB, v[i], c), lambda i, c: atlas(skin.STAB, v[i], c))

    def fin_uv(st):
        return lambda i, c: atlas(skin.FIN, (st[i][2] - c * st[i][3] - skin.FIN_Z[0]) / (skin.FIN_Z[1] - skin.FIN_Z[0]),
                                  (st[i][1] - skin.FIN_Y[0]) / (skin.FIN_Y[1] - skin.FIN_Y[0]))
    st = [(0, 1.15, -9.95, 6.05, 0.52, 0), (0, 2.2, -11.05, 5.25, 0.47, 0), (0, 3.4, -12.2, 4.4, 0.42, 0), (0, 5.4, -13.75, 3.38, 0.34, 0),
          (0, 7.3, -15.2, 2.42, 0.26, 0), (0, 7.5, -15.45, 2.10, 0.17, 0), (0, 7.58, -15.85, 1.50, 0.06, 0)]
    foil(hull, st, fin_uv(st), fin_uv(st), upright=True)
    st = [(0, 1.55, -7.1, 5.6, 0.20, 0), (0, 2.05, -8.7, 4.3, 0.22, 0), (0, 2.6, -10.4, 2.9, 0.22, 0), (0, 3.25, -12.0, 1.2, 0.14, 0)]
    foil(hull, st, fin_uv(st), fin_uv(st), upright=True)        # 꼬리날개 앞으로 길게 뻗은 밑동

    # 날개와 동체가 만나는 배 밑 덮개
    belly = [(0, -1.20, 10.9, 0.25, 0.30), (0, -1.28, 10.2, 1.00, 0.60), (0, -1.34, 9.2, 1.62, 0.76), (0, -1.38, 7.8, 1.92, 0.84),
             (0, -1.40, 5.0, 1.98, 0.86), (0, -1.40, 2.6, 1.94, 0.84), (0, -1.34, 0.9, 1.66, 0.76), (0, -1.24, -0.6, 1.05, 0.62), (0, -1.12, -1.7, 0.25, 0.30)]
    pod(hull, belly, skin.PLAIN, 28)

    # ── 엔진 ─────────────────────────────────────────────────────────────────
    for s in (1, -1):
        x, y, z = s * ENGINE_X, ENGINE_Y, ENGINE_Z
        turned(hull, x, y, [(z + 1.66, 1.01), (z + 1.4, 1.055), (z + 1.0, 1.09), (z + 0.4, 1.105), (z - 0.3, 1.085), (z - 0.9, 1.03), (z - 1.45, 0.94)], skin.COWL)
        # 앞 입술: 겉에서 안으로 둥글게 말려 들어가는 맨 금속
        lip = [(z + 1.66, 1.01), (z + 1.78, 0.975), (z + 1.845, 0.935), (z + 1.86, 0.90), (z + 1.84, 0.865), (z + 1.76, 0.84), (z + 1.62, 0.825)]
        rows = [[Vector((x + math.sin(math.tau * i / 44) * r, y + math.cos(math.tau * i / 44) * r, q)) for i in range(44)] for q, r in lip]
        metal.sheet(rows, lambda i, j: (j / 8, i / 8), lambda p: Vector((0, 0, 1)), ring=True, split=0)
        turned(dark, x, y, [(z + 1.62, 0.825), (z + 1.2, 0.85), (z + 0.85, 0.86)], inward=True)
        # 팬: 비틀린 날 24장과 뾰족한 가운데 덮개
        for i in range(24):
            a = math.tau * i / 24
            rows = []
            for r, twist, wide in ((0.24, 0.35, 0.10), (0.50, 0.75, 0.16), (0.72, 1.00, 0.19), (0.845, 1.15, 0.19)):
                c = Vector((math.cos(a), math.sin(a), 0)) * r + Vector((x, y, z + 1.02))
                t = Vector((-math.sin(a), math.cos(a), 0))
                d = t * math.sin(twist) * wide * s + Vector((0, 0, -math.cos(twist) * wide))
                rows.append([c - d, c, c + d])
            metal.sheet(rows, lambda i, j: (i / 4, j / 4), lambda p: Vector((0, 0, 1)), split=0)
        dark.cap([Vector((x + math.cos(math.tau * i / 32) * 0.86, y + math.sin(math.tau * i / 32) * 0.86, z + 0.84)) for i in range(32)], Vector((0, 0, 1)))
        turned(dark, x, y, [(z + 1.52, 0.012), (z + 1.49, 0.06), (z + 1.40, 0.13), (z + 1.24, 0.21), (z + 1.0, 0.27)], sides=24, split=0)
        # 팬 공기가 나오는 틈, 안쪽 덮개, 배기관과 원뿔
        turned(dark, x, y, [(z - 1.45, 0.94), (z - 1.42, 0.915), (z - 1.0, 0.93)], inward=True)
        dark.cap([Vector((x + math.cos(math.tau * i / 32) * 0.94, y + math.sin(math.tau * i / 32) * 0.94, z - 1.02)) for i in range(32)], Vector((0, 0, -1)))
        turned(metal, x, y, [(z - 1.0, 0.72), (z - 1.5, 0.69), (z - 2.0, 0.59), (z - 2.45, 0.47)], sides=36)
        turned(dark, x, y, [(z - 2.45, 0.47), (z - 2.43, 0.45), (z - 2.1, 0.46)], sides=36, inward=True)
        dark.cap([Vector((x + math.cos(math.tau * i / 28) * 0.47, y + math.sin(math.tau * i / 28) * 0.47, z - 2.12)) for i in range(28)], Vector((0, 0, -1)))
        turned(metal, x, y, [(z - 2.1, 0.30), (z - 2.5, 0.24), (z - 2.85, 0.13), (z - 3.05, 0.02)], sides=24)
        strut(hull, (x, y + 0.90, z + 0.95, 5.0), (x, y + 1.42, z - 0.55, 4.0), 0.36, skin.PLAIN)
        # 덮개 옆의 작은 지느러미
        fin = [Vector((x - s * 0.72, y + 0.80, z + 1.05)), Vector((x - s * 0.72, y + 0.76, z + 0.15)), Vector((x - s * 0.96, y + 1.05, z + 0.25))]
        for way in (1, -1):
            hull.cap(fin, Vector((s, 1, 0)) * way, atlas(skin.PLAIN, 0.1, 0.1))

        # 플랩 레일 덮개: 날개 뒷전 밑의 길쭉한 물방울 셋
        for fx, fy, fz, size in ((3.4, -1.02, 1.55, 1.0), (7.9, -0.60, 0.55, 0.85), (10.9, -0.34, -0.85, 0.70)):
            pod(hull, [(s * fx, fy + 0.06, fz + 1.5 * size, 0.02, 0.02), (s * fx, fy, fz + 1.1 * size, 0.11 * size, 0.13 * size),
                       (s * fx, fy - 0.04, fz + 0.3 * size, 0.16 * size, 0.22 * size), (s * fx, fy - 0.02, fz - 0.7 * size, 0.14 * size, 0.19 * size),
                       (s * fx, fy + 0.04, fz - 1.5 * size, 0.07 * size, 0.09 * size), (s * fx, fy + 0.08, fz - 1.95 * size, 0.01, 0.01)], skin.PLAIN, 12)
        for k, lamp in enumerate((red if s > 0 else green, white)):  # Unity가 X를 뒤집으므로 파일의 +X가 왼쪽(빨강)이다
            at = Vector((s * 16.72, 0.99, -2.22)) if k == 0 else Vector((s * 1.90, -0.93, 8.02))
            size = 0.07 if k == 0 else 0.11
            pod(lamp, [(at.x, at.y, at.z + size * 1.6, 0.005, 0.005), (at.x, at.y, at.z + size, size * 0.7, size * 0.7), (at.x, at.y, at.z, size, size),
                       (at.x, at.y, at.z - size * 2, 0.005, 0.005)], skin.PLAIN, 10)
    for y0, z0, way in ((R, 2.0, 1), (-2.24, 4.0, -1)):          # 동체 위아래의 붉은 충돌 방지등
        pod(red, [(0, y0, z0 + 0.16, 0.01, 0.01), (0, y0, z0 + 0.10, 0.07, 0.07), (0, y0, z0 - 0.05, 0.08, 0.09), (0, y0, z0 - 0.18, 0.01, 0.01)], skin.PLAIN, 10)
    for z0, way, tall in ((9.5, 1, 0.34), (-3.5, 1, 0.28), (12.2, -1, 0.30), (-4.8, -1, 0.26)):   # 안테나
        strut(hull, (0, way * (R - 0.02), z0, 0.42), (0, way * (R + tall), z0 - 0.22, 0.20), 0.05, skin.PLAIN)
    for s in (0, 180):                                           # 기수 옆의 피토관
        for z0, deg in ((16.0, -6), (16.0, 2)):
            p = on_skin(z0, deg if s == 0 else 180 - deg, 0.07)
            pod(metal, [(p.x, p.y, z0 + 0.22, 0.006, 0.006), (p.x, p.y, z0 + 0.2, 0.014, 0.014), (p.x, p.y, z0 - 0.05, 0.016, 0.016), (p.x * 0.97, p.y, z0 - 0.12, 0.03, 0.03)], skin.PLAIN, 8)

    # ── 유리 ─────────────────────────────────────────────────────────────────
    for side in (0, 180):
        for z0 in skin.WINDOWS:                                   # 승객 창: 모서리가 둥근 한 장
            ring = []
            for k in range(16):
                a = math.tau * k / 16
                sx = math.copysign(abs(math.cos(a)) ** 0.55, math.cos(a)) * skin.WIN_W / 2 * 0.90
                sy = math.copysign(abs(math.sin(a)) ** 0.60, math.sin(a)) * (skin.WIN_HI - skin.WIN_LO) / 2 * 0.95
                deg = (skin.WIN_LO + skin.WIN_HI) / 2 + sy
                ring.append(on_skin(z0 + skin.WIN_W / 2 + sx, deg if side == 0 else 180 - deg, 0.008))
            window.cap(ring, Vector((1 if side == 0 else -1, 0.3, 0)), (0.5, 0.5))
        for pane in COCKPIT:
            window.sheet(cockpit_grid(pane, side, 0.022, 8, 10), lambda i, j: (i / 8, j / 10),
                         lambda p: Vector((p.x, p.y - fuse_at(p.z)[0], 0.3)), split=0)
            edge = frame(pane, side)
            dark.sheet(edge, lambda i, j: (j / 8, i), lambda p: Vector((p.x, p.y - fuse_at(p.z)[0], 0.3)), ring=True, split=0)
    return hull, metal, dark, window, red, green, white


def frame(pane, side):
    """조종석 창 둘레의 어두운 고무 테. 창보다 4cm 넓은 고리다."""
    g = cockpit_grid(pane, side, 0.024, 8, 10)
    inner = [g[i][0] for i in range(9)] + g[8][1:] + [g[i][10] for i in range(7, -1, -1)] + [g[0][j] for j in range(9, 0, -1)]
    mid = sum(inner, Vector()) / len(inner)
    outer = []
    for p in inner:
        q = p + (p - mid).normalized() * 0.045
        cy, r = fuse_at(min(q.z, FUSE[-1][0]))
        d = Vector((q.x, q.y - cy, 0)).normalized()
        outer.append(Vector((d.x * (r + 0.012), cy + d.y * (r + 0.012), q.z)))
    return [inner, outer]


def main():
    mg.reset_scene()
    objs = []
    for part in build():
        obj = mg.new_object(part.name, part.bm)
        mg.triangulate(obj)
        objs.append(obj)
    tris = {o.name: len(o.data.polygons) for o in objs}
    lo, hi = mg.union_bbox(objs)
    assert sum(tris.values()) <= TRI_LIMIT, tris
    assert abs(lo.x + hi.x) < 1e-3, "좌우 대칭이 깨졌다"
    assert 37.5 < hi.z - lo.z < 39.0 and 33.0 < hi.x - lo.x < 36.0, (lo, hi)
    out = os.path.join(mg.MODELS_DIR, "airliner_intact_a.obj")
    mg.export_obj(objs, out)
    mg.inject_usemtl(out)
    print("OK tris", sum(tris.values()), tris, "size", [round(v, 2) for v in (hi - lo)])


if __name__ == "__main__":
    main()
