#!/usr/bin/env python3
"""
crash_*_a - 불시착 현장에 흩어진 짐과 기체 파편. 겉모습 전용(충돌 없음).

    python3 Tools/blender/units/crash_debris.py            # 모델 굽기
    python3 Tools/blender/units/crash_debris.py --preview /tmp/debris.png

좌표는 +Y = 위, 바닥이 y=0, 원점은 바닥 가운데다. 파일마다 오브젝트가 둘 이상이고 그 순서가 곧 서브메시 순서라
CrashDebris.cs의 표와 같아야 한다. 난수를 쓰지 않는다.
"""

import math
import os
import sys

_UNITS_DIR = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(_UNITS_DIR))

import mgbuild as mg  # noqa: E402
import bmesh  # noqa: E402
import bpy  # noqa: E402
from mathutils import Matrix, Vector  # noqa: E402

TRI_LIMIT = 1500


def box(bm, center, size, bevel=0.0, rot=None, segments=2):
    """모서리를 둥글린 상자."""
    tmp = bmesh.new()
    bmesh.ops.create_cube(tmp, size=1.0)
    bmesh.ops.scale(tmp, vec=size, verts=tmp.verts)
    if bevel:
        bmesh.ops.bevel(tmp, geom=tmp.edges[:], offset=bevel, segments=segments, profile=0.6, affect="EDGES")
    m = Matrix.Translation(center) @ (rot.to_4x4() if rot else Matrix.Identity(4))
    bmesh.ops.transform(tmp, matrix=m, verts=tmp.verts)
    merge(bm, tmp)


def merge(bm, tmp):
    mesh = bpy.data.meshes.new("tmp")
    tmp.to_mesh(mesh)
    tmp.free()
    bm.from_mesh(mesh)
    bpy.data.meshes.remove(mesh)


def cylinder(bm, a, b, radius, sides=8, radius2=None):
    """두 점을 잇는 원기둥."""
    a, b = Vector(a), Vector(b)
    tmp = bmesh.new()
    bmesh.ops.create_cone(tmp, cap_ends=True, segments=sides, radius1=radius, radius2=radius if radius2 is None else radius2,
                          depth=(b - a).length)
    m = Matrix.Translation((a + b) / 2) @ (b - a).to_track_quat("Z", "Y").to_matrix().to_4x4()
    bmesh.ops.transform(tmp, matrix=m, verts=tmp.verts)
    merge(bm, tmp)


def rx(deg):
    return Matrix.Rotation(math.radians(deg), 3, "X")


def ry(deg):
    return Matrix.Rotation(math.radians(deg), 3, "Y")


def rz(deg):
    return Matrix.Rotation(math.radians(deg), 3, "Z")


def seats():
    """뜯겨 나온 2인 좌석. 등받이 하나는 앞으로 꺾여 있다."""
    cloth, frame = bmesh.new(), bmesh.new()
    for i, (x, back) in enumerate(((-0.29, -14), (0.29, 38))):
        box(cloth, (x, 0.45, 0.02), (0.47, 0.16, 0.50), 0.05)
        r = rx(back)
        pivot = Vector((x, 0.50, -0.22))
        box(cloth, pivot + r @ Vector((0, 0.34, 0)), (0.46, 0.68, 0.13), 0.05, r)
        box(cloth, pivot + r @ Vector((0, 0.74, 0.02)), (0.32, 0.18, 0.12), 0.045, r)
    for x in (-0.56, 0.0, 0.56):
        box(frame, (x, 0.62, -0.02), (0.05, 0.05, 0.42), 0.015, segments=1)
        box(frame, (x, 0.50, -0.18), (0.045, 0.26, 0.05), 0.0)
    for z in (-0.16, 0.18):
        cylinder(frame, (-0.6, 0.34, z), (0.6, 0.34, z), 0.022, 6)
    for x in (-0.36, 0.36):
        cylinder(frame, (x, 0.34, 0.18), (x, 0.02, 0.24), 0.02, 6)
        cylinder(frame, (x, 0.34, -0.16), (x, 0.02, -0.26), 0.02, 6)
        box(frame, (x, 0.015, 0.0), (0.06, 0.03, 0.66), 0.0)
    return "crash_seats_a", [("seat_cloth", cloth), ("seat_frame", frame)]


