#!/usr/bin/env python3
"""
tool_* - 손에 드는 도구 7종 (칼, 손도끼, 창과 각각의 정제 등급, 낚싯대).

    python3 Tools/blender/units/handtools.py

산출물: Assets/_Project/Resources/Models/tool_*.obj (+ .mtl, .meta)

좌표: 미터, 자루가 +Y로 서고 밑면이 y=0, 자루 축이 x=z=0. **날은 +Z를 향한다.**
`o` 오브젝트 3개 = 런타임 머티리얼 3개(순서 = 서브메시 순서):
  wood   나무 자루 / 대나무 대
  metal  날, 촉, 쇠고리. 원본 손도끼와 창은 이 자리가 돌이다(HeldToolView가 돌 재질을 물린다)
  wrap   감은 노끈 / 정제 등급의 손잡이 감개
원본과 정제 등급은 색만이 아니라 날의 윤곽이 다르다(돌날 -> 강철날).
삼각형 예산은 small_prop(1500)이다.
"""

import hashlib
import math
import os
import sys

_UNITS_DIR = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(_UNITS_DIR))
sys.path.insert(0, _UNITS_DIR)

import mgbuild as mg  # noqa: E402
import bpy  # noqa: E402,F401
import bmesh  # noqa: E402
from mathutils import Vector  # noqa: E402
from raftparts import obj_from, torus  # noqa: E402
from raftparts import poly_tube as _poly_tube  # noqa: E402

UP = Vector((0, 0, 1))


def poly_tube(bm, pts, radii, **kw):
    """raftparts.poly_tube와 같되, 세로 자루의 타원 반지름을 (앞뒤 z, 좌우 x) 순서로 받는다."""
    if kw.get("up") is UP:
        radii = [(r[1], r[0]) if isinstance(r, tuple) else r for r in radii]
    return _poly_tube(bm, pts, radii, **kw)


def loft(bm, rings, smooth=False, honed=None):
    """같은 점 수의 고리들을 이어 막힌 덩어리를 만든다. honed(고리 번호, 점 번호)가 참인 면은 갈린 날끝으로 표시한다."""
    mark = bm.faces.layers.int.get("honed") or bm.faces.layers.int.new("honed")
    loops = [[bm.verts.new(Vector(p)) for p in ring] for ring in rings]
    faces = []
    for k, (lo, hi) in enumerate(zip(loops, loops[1:])):
        n = len(lo)
        for i in range(n):
            j = (i + 1) % n
            faces.append(bm.faces.new((lo[i], lo[j], hi[j], hi[i])))
            faces[-1][mark] = int(bool(honed and honed(k, i)))
    faces.append(bm.faces.new(loops[0]))
    faces.append(bm.faces.new(loops[-1]))
    for f in faces:
        f.smooth = smooth
    bmesh.ops.recalc_face_normals(bm, faces=faces)


