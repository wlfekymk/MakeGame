#!/usr/bin/env python3
"""
airliner_intact_a - 오프닝(불시착)에서 날아가는 온전한 여객기.

    python3 Tools/blender/units/airliner_intact.py

해변 잔해(airliner.py)와 같은 기체로 보여야 하므로 동체 지름, 기수·꼬리 위치, 흰 바탕에 빨간 띠를
그대로 맞춘다. 좌표도 잔해와 같다(+Z = 기수, +Y = 위). 다만 원점은 지면이 아니라 **동체 중심축**이다.
날아다니는 물체라 접지 정렬을 하면 회전축이 배 밑으로 내려가 기울 때 어색해진다.
그래서 접지를 강제하는 mg.enforce_contract_group은 쓰지 않고, 여기서 삼각형 수와 크기를 따로 검사한다.

오브젝트 5개 = 런타임 머티리얼 5개 (순서가 곧 서브메시 순서):
  intact_hull / intact_metal / intact_dark / intact_stripe / intact_window
난수를 쓰지 않으므로 다시 구워도 같은 파일이 나온다. 좌우 대칭이라 임포터의 X 반전에도 안전하다.
"""

import math
import os
import sys

_UNITS_DIR = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(_UNITS_DIR))

import mgbuild as mg  # noqa: E402
import bmesh  # noqa: E402
import bpy  # noqa: E402
from mathutils import Vector  # noqa: E402

R = 1.95           # 동체 반지름(잔해와 같다)
SIDES = 28
TRI_LIMIT = 14000  # mg.TRI_BUDGET["hero"](20000) 안쪽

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


def loft(bm, loops, close=True, caps=True, smooth=True):
    """같은 정점 수의 고리들을 이어 붙인다. 법선은 마지막에 한 번에 바깥으로 맞춘다."""
    vs = [[bm.verts.new(p) for p in loop] for loop in loops]
    n = len(vs[0])
    faces = []
    for a, b in zip(vs, vs[1:]):
        for i in range(n if close else n - 1):
            f = bm.faces.new((a[i], a[(i + 1) % n], b[(i + 1) % n], b[i]))
            f.smooth = smooth
            faces.append(f)
    if caps:
        for loop in (vs[0], vs[-1]):
            faces.append(bm.faces.new(loop))
    bmesh.ops.recalc_face_normals(bm, faces=faces)


def tube(bm, rings, sides=SIDES, caps=True):
    """rings = [(x, y, z, 반지름)] - Z축 방향 튜브."""
    loft(bm, [[(x + math.cos(math.tau * i / sides) * r, y + math.sin(math.tau * i / sides) * r, z)
               for i in range(sides)] for x, y, z, r in rings], caps=caps)


# 두께 1, 시위 1의 날개 단면(앞전 0 → 뒷전 1, 위쪽 먼저).
AIRFOIL = [(0.0, 0.0), (0.03, 0.26), (0.12, 0.46), (0.30, 0.54), (0.55, 0.42), (0.80, 0.20), (1.0, 0.03),
           (1.0, -0.03), (0.80, -0.12), (0.55, -0.26), (0.30, -0.36), (0.12, -0.32), (0.03, -0.18)]


def wing(bm, stations, vertical=False):
    """stations = [(뻗은 거리, 높이, 앞전 z, 시위, 두께)]. vertical이면 수직 꼬리날개(뻗은 거리 = 높이)."""
    loops = []
    for span, height, lead, chord, thick in stations:
        loop = []
        for c, t in AIRFOIL:
            z = lead - c * chord
            loop.append((t * thick, span, z) if vertical else (span, height + t * thick, z))
        loops.append(loop)
    loft(bm, loops)


def main_wing(side):
    return [(side * 1.2, -0.95, 8.6, 7.4, 0.95), (side * 5.6, -0.62, 5.6, 4.9, 0.62),
            (side * 11.5, -0.18, 1.9, 3.3, 0.38), (side * 16.6, 0.25, -1.3, 1.9, 0.20)]


