"""아이콘 촬영실: Blender(bpy)로 물건을 만들고 스튜디오 조명에서 찍는 공용 부품.

모든 물건은 대략 2m 크기로 짓고 카메라가 알아서 화면에 꽉 채운다. 좌표는 Blender 기준(Z가 위).
"""
import math
import os
import random

import bpy
import bmesh
from mathutils import Vector, Matrix, noise, Euler

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
MODELS = os.path.join(ROOT, "Assets/_Project/Resources/Models")
TEX = os.path.join(ROOT, "Assets/_Project/Resources/Textures")
TAU = math.tau


# ── 재질 ─────────────────────────────────────────────────────────────────────
def rgb(h):
    h = h.lstrip("#")
    h = h if len(h) == 6 else "".join(c * 2 for c in h)
    c = [int(h[i:i + 2], 16) / 255 for i in (0, 2, 4)]
    return tuple((v / 12.92 if v <= .04045 else ((v + .055) / 1.055) ** 2.4) for v in c) + (1,)


_mats = {}


def mat(a, b=None, rough=.6, metal=0, scale=4, stretch=(1, 1, 1), bump=.15, detail=8, contrast=.25,
        sss=0, trans=0, coat=0, emit=None, emit_s=0, spec=.5, kind="noise", bscale=None, ior=1.45, c=None, sheen=0,
        rvar=.12):
    """두 색을 잡음으로 섞고 같은 잡음으로 표면을 살짝 울퉁불퉁하게 만든 재질."""
    key = repr(locals())
    if key in _mats:
        return _mats[key]
    m = bpy.data.materials.new("m")
    m.use_nodes = True
    nt = m.node_tree
    N, L = nt.nodes, nt.links
    p = next(n for n in N if n.type == "BSDF_PRINCIPLED")
    tc = N.new("ShaderNodeTexCoord")
    mp = N.new("ShaderNodeMapping")
    mp.inputs["Scale"].default_value = stretch
    L.new(tc.outputs["UV" if kind.startswith("uv") else "Object"], mp.inputs[0])
    if "voronoi" in kind:
        t = N.new("ShaderNodeTexVoronoi")
        t.inputs["Scale"].default_value = scale
        out = t.outputs["Distance"]
    elif "wave" in kind:
        t = N.new("ShaderNodeTexWave")
        t.inputs["Scale"].default_value = scale
        t.inputs["Distortion"].default_value = detail
        t.inputs["Detail"].default_value = 3
        out = t.outputs["Fac"]
    else:
        t = N.new("ShaderNodeTexNoise")
        t.inputs["Scale"].default_value = scale
        t.inputs["Detail"].default_value = detail
        t.inputs["Roughness"].default_value = .62
        out = t.outputs[0]
    L.new(mp.outputs[0], t.inputs["Vector"])
    ramp = N.new("ShaderNodeValToRGB")
    e = ramp.color_ramp.elements
    e[0].position, e[1].position = .5 - contrast, .5 + contrast
    e[0].color, e[1].color = rgb(a), rgb(b or a)
    if c:
        x = ramp.color_ramp.elements.new(.5)
        x.color = rgb(c)
    L.new(out, ramp.inputs[0])
    L.new(ramp.outputs[0], p.inputs["Base Color"])
    if bump:
        src = out
        if bscale:
            t2 = N.new("ShaderNodeTexNoise")
            t2.inputs["Scale"].default_value = bscale
            t2.inputs["Detail"].default_value = 6
            L.new(mp.outputs[0], t2.inputs["Vector"])
            src = t2.outputs[0]
        bn = N.new("ShaderNodeBump")
        bn.inputs["Strength"].default_value = min(1, bump * 2)
        bn.inputs["Distance"].default_value = bump * .25
        L.new(src, bn.inputs["Height"])
        L.new(bn.outputs[0], p.inputs["Normal"])
    if rvar:
        mr = N.new("ShaderNodeMapRange")
        mr.inputs[1].default_value, mr.inputs[2].default_value = .3, .7
        mr.inputs[3].default_value, mr.inputs[4].default_value = max(.02, rough - rvar), min(1, rough + rvar)
        L.new(out, mr.inputs[0])
        L.new(mr.outputs[0], p.inputs["Roughness"])
    else:
        p.inputs["Roughness"].default_value = rough
    p.inputs["Metallic"].default_value = metal
    p.inputs["IOR"].default_value = ior
    p.inputs["Specular IOR Level"].default_value = spec
    p.inputs["Subsurface Weight"].default_value = sss
    p.inputs["Subsurface Scale"].default_value = .12
    p.inputs["Transmission Weight"].default_value = trans
    p.inputs["Coat Weight"].default_value = coat
    p.inputs["Coat Roughness"].default_value = .12
    p.inputs["Sheen Weight"].default_value = sheen
    if emit:
        p.inputs["Emission Color"].default_value = rgb(emit)
        p.inputs["Emission Strength"].default_value = emit_s
    _mats[key] = m
    return m