def blade_y(bm, stations, step=0.022, fuller=None, nick=None):
    """y로 뻗는 날. 단면은 (등 z, 어깨 z, 날끝 z, 등 반두께, 어깨 반두께).

    등 모서리를 깎고, 날끝에 숫돌로 세운 좁은 면을 따로 두어 빛이 세 갈래로 나뉜다.
    fuller=(시작 y, 끝 y)면 옆면에 얕은 홈을 판다. nick=(난수, 깊이)면 날끝의 이가 조금씩 빠진다.
    """
    rows = []
    for i, (a, b) in enumerate(zip(stations, stations[1:])):
        n = max(1, round((b[0] - a[0]) / step))
        before, after = stations[max(i - 1, 0)], stations[min(i + 2, len(stations) - 1)]
        for k in range(n):  # 배와 등의 윤곽이 꺾이지 않게 곡선으로 잇는다(높이 y만 고르게)
            u = k / n
            row = [a[0] + (b[0] - a[0]) * u]
            for o, p, q, r in list(zip(before, a, b, after))[1:]:
                ma, mb = [(e - d) / max(1e-6, yb - ya) * (b[0] - a[0]) for d, e, ya, yb in ((o, q, before[0], b[0]), (p, r, a[0], after[0]))]
                row.append(p * (2 * u ** 3 - 3 * u ** 2 + 1) + ma * (u ** 3 - 2 * u ** 2 + u) + q * (3 * u ** 2 - 2 * u ** 3) + mb * (u ** 3 - u ** 2))
            rows.append(row)
    rows.append(list(stations[-1]))
    rings = []
    for k, (y, z0, z1, z2, ts, t) in enumerate(rows):
        if nick and 0 < k < len(rows) - 2:
            z2 -= nick[0].uniform(0, nick[1])
        h = z1 - z0
        depth = 0.45 * t if fuller and fuller[0] < y < fuller[1] else 0.0
        honed = z2 - min(0.0026, (z2 - z1) * 0.3)
        side = [(ts, z0 + h * 0.10), (t, z0 + h * 0.30), (t - depth, z0 + h * 0.46), (t - depth, z0 + h * 0.66),
                (t, z0 + h * 0.82), (t * 0.97, z1), (t * 0.34, honed)]
        rings.append([(ts * 0.5, y, z0)] + [(x, y, z) for x, z in side] + [(0, y, z2)]
                     + [(-x, y, z) for x, z in reversed(side)] + [(-ts * 0.5, y, z0)])
    loft(bm, rings, honed=lambda k, i: i in (7, 8))


def metal_uv(o):
    """tool_steel 그림에 맞춘 UV. 몸통은 왼쪽 0.84, 갈린 날끝은 오른쪽 띠를 쓴다. 세로(y)로는 그림이 이어진다."""
    me = o.data
    attr = me.attributes.get("honed")
    uv = me.uv_layers[0].data if me.uv_layers else me.uv_layers.new(name="UVMap").data
    for f in me.polygons:
        n = [abs(c) for c in f.normal]
        axis = n.index(max(n))
        for li in f.loop_indices:
            x, y, z = me.vertices[me.loops[li].vertex_index].co
            if attr and attr.data[f.index].value:
                uv[li].uv = (min(0.985, max(0.875, 0.930 + (z - f.center.z) * 4)), y * 4)
            else:
                a, b = ((z, y), (z, x), (x, y))[axis]
                uv[li].uv = (0.30 + a * 4, b * 4)


def shaft(bm, pts, radii, sides=10):
    """살짝 굽은 자루. 양 끝 모서리를 한 번 깎아 둥글린다."""
    pts = [Vector(p) for p in pts]
    d0 = (pts[1] - pts[0]).normalized()
    d1 = (pts[-1] - pts[-2]).normalized()
    pts = [pts[0], pts[0] + d0 * 0.006] + pts[1:-1] + [pts[-1] - d1 * 0.006, pts[-1]]

    def shrink(r):
        return (r[0] * 0.72, r[1] * 0.72) if isinstance(r, tuple) else r * 0.72
    radii = [shrink(radii[0]), radii[0]] + list(radii[1:-1]) + [radii[-1], shrink(radii[-1])]
    poly_tube(bm, pts, radii, sides=sides, up=UP, smooth=True)


def coil(bm, y0, n, r, t, pitch=None, z=0.0, sides=9):
    """자루에 감은 끈 n바퀴. 골과 마루가 번갈아 나오는 통 하나로 만들어 삼각형을 아낀다.

    r은 자루 반지름이고, 타원 자루면 (앞뒤 z, 좌우 x)를 준다.
    """
    pitch = pitch or t * 1.7
    rz, rx = r if isinstance(r, tuple) else (r, r)
    pts, radii = [], []
    for i in range(n):
        pts += [(0, y0 + (i - 0.5) * pitch, z), (0, y0 + i * pitch, z)]
        radii += [(rz + t * 0.25, rx + t * 0.25), (rz + t * 1.05, rx + t * 1.05)]
    pts.append((0, y0 + (n - 0.5) * pitch, z))
    radii.append((rz + t * 0.25, rx + t * 0.25))
    poly_tube(bm, pts, radii, sides=sides, up=UP, smooth=True)


