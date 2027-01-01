#!/usr/bin/env python3
"""
airliner_wreck_a v3 - 시작 섬 해안에 부서진 채 누운 여객기. 안으로 걸어 들어갈 수 있다.

    python3 Tools/textures/make_airliner.py     # 겉면 그림(airliner_skin). 창 자리를 바꾸면 먼저 다시 굽는다
    python3 Tools/blender/units/airliner.py

v2에서 바뀐 점: 멀리서도 부서진 여객기로 읽히게 겉면 그림(창틀, 도색, 이음매, 그을음, 흙)을 입히고, 창을 한 칸씩
실제로 뚫었다. 절단부는 톱니처럼 찢고 뼈대와 보강재를 드러냈다. 기수, 꼬리, 날개, 엔진은 오프닝의 온전한 기체
(airliner_intact.py)와 같은 모양이다.

자리와 크기는 v2 그대로다. 정렬 오프셋(ALIGN)을 상수로 고정해 AirlinerWreck.cs의 충돌 상자, 수거 지점,
OpeningSequence.WreckFuselage가 계속 맞는다. 좌표는 +Z = 기수, +Y = 위, 지면 y = 0.
Unity의 OBJ 임포터는 X를 뒤집는다. AirlinerWreck.cs가 이를 알아보고 충돌 상자도 함께 뒤집는다.

오브젝트 8개 = 런타임 재질 8개(o 순서 = 서브메시 순서):
  airliner_hull 겉면(airliner_skin)   airliner_dark 바닥, 엔진 속, 부러진 쇠   airliner_inner 절단부의 안쪽 벽과 뼈대
  airliner_window 유리                airliner_soot 지면 그을음                airliner_trim 객실의 밝은 벽판과 짐칸
  airliner_seat 좌석 천               airliner_carpet 바닥 깔개와 벽 아랫단
airliner_wreck_col.obj는 같은 자리의 충돌 모델이다(AirlinerWreck.BuildColliders). 겉면, 벽판, 날개, 엔진, 꼬리, 좌석 줄, 경사판만 담는다.
씨앗 고정이라 다시 구워도 같은 파일이 나온다.
"""

import math
import os
import random
import sys

_UNITS_DIR = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(_UNITS_DIR))
sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(_UNITS_DIR)), "textures"))

import mgbuild as mg  # noqa: E402
import bmesh  # noqa: E402
import bpy  # noqa: E402,F401
from mathutils import Matrix, Vector  # noqa: E402
import airliner_intact as intact  # noqa: E402
import make_airliner as skin  # noqa: E402

R = 1.95               # 동체 반지름
CY = 2.05              # 동체 중심 높이
FLOOR_Y = 0.95         # 객실 바닥 윗면
ALIGN = Vector((2.8246, 0.0, -2.8362))   # AirlinerWreck.cs AlignOffset과 같은 값
TRI_LIMIT = 30000      # 섬에 하나뿐이고 객실 안을 걸어 다니는 물체라 hero(20000)보다 넉넉하게 둔다

FRONT_BREAK, REAR_BREAK = skin.FRONT_BREAK, skin.REAR_BREAK
REAR = (Matrix.Translation(Vector((-4.2, 0.0, 0.0)))
        @ Matrix.Rotation(math.radians(24.0), 4, "Y")
        @ Matrix.Rotation(math.radians(-4.0), 4, "Z"))
FRONT = Matrix.Rotation(math.radians(2.0), 4, "Z")

# 둘레를 나누는 각도(+X에서 위쪽으로 잰 도). 창의 위아래 변(14, 25)이 반드시 들어 있어야 한다.
_SIDE = [-79, -68, -57, -46, -36, -26, -16, -6, 4, 14, 25, 36, 47, 58, 69, 80]
ANGLES = [-90] + _SIDE + [90] + [180 - a for a in reversed(_SIDE)]
WIN_LEFT = ANGLES.index(14), ANGLES.index(155)      # 창이 뚫리는 칸(오른쪽, 왼쪽)