def texmat(tex, rough=.7, metal=0, tint=None, bump=1, emit=None, tile=None):
    """게임에서 쓰는 그림을 그대로 입힌 재질."""
    key = ("tex", tex, rough, metal, tint, emit, tile)
    if key in _mats:
        return _mats[key]
    m = bpy.data.materials.new(tex)
    m.use_nodes = True
    N, L = m.node_tree.nodes, m.node_tree.links
    p = next(n for n in N if n.type == "BSDF_PRINCIPLED")

    def img(name, data):
        t = N.new("ShaderNodeTexImage")
        t.image = bpy.data.images.load(os.path.join(TEX, name + ".png"), check_existing=True)
        if data:
            t.image.colorspace_settings.name = "Non-Color"
        if tile:
            tc, mp = N.new("ShaderNodeTexCoord"), N.new("ShaderNodeMapping")
            mp.inputs["Scale"].default_value = (tile, tile, tile)
            L.new(tc.outputs["UV"], mp.inputs[0])
            L.new(mp.outputs[0], t.inputs[0])
        return t
    c = img(tex, False).outputs[0]
    if tint:
        mx = N.new("ShaderNodeMixRGB")
        mx.blend_type = "MULTIPLY"
        mx.inputs[0].default_value = 1
        mx.inputs[2].default_value = tint + (1,)
        L.new(c, mx.inputs[1])
        c = mx.outputs[0]
    L.new(c, p.inputs["Base Color"])
    if os.path.exists(os.path.join(TEX, tex + "_n.png")):
        nm = N.new("ShaderNodeNormalMap")
        nm.inputs[0].default_value = bump
        L.new(img(tex + "_n", True).outputs[0], nm.inputs["Color"])
        L.new(nm.outputs[0], p.inputs["Normal"])
    if emit:
        L.new(img(emit, False).outputs[0], p.inputs["Emission Color"])
        p.inputs["Emission Strength"].default_value = 3
    p.inputs["Roughness"].default_value = rough
    p.inputs["Metallic"].default_value = metal
    _mats[key] = m
    return m


# ── 형태 ─────────────────────────────────────────────────────────────────────
def obj(name, verts, faces, m, smooth=True, uv=None):
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(v) for v in verts], [], faces)
    me.update()
    if uv:
        layer = me.uv_layers.new()
        for l in me.loops:
            layer.data[l.index].uv = uv[l.vertex_index]
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    if m:
        me.materials.append(m)
    for p in me.polygons:
        p.use_smooth = smooth
    return o


def mod(o, kind, **kw):
    x = o.modifiers.new(kind, kind)
    for k, v in kw.items():
        setattr(x, k, v)
    return o


def put(o, loc=(0, 0, 0), rot=(0, 0, 0), s=1):
    """도 단위 회전과 이동을 이미 있는 변환 앞에 곱한다. 목록도 받는다."""
    sc = (s, s, s) if isinstance(s, (int, float)) else s
    M = Matrix.Translation(loc) @ Euler([math.radians(a) for a in rot]).to_matrix().to_4x4() @ Matrix.Diagonal(sc + (1,))
    for x in (o if isinstance(o, (list, tuple)) else [o]):
        x.matrix_world = M @ x.matrix_world
        bpy.context.view_layer.update()
    return o


def dup(o):
    n = o.copy()
    bpy.context.scene.collection.objects.link(n)
    return n


def rough_up(o, amp, scale=2, seed=0, axis=None):
    """정점을 잡음만큼 밀어 손으로 만든 듯 흐트러뜨린다."""
    off = Vector((seed * 7.3, seed * 3.1, seed * 5.7))
    for v in o.data.vertices:
        n = noise.fractal(v.co * scale + off, .6, 2, 4)
        v.co += (Vector(axis) if axis else v.normal) * n * amp
    o.data.update()
    return o