def stone_ring(rng, pts, amount):
    """돌을 깨뜨린 듯 조금씩 어긋난 고리."""
    return [(x + rng.uniform(-amount, amount), y + rng.uniform(-amount, amount), z + rng.uniform(-amount, amount))
            for x, y, z in pts]


def knife_a(rng, wood, metal, wrap):
    """칼: 불시착 때 챙긴 짧은 만능칼. 나무 손잡이에 쇠못 두 개."""
    shaft(wood, [(0, 0, 0.002), (0, 0.03, 0.0), (0, 0.07, -0.002), (0, 0.118, 0)],
          [(0.017, 0.0105), (0.0155, 0.010), (0.0165, 0.0105), (0.0150, 0.010)], sides=12)
    blade_y(metal, [(0.112, -0.013, 0.002, 0.015, 0.0020, 0.0024), (0.128, -0.014, 0.002, 0.0175, 0.0019, 0.0023),
                    (0.190, -0.014, 0.003, 0.0185, 0.0017, 0.0021), (0.235, -0.0125, 0.003, 0.0160, 0.0014, 0.0017),
                    (0.265, -0.0085, 0.0015, 0.0095, 0.0010, 0.0011), (0.285, -0.0020, -0.0005, 0.0008, 0.0003, 0.0004)],
            step=0.010, nick=(rng, 0.0007))
    poly_tube(metal, [(0, 0.108, 0), (0, 0.117, 0)], [(0.0185, 0.0118)] * 2, sides=12, up=UP, smooth=False)
    for y in (0.035, 0.082):
        poly_tube(metal, [(-0.0115, y, 0), (0.0115, y, 0)], [0.0034] * 2, sides=6, smooth=False)
    coil(wrap, 0.098, 2, (0.0155, 0.0102), 0.0022, sides=12)


def knife_b(rng, wood, metal, wrap):
    """정제 칼: 끝이 치켜 올라간 긴 강철 날, 쇠 코등이와 감개 손잡이."""
    shaft(wood, [(0, 0.004, 0), (0, 0.05, 0), (0, 0.124, 0)], [(0.0145, 0.0095)] * 3, sides=10)
    blade_y(metal, [(0.126, -0.014, 0.003, 0.0175, 0.0024, 0.0028), (0.145, -0.0155, 0.003, 0.0200, 0.0023, 0.0027),
                    (0.205, -0.0155, 0.004, 0.0215, 0.0021, 0.0025), (0.255, -0.0145, 0.004, 0.0215, 0.0018, 0.0021),
                    (0.290, -0.0080, 0.004, 0.0180, 0.0012, 0.0016), (0.318, -0.0010, 0.004, 0.0110, 0.0008, 0.0010),
                    (0.338, 0.0040, 0.0050, 0.0062, 0.0003, 0.0004)],
            step=0.030, fuller=(0.140, 0.256))
    loft(metal, [[(-0.0085, y, -0.027), (0.0085, y, -0.027), (0.0115, y, 0), (0.0085, y, 0.029), (-0.0085, y, 0.029), (-0.0115, y, 0)]
                 for y in (0.120, 0.129)])
    poly_tube(metal, [(0, 0, 0), (0, 0.004, 0), (0, 0.012, 0)], [(0.0125, 0.0085), (0.0175, 0.0120), (0.0160, 0.0110)],
              sides=10, up=UP, smooth=False)
    coil(wrap, 0.017, 20, (0.0145, 0.0095), 0.0027, pitch=0.0051, sides=10)