ENGINE_X, ENGINE_Y, ENGINE_Z = 5.9, -1.85, 6.4   # 엔진 중심(왼쪽은 -X). OpeningEffects의 불 위치와 같은 값이다.


def build_hull():
    bm = bmesh.new()
    tube(bm, [(0, y, z, r) for z, y, r in FUSE])
    for s in (1, -1):
        wing(bm, main_wing(s))
        # 날개 끝 윙렛
        wing(bm, [(s * 16.5, 0.22, -1.25, 1.9, 0.18), (s * 17.0, 1.0, -1.9, 1.35, 0.13), (s * 17.25, 2.0, -2.7, 0.7, 0.08)])
        # 수평 꼬리날개
        wing(bm, [(s * 0.4, 0.95, -12.6, 3.6, 0.40), (s * 6.4, 1.35, -15.6, 1.6, 0.18)])
    # 수직 꼬리날개(잔해처럼 높이 7.5m)
    wing(bm, [(1.3, 0, -10.2, 5.8, 0.50), (3.4, 0, -12.2, 4.4, 0.42), (7.55, 0, -15.4, 2.3, 0.26)], vertical=True)
    # 날개와 동체가 만나는 배 밑 덮개
    loft(bm, [[(math.cos(math.tau * i / 16) * w, -1.35 + math.sin(math.tau * i / 16) * h, z) for i in range(16)]
              for z, w, h in ((0.4, 0.3, 0.2), (2.2, 1.65, 0.75), (7.0, 1.75, 0.8), (9.4, 1.2, 0.55), (10.6, 0.3, 0.2))])
    return bm, "intact_hull", 3.0


def build_metal():
    bm = bmesh.new()
    for s in (1, -1):
        x, y, z = s * ENGINE_X, ENGINE_Y, ENGINE_Z
        # 앞이 뚫린 엔진 덮개: 바깥 껍질에서 입술을 돌아 안쪽으로 들어간다.
        tube(bm, [(x, y, z - 2.3, 0.62), (x, y, z - 1.2, 0.92), (x, y, z + 0.4, 1.08), (x, y, z + 1.5, 1.04),
                  (x, y, z + 1.85, 0.95), (x, y, z + 1.80, 0.86), (x, y, z + 1.2, 0.83)], sides=24, caps=False)
        # 날개에 매단 기둥
        wing(bm, [(y + 0.9, 0, z + 0.9, 3.4, 0.22), (y + 1.55, 0, z + 0.3, 3.6, 0.22)], vertical=True)
        for v in list(bm.verts)[-26:]:
            v.co.x += x
    return bm, "intact_metal", 1.8


def build_dark():
    bm = bmesh.new()
    for s in (1, -1):
        x, y, z = s * ENGINE_X, ENGINE_Y, ENGINE_Z
        tube(bm, [(x, y, z + 1.15, 0.84), (x, y, z + 1.20, 0.30), (x, y, z + 1.55, 0.05)], sides=24)
        tube(bm, [(x, y, z - 2.25, 0.60), (x, y, z - 2.6, 0.40), (x, y, z - 3.2, 0.10)], sides=16)
        # 팬 날개: 정면에서 엔진이 납작한 원판으로 보이지 않게 한다.
        for i in range(14):
            a = math.tau * i / 14
            u = Vector((math.cos(a), math.sin(a), 0))
            w = Vector((-math.sin(a), math.cos(a), 0)) * 0.07
            c = Vector((x, y, z + 1.27))
            loft(bm, [[c + u * 0.24 - w, c + u * 0.24 + w + Vector((0, 0, 0.08)), c + u * 0.24 + w],
                      [c + u * 0.80 - w * 1.6, c + u * 0.80 + w * 1.6 + Vector((0, 0, 0.10)), c + u * 0.80 + w * 1.6]],
                 smooth=False)
    return bm, "intact_dark", 1.8


