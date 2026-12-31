"""섬 생물의 먼 모델과 작은 생물 모델을 만든다. Unity 불필요, Blender(bpy)만 쓴다.

  python3 Tools/blender/units/wildlife_far.py          전부
  python3 Tools/blender/units/wildlife_far.py far      wild_*_far.obj   (wild_*.obj를 줄인 것. 좌표와 UV가 같아 셰이더 값을 그대로 쓴다)
  python3 Tools/blender/units/wildlife_far.py critter  critter_*.obj    (게, 나비, 물고기)

wild_*.obj나 hazard_*.obj를 다시 구웠으면 far도 다시 돌릴 것.

critter의 UV는 그림 좌표가 아니라 셰이더(MGCritter)가 읽는 표식이다.
  u = 움직이는 정도(0 = 몸통, 1 = 다리·날개·꼬리의 끝),  v = 색 칸(0.125 등 / 0.375 배 / 0.625 무늬 / 0.875 눈)
"""
import math, os, re, sys, uuid
import bpy

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
MODELS = os.path.join(ROOT, "Assets", "_Project", "Resources", "Models")
FAR = {"deer": 1100, "boar": 1000, "goat": 1100, "monkey": 1000, "lizard": 900, "turtle": 800, "croc": 1400,
       "gull_fly": 420, "gull_sit": 420, "macaw_fly": 420, "macaw_sit": 420,
       "hazard_shark": 1100, "hazard_crab": 1700, "hazard_snake": 700, "hazard_scorpion": 1300, "hazard_cannibal": 1500}


def write_meta(path, template):
    """이미 있으면 그대로 둔다(GUID가 바뀌면 안 된다)."""
    if not os.path.exists(path + ".meta"):
        text = open(template, encoding="utf-8").read()
        text = re.sub(r"guid: \w+", "guid: " + uuid.uuid4().hex, text, count=1)
        open(path + ".meta", "w", encoding="utf-8").write(text)


def far(key, budget):
    name = key if key.startswith("hazard_") else "wild_" + key
    bpy.ops.wm.read_factory_settings(use_empty=True)
    source = os.path.join(MODELS, name + ".obj")
    bpy.ops.wm.obj_import(filepath=source, forward_axis="Y", up_axis="Z")
    for o in list(bpy.context.scene.objects):
        if o.name.startswith("fin"):
            bpy.data.objects.remove(o)
    body = bpy.context.scene.objects[0]
    bpy.context.view_layer.objects.active = body
    body.select_set(True)
    if body.data.has_custom_normals:
        bpy.ops.mesh.customdata_custom_splitnormals_clear()
    # OBJ는 UV 이음매에서 정점이 이미 하나로 이어져 있어 이음매를 지키며 줄일 수 있다.
    mod = body.modifiers.new("far", "DECIMATE")
    mod.ratio = budget / len(body.data.polygons)
    mod.use_collapse_triangulate = True
    bpy.ops.object.modifier_apply(modifier="far")
    body.data.polygons.foreach_set("use_smooth", [True] * len(body.data.polygons))
    body.data.materials.clear()
    out = os.path.join(MODELS, name + "_far.obj")
    bpy.ops.wm.obj_export(filepath=out, export_selected_objects=True, export_triangulated_mesh=True, export_normals=True,
                          export_uv=True, export_materials=False, forward_axis="Y", up_axis="Z")
    write_meta(out, source + ".meta")
    print(f"FAR {name} {len(body.data.polygons)}")