def suitcase():
    """옆으로 누운 딱딱한 여행 가방. 세로 홈과 바퀴, 뽑힌 손잡이."""
    shell, trim = bmesh.new(), bmesh.new()
    box(shell, (0, 0.15, 0), (0.48, 0.28, 0.72), 0.07, segments=3)
    for x in (-0.15, -0.05, 0.05, 0.15):
        box(shell, (x, 0.295, 0), (0.045, 0.02, 0.60), 0.008, segments=1)
    box(trim, (0, 0.15, 0), (0.492, 0.022, 0.732), 0.008, segments=1)
    for x in (-0.18, 0.18):
        for y in (0.06, 0.24):
            cylinder(trim, (x - 0.02, y, -0.39), (x + 0.02, y, -0.39), 0.035, 10)
    for x in (-0.11, 0.11):
        cylinder(trim, (x, 0.23, 0.34), (x, 0.23, 0.66), 0.011, 6)
    cylinder(trim, (-0.13, 0.23, 0.66), (0.13, 0.23, 0.66), 0.018, 8)
    return "crash_suitcase_a", [("case_shell", shell), ("case_trim", trim)]


def folded(bm, center, size, yaw):
    """개어 놓은 옷. 접힌 쪽이 둥글고 윗면이 살짝 꺼진 납작한 덩어리."""
    tmp = bmesh.new()
    bmesh.ops.create_cube(tmp, size=1.0)
    bmesh.ops.subdivide_edges(tmp, edges=tmp.edges[:], cuts=2, use_grid_fill=True)
    sx, sy, sz = size
    for v in tmp.verts:
        x, y, z = v.co * 2
        k = 1 - 0.10 * (abs(x * z) ** 3)                    # 귀퉁이를 둥글린다
        puff = 1 - 0.35 * max(abs(x), abs(z)) ** 4           # 가장자리가 얇다
        v.co = Vector((x * k * sx / 2 * (1 - 0.06 * y * y), (y * puff + 0.10 * math.sin(3 * x + 2 * z)) * sy / 2 + sy / 2, z * k * sz / 2))
    for f in tmp.faces:
        f.smooth = True
    bmesh.ops.transform(tmp, matrix=Matrix.Translation(center) @ ry(yaw).to_4x4(), verts=tmp.verts)
    merge(bm, tmp)


def shirt(bm, center, size, height, yaw, seed):
    """던져진 반소매 옷. 몸통과 두 소매의 윤곽을 따라 펼친 천에 완만한 주름을 준다."""
    tmp = bmesh.new()
    # 아래에서 위로: (높이, 반폭). 소매는 위쪽 칸에서 옆으로 뻗는다.
    rows = [(-0.50, 0.27), (-0.38, 0.285), (-0.24, 0.27), (-0.10, 0.265), (0.03, 0.27), (0.12, 0.44), (0.24, 0.50), (0.36, 0.36), (0.44, 0.17)]
    n = 10
    grid = []
    for v, half in rows:
        row = []
        for i in range(n):
            u = (i / (n - 1) * 2 - 1)
            x = u * half
            z = v - (0.13 * max(0.0, abs(x) - 0.24) if v > 0.05 else 0) - (0.07 * (1 - (u * 1.4) ** 2) if v > 0.4 and abs(u) < 0.7 else 0)
            rim = max(abs(u) ** 6, (abs(v) * 2) ** 8 if v < 0 else (v / 0.44) ** 8)
            fold = 0.5 + 0.28 * math.sin(x * 19 + z * 7 + seed * 2.1) + 0.22 * math.sin(z * 11 - x * 6 + seed * 1.3)
            bend = 0.05 * math.sin(z * 5 + seed)               # 몸통이 살짝 휜다
            row.append(tmp.verts.new(((x + bend) * size, 0.004 + height * (0.22 + 0.78 * fold) * (1 - 0.9 * rim), -z * size)))
        grid.append(row)
    for a, b in zip(grid, grid[1:]):
        for i in range(n - 1):
            f = tmp.faces.new((a[i], a[i + 1], b[i + 1], b[i]))
            f.normal_update()
            if f.normal.y < 0:
                f.normal_flip()
            f.smooth = True
    bmesh.ops.transform(tmp, matrix=Matrix.Translation(center) @ ry(yaw).to_4x4(), verts=tmp.verts)
    merge(bm, tmp)