def axe_a(rng, wood, metal, wrap):
    """손도끼: 쪼갠 돌날을 나뭇가지에 끼우고 노끈으로 엇걸어 묶었다."""
    shaft(wood, [(0, 0, 0.004), (0.002, 0.10, -0.004), (-0.002, 0.24, 0.002), (0.001, 0.33, 0.0), (0, 0.415, 0.002)],
          [(0.0190, 0.0165), (0.0182, 0.0150), 0.0145, 0.0150, 0.0165], sides=10)   # 쥐는 자리는 손에 맞게 굵고 납작하다
    prof = [(-0.050, 0.020, 0.012), (-0.022, 0.030, 0.021), (0.022, 0.034, 0.022), (0.062, 0.043, 0.016), (0.098, 0.054, 0.0065)]
    rings = []
    for z, h, t in prof:
        rings.append(stone_ring(rng, [(-t * 0.5, 0.345 - h, z), (t * 0.5, 0.345 - h, z), (t, 0.345 - h * 0.35, z), (t * 0.9, 0.345 + h * 0.4, z),
                                      (t * 0.4, 0.345 + h, z), (-t * 0.4, 0.345 + h, z), (-t, 0.345 + h * 0.3, z), (-t * 0.9, 0.345 - h * 0.4, z)], 0.0028))
    rings.append([(math.copysign(0.0012, x), 0.345 + (y - 0.345) * 0.88, 0.113 - abs(y - 0.345) * 0.22) for x, y, z in rings[-1]])
    loft(metal, rings)
    for s in (-1, 1):
        for k in range(3):  # 돌과 자루를 엇걸어 묶은 끈
            o = (k - 1) * 0.0062
            poly_tube(wrap, [(-0.020, 0.345 - 0.040 * s + o, -0.012), (-0.0275, 0.345 + o, 0.004), (-0.020, 0.345 + 0.040 * s + o, 0.018)],
                      [0.0034] * 3, sides=5, smooth=True)
            poly_tube(wrap, [(0.020, 0.345 - 0.040 * s + o, -0.012), (0.0275, 0.345 + o, 0.004), (0.020, 0.345 + 0.040 * s + o, 0.018)],
                      [0.0034] * 3, sides=5, smooth=True)
    coil(wrap, 0.284, 4, 0.0150, 0.0036, pitch=0.0066)
    coil(wrap, 0.388, 3, 0.0155, 0.0036, pitch=0.0066)


def axe_b(rng, wood, metal, wrap):
    """정제 손도끼: 아래로 턱이 진 강철 날과 감개 손잡이."""
    shaft(wood, [(0, 0, 0.010), (0, 0.05, 0.002), (0, 0.17, -0.004), (0, 0.30, 0.0), (0, 0.425, 0)],
          [(0.0195, 0.0145), (0.0165, 0.0125), (0.0160, 0.0120), (0.0165, 0.0125), (0.0160, 0.0120)], sides=12)

    # 머리: 뒤통수, 자루 구멍 둘레, 잘록한 목, 둥글게 휜 날. 마지막 두 고리 사이가 갈린 날끝이다
    head = [(-0.037, 0.353, 0.407, 0.0120, 0), (-0.033, 0.349, 0.411, 0.0160, 0), (0.018, 0.346, 0.413, 0.0175, 0),
            (0.034, 0.349, 0.412, 0.0112, 0.001), (0.056, 0.335, 0.414, 0.0074, 0.003), (0.080, 0.312, 0.420, 0.0054, 0.006),
            (0.102, 0.294, 0.430, 0.0038, 0.010), (0.112, 0.288, 0.434, 0.0004, 0.012)]
    rings = []
    for z, lo, hi, t, bow in head:
        side = [(t * (0.72 if q in (0, 1) else 1.0), lo + (hi - lo) * q, z + bow * (1 - (2 * q - 1) ** 2)) for q in (0, 0.08, 0.36, 0.64, 0.92, 1)]
        rings.append(side + [(-x, y, z2) for x, y, z2 in reversed(side)])
    loft(metal, rings, honed=lambda k, i: k == len(head) - 2)
    coil(wrap, 0.045, 18, (0.0166, 0.0125), 0.0031, pitch=0.0058, z=0.001, sides=12)
    coil(wrap, 0.328, 2, (0.0165, 0.0125), 0.0031, pitch=0.0058, sides=12)