class Shape:
    """삼각형 모음. 좌표는 Unity와 같다(x 오른쪽, y 위, z 앞)."""

    def __init__(self):
        self.v, self.t, self.f = [], [], []

    def point(self, p, move, color):
        self.v.append(p)
        self.t.append((move, 0.125 + 0.25 * color))
        return len(self.v)

    def tri(self, *i):
        self.f.append(i)

    def ellipsoid(self, c, r, color, belly=None, rings=5, sides=8, shape=None):
        """shape(t, a) -> 가로 배율. t는 -1(뒤)~1(앞)."""
        rows = []
        for k in range(rings + 1):
            t = -math.cos(math.pi * k / rings)
            w = math.sqrt(max(0.0, 1 - t * t))
            row = []
            for s in range(sides):
                a = 2 * math.pi * s / sides
                x, y = math.cos(a) * w, math.sin(a) * w
                q = shape(t, a) if shape else 1.0
                col = belly if belly is not None and y < -0.25 * w else color
                row.append(self.point((c[0] + x * r[0] * q, c[1] + y * r[1] * q, c[2] + t * r[2]), 0.0, col))
            rows.append(row)
        for k in range(rings):
            for s in range(sides):
                a, b = rows[k][s], rows[k][(s + 1) % sides]
                d, e = rows[k + 1][s], rows[k + 1][(s + 1) % sides]
                self.tri(a, b, e)
                self.tri(a, e, d)

    def limb(self, path, radii, moves, color):
        """세모 기둥으로 이은 다리."""
        rows = []
        for (p, r, m) in zip(path, radii, moves):
            rows.append([self.point((p[0], p[1] + math.sin(a) * r, p[2] + math.cos(a) * r), m, color)
                         for a in (math.pi / 2, math.pi * 7 / 6, math.pi * 11 / 6)])
        for a, b in zip(rows, rows[1:]):
            for s in range(3):
                n = (s + 1) % 3
                self.tri(a[s], a[n], b[n])
                self.tri(a[s], b[n], b[s])

    def write(self, name):
        me = bpy.data.meshes.new(name)
        me.from_pydata(self.v, [], [tuple(i - 1 for i in f) for f in self.f])
        import bmesh
        bm = bmesh.new()
        bm.from_mesh(me)
        # 끝이 한 점으로 모인 고리의 넓이 없는 삼각형을 뺀다.
        bmesh.ops.delete(bm, geom=[f for f in bm.faces if f.calc_area() < 1e-10], context="FACES")
        bm.verts.ensure_lookup_table()
        keep = {v.index: n for n, v in enumerate(bm.verts)}
        for f in bm.faces:
            f.smooth = True
        bm.normal_update()
        path = os.path.join(MODELS, name + ".obj")
        with open(path, "w") as h:
            h.write(f"# {name} (Tools/blender/units/wildlife_far.py)\no body\n")
            for v in bm.verts:
                h.write("v %.5f %.5f %.5f\n" % tuple(v.co))
            for v in bm.verts:
                h.write("vt %.4f %.4f\n" % self.t[v.index])
            for v in bm.verts:
                h.write("vn %.4f %.4f %.4f\n" % tuple(v.normal))
            for f in bm.faces:
                h.write("f " + " ".join("%d/%d/%d" % ((v.index + 1,) * 3) for v in f.verts) + "\n")
        write_meta(path, os.path.join(MODELS, "wild_deer.obj.meta"))
        print(f"CRITTER {name} tris={len(bm.faces)} verts={len(bm.verts)}")


def crab():
    """달랑게. 등딱지 폭 9cm. 다리는 x가 클수록 끝이다."""
    s = Shape()
    s.ellipsoid((0, 0.040, 0), (0.047, 0.021, 0.037), 0, 1, 6, 10,
                lambda t, a: 1.0 + 0.16 * t)
    for side in (-1, 1):
        for i in range(4):
            z = 0.024 - i * 0.019
            fan = 0.030 - i * 0.022
            s.limb([(side * 0.036, 0.038, z), (side * 0.074, 0.060, z + fan * 0.5), (side * 0.104, 0.030, z + fan),
                    (side * 0.120, 0.0, z + fan * 1.25)], [0.0065, 0.0060, 0.0042, 0.0012], [0, 0.45, 0.8, 1.0], 2)
        big = 1.35 if side > 0 else 0.9          # 달랑게는 한쪽 집게가 1.5배 크다
        s.limb([(side * 0.030, 0.036, 0.030), (side * 0.060, 0.040, 0.052)], [0.007, 0.008], [0, 0], 0)
        # 손바닥에서 두 손가락이 갈라져 나와 끝이 안으로 굽는다.
        px, py, pz = side * 0.058, 0.040, 0.060
        s.ellipsoid((px, py, pz), (0.010 * big, 0.012 * big, 0.014 * big), 0, 1, 4, 6)
        for out, thick in ((1, 0.0062), (-1, 0.0048)):
            s.limb([(px + side * out * 0.005 * big, py, pz + 0.006 * big), (px + side * out * 0.012 * big, py + 0.002, pz + 0.021 * big),
                    (px + side * out * 0.003 * big, py + 0.001, pz + 0.037 * big)],
                   [thick * big, thick * 0.8 * big, 0.0008], [0, 0, 0], 1)
        s.limb([(side * 0.014, 0.056, 0.028), (side * 0.016, 0.078, 0.031)], [0.003, 0.0028], [0, 0], 0)
        s.ellipsoid((side * 0.016, 0.081, 0.031), (0.0055, 0.0075, 0.0055), 3, None, 4, 6)
    s.write("critter_crab")


def butterfly():
    """날개 폭 11cm(게임에서 조금 키운다). 날개의 u는 몸통에서 떨어진 정도다."""
    s = Shape()
    s.ellipsoid((0, 0, 0), (0.0035, 0.0035, 0.022), 3, None, 4, 5)
    fore = [(0.003, 0.010), (0.022, 0.034), (0.046, 0.044), (0.056, 0.036), (0.050, 0.016), (0.036, 0.002), (0.003, -0.002)]
    hind = [(0.003, 0.000), (0.034, 0.002), (0.043, -0.014), (0.038, -0.032), (0.022, -0.040), (0.010, -0.026), (0.003, -0.012)]
    for side in (-1, 1):
        for lift, ring in ((0.0008, fore), (0.0, hind)):
            cx = sum(p[0] for p in ring) / len(ring) * 0.8
            cz = sum(p[1] for p in ring) / len(ring)
            # 안쪽 판은 바탕색, 가장자리 띠는 무늬색이다.
            inner = [(cx + (x - cx) * 0.78, cz + (z - cz) * 0.78) for x, z in ring]
            hub = s.point((side * cx, lift, cz), cx / 0.056, 0)
            a = [s.point((side * x, lift, z), x / 0.056, 0) for x, z in inner]
            a2 = [s.point((side * x, lift, z), x / 0.056, 2) for x, z in inner]
            b = [s.point((side * x, lift, z), x / 0.056, 2) for x, z in ring]
            for i in range(len(ring)):
                j = (i + 1) % len(ring)
                for tri in ((hub, a[i], a[j]), (a2[i], b[i], b[j]), (a2[i], b[j], a2[j])):
                    s.tri(*(tri if side > 0 else tri[::-1]))
    s.write("critter_butterfly")