def open_case():
    """터져서 열린 가방과 쏟아진 옷가지."""
    shell, clothes = bmesh.new(), bmesh.new()
    for side, tilt in ((-1, 0), (1, 14)):
        r = rz(tilt)
        off = Vector((side * 0.27, 0.0, 0))
        for c, s in (((0, 0.02, 0), (0.50, 0.03, 0.74)), ((-0.24, 0.09, 0), (0.025, 0.16, 0.74)), ((0.24, 0.09, 0), (0.025, 0.16, 0.74)),
                     ((0, 0.09, -0.36), (0.50, 0.16, 0.025)), ((0, 0.09, 0.36), (0.50, 0.16, 0.025))):
            box(shell, off + r @ Vector(c), s, 0.008, r, segments=1)
    for x, y, z, sx, sy, sz, yaw in ((-0.36, 0.035, 0.17, 0.24, 0.055, 0.32, 6), (-0.35, 0.088, 0.16, 0.23, 0.05, 0.30, -9),
                                     (-0.17, 0.035, -0.17, 0.27, 0.06, 0.30, 84), (0.22, 0.075, 0.18, 0.30, 0.06, 0.26, -12)):
        folded(clothes, (x, y, z), (sx, sy, sz), yaw)
    shirt(clothes, (-0.30, 0.10, -0.16), 0.50, 0.11, 24, 1)       # 가방 안에 구겨진 옷
    shirt(clothes, (0.25, 0.08, -0.12), 0.52, 0.11, -70, 2)
    shirt(clothes, (0.66, 0.0, 0.34), 0.72, 0.07, 35, 3)          # 밖으로 쏟아진 옷
    shirt(clothes, (-0.72, 0.0, -0.32), 0.70, 0.07, -28, 4)
    return "crash_opencase_a", [("case_shell", shell), ("case_clothes", clothes)]


def duffel():
    """처진 천 가방."""
    cloth, strap = bmesh.new(), bmesh.new()
    rings = []
    for i in range(9):
        k = i / 8
        r = 0.17 * (0.55 + 0.45 * math.sin(math.pi * min(1, max(0, 0.08 + k * 0.84))) ** 0.5)
        rings.append([Vector((k * 0.66 - 0.33, max(0.0, 0.15 + math.sin(a) * r * (0.85 + 0.12 * math.sin(k * 9))),
                              math.cos(a) * r * 1.15)) for a in (math.tau * j / 12 for j in range(12))])
    vs = [[cloth.verts.new(p) for p in ring] for ring in rings]
    for a, b in zip(vs, vs[1:]):
        for j in range(12):
            cloth.faces.new((a[j], a[(j + 1) % 12], b[(j + 1) % 12], b[j])).smooth = True
    cloth.faces.new(vs[0])
    cloth.faces.new(vs[-1])
    for z in (-0.09, 0.09):
        pts = [Vector((-0.16 + 0.32 * k, 0.28 + 0.15 * math.sin(math.pi * k), z * (1 + 0.8 * math.sin(math.pi * k)))) for k in (i / 7 for i in range(8))]
        for a, b in zip(pts, pts[1:]):
            cylinder(strap, a, b, 0.013, 5)
    for x in (-0.18, 0.18):
        box(strap, (x, 0.155, 0), (0.04, 0.33, 0.40), 0.10, segments=2)
    return "crash_duffel_a", [("bag_cloth", cloth), ("bag_strap", strap)]


def sheet(bm, width, length, radius, bend, cut, thick=0.03):
    """동체 곡률로 휜 외피 조각. 가장자리는 찢어져 들쭉날쭉하고, cut(창 자리)은 비운다."""
    nx, nz = 14, 12
    top, low = [], []
    for iz in range(nz + 1):
        a_row, b_row = [], []
        for ix in range(nx + 1):
            u, w = ix / nx - 0.5, iz / nz - 0.5
            if ix in (0, nx):
                u += 0.045 * math.sin(iz * 2.7) + 0.02 * math.sin(iz * 5.3)
            if iz in (0, nz):
                w += 0.05 * math.sin(ix * 1.9 + 1) + 0.025 * math.sin(ix * 4.7)
            a = u * width / radius
            curl = bend * max(0.0, w - 0.18) ** 2
            n = Vector((math.sin(a), math.cos(a), 0))
            p = n * radius - Vector((0, radius * math.cos(width / radius / 2), 0)) + Vector((0, curl, w * length))
            a_row.append(bm.verts.new(p + n * thick))
            b_row.append(bm.verts.new(p))
        top.append(a_row)
        low.append(b_row)
    keep = lambda ix, iz: (ix, iz) not in cut
    for iz in range(nz):
        for ix in range(nx):
            if not keep(ix, iz):
                continue
            t, l = top, low
            bm.faces.new((t[iz][ix], t[iz + 1][ix], t[iz + 1][ix + 1], t[iz][ix + 1])).smooth = True
            bm.faces.new((l[iz][ix], l[iz][ix + 1], l[iz + 1][ix + 1], l[iz + 1][ix])).smooth = True
            for (dx, dz), (p, q) in (((-1, 0), ((0, 0), (1, 0))), ((1, 0), ((1, 1), (0, 1))), ((0, -1), ((0, 1), (0, 0))), ((0, 1), ((1, 0), (1, 1)))):
                jx, jz = ix + dx, iz + dz
                if 0 <= jx < nx and 0 <= jz < nz and keep(jx, jz):
                    continue
                a, b = (iz + p[0], ix + p[1]), (iz + q[0], ix + q[1])
                bm.faces.new((t[a[0]][a[1]], l[a[0]][a[1]], l[b[0]][b[1]], t[b[0]][b[1]]))
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context="VERTS")
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])