def lathe(prof, m, seg=72, wob=0, seed=0, cap=True, smooth=True, pleat=0, npleat=0):
    """(반지름, 높이) 윤곽을 돌려 만든 그릇, 병, 열매."""
    V, F, U = [], [], []
    for j, (r, z) in enumerate(prof):
        for i in range(seg):
            a = TAU * i / seg
            k = 1 + (wob * noise.noise(Vector((math.cos(a) * 1.5 + seed, math.sin(a) * 1.5, z * 1.3))) if wob else 0)
            if pleat:
                k += pleat * math.sin(a * npleat + seed) * (.6 + .4 * math.sin(a * 3 + seed))
            V.append((r * k * math.cos(a), r * k * math.sin(a), z))
            U.append((i / seg, j / (len(prof) - 1)))
    for j in range(len(prof) - 1):
        for i in range(seg):
            n = (i + 1) % seg
            F.append((j * seg + i, j * seg + n, (j + 1) * seg + n, (j + 1) * seg + i))
    if cap:
        if prof[0][0] > 1e-4:
            F.append(tuple(reversed(range(seg))))
        if prof[-1][0] > 1e-4:
            F.append(tuple(range((len(prof) - 1) * seg, len(prof) * seg)))
    o = obj("lathe", V, F, m, smooth, U)
    if smooth:
        sharp(o, 38)
    return o