def fish():
    """길이 16cm의 산호 물고기. 꼬리 쪽 u가 1이다."""
    s = Shape()
    s.ellipsoid((0, 0, 0.012), (0.013, 0.036, 0.062), 0, 1, 7, 8, lambda t, a: 1.0 - 0.20 * t * t)
    s.t = [(max(0.0, min(1.0, (0.03 - p[2]) / 0.12)) ** 1.5, uv[1]) for p, uv in zip(s.v, s.t)]
    # 가운데 고리를 무늬색 줄로 칠한다.
    s.t = [(uv[0], 0.625 if abs(p[2] - 0.026) < 0.014 and abs(p[1]) < 0.045 else uv[1]) for p, uv in zip(s.v, s.t)]

    def blade(points, color):
        """양면으로 보이는 얇은 지느러미. 셰이더가 뒷면도 그리므로 한 겹만 만든다."""
        ids = [s.point((0.0, y, z), max(0.0, min(1.0, (0.03 - z) / 0.12)) ** 1.5, color) for y, z in points]
        for i in range(1, len(ids) - 1):
            s.tri(ids[0], ids[i], ids[i + 1])

    blade([(0.0, -0.044), (0.010, -0.052), (0.034, -0.088), (0.012, -0.076), (0.0, -0.072)], 2)
    blade([(0.0, -0.044), (-0.010, -0.052), (-0.034, -0.088), (-0.012, -0.076), (0.0, -0.072)], 2)
    blade([(0.026, 0.035), (0.052, 0.012), (0.044, -0.024), (0.014, -0.040)], 2)
    blade([(-0.026, 0.010), (-0.048, -0.008), (-0.040, -0.026), (-0.014, -0.040)], 2)
    for side in (-1, 1):
        s.ellipsoid((side * 0.0085, 0.008, 0.052), (0.004, 0.0055, 0.0055), 3, None, 3, 6)
    s.write("critter_fish")


def bee():
    """몸길이 2.4cm의 벌. 배에 검은 줄이 있고 날개는 네 장이다. 색 칸: 0 날개, 1 누런 털, 2 검은 줄, 3 머리와 다리."""
    s = Shape()
    s.ellipsoid((0, 0, 0.0095), (0.0026, 0.0026, 0.0024), 3, None, 4, 6)
    s.ellipsoid((0, 0.0004, 0.0040), (0.0036, 0.0036, 0.0042), 1, None, 5, 7)
    start = len(s.v)
    s.ellipsoid((0, -0.0006, -0.0060), (0.0038, 0.0036, 0.0072), 1, None, 9, 7)
    band = lambda z: 0.625 if int((z + 0.0135) / 0.0026) % 2 == 0 else 0.375
    s.t = [(uv[0], band(p[2])) if i >= start else uv for i, (p, uv) in enumerate(zip(s.v, s.t))]
    fore = [(0.002, 0.0060), (0.010, 0.0080), (0.0165, 0.0050), (0.0150, 0.0010), (0.008, 0.0005), (0.002, 0.0030)]
    hind = [(0.002, 0.0025), (0.008, 0.0000), (0.0105, -0.0040), (0.0075, -0.0060), (0.002, 0.0000)]
    for side in (-1, 1):
        for lift, ring in ((0.0034, fore), (0.0030, hind)):
            a = [s.point((side * x, lift, z), x / 0.0165, 0) for x, z in ring]
            for i in range(1, len(a) - 1):
                s.tri(*((a[0], a[i], a[i + 1]) if side > 0 else (a[0], a[i + 1], a[i])))
        for z in (0.0060, 0.0035, 0.0010):       # 늘어뜨린 다리
            b = [s.point(p, 0, 3) for p in ((side * 0.0022, -0.0020, z), (side * 0.0040, -0.0075, z - 0.003), (side * 0.0022, -0.0020, z - 0.0009))]
            s.tri(*b)
    s.write("critter_bee")


if __name__ == "__main__":
    what = sys.argv[1:] or ["far", "critter"]
    for w in what:
        if w == "far":
            for k, n in FAR.items():
                far(k, n)
        elif w == "critter":
            crab(); butterfly(); fish(); bee()
        else:
            far(w, FAR[w])