def spear_a(rng, wood, metal, wrap):
    """창: 곧은 나뭇가지 끝을 갈라 돌촉을 물리고 노끈으로 감았다."""
    shaft(wood, [(0, 0, 0), (0.004, 0.35, 0.003), (-0.003, 0.80, -0.004), (0.003, 1.20, 0.002), (0, 1.56, 0)],
          [0.0150, 0.0165, 0.0160, 0.0150, 0.0125], sides=8)
    prof = [(1.520, 0.012, 0.0060), (1.560, 0.022, 0.0105), (1.605, 0.034, 0.0120), (1.650, 0.030, 0.0105), (1.700, 0.019, 0.0075), (1.742, 0.007, 0.0035)]
    rings = [stone_ring(rng, [(-t, y, 0), (-t * 0.45, y, w * 0.6), (0, y, w), (t * 0.45, y, w * 0.6), (t, y, 0),
                              (t * 0.45, y, -w * 0.6), (0, y, -w), (-t * 0.45, y, -w * 0.6)], 0.0020) for y, w, t in prof]
    rings.append([(x * 0.12, 1.760, z * 0.12) for x, y, z in rings[-1]])
    loft(metal, rings)
    coil(wrap, 1.485, 10, 0.0135, 0.0036, pitch=0.0066)
    coil(wrap, 0.905, 7, 0.0172, 0.0036, pitch=0.0068)   # 손 바로 위. 쥐는 자리에 감으면 손가락 사이로 톱니처럼 비친다


def spear_b(rng, wood, metal, wrap):
    """정제 창: 소켓이 달린 잎사귀꼴 강철 촉, 쇠 물미, 감개 손잡이."""
    shaft(wood, [(0, 0.03, 0), (0, 0.50, 0), (0, 1.00, 0), (0, 1.50, 0)], [0.0145, 0.0155, 0.0155, 0.0140], sides=10)
    poly_tube(metal, [(0, 0, 0), (0, 0.030, 0), (0, 0.085, 0)], [0.005, 0.0165, 0.0172], sides=12, up=UP, smooth=True)
    poly_tube(metal, [(0, 1.440, 0), (0, 1.448, 0), (0, 1.540, 0), (0, 1.590, 0)], [0.0185, 0.0180, 0.0130, 0.0080],
              sides=12, up=UP, smooth=True)
    rings = []
    for y, w, t in [(1.560, 0.010, 0.0070), (1.572, 0.018, 0.0072), (1.590, 0.028, 0.0072), (1.612, 0.0355, 0.0071), (1.640, 0.037, 0.0068),
                    (1.680, 0.033, 0.0062), (1.720, 0.0265, 0.0053), (1.765, 0.0170, 0.0040), (1.805, 0.0080, 0.0026), (1.830, 0.0008, 0.0004)]:
        e = max(w * 0.55, w - 0.006)  # 가장자리 6mm만 갈아 세운다
        k = t * 0.30
        rings.append([(-t, y, 0), (-k, y, e), (0, y, w), (k, y, e), (t, y, 0), (k, y, -e), (0, y, -w), (-k, y, -e)])
    loft(metal, rings, honed=lambda k, i: i in (1, 2, 5, 6))
    coil(wrap, 0.740, 26, 0.0153, 0.0016, pitch=0.0064)