def hull_panel():
    """창 두 개가 뚫린 동체 외피 조각. 안쪽에 갈비뼈, 겉에 빨간 띠."""
    skin, ribs, stripe = bmesh.new(), bmesh.new(), bmesh.new()
    cut = {(ix, iz) for iz in (3, 8) for ix in (5, 6)} | {(ix, iz) for iz in (4, 9) for ix in (5, 6)}
    R, W, L = 1.95, 2.3, 2.6
    sheet(skin, W, L, R, 1.6, cut)
    base = R * math.cos(W / R / 2)
    for z in (-0.85, 0.05, 0.75):
        pts = [Vector((math.sin(a) * (R - 0.05), math.cos(a) * (R - 0.05) - base, z)) for a in (W / R * (i / 8 - 0.5) * 0.94 for i in range(9))]
        for a, b in zip(pts, pts[1:]):
            box(ribs, (a + b) / 2, ((b - a).length * 1.02, 0.09, 0.04), 0.0, rz(math.degrees(math.atan2((b - a).y, (b - a).x))))
    for i in range(3):
        a0, a1 = 0.27 + i * 0.07, 0.34 + i * 0.07
        vs = [stripe.verts.new((math.sin(a) * (R + 0.036), math.cos(a) * (R + 0.036) - base, z)) for z in (-1.18, 0.42) for a in (a0, a1)]
        stripe.faces.new((vs[0], vs[2], vs[3], vs[1]))
    return "crash_panel_a", [("panel_skin", skin), ("panel_ribs", ribs), ("panel_stripe", stripe)]


def cart():
    """넘어진 기내식 카트."""
    body, dark = bmesh.new(), bmesh.new()
    box(body, (0, 0.17, 0), (0.80, 0.30, 0.98), 0.025, segments=2)
    r = ry(-58)
    box(body, Vector((0.40, 0.17, 0.49)) + r @ Vector((-0.02, 0, 0.37)), (0.03, 0.28, 0.76), 0.008, r, segments=1)
    for y in (0.07, 0.15, 0.23):
        box(dark, (0.02, y, 0.495), (0.70, 0.012, 0.02), 0.0)
    box(dark, (0, 0.17, 0.485), (0.74, 0.25, 0.02), 0.0)
    for y in (0.06, 0.28):
        for z in (-0.40, 0.40):
            cylinder(dark, (-0.46, y - 0.018, z), (-0.46, y + 0.018, z), 0.055, 10)
    cylinder(dark, (0.43, 0.05, -0.46), (0.43, 0.29, -0.46), 0.014, 6)
    return "crash_cart_a", [("cart_body", body), ("cart_dark", dark)]


def wheel():
    """뜯긴 착륙 바퀴. 휠과 부러진 다리."""
    tyre, metal = bmesh.new(), bmesh.new()
    prof = [(0.30, -0.13), (0.42, -0.17), (0.50, -0.14), (0.53, -0.07), (0.53, 0.07), (0.50, 0.14), (0.42, 0.17), (0.30, 0.13)]
    n = 24
    vs = [[tyre.verts.new((math.cos(a) * r, 0.18 + h, math.sin(a) * r)) for r, h in prof] for a in (math.tau * i / n for i in range(n))]
    for i in range(n):
        for j in range(len(prof)):
            k = (j + 1) % len(prof)
            tyre.faces.new((vs[i][j], vs[i][k], vs[(i + 1) % n][k], vs[(i + 1) % n][j])).smooth = True
    bmesh.ops.recalc_face_normals(tyre, faces=tyre.faces[:])
    cylinder(metal, (0, 0.08, 0), (0, 0.27, 0), 0.31, 20)
    cylinder(metal, (0, 0.05, 0), (0, 0.40, 0), 0.09, 12)
    cylinder(metal, (0, 0.36, 0), (0.86, 0.16, 0.24), 0.055, 10)
    cylinder(metal, (0.12, 0.30, 0.02), (0.62, 0.10, 0.40), 0.028, 8)
    return "crash_wheel_a", [("wheel_tyre", tyre), ("wheel_metal", metal)]