def skin_patch(bm, z0, z1, a0, a1, lift, zs=1, angs=1):
    """동체 표면을 따라 얇게 덮는 판(각도는 +X에서 위쪽으로 잰 도)."""
    grid = []
    for iz in range(zs + 1):
        z = z0 + (z1 - z0) * iz / zs
        cy, r = fuse_at(z)
        row = []
        for ia in range(angs + 1):
            a = math.radians(a0 + (a1 - a0) * ia / angs)
            row.append(bm.verts.new((math.cos(a) * (r + lift), cy + math.sin(a) * (r + lift), z)))
        grid.append(row)
    for p, q in zip(grid, grid[1:]):
        for i in range(angs):
            f = bm.faces.new((p[i], p[i + 1], q[i + 1], q[i]))
            f.normal_update()
            mid = f.calc_center_median()
            if f.normal.dot(Vector((mid.x, mid.y - fuse_at(mid.z)[0], 0))) < 0:
                f.normal_flip()
            f.smooth = angs > 1


def build_stripe():
    bm = bmesh.new()
    for base in (0, 180):
        a = (-23, -9) if base == 0 else (189, 203)
        skin_patch(bm, -9.5, 16.0, a[0], a[1], 0.018, zs=20, angs=2)
    # 꼬리날개 빨간 부분(겉에 살짝 띄운다)
    wing(bm, [(4.6, 0, -13.05, 3.9, 0.43), (7.62, 0, -15.38, 2.36, 0.30)], vertical=True)
    # 윙렛 끝
    for s in (1, -1):
        wing(bm, [(s * 17.02, 1.05, -1.9, 1.4, 0.16), (s * 17.27, 2.03, -2.66, 0.78, 0.11)])
    return bm, "intact_stripe", 1.2


def build_window():
    bm = bmesh.new()
    for side in (0, 180):
        z = -7.6
        while z < 14.4:   # 승객 창
            a = (14, 25) if side == 0 else (155, 166)
            skin_patch(bm, z, z + 0.34, a[0], a[1], 0.022)
            z += 0.74
        for pane in COCKPIT:
            rows = [[bm.verts.new(p) for p in row] for row in cockpit_grid(pane, side, 0.03)]
            for p, q in zip(rows, rows[1:]):
                for i in range(len(p) - 1):
                    f = bm.faces.new((p[i], p[i + 1], q[i + 1], q[i]))
                    f.normal_update()
                    mid = f.calc_center_median()
                    if f.normal.dot(Vector((mid.x, mid.y - fuse_at(mid.z)[0], 0.3))) < 0:
                        f.normal_flip()
                    f.smooth = True
    return bm, "intact_window", 1.2


def main():
    mg.reset_scene()
    objs = []
    for bm, name, tile in (build_hull(), build_metal(), build_dark(), build_stripe(), build_window()):
        obj = mg.new_object(name, bm)
        mg.box_uv(obj, tile=tile)
        mg.triangulate(obj)
        objs.append(obj)
    tris = sum(len(o.data.polygons) for o in objs)
    lo, hi = mg.union_bbox(objs)
    assert tris <= TRI_LIMIT, tris
    assert abs(lo.x + hi.x) < 1e-3, "좌우 대칭이 깨졌다"
    assert 37.5 < hi.z - lo.z < 39.0 and 33.0 < hi.x - lo.x < 36.0, (lo, hi)
    for o in objs:
        assert not [p for p in o.data.polygons if p.area < 1e-9], o.name + ": 면적 0"
    out = os.path.join(mg.MODELS_DIR, "airliner_intact_a.obj")
    mg.export_obj(objs, out)
    mg.inject_usemtl(out)
    print("OK tris", tris, "size", [round(v, 2) for v in (hi - lo)])


if __name__ == "__main__":
    main()