def rod_a(rng, wood, metal, wrap):
    """낚싯대: 마디진 대나무 대에 노끈 손잡이와 쇠고리. 끝으로 갈수록 가늘고 조금 휜다."""
    n, h = 8, 1.90
    pts, radii = [], []
    for i in range(n + 1):
        t = i / n
        c = Vector((0, h * t, 0.055 * t ** 3))
        r = 0.0150 * (1 - t) + 0.0034 * t
        if 0 < i < n:  # 대나무 마디
            pts += [c - Vector((0, 0.007, 0)), c, c + Vector((0, 0.007, 0))]
            radii += [r, r * 1.22, r * 0.98]
        else:
            pts.append(c)
            radii.append(r)
    shaft(wood, pts, radii, sides=7)
    for t in (0.42, 0.62, 0.80, 0.992):
        z = 0.055 * t ** 3 + 0.0150 * (1 - t) + 0.0034 * t + 0.007
        torus(metal, (0, h * t, z), 0.0068, 0.0015, seg=8, sides=4, axis="Y")
    poly_tube(metal, [(0, 0, 0), (0, 0.0035, 0), (0, 0.0085, 0), (0, 0.016, 0), (0, 0.0175, 0)],  # 닳아 둥글어진 쇠 마개
              [0.0100, 0.0152, 0.0170, 0.0163, 0.0148], sides=14, up=UP, smooth=[True, True, True, False])
    coil(wrap, 0.198, 6, 0.0137, 0.0036, pitch=0.0068)   # 손 바로 위
    for t in (0.42, 0.62, 0.80):
        coil(wrap, h * t - 0.004, 2, 0.0150 * (1 - t) + 0.0034 * t, 0.0022, pitch=0.0040, z=0.055 * t ** 3)


SPECS = [("tool_knife_a", 81001, knife_a), ("tool_knife_b", 81002, knife_b), ("tool_axe_a", 81003, axe_a),
         ("tool_axe_b", 81004, axe_b), ("tool_spear_a", 81005, spear_a), ("tool_spear_b", 81006, spear_b),
         ("tool_rod_a", 81007, rod_a)]

STONE = ("tool_axe_a", "tool_spear_a")   # metal 자리가 돌이라 돌 그림의 상자 UV를 그대로 쓴다


def write_meta(path, template):
    """같은 종류의 기존 .meta 설정을 쓰고 GUID만 새로 준다. 이미 있으면 그대로 둔다."""
    if os.path.exists(path + ".meta"):
        return
    text = open(template, encoding="utf-8").read()
    old = text.split("guid: ", 1)[1][:32]
    guid = hashlib.md5(("LostSurvivor/model/" + os.path.basename(path)).encode()).hexdigest()
    open(path + ".meta", "w", encoding="utf-8", newline="\n").write(text.replace(old, guid))


def main():
    """7종을 만들어 계약을 검사하고 내보낸다."""
    for name, seed, builder in SPECS:
        mg.reset_scene()
        bms = {k: bmesh.new() for k in ("wood", "metal", "wrap")}
        builder(mg.Rng(seed), bms["wood"], bms["metal"], bms["wrap"])
        # 도구는 화면 가까이에 뜨므로 결 간격을 뗏목(0.6m)보다 촘촘히 잡는다.
        objs = [obj_from(k, bms[k], tile=0.25) for k in ("wood", "metal", "wrap")]
        if name not in STONE:
            metal_uv(objs[1])
        for o in objs:
            mg.triangulate(o)
        lo, hi = mg.union_bbox(objs)
        stats = mg.enforce_contract_group(objs, tri_budget=1500, expect_size=tuple(hi - lo), tri_floor=120,
                                          name=name, align="ground", ground_band=0.003)
        out = os.path.join(mg.MODELS_DIR, name + ".obj")
        mg.export_obj(objs, out)
        stats = mg.verify_obj_file(out, stats)
        mg.inject_usemtl(out)
        write_meta(out, os.path.join(mg.MODELS_DIR, "raft_motor.obj.meta"))
        write_meta(out[:-4] + ".mtl", os.path.join(mg.MODELS_DIR, "raft_motor.mtl.meta"))
        mg.report(stats)


if __name__ == "__main__":
    main()