BUILDERS = [seats, suitcase, open_case, duffel, hull_panel, cart, wheel]


def build(make):
    name, parts = make()
    objs = []
    for part, bm in parts:
        obj = mg.new_object(part, bm)
        mg.box_uv(obj, tile=0.8)
        mg.triangulate(obj)
        objs.append(obj)
    lo, hi = mg.union_bbox(objs)
    for o in objs:   # 바닥 가운데를 원점으로
        o.data.transform(Matrix.Translation((-(lo.x + hi.x) / 2, -lo.y, -(lo.z + hi.z) / 2)))
    tris = sum(len(o.data.polygons) for o in objs)
    assert tris <= TRI_LIMIT, (name, tris)
    print("OK", name, "tris", tris, "size", [round(v, 2) for v in (hi - lo)])
    return name, objs


def main():
    for make in BUILDERS:
        mg.reset_scene()
        name, objs = build(make)
        out = os.path.join(mg.MODELS_DIR, name + ".obj")
        mg.export_obj(objs, out)
        mg.inject_usemtl(out)


def preview(path):
    """모두 늘어놓고 한 장 그린다."""
    mg.reset_scene()
    colors = {"seat_cloth": (.03, .06, .16), "case_shell": (.45, .06, .04), "case_clothes": (.5, .42, .3), "bag_cloth": (.10, .13, .07),
              "panel_skin": (.8, .81, .82), "panel_stripe": (.42, .015, .01), "cart_body": (.45, .47, .5), "wheel_tyre": (.012, .012, .013)}
    for i, make in enumerate(BUILDERS):
        _, objs = build(make)
        for o in objs:
            m = bpy.data.materials.new(o.name)
            m.use_nodes = True
            b = m.node_tree.nodes["Principled BSDF"]
            b.inputs["Base Color"].default_value = (*colors.get(o.name.split(".")[0], (.12, .125, .13)), 1)
            b.inputs["Roughness"].default_value = .6
            o.data.materials.clear()
            o.data.materials.append(m)
            o.location = ((i % 4 - 1.5) * 2.5, 0, (i // 4) * -2.9)
            o.rotation_euler = (0, 0.5, 0)
    bpy.ops.mesh.primitive_plane_add(size=60, rotation=(-math.pi / 2, 0, 0))
    m = bpy.data.materials.new("g")
    m.use_nodes = True
    m.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (.42, .33, .2, 1)
    bpy.context.object.data.materials.append(m)
    s = bpy.context.scene
    sun = bpy.data.objects.new("s", bpy.data.lights.new("s", "SUN"))
    sun.data.energy = 3.5
    sun.rotation_mode = "QUATERNION"
    sun.rotation_quaternion = Vector((.5, -1, -.6)).to_track_quat("-Z", "Y")
    s.collection.objects.link(sun)
    s.world = bpy.data.worlds.new("w")
    s.world.use_nodes = True
    s.world.node_tree.nodes["Background"].inputs[0].default_value = (.5, .6, .75, 1)
    cam = bpy.data.objects.new("c", bpy.data.cameras.new("c"))
    s.collection.objects.link(cam)
    eye = Vector((0, 4.6, 6.6))
    back = (eye - Vector((0, 0.1, -1.6))).normalized()
    side = Vector((0, 1, 0)).cross(back).normalized()
    cam.matrix_world = Matrix((side, back.cross(side), back)).transposed().to_4x4()
    cam.location = eye
    cam.data.lens = 28
    s.camera = cam
    s.render.engine = "CYCLES"
    s.cycles.samples = 24
    s.cycles.use_denoising = True
    s.render.resolution_x, s.render.resolution_y = 1280, 720
    s.render.filepath = path
    bpy.ops.render.render(write_still=True)


if __name__ == "__main__":
    if "--preview" in sys.argv:
        preview(sys.argv[sys.argv.index("--preview") + 1])
    else:
        main()