def sharp(o, deg):
    """이 각도보다 꺾인 모서리는 날카롭게 남긴다."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    for e in bm.edges:
        if len(e.link_faces) == 2 and e.calc_face_angle(0) > math.radians(deg):
            e.smooth = False
    bm.to_mesh(o.data)
    bm.free()
    return o


def smoothpts(pts, n):
    """제어점을 지나는 매끈한 곡선."""
    P = [Vector(p) for p in pts]
    P = [P[0] * 2 - P[1]] + P + [P[-1] * 2 - P[-2]]
    out = []
    for i in range(1, len(P) - 2):
        for k in range(n):
            t = k / n
            a, b, c, d = P[i - 1:i + 3]
            out.append(.5 * ((2 * b) + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t ** 3))
    return out + [P[-2]]


def tube(pts, r, m, seg=20, caps=True, flat=1, shape=None, smooth=True):
    """점들을 따라가는 관. r은 숫자, 목록, 또는 0~1을 받는 함수."""
    P = [Vector(p) for p in pts]
    n = len(P)
    V, F, U = [], [], []
    T = [(P[min(i + 1, n - 1)] - P[max(i - 1, 0)]).normalized() for i in range(n)]
    up = Vector((0, 0, 1)) if abs(T[0].z) < .9 else Vector((1, 0, 0))
    u = T[0].cross(up).normalized()
    length = 0
    for i in range(n):
        u = (u - T[i] * u.dot(T[i])).normalized()
        w = T[i].cross(u)
        rr = r(i / (n - 1)) if callable(r) else (r[i] if isinstance(r, (list, tuple)) else r)
        if i:
            length += (P[i] - P[i - 1]).length
        for j in range(seg):
            a = TAU * j / seg
            k = shape(a, i / (n - 1)) if shape else 1
            V.append(P[i] + (u * math.cos(a) + w * math.sin(a) * flat) * rr * k)
            U.append((j / seg, length))
    for i in range(n - 1):
        for j in range(seg):
            k = (j + 1) % seg
            F.append((i * seg + j, i * seg + k, (i + 1) * seg + k, (i + 1) * seg + j))
    if caps:
        F += [tuple(reversed(range(seg))), tuple(range((n - 1) * seg, n * seg))]
    o = obj("tube", V, F, m, smooth, U)
    return sharp(o, 50) if caps and smooth else o


def rope(pts, r, m, turns=9, strands=3):
    """꼰 밧줄: 가닥 세 개가 길을 따라 돈다."""
    P = smoothpts(pts, 14)
    n = len(P)
    out = []
    T = [(P[min(i + 1, n - 1)] - P[max(i - 1, 0)]).normalized() for i in range(n)]
    up = Vector((0, 0, 1)) if abs(T[0].z) < .9 else Vector((1, 0, 0))
    us, u, L = [], T[0].cross(up).normalized(), [0]
    for i in range(n):
        u = (u - T[i] * u.dot(T[i])).normalized()
        us.append(u.copy())
        if i:
            L.append(L[-1] + (P[i] - P[i - 1]).length)
    for s in range(strands):
        q = []
        for i in range(n):
            a = TAU * (s / strands + L[i] * turns)
            q.append(P[i] + (us[i] * math.cos(a) + T[i].cross(us[i]) * math.sin(a)) * r * .52)
        out.append(tube(q, r * .58, m, 10))
    return out


def box(x, y, z, m, bevel=.03, rough=0, seed=0, seg=3):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1)
    bmesh.ops.scale(bm, vec=(x, y, z), verts=bm.verts)
    if rough:
        bmesh.ops.subdivide_edges(bm, edges=bm.edges, cuts=10, use_grid_fill=True)
    me = bpy.data.meshes.new("box")
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new("box", me)
    bpy.context.scene.collection.objects.link(o)
    me.materials.append(m)
    if rough:
        rough_up(o, rough, 2.2, seed)
    for p in me.polygons:
        p.use_smooth = True
    sharp(o, 60)
    if bevel:
        mod(o, "BEVEL", width=bevel, segments=seg, limit_method="ANGLE", angle_limit=.9, harden_normals=False)
    return o


def ball(rx, ry, rz, m, amp=0, scale=1.5, seed=0, sub=5):
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=sub, radius=1)
    me = bpy.data.meshes.new("ball")
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new("ball", me)
    bpy.context.scene.collection.objects.link(o)
    me.materials.append(m)
    for v in me.vertices:
        v.co = Vector((v.co.x * rx, v.co.y * ry, v.co.z * rz))
    me.update()
    if amp:
        rough_up(o, amp, scale, seed)
    for p in me.polygons:
        p.use_smooth = True
    return o


def rock(m, seed=1, size=(1, .8, .7), n=16, amp=.03, bevel=.03, facets=False):
    """깨진 돌: 무작위 점의 볼록 껍질을 다듬고 거칠게 한다."""
    R = random.Random(seed)
    bm = bmesh.new()
    for _ in range(n):
        v = Vector((R.gauss(0, 1), R.gauss(0, 1), R.gauss(0, 1))).normalized() * R.uniform(.82, 1)
        bm.verts.new((v.x * size[0], v.y * size[1], v.z * size[2]))
    res = bmesh.ops.convex_hull(bm, input=bm.verts)
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context="VERTS")
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bmesh.ops.bevel(bm, geom=list(bm.edges), offset=bevel, segments=2, affect="EDGES", profile=.6, clamp_overlap=True, miter_outer="ARC")
    bmesh.ops.triangulate(bm, faces=bm.faces)
    if not facets:
        bmesh.ops.subdivide_edges(bm, edges=bm.edges, cuts=5, use_grid_fill=True)
    me = bpy.data.meshes.new("rock")
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new("rock", me)
    bpy.context.scene.collection.objects.link(o)
    me.materials.append(m)
    if not facets:
        rough_up(o, amp, 3, seed)
        for p in me.polygons:
            p.use_smooth = True
        sharp(o, 28)
    return o


def sheet(fn, nu, nv, m, thick=0, smooth=True):
    """u, v(0~1)를 자리로 바꾸는 함수로 만든 면(잎, 천, 지느러미)."""
    V, F, U = [], [], []
    for j in range(nv + 1):
        for i in range(nu + 1):
            V.append(fn(i / nu, j / nv))
            U.append((i / nu, j / nv))
    for j in range(nv):
        for i in range(nu):
            a = j * (nu + 1) + i
            F.append((a, a + 1, a + nu + 2, a + nu + 1))
    o = obj("sheet", V, F, m, smooth, U)
    if thick:
        mod(o, "SOLIDIFY", thickness=thick, offset=0)
    return o


def plate(poly, depth, m, bevel=.02, seg=3):
    """평면 윤곽(x, z)을 두께만큼 밀어 낸 판."""
    n = len(poly)
    V = [(x, -depth / 2, z) for x, z in poly] + [(x, depth / 2, z) for x, z in poly]
    F = [tuple(range(n)), tuple(reversed(range(n, 2 * n)))] + [(i, i + n, (i + 1) % n + n, (i + 1) % n) for i in range(n)]
    o = obj("plate", V, F, m, True)
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(o.data)
    bm.free()
    sharp(o, 35)
    if bevel:
        mod(o, "BEVEL", width=bevel, segments=seg, limit_method="ANGLE", angle_limit=.6)
    return o


_leafm = {}


def leafmat(a, b, vein, n=9, rough=.45):
    """가운데 잎맥과 곁잎맥이 있는 잎 재질. UV의 u가 폭, v가 길이다."""
    k = (a, b, vein, n, rough)
    if k in _leafm:
        return _leafm[k]
    m = bpy.data.materials.new("leaf")
    m.use_nodes = True
    N, L = m.node_tree.nodes, m.node_tree.links
    p = next(x for x in N if x.type == "BSDF_PRINCIPLED")

    def math_(op, x, y=None):
        q = N.new("ShaderNodeMath")
        q.operation = op
        for i, s in enumerate((x, y)):
            if s is None:
                continue
            if isinstance(s, (int, float)):
                q.inputs[i].default_value = s
            else:
                L.new(s, q.inputs[i])
        return q.outputs[0]
    sep = N.new("ShaderNodeSeparateXYZ")
    L.new(N.new("ShaderNodeTexCoord").outputs["UV"], sep.inputs[0])
    d = math_("ABSOLUTE", math_("SUBTRACT", sep.outputs[0], .5))
    mid = math_("LESS_THAN", d, .022)
    w = math_("FRACT", math_("SUBTRACT", math_("MULTIPLY", sep.outputs[1], n), math_("MULTIPLY", d, 5)))
    side = math_("MULTIPLY", math_("LESS_THAN", w, .09), .55)
    v = math_("MAXIMUM", mid, side)
    nz = N.new("ShaderNodeTexNoise")
    nz.inputs["Scale"].default_value = 6
    mix = N.new("ShaderNodeMixRGB")
    L.new(nz.outputs[0], mix.inputs[0])
    mix.inputs[1].default_value, mix.inputs[2].default_value = rgb(a), rgb(b)
    mx2 = N.new("ShaderNodeMixRGB")
    L.new(v, mx2.inputs[0])
    L.new(mix.outputs[0], mx2.inputs[1])
    mx2.inputs[2].default_value = rgb(vein)
    L.new(mx2.outputs[0], p.inputs["Base Color"])
    bn = N.new("ShaderNodeBump")
    bn.inputs["Strength"].default_value = .5
    bn.inputs["Distance"].default_value = .02
    L.new(v, bn.inputs["Height"])
    L.new(bn.outputs[0], p.inputs["Normal"])
    p.inputs["Roughness"].default_value = rough
    p.inputs["Subsurface Weight"].default_value = .15
    p.inputs["Subsurface Scale"].default_value = .05
    _leafm[k] = m
    return m


def leaf(length, width, m, bend=.35, fold=.25, wave=0, seed=0, tip=1.0, peak=.42, teeth=0):
    """뿌리가 원점이고 +Z로 뻗다가 -Y 쪽으로 휘는 잎."""
    def fn(u, v):
        w = math.sin(math.pi * min(1, v ** (math.log(.5) / math.log(peak)))) ** .8 if 0 < v < 1 else 0
        x = (u - .5) * 2
        e = 1 + (teeth * (abs((v * 14) % 1 - .5)) if teeth and abs(x) > .7 else 0)
        y = -bend * length * v * v - abs(x) * -fold * width * w + wave * math.sin(v * 17 + seed + x) * abs(x) * width
        return Vector((x * width * .5 * w * e, y, length * v * (1 - .25 * bend * v) * tip))
    return sheet(fn, 12, 36, m, thick=.008)


def load(name, mats, parts=None):
    """게임 모델을 읽어 재질 이름마다 재질을 입힌다."""
    before = set(bpy.data.objects)
    bpy.ops.wm.obj_import(filepath=os.path.join(MODELS, name + ".obj"), forward_axis="NEGATIVE_Z", up_axis="Y")
    new = [o for o in bpy.data.objects if o not in before]
    for o in new:
        for s in o.material_slots:
            n = (s.material.name if s.material else "").split(".")[0]
            s.material = mats.get(n, mats.get("*", s.material)) if isinstance(mats, dict) else mats
        if not o.material_slots:
            o.data.materials.append(mats.get(o.name.split(".")[0], mats.get("*")) if isinstance(mats, dict) else mats)
    return new


# ── 촬영 ─────────────────────────────────────────────────────────────────────
def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    _mats.clear()
    _leafm.clear()
    s = bpy.context.scene
    s.render.engine = "CYCLES"
    s.cycles.device = "CPU"
    s.cycles.use_denoising = True
    s.cycles.max_bounces = 8
    s.render.film_transparent = True
    s.render.image_settings.file_format = "PNG"
    s.render.image_settings.color_mode = "RGBA"
    s.view_settings.view_transform = "AgX"
    s.view_settings.look = "AgX - Punchy"
    w = bpy.data.worlds.new("w")
    s.world = w
    w.use_nodes = True
    N, L = w.node_tree.nodes, w.node_tree.links
    bg = next(n for n in N if n.type == "BACKGROUND")
    # 위는 밝은 하늘, 옆은 부드러운 회색, 아래는 따뜻한 땅. 금속에 비칠 거리를 준다.
    tc, sp, rp = N.new("ShaderNodeTexCoord"), N.new("ShaderNodeSeparateXYZ"), N.new("ShaderNodeValToRGB")
    L.new(tc.outputs["Generated"], sp.inputs[0])
    mr = N.new("ShaderNodeMapRange")
    mr.inputs[1].default_value = -1
    L.new(sp.outputs[2], mr.inputs[0])
    L.new(mr.outputs[0], rp.inputs[0])
    e = rp.color_ramp.elements
    e[0].color, e[0].position = (.10, .075, .055, 1), .35
    e[1].color, e[1].position = (.75, .82, .95, 1), .95
    x = e.new(.52)
    x.color = (.30, .30, .31, 1)
    L.new(rp.outputs[0], bg.inputs[0])
    bg.inputs[1].default_value = .75


def area(loc, size, power, color, target):
    d = bpy.data.lights.new("a", "AREA")
    d.size, d.energy, d.color = size, power, color
    o = bpy.data.objects.new("a", d)
    bpy.context.scene.collection.objects.link(o)
    o.location = loc
    o.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()


def shoot(path, view=(.30, -1, .42), size=256, samples=64, fill=.95, expo=0):
    """물건이 화면에 꽉 차게 카메라를 놓고 찍는다."""
    s = bpy.context.scene
    dg = bpy.context.evaluated_depsgraph_get()
    pts = []
    for o in s.objects:
        if o.type != "MESH":
            continue
        ev = o.evaluated_get(dg)
        me = ev.to_mesh()
        step = max(1, len(me.vertices) // 4000)
        pts += [o.matrix_world @ me.vertices[i].co for i in range(0, len(me.vertices), step)]
        ev.to_mesh_clear()
    lo = Vector([min(p[i] for p in pts) for i in range(3)])
    hi = Vector([max(p[i] for p in pts) for i in range(3)])
    ctr, R = (lo + hi) / 2, (hi - lo).length / 2
    d = Vector(view).normalized()
    cam = bpy.data.cameras.new("c")
    cam.lens, cam.sensor_width = 90, 36
    c = bpy.data.objects.new("c", cam)
    s.collection.objects.link(c)
    s.camera = c
    q = d.to_track_quat("Z", "Y")
    c.rotation_euler = q.to_euler()
    inv = q.to_matrix().inverted()
    L = [inv @ (p - ctr) for p in pts]
    half = .5 * 36 / 90 * fill
    lo_, hi_ = R * 1.02, R * 40
    for _ in range(40):
        D = (lo_ + hi_) / 2
        xs = [p.x / (D - p.z) for p in L]
        ys = [p.y / (D - p.z) for p in L]
        if max(max(xs) - min(xs), max(ys) - min(ys)) / 2 > half:
            lo_ = D
        else:
            hi_ = D
    D = hi_
    xs = [p.x / (D - p.z) for p in L]
    ys = [p.y / (D - p.z) for p in L]
    cam.shift_x = (max(xs) + min(xs)) / 2 * 90 / 36
    cam.shift_y = (max(ys) + min(ys)) / 2 * 90 / 36
    c.location = ctr + d * D
    cam.clip_end = D * 4
    cam.clip_start = D * .01
    # 왼쪽 위 따뜻한 주광, 오른쪽 차가운 보조광, 뒤에서 윤곽을 살리는 빛. 크기는 물건에 맞춘다.
    right = q @ Vector((1, 0, 0))
    up = q @ Vector((0, 1, 0))
    k = R * R
    area(ctr + (d * 1.6 - right * 1.9 + up * 2.3) * R, R * 1.6, 130 * k, (1, .95, .86), ctr)
    area(ctr + (d * 2.0 + right * 2.6 + up * .3) * R, R * 2.2, 38 * k, (.82, .90, 1), ctr)
    area(ctr + (d * -2.0 + right * 1.5 + up * 1.9) * R, R * 1.4, 150 * k, (1, .97, .92), ctr)
    s.view_settings.exposure = expo
    s.render.resolution_x = s.render.resolution_y = size
    s.cycles.samples = samples
    s.render.filepath = path
    bpy.ops.render.render(write_still=True)