class Build:
    """bmesh 하나와 그 UV를 함께 쌓는다."""

    def __init__(self, name):
        self.name = name
        self.bm = bmesh.new()
        self.uv = self.bm.loops.layers.uv.new("UVMap")

    def face(self, points, uvs, smooth=False):
        f = self.bm.faces.new([self.bm.verts.new(p) for p in points])
        for loop, uv in zip(f.loops, uvs):
            loop[self.uv].uv = uv
        f.smooth = smooth
        return f

    def grid(self, rows, uvs, smooth=True, keep=None, out=None, weld=False):
        """점의 격자를 잇는다. keep(i, j)가 거짓이면 그 칸은 비운다. out(중심)은 바깥 방향을 돌려준다."""
        vs = [[self.bm.verts.new(p) for p in row] for row in rows]
        for i in range(len(rows) - 1):
            n = len(rows[i])
            for j in range(n if weld else n - 1):
                k = (j + 1) % n
                if keep and not keep(i, j):
                    continue
                quad = [(i, j), (i, k), (i + 1, k), (i + 1, j)]
                pts = [vs[a][b] for a, b in quad]
                if (pts[0].co - pts[3].co).length < 1e-4 and (pts[1].co - pts[2].co).length < 1e-4:
                    continue
                uv = [uvs(a, b, j) for a, b in quad]
                for tri in ((0, 1, 2), (0, 2, 3)):
                    p = [pts[t] for t in tri]
                    normal = (p[1].co - p[0].co).cross(p[2].co - p[0].co)
                    if normal.length < 1e-6:
                        continue
                    order = tri
                    if out and normal.dot(out((p[0].co + p[1].co + p[2].co) / 3)) < 0:
                        order = tuple(reversed(tri))
                    f = self.bm.faces.new([pts[t] for t in order])
                    for loop, t in zip(f.loops, order):
                        loop[self.uv].uv = uv[t]
                    f.smooth = smooth

    def bar(self, a, b, w, h, up=Vector((0, 1, 0)), tile=1.0):
        """a에서 b까지 네모난 막대. w = 옆 폭, h = up 방향 두께."""
        a, b = Vector(a), Vector(b)
        axis = (b - a).normalized()
        side = axis.cross(up)
        if side.length < 1e-3:
            side = axis.cross(Vector((1, 0, 0)))
        side.normalize()
        top = side.cross(axis).normalized()
        ring = [side * (w / 2) * s + top * (h / 2) * t for s, t in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
        L = (b - a).length / tile
        for i in range(4):
            j = (i + 1) % 4
            q = [a + ring[i], a + ring[j], b + ring[j], b + ring[i]]
            n = (q[1] - q[0]).cross(q[2] - q[0])
            uv = [(0, i * .25), (0, i * .25 + .25), (L, i * .25 + .25), (L, i * .25)]
            if n.dot(ring[i] + ring[j]) < 0:
                q.reverse()
                uv.reverse()
            self.face(q, uv)
        for c, sgn in ((a, -1), (b, 1)):
            q = [c + r for r in ring]
            if (q[1] - q[0]).cross(q[2] - q[0]).dot(axis) * sgn < 0:
                q.reverse()
            self.face(q, [(0, 0), (.1, 0), (.1, .1), (0, .1)])

    def mark(self):
        self.bm.verts.ensure_lookup_table()
        return len(self.bm.verts)

    def move(self, start, matrix):
        self.bm.verts.ensure_lookup_table()
        for v in self.bm.verts[start:]:
            v.co = matrix @ v.co

    def crease(self, start, degrees=40.0):
        """start 뒤에 더한 면에서 그보다 크게 꺾인 모서리를 갈라 노멀을 나눈다. 이어 두면 앞면까지 아래를 보는 노멀이 번져 검어진다."""
        self.bm.verts.ensure_lookup_table()
        fresh = set(self.bm.verts[start:])
        faces = {f for v in fresh for f in v.link_faces}
        for f in faces:
            f.normal_update()
        sharp = [e for e in {e for f in faces for e in f.edges}
                 if len(e.link_faces) == 2 and e.calc_face_angle(0.0) > math.radians(degrees)]
        bmesh.ops.split_edges(self.bm, edges=sharp)

    def finish(self):
        self.bm.normal_update()
        for v in self.bm.verts:
            v.co += ALIGN
        obj = mg.new_object(self.name, self.bm)
        mg.triangulate(obj)
        return obj


def at(angle, r, z, cy=0.0):
    a = math.radians(angle)
    return Vector((math.cos(a) * r, CY + cy + math.sin(a) * r, z))


def atlas(x, y):
    return x / skin.N, 1.0 - y / skin.N


def fuse_uv(sheet, z, angle):
    """동체 겉면 그림의 자리. 좌우를 접으므로 꼭대기에서 잰 각도의 크기만 쓴다."""
    x0, y0, z0 = sheet
    top = abs((90.0 - angle + 180.0) % 360.0 - 180.0)
    return atlas(x0 + (z - z0) * skin.PX, y0 + top / 180.0 * skin.ROW)


# ── 동체 ──────────────────────────────────────────────────────────────────────
def tear_line(rng, brk, inward):
    """각도마다 찢어진 끝의 z. 큰 물결에 톱니를 얹고, 몇 군데는 깊게 찢는다."""
    phase = [rng.uniform(0, math.tau) for _ in range(3)]
    line = []
    for i, a in enumerate(ANGLES):
        t = math.radians(a)
        d = 0.45 + 0.35 * math.sin(2 * t + phase[0]) + 0.25 * math.sin(5 * t + phase[1])
        d += 0.38 if i % 2 else -0.10
        d += rng.uniform(-0.16, 0.16)
        line.append(max(-0.30, d))
    for i in rng.sample(range(2, len(ANGLES) - 2), 4):
        line[i] += rng.uniform(0.7, 1.3)
    # 배와 바닥 쪽은 거의 그대로 두어 걸어 들어가는 자리에 구멍이 나지 않게 한다.
    for i, a in enumerate(ANGLES):
        if -90 <= a <= -36 or a >= 216:
            line[i] = min(line[i], 0.25)
    return [brk + inward * d for d in line]


def outward(quad):
    """동체 축에서 그 면으로 향하는 바깥 방향."""
    mid = (quad[0] + quad[2]) / 2
    return Vector((mid.x, mid.y - CY - intact.fuse_at(mid.z)[0], 0))


def shell(hull, inner, window, rng, sheet, brk, inward, zs, wins, matrix, inner_end):
    """겉면과 안쪽 벽 한 겹씩. 창 칸은 뚫고 유리를 안쪽에 끼운다. 절단부는 tear_line을 따라 끊는다."""
    line = TEARS[brk] = tear_line(rng, brk, inward)
    curl = [rng.uniform(0.02, 0.30) * (1 if rng.random() < 0.6 else -0.7) for _ in ANGLES]
    order = sorted(zs, key=lambda z: z * inward)        # 절단부에서 끝으로

    def ring(z, radius_off):
        row = []
        for i, a in enumerate(ANGLES):
            cut = (line[i] - z) * inward
            zz = line[i] if cut > 0 else z
            cy, r = intact.fuse_at(zz)
            # 찢어진 끝 0.7m는 안팎으로 말린다.
            near = max(0.0, 1.0 - (zz - line[i]) * inward / 0.7)
            r += curl[i] * near * near + radius_off
            row.append(at(a, max(r, 0.02), zz, cy))
        return row

    def win_cell(i, j):
        if j not in WIN_LEFT:
            return None
        lo, hi = sorted((order[i], order[i + 1]))
        for k, w in enumerate(wins):
            if abs(lo - w) < 1e-3 and abs(hi - w - skin.WIN_W) < 1e-3:
                return k
        return None

    m0, m1, m2 = hull.mark(), inner.mark(), window.mark()
    outer_rows = [ring(z, 0.0) for z in order]
    hull.grid(outer_rows, lambda i, j, c: fuse_uv(sheet, outer_rows[i][j].z, _corner_angle(j, c)),
              keep=lambda i, j: win_cell(i, j) is None, weld=True,
              out=lambda p: Vector((p.x, p.y - CY - intact.fuse_at(p.z)[0], 0)))
    inner_order = [z for z in order if (inner_end - z) * inward >= 0]
    inner_rows = [ring(z, -0.09) for z in inner_order]
    inner.grid(inner_rows, lambda i, j, c: (inner_rows[i][j].z / 1.6, _corner_angle(j, c) / 60.0),
               keep=lambda i, j: win_cell(i, j) is None, weld=True,
               out=lambda p: -Vector((p.x, p.y - CY - intact.fuse_at(p.z)[0], 0)))
    # 찢어진 끝에서 겉면과 안쪽 벽 사이를 막아 두께를 만든다.
    n = len(ANGLES)
    for j in range(n):
        k = (j + 1) % n
        q = [outer_rows[0][j], outer_rows[0][k], inner_rows[0][k], inner_rows[0][j]]
        for quad in (q, list(reversed(q))):
            inner.face(quad, [(0, 0), (.2, 0), (.2, .06), (0, .06)])
    # 창: 터지지 않은 창에는 유리, 모든 창에 테두리 두께
    for i in range(len(order) - 1):
        for j in WIN_LEFT:
            w = win_cell(i, j)
            if w is None:
                continue
            o = [outer_rows[i][j], outer_rows[i][j + 1], outer_rows[i + 1][j + 1], outer_rows[i + 1][j]]
            q = [inner_rows[i][j], inner_rows[i][j + 1], inner_rows[i + 1][j + 1], inner_rows[i + 1][j]]
            mid = (o[0] + o[1] + o[2] + o[3]) / 4
            for e in range(4):
                f = (e + 1) % 4
                quad = [o[e], o[f], q[f], q[e]]
                if (quad[1] - quad[0]).cross(quad[2] - quad[0]).dot(mid - (quad[0] + quad[1]) / 2) < 0:
                    quad.reverse()
                inner.face(quad, [(0, 0), (.2, 0), (.2, .05), (0, .05)])
            if w < 2 or rng.random() < 0.18:
                continue                                    # 터져 나가 하늘이 비치는 창
            g = [a.lerp(b, 0.35) for a, b in zip(o, q)]
            # 바깥을 보는 면만 둔다. 안에서는 뒷면이라 안 그려져 창밖 풍경이 그대로 보인다.
            radial = outward(g)
            if (g[1] - g[0]).cross(g[2] - g[0]).dot(radial) < 0:
                g.reverse()
            window.face(g, [(0, 0), (1, 0), (1, 1), (0, 1)])

    # 드러난 뼈대: 찢어진 자리 안쪽의 둥근 틀과, 밖으로 삐져나온 가는 보강재
    for step in range(4):
        z = brk + inward * (0.15 + 0.74 * step)
        gone = {rng.randrange(n) for _ in range(5 - step)}
        for j in range(n):
            if j in gone or (step == 0 and -40 < ANGLES[j] < 220 and rng.random() < 0.25):
                continue
            a0, a1 = ANGLES[j], ANGLES[(j + 1) % n] + (360 if j == n - 1 else 0)
            if FLOOR_Y - 0.1 > min(at(a0, 1.80, z).y, at(a1, 1.80, z).y):
                continue
            inner.bar(at(a0, 1.80, z), at(a1, 1.80, z), 0.07, 0.11, up=at((a0 + a1) / 2, 1, 0) - Vector((0, CY, 0)))
    for j, a in enumerate(ANGLES):
        if a < -36 or a > 216 or rng.random() < 0.35:
            continue
        reach = rng.uniform(0.15, 0.85)
        start = at(a, 1.83, line[j] + inward * 0.9)
        edge = at(a, 1.83, line[j])
        tip = at(a + rng.uniform(-9, 9), 1.83 + rng.uniform(-0.35, 0.30), line[j] - inward * reach)
        radial = at(a, 1, 0) - Vector((0, CY, 0))
        inner.bar(start, edge, 0.05, 0.06, up=radial)
        inner.bar(edge, tip, 0.05, 0.05, up=radial)
    for part, start in ((hull, m0), (inner, m1), (window, m2)):
        part.move(start, matrix)


def _corner_angle(j, cell):
    """격자의 마지막 칸은 다시 -90도(=270도)로 돌아온다. 좌우를 접어 쓰므로 값은 그대로 써도 된다."""
    return ANGLES[j]


def stations(lo, hi, wins, extra):
    """창의 양쪽 변을 꼭 지나는 z 자리들."""
    zs = {round(w, 4) for w in wins} | {round(w + skin.WIN_W, 4) for w in wins} | {round(e, 4) for e in extra} | {lo, hi}
    return sorted(z for z in zs if lo <= z <= hi)


# ── 날개, 꼬리, 엔진 ──────────────────────────────────────────────────────────
# 두께 1, 시위 1의 날개 단면(앞전 0 → 뒷전 1, 위쪽 먼저).
AIRFOIL = [(0.0, 0.0), (0.03, 0.26), (0.12, 0.46), (0.30, 0.54), (0.55, 0.42), (0.80, 0.20), (1.0, 0.03),
           (1.0, -0.03), (0.80, -0.12), (0.55, -0.26), (0.30, -0.36), (0.12, -0.32), (0.03, -0.18)]


def airfoil(part, stations, uv, vertical=False, open_root=False):
    """stations = (뻗은 거리, 높이, 앞전 z, 시위, 두께)."""
    rows = []
    for span, height, lead, chord, thick in stations:
        rows.append([Vector((t * thick, span, lead - c * chord)) if vertical else Vector((span, height + t * thick, lead - c * chord))
                     for c, t in AIRFOIL])
    n = len(AIRFOIL)
    start = part.mark()
    vs = [[part.bm.verts.new(p) for p in row] for row in rows]
    faces = []
    for a, b, sa, sb in zip(vs, vs[1:], stations, stations[1:]):
        for i in range(n):
            k = (i + 1) % n
            f = part.bm.faces.new((a[i], a[k], b[k], b[i]))
            ci, ck = AIRFOIL[i][0], AIRFOIL[k][0]
            for loop, val in zip(f.loops, (uv(sa, ci), uv(sa, ck), uv(sb, ck), uv(sb, ci))):
                loop[part.uv].uv = val
            f.smooth = True
            faces.append(f)
    for loop, st in ((vs[0], stations[0]), (vs[-1], stations[-1])):
        f = part.bm.faces.new(loop)
        for lp, (c, _) in zip(f.loops, AIRFOIL):
            lp[part.uv].uv = uv(st, c)
        faces.append(f)
    bmesh.ops.recalc_face_normals(part.bm, faces=faces)
    return start


def wing_uv(root, tip):
    x, y, w, h = skin.WING
    return lambda st, c: atlas(x + 4 + (st[0] - root) / (tip - root) * (w - 8), y + 4 + c * (h - 8))


def fin_uv(st, c):
    x, y, w, h = skin.FIN
    lead, back = -10.2, -17.8
    z = st[2] - c * st[3]
    return atlas(x + 6 + (z - back) / (lead - back) * (w - 12), y + 6 + (7.55 - st[0]) / 6.25 * (h - 12))


def wings(hull, dark, rng):
    # 오른쪽 날개: 동체에 붙은 채 끝이 들려 있다. 윗면은 걸어 오르는 충돌 상자와 높이가 맞는다.
    span = [(1.82, 1.56, 11.45, 5.9, 0.72), (6.0, 1.99, 9.8, 4.6, 0.58), (11.0, 2.44, 8.05, 3.4, 0.46), (15.0, 2.78, 6.7, 2.4, 0.34)]
    airfoil(hull, span, wing_uv(1.82, 15.0))
    # 왼쪽 날개: 뜯겨 나가 앞왼쪽 모래에 누웠다. 뿌리는 톱니처럼 찢기고 안쪽 뼈대가 나와 있다.
    lay = Matrix.Translation(Vector((-12.4, 0.0, 11.6))) @ Matrix.Rotation(math.radians(146.0), 4, "Y")
    start = airfoil(hull, [(0.2, 0.36, 2.6, 5.0, 0.62), (4.0, 0.30, 1.75, 3.95, 0.52), (7.6, 0.25, 0.95, 3.0, 0.40), (10.6, 0.20, 0.4, 2.3, 0.28)],
                    wing_uv(0.2, 10.6))
    hull.bm.verts.ensure_lookup_table()
    for v in hull.bm.verts[start:start + len(AIRFOIL)]:
        v.co.x += rng.uniform(-0.55, 0.75)
    hull.move(start, lay)
    start = dark.mark()
    for z, reach in ((1.5, 0.9), (0.4, 1.5), (-0.9, 1.1), (-1.8, 0.6)):
        dark.bar((0.9, 0.36, z), (-reach, 0.36 + rng.uniform(-0.1, 0.3), z + rng.uniform(-0.25, 0.25)), 0.10, 0.24)
    dark.move(start, lay)


def tail(hull):
    start = hull.mark()
    up = Matrix.Translation(Vector((0, CY, 0)))
    s = airfoil(hull, [(1.3, 0, -10.2, 5.8, 0.50), (3.4, 0, -12.2, 4.4, 0.42), (5.6, 0, -13.9, 3.3, 0.33), (7.55, 0, -15.4, 2.3, 0.26)],
                fin_uv, vertical=True)
    hull.move(s, up)
    for side in (1, -1):
        s = airfoil(hull, [(side * 0.4, 0.95, -12.6, 3.6, 0.40), (side * 6.4, 1.35, -15.6, 1.6, 0.18)],
                    lambda st, c: atlas(skin.WING[0] + 520 + abs(st[0]) / 6.4 * 560, skin.WING[1] + 6 + c * 600))
        hull.move(s, up)
    hull.move(start, REAR)


def engine(hull, dark, matrix, torn, rng):
    """앞이 뚫린 엔진. 충돌 상자(1.9 x 1.9 x 3.8) 안에 들어간다."""
    k = 0.86
    x, y, w, h = skin.COWL
    sides = 24
    prof = [(-1.85, 0.62), (-1.1, 0.92), (0.3, 1.08), (1.4, 1.04), (1.80, 0.95), (1.75, 0.86), (1.1, 0.83)]
    if torn:
        prof = prof[1:]
    rows = [[Vector((math.sin(math.tau * i / sides) * r * k, math.cos(math.tau * i / sides) * r * k, z)) for i in range(sides + 1)] for z, r in prof]
    if torn:
        for i in range(sides):
            rows[0][i].z += rng.uniform(-0.35, 0.45)
            rows[0][i] *= 1.0
        rows[0][sides] = rows[0][0].copy()
    mid = 4 if not torn else 3
    s0, s1 = hull.mark(), dark.mark()

    def uv(i, j, c):
        t = abs(((j / sides) * 2 + 1) % 2 - 1)
        return atlas(x + 4 + min(max((prof[i][0] + 1.85) / 3.65, 0), 1) * (w - 8), y + 4 + t * (h - 8))
    hull.grid(rows[:mid + 1], uv, out=lambda p: Vector((p.x, p.y, 0.0)))
    # 안쪽으로 말려 들어가는 입술과 통로
    dark.grid(rows[mid:], lambda i, j, c: (j / 6.0, i / 2.0), out=lambda p: -Vector((p.x, p.y, -0.01)))
    if torn:                                                # 뜯긴 뒤쪽: 껍질 안쪽 면과 드러난 압축기
        dark.grid([[p * 0.985 for p in r] for r in rows[:mid]], lambda i, j, c: (j / 6.0, i / 2.0), out=lambda p: -Vector((p.x, p.y, 0.0)))
    core = [(-2.0 if torn else -1.9, 0.30), (-1.5, 0.52), (-0.6, 0.46), (0.4, 0.60), (0.98, 0.60), (1.0, 0.24), (1.45, 0.03)]
    dark.grid([[Vector((math.sin(math.tau * i / 16) * r, math.cos(math.tau * i / 16) * r, z)) for i in range(17)] for z, r in core],
              lambda i, j, c: (j / 5.0, core[i][0] / 1.5), out=lambda p: Vector((p.x, p.y, 0.15 if p.z > 1 else 0.0)))
    dark.face([Vector((math.sin(-math.tau * i / 16) * 0.30, math.cos(-math.tau * i / 16) * 0.30, core[0][0])) for i in range(16)],
              [(0.1 * i, 0.1) for i in range(16)])
    for i in range(16):                                     # 팬 날개. 떨어진 엔진은 몇 장이 부러져 없다
        if torn and i in (3, 4, 9):
            continue
        a = math.tau * i / 16
        u = Vector((math.sin(a), math.cos(a), 0))
        t = Vector((math.cos(a), -math.sin(a), 0))
        q = [u * 0.22 - t * 0.05 + Vector((0, 0, 1.02)), u * 0.70 - t * 0.12 + Vector((0, 0, 1.0)),
             u * 0.70 + t * 0.12 + Vector((0, 0, 1.12)), u * 0.22 + t * 0.05 + Vector((0, 0, 1.10))]
        for quad in (q, list(reversed(q))):
            dark.face(quad, [(0, 0), (.4, 0), (.4, .1), (0, .1)])
    hull.move(s0, matrix)
    dark.move(s1, matrix)


# ── 객실 안과 파편 ────────────────────────────────────────────────────────────
LINER = 0.14            # 벽판이 겉면에서 안으로 들어온 거리
SEAT_PITCH = 0.84
REAR_WALL = -10.15       # 꼬리날개 뿌리(z -10.2부터)가 객실로 튀어나오지 않게 그 앞을 막는다
SEAT_X = (0.93, 1.365)  # 좌석 두 개의 가운데
AISLE = 0.70            # 통로 반폭. 플레이어(반지름 0.5m, 벽과의 틈 0.08m)가 좌석에 걸리지 않고 지나갈 수 있어야 한다
TEARS = {}              # 절단부마다 찢어진 끝의 z(각도 순서). 충돌 껍질이 보이는 끝과 같은 자리에서 끝나게 한다


def extrude(part, poly, x0, x1, matrix=None, tile=1.0):
    """(z, y) 단면을 x 방향으로 늘인 덩어리. 옆면은 부드럽고 양 끝은 평평하다."""
    matrix = matrix or Matrix.Identity(4)
    rows = [[matrix @ Vector((x, y, z)) for z, y in poly] for x in (x0, x1)]
    mid = sum((p for row in rows for p in row), Vector()) / (2 * len(poly))
    axis = (rows[1][0] - rows[0][0]).normalized()

    def out(p):
        q = p - mid
        return q - axis * q.dot(axis)
    # 오목한 단면은 가운데에서 재는 바깥 방향이 틀리므로 볼록한 단면만 넣는다.
    start = part.mark()
    part.grid(rows, lambda a, b, j: (rows[a][b].z / tile, (rows[a][b].x + rows[a][b].y) / tile), out=out, weld=True)
    part.crease(start)
    for row, sgn in ((rows[0], -1), (rows[1], 1)):
        q = list(row)
        if (q[1] - q[0]).cross(q[2] - q[0]).dot(axis) * sgn < 0:
            q.reverse()
        part.face(q, [(v.z / tile, v.y / tile) for v in q])


CUSHION = [(-0.24, 0.33), (0.20, 0.34), (0.27, 0.39), (0.27, 0.45), (0.20, 0.49), (-0.20, 0.46)]
BACK = [(-0.19, 0.42), (-0.13, 0.50), (-0.21, 0.82), (-0.25, 1.10), (-0.30, 1.17), (-0.36, 1.16), (-0.39, 1.08), (-0.29, 0.44)]
COVER = [(-0.215, 0.90), (-0.236, 1.105), (-0.295, 1.187), (-0.37, 1.175), (-0.408, 1.08), (-0.385, 0.92)]


def seat_row(seat, trim, dark, side, z, fold, tilt, rng):
    """2인 좌석 한 줄. fold = 등받이가 앞으로 꺾인 도, tilt = 통째로 기운 도."""
    place = Matrix.Translation(Vector((0, FLOOR_Y, z))) @ Matrix.Rotation(math.radians(tilt), 4, "X")
    for k, x in enumerate(SEAT_X):
        x *= side
        extrude(seat, CUSHION, x - 0.20, x + 0.20, place)
        lean = fold if k == 0 or fold < 25 else rng.uniform(-6, 8)
        hinge = place @ Matrix.Translation(Vector((0, 0.44, -0.22))) @ Matrix.Rotation(math.radians(lean), 4, "X") @ Matrix.Translation(Vector((0, -0.44, 0.22)))
        extrude(seat, BACK, x - 0.195, x + 0.195, hinge)
        extrude(trim, COVER, x - 0.15, x + 0.15, hinge)
    for x in (SEAT_X[0] - 0.215, (SEAT_X[0] + SEAT_X[1]) / 2, SEAT_X[1] + 0.215):
        dark.bar(place @ Vector((side * x, 0.64, -0.22)), place @ Vector((side * x, 0.64, 0.16)), 0.05, 0.04)
        dark.bar(place @ Vector((side * x, 0.36, -0.16)), place @ Vector((side * x, 0.64, -0.12)), 0.04, 0.03, up=Vector((0, 0, 1)))
    for x in (SEAT_X[0], SEAT_X[1]):
        dark.bar(place @ Vector((side * x, 0.0, -0.10)), place @ Vector((side * x, 0.36, 0.02)), 0.05, 0.05, up=Vector((0, 0, 1)))


def torn_ramp(inner, dark, carpet, a, b):
    """뜯겨 내려온 바닥판. 가운데가 꺾이고 비틀렸으며 옆과 끝은 들쭉날쭉하다. 밟는 높이는 충돌(곧은 판)과 5cm 안에서만 다르다."""
    rng = random.Random(6127)
    up = (b - a).cross(Vector((1, 0, 0))).normalized()
    up = up if up.y > 0 else -up
    cols, n = (-1.0, -0.62, -0.2, 0.22, 0.6, 1.0), 9
    tip = [rng.uniform(0.80, 1.0) for _ in cols]
    half = [[0.78 if i == 0 else rng.uniform(0.66, 0.84) for i in range(n)] for _ in (0, 1)]

    def spot(i, c, lift):
        """i번째 줄, 옆 자리 c(-1~1)의 점. lift = 판 윗면에서 잰 높이."""
        k = i / (n - 1) * tip[cols.index(c)]
        fold = 0.045 - 0.09 * abs(k - 0.45) / 0.55            # 가운데가 솟고 양 끝이 처진다
        twist = 0.04 * c * (k - 0.35)
        return a.lerp(b, k) + Vector((c * half[c > 0][i], 0, 0)) + up * (0.06 + (fold + twist if i else 0) + lift)

    def sheet(part, lift, keep_cols, last, out, tile):
        rows = [[spot(i, c, lift) for c in keep_cols] for i in range(last)]
        part.grid(rows, lambda i, j, c: (rows[i][j].x / tile, rows[i][j].z / tile), smooth=False, out=lambda p: out)
    sheet(dark, 0.0, cols, n, up, 1.8)
    sheet(inner, -0.07, cols, n, -up, 1.8)
    sheet(carpet, 0.012, cols[1:], 5, up, 0.9)                # 깔개는 가운데 꺾인 데까지만 붙어 있다
    for side, c in ((-1, -1.0), (1, 1.0)):                    # 옆면
        rows = [[spot(i, c, 0.0), spot(i, c, -0.07)] for i in range(n)]
        dark.grid(rows, lambda i, j, k: (i / 4, j * 0.05), smooth=False, out=lambda p: Vector((side, 0, 0)))
    rows = [[spot(n - 1, c, lift) for c in cols] for lift in (0.0, -0.07)]
    dark.grid(rows, lambda i, j, k: (j / 4, i * 0.05), smooth=False, out=lambda p: b - a)
    for i in range(1, n - 1, 2):                              # 판 밑을 가로지르던 뼈대가 옆으로 삐져나왔다
        l, r = spot(i, -1.0, -0.10), spot(i, 1.0, -0.10)
        l.x -= rng.uniform(0.0, 0.22)
        r.x += rng.uniform(0.0, 0.22)
        l.y += rng.uniform(-0.05, 0.02)
        inner.bar(l, r, 0.07, 0.07)


def cabin(parts, col, brk, end, wins, matrix, inward, taken):
    """객실 안: 바닥과 깔개, 벽판과 창 안틀, 머리 위 짐칸, 줄지은 좌석, 끝 벽. taken = 수거 물건이 놓인 (옆, z)."""
    inner, dark, trim, seat, carpet = parts
    marks = [p.mark() for p in parts]
    col_mark = col.mark()
    rng = random.Random(4409 + int(brk * 10))
    start = brk + inward * 0.2
    lined = brk + inward * 1.9                              # 여기까지는 벽판이 뜯겨 뼈대가 보인다

    def half_at(z, lift=0.0):
        cy, rr = intact.fuse_at(z)
        return math.sqrt(max(0.01, (rr - 0.12) ** 2 - (CY + cy - FLOOR_Y + 0.16 - lift) ** 2))

    lo, hi = min(start, end), max(start, end)
    z = lo
    while z < hi - 0.01:                                    # 꼬리와 기수로 갈수록 좁아지는 동체 안에 맞춘다
        e = min(z + 1.6, hi)
        half = min(half_at(z), half_at(e))
        dark.bar((0, FLOOR_Y - 0.08, z), (0, FLOOR_Y - 0.08, e), half * 2, 0.16, tile=1.8)
        z = e

    # 깔개: 절단부 쪽 끝은 들쭉날쭉하게 찢겼다
    cols = [-1.0, -0.6, -0.25, 0.1, 0.45, 0.8, 1.0]
    length = abs(end - start)
    steps = max(2, int(length / 1.4))
    rows = []
    for i in range(steps + 1):
        zz = start + inward * (0.7 + (length - 0.7) * i / steps)
        rows.append([Vector((c * (half_at(zz) + 0.16), FLOOR_Y + (0.05 if abs(c) == 1.0 else 0.014), zz + (inward * rng.uniform(-0.5, 0.7) if i == 0 else 0))) for c in cols])
    carpet.grid(rows, lambda i, j, c: (rows[i][j].x / 0.9, rows[i][j].z / 0.9), smooth=False, out=lambda p: Vector((0, 1, 0)))

    # 벽판. 창이 있는 칸은 비우고 안쪽으로 좁아지는 창틀을 끼운다.
    zs = sorted({round(v, 4) for w in wins for v in (w, w + skin.WIN_W)} | {round(lined, 4), round(end, 4)}
                | {round(v, 4) for v in (14.6, 15.6, -10.8) if lo < v < hi}, key=lambda v: v * inward)
    zs = [v for v in zs if (v - lined) * inward >= -1e-4 and (end - v) * inward >= -1e-4]
    first, last = ANGLES.index(-36), ANGLES.index(216)
    cols = list(range(first, last + 1))

    def wall(z, j, off):
        cy, rr = intact.fuse_at(z)
        return at(ANGLES[j], rr - off, z, cy)
    torn = [inward * rng.uniform(-0.45, 0.25) for _ in cols]
    rows = [[wall(v, j, LINER) + Vector((0, 0, torn[k] if i == 0 else 0)) for k, j in enumerate(cols)] for i, v in enumerate(zs)]

    def is_window(i, k):
        a, b = sorted((zs[i], zs[i + 1]))
        return cols[k] in WIN_LEFT and any(abs(a - w) < 1e-3 and abs(b - w - skin.WIN_W) < 1e-3 for w in wins)

    def low(k):
        return ANGLES[cols[k]] < -6 or ANGLES[cols[k]] >= 186

    def inside(p):
        return -Vector((p.x, p.y - CY - intact.fuse_at(p.z)[0], 0))

    def wall_uv(i, j, c):
        return rows[i][j].z / 1.5, ANGLES[cols[j]] / 50.0
    trim.grid(rows, wall_uv, keep=lambda i, k: not is_window(i, k) and not low(k), out=inside)
    carpet.grid(rows, wall_uv, keep=lambda i, k: low(k), out=inside)
    for i in range(len(zs) - 1):
        for k in range(len(cols) - 1):
            if not is_window(i, k):
                continue
            j = cols[k]
            o = [rows[i][k], rows[i][k + 1], rows[i + 1][k + 1], rows[i + 1][k]]
            deep = [wall(zs[i], j, 0.05), wall(zs[i], j + 1, 0.05), wall(zs[i + 1], j + 1, 0.05), wall(zs[i + 1], j, 0.05)]
            mid = sum(deep, Vector()) / 4
            deep = [mid + (p - mid) * 0.86 for p in deep]
            for e in range(4):
                f = (e + 1) % 4
                quad = [o[e], o[f], deep[f], deep[e]]
                if (quad[1] - quad[0]).cross(quad[2] - quad[0]).dot(mid - (quad[0] + quad[1]) / 2) < 0:
                    quad.reverse()
                trim.face(quad, [(0, 0), (.2, 0), (.2, .1), (0, .1)])

    # 벽판 이음매: 창 두 칸마다 얇은 세로 줄
    for n, w in enumerate(sorted(wins, key=lambda v: v * inward)):
        z = w - (skin.WIN_PITCH - skin.WIN_W) / 2
        if n % 2 or (z - lined) * inward < 0.3 or (end - z) * inward < 0.3:
            continue
        for side in (0, 1):
            angs = (-6, 10, 26, 40)
            cy, rr = intact.fuse_at(z)
            pts = [at(a if side == 0 else 180 - a, rr - LINER - 0.004, z, cy) for a in angs]
            for a, b in zip(pts, pts[1:]):
                dark.bar(a, b, 0.012, 0.014, up=Vector((-1 if side == 0 else 1, 0, 0)))

    # 머리 위 짐칸: 배가 둥근 상자. 하나씩 처지거나 떨어져 나갔다.
    for side in (1, -1):
        a = lined + inward * (0.1 if side > 0 else 0.5)
        n = 0
        while (end - a) * inward > 1.5:
            b = a + inward * 1.44
            cy, rr = (min(intact.fuse_at(v)[0] for v in (a, b)), min(intact.fuse_at(v)[1] for v in (a, b)))
            n += 1
            if not (n == 2 and side < 0):
                drop = 0.09 if n % 4 == 1 else 0.0
                top = CY + cy + 1.36 * rr / R
                x_out = math.sqrt(max(0.1, (rr - 0.18) ** 2 - (top - 0.42 - CY - cy) ** 2))
                x_top = math.sqrt(max(0.1, (rr - 0.18) ** 2 - (top - CY - cy) ** 2))
                prof = [(x_out, top - 0.44), (1.05, top - 0.50), (0.84, top - 0.42), (0.72, top - 0.26), (0.72, top - 0.10), (0.80, top), (x_top, top)]
                tip = Matrix.Translation(Vector((0, -drop, 0))) if drop else Matrix.Identity(4)
                rows = [[tip @ Vector((side * x, y, v)) for x, y in prof] for v in (a, b - inward * 0.02)]
                mid = Vector((side * 1.1, top - 0.24, 0))
                bins = rows
                fresh = trim.mark()
                trim.grid(rows, lambda i, j, c: (bins[i][j].z / 1.5, j / 6), out=lambda p: Vector((p.x - mid.x, p.y - mid.y, 0)), weld=True)
                trim.crease(fresh)
                for row, sgn in ((rows[0], -inward), (rows[1], inward)):
                    q = list(row)
                    if (q[1] - q[0]).cross(q[2] - q[0]).z * sgn < 0:
                        q.reverse()
                    trim.face(q, [(v.x, v.y) for v in q])
                # 손잡이
                m = (a + b) / 2
                dark.bar((side * 0.712, top - 0.28 - drop, m - 0.07), (side * 0.712, top - 0.28 - drop, m + 0.07), 0.02, 0.05)
            a = b + inward * 0.03

    # 천장 가운데의 불 꺼진 등판과, 절단부에서 늘어진 배관
    z = lined + inward * 0.3
    while (end - z) * inward > 1.3:
        cy, rr = intact.fuse_at(z + inward * 1.2)
        y = CY + cy + rr - LINER - 0.05
        dark.bar((0, y, z), (0, y, z + inward * 1.2), 0.40, 0.02)
        trim.bar((0, y - 0.012, z + inward * 0.02), (0, y - 0.012, z + inward * 1.18), 0.34, 0.02)
        z += inward * 1.32
    dark.bar((0.35, 3.72, start + inward * 0.1), (0.35, 3.74, lined + inward * 0.5), 0.10, 0.08)
    dark.bar((-0.30, 3.52, start - inward * 0.3), (-0.30, 3.76, lined + inward * 0.4), 0.06, 0.06)

    # 좌석: 모두 기수를 본다. 절단부에 가까울수록 많이 부서졌다.
    runs = {1: [], -1: []}
    z = lined - inward * 0.2
    n = 0
    while (end - z) * inward > 0.75:
        for side in (1, -1):
            n += 1
            near = max(0.0, 1 - abs(z - brk) / 6.0)
            if any(side * x > 0 and abs(z - tz) < 0.95 for x, tz in taken) or half_at(z) < 1.28:
                continue
            runs[side].append(z)
            if rng.random() < 0.08 + 0.22 * near:            # 바닥에서 뜯겨 통째로 앞으로 엎어진 좌석
                seat_row(seat, trim, dark, side, z - 0.18, rng.uniform(-4, 30), rng.uniform(38, 62), rng)
                continue
            fold = rng.uniform(35, 72) if rng.random() < 0.16 + 0.3 * near else rng.uniform(-5, 4)
            seat_row(seat, trim, dark, side, z + rng.uniform(-0.03, 0.03), fold, rng.uniform(-9, 9) * near, rng)
        z += inward * SEAT_PITCH

    # 좌석의 충돌. 줄 사이 틈에 몸이 끼지 않게 이어진 줄은 한 덩어리로 막는다. 높이는 팔걸이까지만 두어
    # 좌석 너머의 물건을 겨눌 수 있게 한다(천장이 낮아 그 위로는 올라서지 못한다).
    for side, zs_run in runs.items():
        zs_run.sort()
        while zs_run:
            k = 1
            while k < len(zs_run) and zs_run[k] - zs_run[k - 1] < SEAT_PITCH * 1.5:
                k += 1
            mid = side * (AISLE + 1.66) / 2
            col.bar((mid, FLOOR_Y + 0.40, zs_run[0] - 0.40), (mid, FLOOR_Y + 0.40, zs_run[k - 1] + 0.30), 1.66 - AISLE, 0.80)
            del zs_run[:k]

    # 끊어진 바닥이 앞으로 꺾여 내려온 경사판. 바닥이 땅보다 0.95m 높아 이것이 없으면 점프로도 겨우 올라선다.
    a, b = Vector((0, FLOOR_Y - 0.06, start + inward * 0.04)), Vector((0, 0.0, start - inward * 2.7))
    col.bar(a, a.lerp(b, 1.3), 1.56, 0.12)                    # 충돌은 땅속까지 이어 끝에 턱이 생기지 않게 한다
    torn_ramp(inner, dark, carpet, a, b)

    # 끝 벽의 충돌
    cy, rr = intact.fuse_at(end)
    pts = [at(a_, rr - 0.05, end, cy) for a_ in ANGLES]
    if (pts[1] - pts[0]).cross(pts[9] - pts[0]).z * -inward < 0:
        pts.reverse()
    col.face(pts, [(0, 0)] * len(pts))
    col.move(col_mark, matrix)

    # 끝 벽과 문
    cy, rr = intact.fuse_at(end)
    pts = [at(a, rr - 0.09, end, cy) for a in ANGLES]
    if (pts[1] - pts[0]).cross(pts[9] - pts[0]).z * -inward < 0:
        pts.reverse()
    trim.face(pts, [(p.x / 1.5, p.y / 1.5) for p in pts])
    z = end - inward * 0.02
    top = FLOOR_Y + min(1.98, CY + cy + rr - 0.35 - FLOOR_Y)
    dark.bar((0, FLOOR_Y, z), (0, top, z), 0.86, 0.04, up=Vector((0, 0, 1)))
    trim.bar((0, FLOOR_Y + 0.03, z - inward * 0.015), (0, top - 0.03, z - inward * 0.015), 0.80, 0.05, up=Vector((0, 0, 1)))
    dark.bar((0.27, FLOOR_Y + 0.98, z - inward * 0.05), (0.33, FLOOR_Y + 0.98, z - inward * 0.05), 0.05, 0.03)
    for part, m in zip(parts, marks):
        part.move(m, matrix)


def scraps(hull, inner, rng):
    """절단부 둘레에 떨어진 겉면 조각 8장. 안쪽 면이 보이게 뒤집힌 것도 있다."""
    for k in range(8):
        cx, cz = rng.uniform(-6.5, 5.0), rng.uniform(-3.5, 6.0)
        w, d = rng.uniform(0.8, 2.0), rng.uniform(0.7, 1.6)
        n = 11
        rim = []
        for i in range(n):
            a = math.tau * i / n
            q = rng.uniform(0.62, 1.12)
            rim.append((math.copysign(abs(math.cos(a)) ** 0.7, math.cos(a)) * w / 2 * q,
                        math.copysign(abs(math.sin(a)) ** 0.7, math.sin(a)) * d / 2 * q))
        u0, v0 = rng.uniform(160, 900), rng.uniform(150, 420)
        bend = rng.uniform(0.10, 0.22)
        m = (Matrix.Translation(Vector((cx, 0.10, cz))) @ Matrix.Rotation(rng.uniform(0, math.tau), 4, "Y")
             @ Matrix.Rotation(rng.uniform(-0.12, 0.12), 4, "X"))
        flip = k % 3 == 1

        def P(p, lift):
            return m @ Vector((p[0], bend * (1 - (2 * p[1] / d) ** 2) + lift, p[1]))
        for i in range(n):
            j = (i + 1) % n
            tri = [(0, 0), rim[j], rim[i]]
            uv = [atlas(u0 + p[0] * 100, v0 + p[1] * 110) for p in tri]
            uv2 = [(p[0] / 1.6, p[1] / 1.6) for p in tri]
            up_part, up_uv, dn_part, dn_uv = (inner, uv2, hull, uv) if flip else (hull, uv, inner, uv2)
            up_part.face([P(p, 0.02) for p in tri], up_uv, True)
            dn_part.face([P(p, 0.0) for p in reversed(tri)], list(reversed(dn_uv)), True)


def soot(rng):
    part = Build("airliner_soot")
    for (cx, cy, cz, radius) in ((0.4, 0.015, 1.6, 4.4), (-4.5, 0.012, 4.6, 2.2), (-5.2, 0.018, -1.4, 3.0)):
        rim = [(cx + math.cos(math.tau * i / 20) * r, cz + math.sin(math.tau * i / 20) * r)
               for i in range(20) for r in (radius * rng.uniform(0.6, 1.3),)]
        for i in range(20):
            j = (i + 1) % 20
            tri = [(cx, cz), rim[j], rim[i]]
            part.face([Vector((x, cy, z)) for x, z in tri], [(x / 2.6, z / 2.6) for x, z in tri])
    return part


def cockpit(window, matrix):
    """조종석 유리. 온전한 기체와 같은 자리에 살짝 띄운다."""
    start = window.mark()
    for side in (0, 180):
        for pane in intact.COCKPIT:
            rows = [[p + Vector((0, CY, 0)) for p in row] for row in intact.cockpit_grid(pane, side, 0.03)]
            window.grid(rows, lambda i, j, c: (i / 4, j / 5), out=lambda p: Vector((p.x, p.y - CY, 0.3)))
    window.move(start, matrix)


def copy_solid(col, part, start):
    """part에서 start 뒤에 더한 면을 그대로 충돌 쪽에 옮긴다."""
    part.bm.verts.index_update()
    twins = {}
    for f in list(part.bm.faces):
        if all(v.index >= start for v in f.verts):
            for v in f.verts:
                if v.index not in twins:
                    twins[v.index] = col.bm.verts.new(v.co)
            col.bm.faces.new([twins[v.index] for v in f.verts])


def shell_solid(col, brk, inward, stops, end, matrix):
    """걸어 들어가는 동체의 충돌 껍질. 바깥 면은 겉면, 안쪽 면은 벽판과 같은 자리이고 창은 막는다."""
    line = TEARS[brk]
    clear = (max(line) if inward > 0 else min(line)) + inward * 0.1

    def rows(off, limit):
        zs = [None, clear] + [z for z in stops if (z - clear) * inward > 0.2 and (limit - z) * inward > 0.05] + [limit]
        out = []
        for z in zs:
            row = []
            for j, a in enumerate(ANGLES):
                zz = line[j] if z is None else z
                cy, rr = intact.fuse_at(zz)
                row.append(at(a, max(0.02, rr - off), zz, cy))
            out.append(row)
        return out

    def outward_of(p):
        return Vector((p.x, p.y - CY - intact.fuse_at(p.z)[0], 0))
    start = col.mark()
    skin_rows, liner = rows(0.0, stops[-1]), rows(LINER, end)
    col.grid(skin_rows, lambda i, j, c: (0, 0), out=outward_of, weld=True)
    col.grid(liner, lambda i, j, c: (0, 0), out=lambda p: -outward_of(p), weld=True)
    n = len(ANGLES)
    for j in range(n):                                       # 찢어진 끝의 두께
        k = (j + 1) % n
        q = [skin_rows[0][j], skin_rows[0][k], liner[0][k], liner[0][j]]
        if (q[1] - q[0]).cross(q[2] - q[0]).z * inward > 0:
            q.reverse()
        col.face(q, [(0, 0)] * 4)
    col.move(start, matrix)


def build():
    hull, dark, inner, window, trim, seat, carpet = (
        Build("airliner_" + n) for n in ("hull", "dark", "inner", "window", "trim", "seat", "carpet"))
    col = Build("airliner_col")                             # 눈에 안 보이는 충돌 모델. 따로 내보낸다
    rng = random.Random(78211)
    zs = stations(1.6, 20.95, skin.FRONT_WIN, [2.0, 2.4, 2.8, 14.6, 15.6, 16.0, 16.6, 17.4, 18.1, 18.7, 19.2, 19.65, 20.0, 20.3, 20.55, 20.75, 20.88])
    shell(hull, inner, window, rng, skin.FRONT, FRONT_BREAK, +1, zs, skin.FRONT_WIN, FRONT, 16.0)
    zs = stations(-17.2, -0.6, skin.REAR_WIN, [-1.0, -1.5, -2.0, -12.0, -13.0, -14.0, -15.0, -16.0, -16.6])
    shell(hull, inner, window, rng, skin.REAR, REAR_BREAK, -1, zs, skin.REAR_WIN, REAR, -13.0)
    cockpit(window, FRONT)
    shell_solid(col, FRONT_BREAK, +1, [14.6, 15.6, 16.6, 17.4, 18.1, 18.7, 19.2, 19.65, 20.0, 20.3, 20.55, 20.75, 20.95], 16.0, FRONT)
    shell_solid(col, REAR_BREAK, -1, [-6.0, -8.4, -10.8, -13.0, -15.0, -16.6, -17.2], REAR_WALL, REAR)
    solid, bones = hull.mark(), dark.mark()
    wings(hull, dark, rng)
    tail(hull)
    copy_solid(col, dark, bones)
    engine(hull, dark, Matrix.Translation(Vector((7.6, 1.02, 6.6))), False, rng)
    engine(hull, dark, Matrix.Translation(Vector((-4.3, 0.95, 4.6))) @ Matrix.Rotation(math.radians(50.0), 4, "Y")
           @ Matrix.Rotation(math.radians(8.0), 4, "Z"), True, rng)
    copy_solid(col, hull, solid)
    # 수거 물건 자리는 AirlinerWreck.BuildSalvagePoints와 같다(뒤쪽은 뒤쪽 동체 기준 좌표).
    parts = (inner, dark, trim, seat, carpet)
    cabin(parts, col, FRONT_BREAK, 16.0, skin.FRONT_WIN, FRONT, +1, ((-1.15, 11.0), (1.15, 6.0), (-1.40, 2.9), (-1.25, 5.6)))
    cabin(parts, col, REAR_BREAK, REAR_WALL, skin.REAR_WIN, REAR, -1, ((1.10, -3.0), (-1.12, -9.0), (-1.15, -7.3), (1.25, -8.3)))
    scraps(hull, inner, rng)
    return [p.finish() for p in (hull, dark, inner, window, soot(rng), trim, seat, carpet, col)]


def main():
    mg.reset_scene()
    *objs, solid = build()
    tris = {o.name: len(o.data.polygons) for o in objs}
    lo, hi = mg.union_bbox(objs)
    assert sum(tris.values()) <= TRI_LIMIT, tris
    assert lo.y > -0.15 and 9.3 < hi.y < 9.9, (lo, hi)
    assert lo.x + hi.x < 0, "뜯긴 왼쪽 날개 쪽(-X)이 더 멀어야 AirlinerWreck과 OpeningSequence가 좌우를 알아본다"
    out = os.path.join(mg.MODELS_DIR, "airliner_wreck_a.obj")
    mg.export_obj(objs, out)
    mg.inject_usemtl(out)
    print("OK tris", sum(tris.values()), tris, "lo", [round(v, 2) for v in lo], "hi", [round(v, 2) for v in hi])
    out = os.path.join(mg.MODELS_DIR, "airliner_wreck_col.obj")
    mg.export_obj([solid], out)
    print("OK col tris", len(solid.data.polygons))
    solid.hide_render = True
    return objs


if __name__ == "__main__":
    main()
