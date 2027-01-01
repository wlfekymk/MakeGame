#!/usr/bin/env python3
"""아이템과 건축 부품 아이콘을 실물 사진처럼 찍는다.

사용법:  python3 Tools/icons/render_icons.py [이름 ...] [--out 폴더] [--samples 64] [--sheet 표.png]
  이름이 없으면 전부. --out이 없으면 게임 폴더에 바로 쓴다. 필요: pip install bpy pillow numpy
이미 있는 .meta의 GUID는 건드리지 않는다. 새 아이템을 더할 때는 아래에 @item("이름") 함수를 하나 쓴다.
"""
import math
import os
import random
import re
import sys
import unicodedata
import uuid

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from iconkit import *  # noqa: E402,F403
import iconkit as K  # noqa: E402

ITEMS, VIEWS = {}, {}
sin, cos, pi = math.sin, math.cos, math.pi


def item(name, **view):
    def d(f):
        ITEMS[name] = f
        VIEWS[name] = view
        return f
    return d


# ── 자주 쓰는 재질 ───────────────────────────────────────────────────────────
def WOOD(): return mat("#4a2f1b", "#9a6d42", .7, stretch=(9, 9, .9), scale=2.2, bump=.35, contrast=.3, rvar=.05)
def BARK(): return mat("#45321f", "#9c7c5c", .9, stretch=(5, 5, 1.2), scale=3, bump=.8, contrast=.25)
def CUTW(): return mat("#a87d4e", "#d9b582", .75, stretch=(1, 1, 8), scale=3, bump=.1)
def ROPEM(): return mat("#8a6a41", "#d2b07a", .92, scale=14, stretch=(1, 1, 1), bump=.4, sheen=.3)
def STEEL(): return mat("#8d9196", "#c9ccd0", .32, 1, scale=3, stretch=(1, 1, 14), bump=.06, rvar=.1)
def IRON(): return mat("#33363a", "#73777c", .5, 1, scale=5, bump=.25, rvar=.15)
def RUST(): return mat("#8a4a26", "#b9bcc0", .5, .55, scale=2.2, bump=.3, contrast=.10, rvar=.12)
def BRASS(): return mat("#8a6526", "#d6ac55", .3, 1, scale=4, bump=.05)
def CLOTH(): return mat("#a99c82", "#e0d6bd", .95, scale=3, bump=.35, bscale=60, sheen=.4)
def RUBBER(c="#17181a", d="#2e3033"): return mat(c, d, .5, scale=5, bump=.08)
def STONE(): return mat("#5d5c59", "#a3a19b", .88, scale=3.2, bump=.5, bscale=14, contrast=.2)
def GLASS(c="#eef6f7"): return mat(c, None, .04, trans=1, bump=0, rvar=0, ior=1.45)
def WATER(): return mat("#9fd4e6", None, .02, trans=1, bump=0, rvar=0, ior=1.33)
def GREEN(): return leafmat("#2c5a1c", "#5b8f33", "#9dbb62")
def STEMG(): return mat("#3f6a24", "#7c9c48", .55, scale=4, bump=.1, sss=.1)
def EMBER(): return mat("#1b1512", "#3a2a20", .9, scale=5, bump=.5, emit="#ff5a14", emit_s=0)


def grains(n, fn, make):
    return [fn(i, dup(make)) for i in range(n)]


def steak(raw, bone=True):
    """뼈가 붙은 고기 한 덩이. raw 0 생것, 1 구운 것, 2 훈제."""
    col = [("#7d1a1c", "#c2504a", "#a22c2c"), ("#3a1a0c", "#9a5a2c", "#6d3517"), ("#250d08", "#7a2f18", "#4d190d")][raw]
    m = mat(col[0], col[1], [.32, .42, .28][raw], scale=2.6, stretch=(1, 1, 2), c=col[2], bump=[.12, .4, .3][raw],
            bscale=9, sss=.25 if raw == 0 else .05, coat=[.5, .35, .7][raw], contrast=.2)
    fat = mat(*[("#e8c3a6", "#f5e3cf"), ("#9c5f2a", "#d6a050"), ("#5d2a13", "#94542a")][raw], .4, sss=.3, coat=.4, scale=3)
    o = ball(1, .36, .78, m, .16, 1.1, 4)
    put(o, (.0, 0, .0))
    put(ball(.99, .30, .80, fat, .16, 1.1, 4), (.05, .05, .045))
    if raw:
        char = mat("#0d0806", "#22120b", .7, bump=.3, scale=8)
        for k in range(4 if raw == 1 else 0):
            x = -.55 + k * .36
            pts = []
            for i in range(13):
                t = i / 12 * 1.5 - .75
                px, pz = x + t * .42, t * .72
                e = 1 - (px / .98) ** 2 - (pz / .76) ** 2
                if e > .03:
                    pts.append((px, -.36 * math.sqrt(e) - .035, pz))
            if len(pts) > 2:
                put(tube(pts, .032, char, 8, flat=.5))
    if bone:
        bm = mat("#c9b594", "#f1e6cf", .55, scale=4, bump=.15, sss=.2) if raw < 2 else mat("#8d6c49", "#cbb08a", .55, scale=4, bump=.15)
        b = [tube([(0, 0, 0), (0, 0, .5), (0, 0, .92)], lambda t: .105 - .02 * sin(t * pi), bm, 20),
             put(ball(.14, .12, .13, bm, .02, 3), (.08, 0, .96)), put(ball(.14, .12, .13, bm, .02, 3, 2), (-.08, 0, .97))]
        put(b, (.72, 0, -.42), (0, 128, 0))


def fish(a, b, belly, fin, rough=.25, metal=.5, coat=.8, eye="#111111", grill=False, bend=.10):
    """몸통을 타원 단면으로 잇고 비늘 결을 올린 물고기. 머리가 왼쪽."""
    n, seg = 64, 40
    V, F = [], []

    def prof(t):
        h = .36 * (sin(pi * min(1, t * 1.02) ** .62)) ** .85 if t < .98 else .07
        return max(h, .065 if t > .5 else .015)
    for i in range(n + 1):
        t = i / n
        h, w = prof(t), prof(t) * .48 * (1 - .35 * t)
        x = -1 + 1.75 * t
        zc = bend * sin(t * pi * 1.3) - .03
        for j in range(seg):
            q = TAU * j / seg
            V.append((x, cos(q) * w, zc + sin(q) * h * (1.0 if sin(q) > 0 else .92)))
    for i in range(n):
        for j in range(seg):
            k = (j + 1) % seg
            F.append((i * seg + j, (i + 1) * seg + j, (i + 1) * seg + k, i * seg + k))
    F += [tuple(range(seg)), tuple(reversed(range(n * seg, (n + 1) * seg)))]
    m = mat(a, b, rough, metal, kind="voronoi", scale=17, stretch=(1, 1, 1.5), bump=.16, coat=coat, contrast=.45, rvar=.05)
    # 등은 어둡고 배는 밝게: 높이에 따라 색을 섞는다.
    nt = m.node_tree
    p = next(x for x in nt.nodes if x.type == "BSDF_PRINCIPLED")
    src = p.inputs["Base Color"].links[0].from_socket
    tc, sp, mr, mx = (nt.nodes.new("ShaderNode" + k) for k in ("TexCoord", "SeparateXYZ", "MapRange", "MixRGB"))
    nt.links.new(tc.outputs["Object"], sp.inputs[0])
    mr.inputs[1].default_value, mr.inputs[2].default_value = -.22, .10
    nt.links.new(sp.outputs[2], mr.inputs[0])
    nt.links.new(mr.outputs[0], mx.inputs[0])
    mx.inputs[1].default_value = rgb(belly)
    nt.links.new(src, mx.inputs[2])
    nt.links.new(mx.outputs[0], p.inputs["Base Color"])
    obj("fish", V, F, m)
    fm = mat(fin, belly, .45, scale=2, stretch=(1, 1, 16), bump=.5, coat=.3)
    zt = bend * sin(1 * pi * 1.3) - .03

    def tail(u, v):
        s = (u - .5) * 2
        return Vector((.72 + .46 * v * (.42 + .58 * abs(s) ** 1.3), .03 * sin(u * 30) * v, zt + s * (.06 + .36 * v)))
    sheet(tail, 30, 12, fm, .014)
    sheet(lambda u, v: Vector((-.35 + .72 * u + .16 * v, .012 * sin(u * 50), .26 + bend * .8 - .12 * u + v * .20 * sin(pi * min(1, u * 1.15 + .12)))), 30, 8, fm, .012)
    sheet(lambda u, v: Vector((.12 + .36 * u + .10 * v, 0, -.24 + bend * .6 + .10 * u - v * .14 * (1 - u * .5))), 16, 6, fm, .012)
    put(sheet(lambda u, v: Vector((.30 * v, -.02 - .07 * v, (u - .5) * .22 * (.3 + v))), 14, 8, fm, .012), (-.36, -.155, -.08), (0, 18, 0))
    gill = mat(belly, a, .4, metal * .6, scale=4, bump=.1)
    tube([(-.50 + .07 * cos(q), -.158 - .012 * cos(q * 1.2), .05 + .20 * sin(q)) for q in [(-1.25 + 2.5 * i / 16) for i in range(17)]], .010, gill, 8)
    put(ball(.066, .03, .066, mat("#d9cf9a" if eye == "#111111" else "#d8d2c4", None, .15, .3, bump=0, coat=1), sub=4), (-.72, -.118, .105))
    put(ball(.036, .03, .036, mat(eye, None, .05, bump=0, coat=1), sub=4), (-.72, -.134, .105))
    tube([(-1.0, -.01, -.015), (-.90, -.075, -.055), (-.82, -.10, -.075)], .010, mat("#2a2018"), 8)
    if grill:
        char = mat("#0d0806", "#22120b", .7, bump=.3, scale=8)
        for k in range(5):
            x = -.36 + k * .20
            pts = []
            for i in range(11):
                t = i / 10
                z = -.16 + .34 * t
                xx = x + (t - .5) * .16
                h = prof((xx + 1) / 1.75)
                e = 1 - ((z - bend * .7) / h) ** 2
                if e > .05:
                    pts.append((xx, -h * .48 * (1 - .35 * (xx + 1) / 1.75) * math.sqrt(e) - .008, z))
            if len(pts) > 2:
                tube(pts, .016, char, 8, flat=.6)


def banana(m, s=1, side=0, peel=None):
    tip = mat("#2b2012", "#5b4420", .8, bump=.3)
    P = smoothpts([(0, 0, 1.0), (.03, -.02, .82), (.16, -.04, .5), (.30, -.05, .05), (.30, -.05, -.40), (.16, -.04, -.78), (.05, -.03, -.93)], 9)

    def r(t):
        if t < .14:
            return .055 + .02 * (t / .14)
        q = (t - .14) / .86
        return .075 + .125 * sin(pi * min(1, q * .93 + .05)) ** .55 if q < .96 else .055
    o = [tube(P, r, m, 30, shape=lambda a, t: 1 + .055 * cos(a * 5)), put(ball(.05, .05, .05, tip, .01, 4), P[-1])]
    return o


def bunch(m, angles=(-34, -12, 10, 32)):
    crown = mat("#4c4a1c", "#8d8434", .7, bump=.3)
    for i, a in enumerate(angles):
        put(put(banana(m), (0, 0, -1), (0, 0, a * .6)), (0, i * .04 - .06, 1), (0, a, 0))
    put(ball(.17, .12, .14, crown, .03, 3), (0, 0, .98))


def strawberry(s=1, loc=(0, 0, 0), rot=(0, 0, 0), seed=0):
    red = mat("#8f0d10", "#d8231c", .28, scale=3, sss=.25, coat=.6, bump=.06, c="#c0140f")
    prof = [(.001, -.98), (.14, -.93), (.33, -.74), (.53, -.42), (.68, -.05), (.74, .25), (.70, .48), (.55, .64), (.30, .68), (.001, .62)]
    P = [(p.x, p.z) for p in smoothpts([(r, 0, z) for r, z in prof], 6)]
    P = [(max(r, .001), z) for r, z in P]
    b = lathe(P, red, 64, .08, seed, cap=False)
    sd = ball(.026, .016, .042, mat("#b98a2c", "#edd07a", .45, bump=0), sub=2)
    o = [b]
    V = [v.co.copy() for v in b.data.vertices]
    NN = [v.normal.copy() for v in b.data.vertices]
    R = random.Random(seed)
    for row in range(11):
        z = -.84 + row * .135
        ring = [(abs(v.z - z), i) for i, v in enumerate(V)]
        zz = min(ring)[1]
        k0 = zz - zz % 64
        rad = math.hypot(V[k0].x, V[k0].y)
        cnt = max(4, int(TAU * rad / .24))
        for c in range(cnt):
            i = k0 + int((c + .5 * (row % 2)) / cnt * 64) % 64
            x = dup(sd)
            x.matrix_world = Matrix.Translation(V[i] + NN[i] * .002) @ NN[i].to_track_quat("Y", "Z").to_matrix().to_4x4()
            o.append(x)
    bpy.data.objects.remove(sd)
    lm = leafmat("#2f6a1e", "#5f9a34", "#a5c46a", 6)
    for i in range(9):
        o.append(put(leaf(.62 * R.uniform(.85, 1.1), .30, lm, .75, .2, peak=.4), (0, 0, .64), (78 + R.uniform(-9, 9), 0, i * 40 + R.uniform(-8, 8))))
    o.append(tube([(0, 0, .6), (.03, 0, .82), (.13, .0, 1.02)], .045, STEMG(), 12))
    return put(o, loc, rot, s)


def raspberry(s=1, loc=(0, 0, 0), rot=(0, 0, 0), seed=0):
    m = mat("#7d0a22", "#d0274a", .25, scale=2, sss=.4, coat=.7, bump=0)
    d = ball(.17, .17, .155, m, sub=3)
    o = []
    for row in range(8):
        t = row / 7
        z, r = .52 - 1.15 * t, .50 * (1 - t ** 2.4 * .82)
        n = max(3, round(TAU * r / .27))
        for i in range(n):
            a = TAU * (i + .5 * (row % 2)) / n
            x = dup(d)
            o.append(put(x, (r * cos(a), r * sin(a), z), (0, 0, math.degrees(a))))
    o.append(put(dup(d), (0, 0, -.68)))
    bpy.data.objects.remove(d)
    lm = leafmat("#4b7a34", "#86a95a", "#b9cf8c", 5)
    for i in range(5):
        o.append(put(leaf(.55, .2, lm, .5, .2), (0, 0, .60), (74, 0, i * 72 + 20)))
    o.append(tube([(0, 0, .55), (.02, 0, .85), (.1, 0, 1.05)], .035, STEMG(), 10))
    return put(o, loc, rot, s)


def blueberry(loc, r=.42, rot=(0, 0, 0), seed=0):
    m = mat("#1c2a5e", "#7c8fc4", .55, scale=1.6, bump=.05, contrast=.3, c="#33468c", sss=.1)
    dark = mat("#0d1430", "#26315c", .7, bump=.2)
    prof = [(.001, -1), (.5, -.87), (.87, -.5), (1, 0), (.90, .45), (.62, .78), (.36, .88), (.34, .80), (.001, .74)]
    P = [(max(p.x, .001), p.z) for p in smoothpts([(a, 0, z) for a, z in prof], 6)]
    o = [lathe(P, m, 48, .03, seed, cap=False)]
    for i in range(5):
        o.append(put(sheet(lambda u, v: Vector(((u - .5) * .34 * (1 - v), 0, v * .26)), 4, 4, dark, .03), (.34 * cos(i * TAU / 5), .34 * sin(i * TAU / 5), .84), (25, 0, math.degrees(i * TAU / 5) + 90)))
    return put(o, loc, rot, r)


def corn(cooked=0):
    k = mat(*[("#e0a21c", "#ffd85a"), ("#8a4a10", "#f0b030")][cooked], .3, scale=1.2, sss=.25, coat=.6, bump=.05, contrast=.2 if cooked else .3)
    burnt = mat("#2a1206", "#6b3610", .5, bump=.2)
    d, db = ball(.085, .075, .070, k, sub=3), ball(.085, .075, .070, burnt, sub=3)
    R = random.Random(3)
    lathe([(.28, -1.0), (.34, -.6), (.32, .3), (.16, .96), (.02, 1.08)], mat("#c98a20"), 40)
    for row in range(25):
        z = -.92 + row * .080
        t = (z + .92) / 1.95
        r = .36 * (1 - max(0, t - .45) ** 2 * 2.6)
        for i in range(16):
            a = TAU * i / 16
            ch = cooked and noise.noise(Vector((cos(a) * 1.5, sin(a) * 1.5, z * 2))) > .12
            x = dup(db if ch else d)
            s = max(.45, r / .36)
            put(x, (r * cos(a), r * sin(a), z), (0, 0, math.degrees(a)), (1, s, 1))
    for x in (d, db):
        bpy.data.objects.remove(x)
    husk = leafmat("#5d8a2e", "#a3bd5c", "#d3dd98", 2, .55) if not cooked else leafmat("#7a6a2c", "#b39a55", "#d8c487", 2, .7)
    for i, (a, l, b) in enumerate([(-75, 1.5, 32), (20, 1.25, 48), (95, 1.6, 34), (170, 1.5, 26), (-140, 1.3, 30)]):
        put(leaf(l, .72, husk, .28, .55, .02, i, peak=.32), (0, 0, -1.16), (-b + 24, 0, a + 90))
    tube([(0, 0, -1.42), (0, 0, -1.05)], lambda t: .12 + .12 * t, STEMG(), 18)
    for o in list(bpy.context.scene.objects):
        put(o, (0, 0, 0), (0, 32, 0))


def tomato(s=1, loc=(0, 0, 0), rot=(0, 0, 0)):
    m = mat("#a80f08", "#e0331a", .16, scale=1.3, sss=.2, coat=.8, bump=.02, c="#cc1d0e")
    P = [(max(p.x, .001), p.z) for p in smoothpts([(.001, 0, -.72), (.35, 0, -.72), (.78, 0, -.48), (.98, 0, 0), (.88, 0, .48), (.50, 0, .74), (.22, 0, .68), (.001, 0, .55)], 7)]
    o = [lathe(P, m, 90, .03, 2, cap=False)]
    for v in o[0].data.vertices:
        a = math.atan2(v.co.y, v.co.x)
        k = 1 - .05 * max(0, cos(a * 5)) ** 6 * max(0, v.co.z + .2)
        v.co.x *= k
        v.co.y *= k
    lm = leafmat("#2f5f1e", "#5a8f30", "#8fb35a", 3)
    for i in range(6):
        o.append(put(leaf(.66, .17, lm, .55 if i % 2 else .25, .3, .03, i), (0, 0, .58), (68, 0, i * 60 + 12)))
    o.append(tube([(0, 0, .55), (.02, 0, .8), (.12, 0, 1.0)], lambda t: .06 - .015 * t, STEMG(), 14))
    return put(o, loc, rot, s)


def sweetpotato(loc=(0, 0, 0), rot=(0, 0, 0), seed=1, s=1, baked=False):
    m = mat("#4f1526", "#a34a5c", .7, scale=2.5, stretch=(1, 3, 3), bump=.3, bscale=9, c="#7c2a3d") if not baked else \
        mat("#1e0d0a", "#6b3529", .75, scale=2.5, stretch=(1, 3, 3), bump=.6, bscale=7, c="#45201a")
    P = smoothpts([(-1.05, 0, -.05), (-.75, 0, .0), (-.25, 0, .06), (.3, 0, .03), (.8, 0, -.06), (1.1, 0, -.02)], 10)
    o = tube(P, lambda t: .03 + .40 * sin(pi * t) ** .72, m, 40, shape=lambda a, t: 1 + .10 * noise.noise(Vector((cos(a) + seed, sin(a), t * 5))))
    hair = mat("#7a4a3a", "#a87b62", .9)
    L = [o]
    if not baked:
        for i in range(3):
            L.append(tube([P[5 + i * 20] + Vector((0, -.2, -.1)), P[5 + i * 20] + Vector((.05, -.30, -.16)), P[5 + i * 20] + Vector((.13, -.34, -.14))], lambda t: .012 * (1.1 - t), hair, 8))
    return put(L, loc, rot, s)


def pouch(seed_make, n, band="#7a3b22", extra=None, spill=9):
    """입을 벌린 삼베 씨앗 자루와 쏟아진 씨앗."""
    bur = mat("#8d7450", "#cdb486", .95, scale=3, bump=.5, bscale=45, sheen=.4)
    P = [(p.x, p.z) for p in smoothpts([(.50, 0, -.78), (.70, 0, -.70), (.80, 0, -.36), (.72, 0, .05), (.56, 0, .32), (.58, 0, .46), (.70, 0, .62)], 8)]
    o = lathe(P, bur, 110, .10, 3, cap=False, pleat=.035, npleat=13)
    mod(o, "SOLIDIFY", thickness=.035, offset=-1)
    put(lathe([(.001, -.77), (.52, -.77)], bur, 40, cap=False))
    for k in range(2):
        rope([((.585 + .01 * k) * cos(a), (.585 + .01 * k) * sin(a), .30 + .055 * k) for a in [i * TAU / 24 for i in range(25)]], .032, mat(band, "#c9a06a", .9, scale=20, bump=.3), 7)
    R = random.Random(n)
    for i in range(n):
        a, r = R.uniform(0, TAU), .47 * math.sqrt(R.random())
        put(dup(seed_make), (r * cos(a), r * sin(a), .46 + .14 * (1 - (r / .47) ** 2) + R.uniform(-.02, .03)), (R.uniform(0, 360), R.uniform(0, 360), 0))
    for i in range(spill):
        put(dup(seed_make), (.2 + .75 * R.random(), -.78 - .36 * R.random(), -.72), (R.uniform(-20, 20), R.uniform(-20, 20), R.uniform(0, 360)))
    bpy.data.objects.remove(seed_make)
    if extra:
        extra()


def crate_boards(w, d, h, m, n=3, t=.05):
    o = []
    bh = h / n
    for k in range(n):
        for s in (-1, 1):
            o.append(put(box(w, t, bh * .94, m, .012, .006, k), (0, s * d / 2, bh * (k + .5))))
            o.append(put(box(t, d, bh * .94, m, .012, .006, k + 9), (s * w / 2, 0, bh * (k + .5))))
    return o


def crystals(m, base, specs, glow=None):
    for x, y, h, r, ax, ay in specs:
        sg = 6
        V = [(r * cos(i * TAU / sg), r * .85 * sin(i * TAU / sg), 0) for i in range(sg)]
        V += [(r * .92 * cos(i * TAU / sg), r * .78 * sin(i * TAU / sg), h * (.72 + .05 * (i % 3))) for i in range(sg)] + [(r * .12, 0, h)]
        F = [(i, (i + 1) % sg, (i + 1) % sg + sg, i + sg) for i in range(sg)] + [(i + sg, (i + 1) % sg + sg, 2 * sg) for i in range(sg)] + [tuple(reversed(range(sg)))]
        o = obj("x", V, F, m, False)
        mod(o, "BEVEL", width=.012, segments=2)
        put(o, (x, y, -.15), (ax, ay, x * 50))
    if base:
        put(rock(base, 5, (.95, .7, .36), 22, .05), (0, 0, -.25))


STATION = lambda: {"w": texmat("build_wood", .78), "s": texmat("build_station", .8), "c": texmat("crops", .6), "a": texmat("build_stone_a", .85),
                   "e": texmat("build_station", .9, emit="build_station_e"), "o": mat("#3f93b5", None, .05, bump=0, coat=1, rvar=0), "*": texmat("build_station", .8)}


def station(name, rot=0, view=None):
    def f():
        put(load("station_" + name, STATION()), (0, 0, 0), (0, 0, rot))
    return f


def tool(name, blade=None):
    steel = blade or texmat("tool_steel", .36, .85)
    o = load(name, {"metal": steel, "wood": WOOD(), "wrap": mat("#7a5630", "#c49a62", .9, scale=16, bump=.4)})
    return o


def lean(a=42):
    for o in list(bpy.context.scene.objects):
        put(o, (0, 0, 0), (0, a, 0))


FRONT = dict(view=(.0, -1, .12))

# ── 재료 ─────────────────────────────────────────────────────────────────────


@item("가는구리선")
def _():
    cu = mat("#9c4a1e", "#f0a06a", .25, 1, scale=3, bump=.03)
    for k in range(3):
        P = []
        for i in range(24 * 7 + 1):
            a = TAU * i / 24
            t = i / (24 * 7)
            P.append(((.72 + .07 * k) * cos(a), (.72 + .07 * k) * sin(a), (-.28 + .56 * (t if k % 2 else 1 - t)) + .01 * sin(a * 3 + k)))
        if k == 2:
            P += [(.9, .35, .30), (1.05, .5, .46), (1.02, .62, .68)]
        tube(P, .036, cu, 10)
    for a in (20, 200):
        put(tube([(.68 + .13 * cos(q), 0, .36 * sin(q)) for q in [i * TAU / 20 for i in range(21)]], .024, cu, 8), (0, 0, 0), (0, 0, a))


@item("강철")
def _():
    m = mat("#6b7078", "#aeb4bb", .30, 1, scale=3, stretch=(1, 6, 1), bump=.08, rvar=.12)
    P = [(-.34, -.15), (.34, -.15), (.25, .15), (-.25, .15)]
    for x, z, y, r in ((-.37, 0, 0, 3), (.37, 0, .02, -2), (0, .31, 0, 1)):
        o = plate([(a, b) for a, b in P], 1.7, m, .035)
        put(o, (x, y, z), (0, 0, r))


@item("고무보트", view=(.45, -1, .75))
def _():
    m = mat("#b8480f", "#e8731f", .42, scale=3, bump=.05, coat=.2)
    g = RUBBER("#3a3d40", "#585c60")
    P = [(1.15 * cos(a) * (1 + .12 * cos(a)), .66 * sin(a) * (1 - .12 * cos(a)), .10 * max(0, cos(a)) ** 2) for a in [i * TAU / 72 for i in range(73)]]
    tube(P, .235, m, 28, caps=False)
    put(ball(1.1, .62, .07, g, sub=4), (0, 0, -.12))
    for x in (-.35, .35):
        put(tube([(x, -.62, .08), (x, .62, .08)], .14, m, 24))
    rope([(x * 1.22, y * 1.35, z + .10 + .05 * sin(i * 1.05)) for i, (x, y, z) in enumerate(P[::4])], .022, mat("#d8d3c4", "#f5f1e6", .9), 9)
    w = WOOD()
    put([tube([(0, 0, -.95), (0, 0, .55)], .035, w, 12), put(box(.20, .03, .5, w, .02), (0, 0, .75))], (.05, -.25, .36), (0, 78, 14))


@item("금간유리알")
def _():
    g = mat("#8fb4bd", "#dff0f2", .04, scale=1.1, bump=0, rvar=0, trans=.55, coat=1, contrast=.4)
    put(ball(.9, .9, .9, g, sub=6))
    cr = mat("#f4fbfc", None, .4, bump=0, emit="#ffffff", emit_s=.15)
    R = random.Random(5)
    c0 = Vector((.12, -1, .18))

    def crack(p, a, n, w):
        P = [p.normalized() * .905]
        for k in range(n):
            a += R.uniform(-.55, .55)
            p = p + Vector((cos(a), 0, sin(a))) * R.uniform(.10, .17)
            q = Vector((p.x, -math.sqrt(max(.02, 1 - p.x ** 2 - p.z ** 2)), p.z))
            P.append(q.normalized() * .905)
            if k == 1 and w > .008:
                crack(q, a + R.choice((-.8, .8)), 3, w * .6)
        tube(P, lambda t: w * (1.1 - t), cr, 6)
    for i in range(8):
        crack(c0, i * TAU / 8 + R.uniform(-.2, .2), 5, .013)
    put(rock(cr, 3, (.06, .02, .05), 8, 0, .004, True), c0.normalized() * .9)


@item("금속조각")
def _():
    m = RUST()
    R = random.Random(8)
    for i, (x, z, r, s) in enumerate([(-.25, 0, 12, 1), (.45, -.18, -28, .8), (.05, .34, 60, .62)]):
        poly = [(cos(a) * s * R.uniform(.55, 1), sin(a) * s * R.uniform(.4, .75)) for a in [k * TAU / 9 + R.uniform(-.2, .2) for k in range(9)]]
        o = plate(poly, .07, m, .012)
        mod(o, "SUBSURF", levels=0)
        put(o, (x, i * -.22, z), (18 * (i - 1), r, 20 * i - 15))
        for k in range(3):
            put(ball(.045, .035, .045, IRON(), sub=3), (x + R.uniform(-.3, .3) * s, i * -.22 - .05, z + R.uniform(-.2, .2) * s))


@item("나뭇가지")
def _():
    b = BARK()
    for i, (r, z, y) in enumerate([(28, .05, 0), (44, -.06, -.18), (12, -.12, -.30)]):
        P = smoothpts([(-1, 0, 0), (-.5, .03, .06 * (1 - i)), (0, 0, -.03), (.5, -.04, .05), (1, 0, .0)], 10)
        o = [tube(P, lambda t: .095 - .035 * t, b, 20, shape=lambda a, t, i=i: 1 + .22 * noise.noise(Vector((cos(a) * 2 + i * 5, sin(a) * 2, t * 7))))]
        o.append(put(tube([(0, 0, 0), (.16, -.04, .20), (.30, -.05, .46)], lambda t: .045 - .02 * t, b, 12), (.1, 0, .02)))
        for x, rr in ((-1.0, .088), (1.0, .055)):
            o.append(put(ball(.012, rr, rr, CUTW(), sub=3), (x, 0, 0)))
        put(o, (0, y, z), (0, -r, 0))


@item("노끈", view=(.2, -1, .8))
def _():
    m = ROPEM()
    P = []
    for i in range(20 * 5 + 1):
        a = TAU * i / 20
        r = .78 - .05 * (i // 50) + .05 * sin(a * 1.9)
        P.append((r * cos(a), r * sin(a), -.16 + .40 * i / 100 + .03 * sin(a * 2.3)))
    P += [(.95, .0, .05), (1.1, -.4, -.14), (.9, -.85, -.18)]
    rope(P, .088, m, 3.1)
    for a in (100, 260):
        rope([(.76 + .2 * cos(q), 0, .04 + .32 * sin(q)) for q in [i * TAU / 12 for i in range(13)]], .05, m, 5)
        for o in list(bpy.context.scene.objects)[-3:]:
            put(o, (0, 0, 0), (0, 0, a))


@item("대나무")
def _():
    m = mat("#4f7a2a", "#a3b85a", .35, scale=1.5, stretch=(6, 6, .7), bump=.05, coat=.4, c="#7a9c3e")
    jm = mat("#a89a5e", "#d8cf98", .6)
    for i, (x, y, h, r) in enumerate([(-.28, 0, 1.0, .17), (.10, -.14, .88, .18), (.42, .08, 1.06, .155)]):
        prof, z = [], -1.0
        while z < h:
            prof += [(r * 1.07, z), (r * 1.0, z + .03), (r * .97, z + .25), (r * 1.0, z + .46), (r * 1.08, z + .49)]
            z += .5
        prof = [p for p in prof if p[1] <= h] + [(r, h), (r * .78, h), (r * .76, h - .25), (.001, h - .25)]
        o = [lathe(prof, m, 48, cap=False)]
        o += [put(lathe([(r * 1.08, k - .012), (r * 1.1, k), (r * 1.08, k + .012)], jm, 48, cap=False)) for k in (-.5, 0, .5)]
        put(o, (x, y, 0), (0, (i - 1) * 7 + 8, 0))
    for z in (-.35, -.27):
        P = [(.10 + .57 * cos(a), .30 * sin(a) - .03, z) for a in [k * TAU / 20 for k in range(21)]]
        rope(P, .04, ROPEM(), 7)
    lm = leafmat("#3f7a22", "#7fae40", "#b4cf7a", 2)
    for a, l in ((60, .7), (95, .62), (30, .5)):
        put(leaf(l, .15, lm, .4), (.62, .0, .52), (0, a, 0))


@item("대리석")
def _():
    m = mat("#9a9a9e", "#f4f2ee", .18, kind="wave", scale=.8, detail=9, bump=.02, coat=.5, contrast=.42, c="#e6e4e0", sss=.1)
    put(box(1.7, 1.1, .8, m, .04, .02, 3), (0, 0, 0), (0, 0, 8))
    put(box(.62, .55, .42, m, .03, .02, 5), (.62, -.85, -.19), (0, 0, -20))


@item("돌조각")
def _():
    put(rock(STONE(), 3, (.9, .7, .72), 15, .04))
    put(rock(STONE(), 9, (.40, .36, .30), 12, .03), (.80, -.55, -.42))
    put(rock(STONE(), 12, (.26, .22, .20), 11, .02), (-.72, -.62, -.50))


@item("부싯돌")
def _():
    m = mat("#4b423b", "#8a7c6c", .3, scale=1.5, bump=.12, coat=.4, c="#665a4f")
    c = mat("#c9bda2", "#efe6d0", .9, scale=4, bump=.35)
    for loc, rot, s, sd in (((-.12, .1, .08), (0, 0, 0), 1, 23), ((.66, -.62, -.42), (10, 40, 30), .5, 27)):
        o = [rock(m, sd, (.9, .55, .70), 20, .012, .03), put(rock(c, sd, (.9, .55, .70), 20, .03, .05), (-.07, .10, .05), (0, 0, 0), (.99, .97, .98))]
        put(o, loc, rot, s)


@item("석재")
def _():
    m = mat("#6b6a66", "#b5b2aa", .9, scale=3.5, bump=.5, bscale=20, contrast=.2)
    put(box(1.25, .8, .6, m, .05, .045, 1), (-.28, .1, -.3), (0, 0, 4))
    put(box(1.2, .8, .58, m, .05, .045, 7), (.15, .05, .32), (0, 0, -9))
    put(box(.7, .6, .5, m, .05, .04, 4), (.85, -.35, -.35), (0, 0, 24))


@item("흑요석")
def _():
    m = mat("#050506", "#16141b", .06, scale=1.6, bump=.10, coat=1, rvar=.04)
    put(rock(m, 41, (.85, .6, 1.0), 12, 0, .012, True), (-.1, 0, .1))
    put(rock(m, 44, (.42, .3, .5), 10, 0, .01, True), (.78, -.42, -.42), (0, 30, 0))


@item("천둥석")
def _():
    crystals(mat("#06184a", "#5aa4ff", .07, scale=1.1, bump=.03, trans=.35, coat=1, contrast=.3, c="#1a4fb8", emit="#1a5cff", emit_s=.06), STONE(),
             [(0, .05, 1.35, .25, 0, 4), (.40, 0, .95, .19, 4, 24), (-.42, .0, 1.0, .20, 6, -22), (.16, -.28, .62, .15, 28, 10), (-.2, -.3, .5, .13, 30, -14)])


@item("심해발광석")
def _():
    crystals(mat("#003f3a", "#3fe6cc", .08, scale=1.1, bump=.03, trans=.3, coat=1, contrast=.3, c="#0a9a86", emit="#00ffc8", emit_s=.16), mat("#14181c", "#353c42", .6, bump=.4, scale=3),
             [(0, .05, 1.1, .28, 0, -5), (.45, 0, 1.25, .20, 2, 20), (-.45, 0, .8, .22, 6, -26), (.12, -.3, .7, .16, 24, 6), (-.28, -.28, .48, .13, 34, -20)])


@item("소금")
def _():
    m = mat("#dfe3e6", "#ffffff", .35, scale=3, sss=.35, bump=.15, coat=.3)
    put(rough_up(lathe([(.95, -.35), (.8, -.28), (.45, -.02), (.18, .16), (.001, .2)], m, 90, .2, 3, cap=False), .05, 5))
    R = random.Random(4)
    for i in range(150):
        a, r = R.uniform(0, TAU), 1.05 * math.sqrt(R.random())
        z = .22 - .55 * r ** 1.1
        s = R.uniform(.05, .13)
        put(box(s, s, s, m, .008), (r * cos(a), r * sin(a), max(-.34, z) + s * .3), (R.uniform(0, 90),) * 3)
    put(box(.42, .42, .42, mat("#eef3f6", None, .08, trans=.7, bump=0, sss=.2), .02), (.05, -.1, .34), (35, 25, 20))


@item("송진")
def _():
    a = mat("#a04a06", "#f2a326", .08, scale=1.5, trans=.55, sss=.4, coat=1, bump=.02)
    put(tube([(-.2, .12, -1), (-.2, .12, 0), (-.18, .12, 1)], .55, BARK(), 48, shape=lambda q, t: 1 + .12 * noise.noise(Vector((cos(q) * 3, sin(q) * 3, t * 4)))))
    put(ball(.012, .0, .0, CUTW(), sub=1))
    for x, z, rx, rz, s in ((.05, .30, .26, .36, 1), (.12, -.15, .22, .44, 2), (-.02, -.60, .30, .28, 3), (.30, -.42, .16, .30, 5)):
        put(ball(rx, .20, rz, a, .05, 2, s), (x, -.40, z))
    put(ball(.30, .26, .22, a, .05, 2, 9), (.55, -.62, -.84))


@item("가죽", hide=True)
def _():
    pass


@item("천조각", view=(.3, -1, .75))
def _():
    m = CLOTH()
    for i in range(3):
        def f(u, v, i=i):
            a = v * 2 - 1
            x = (u - .5) * (1.95 - .07 * i)
            # 앞쪽은 접힌 자리라 둥글게 말려 들어가고, 뒤쪽은 두 겹 끝이 보인다.
            th = .085
            if v < .45:
                y, z = -.60 + 1.2 * (v / .45), th
            elif v < .55:
                q = (v - .45) / .10 * pi
                y, z = .60 + th * sin(q), th * cos(q)
            else:
                y, z = .60 - 1.2 * (v - .55) / .45, -th
            return Vector((x, -y, z + i * .215 + .022 * sin(x * 5 + i * 2) + .018 * sin(y * 7 + x * 3 + i)))
        put(sheet(f, 60, 90, m, .035), (0, 0, 0), (0, 0, i * 4 - 4))
    st = mat("#8a7a5c", "#b5a582", .9)
    for k in range(12):
        x = -.82 + k * .15
        tube([(x, -.58, .535), (x + .07, -.58, .54)], .008, st, 6)


@item("은빛얇은막")
def _():
    m = mat("#b9bec6", "#eef1f5", .14, 1, scale=3, bump=.05, rvar=.06)

    def fn(u, v):
        x, y = (u - .5) * 2, (v - .5) * 1.9
        z = .20 * noise.fractal(Vector((x * 1.4, y * 1.4, 2)), .6, 2, 3) + .10 * abs(((x + y) * 2.2) % 1 - .5) + .10 * abs(((x - y * .6) * 1.7) % 1 - .5)
        return Vector((x * (1 - .06 * sin(v * 11)), y * (1 - .06 * sin(u * 13)), z))
    put(sheet(fn, 90, 90, m, .01), (0, 0, 0), (38, 0, 12))


@item("야자잎", view=(.1, -1, .2))
def _():
    lm = leafmat("#2f6420", "#6d9a38", "#b0c070", 1, .4)
    P = smoothpts([(-1.15, 0, -.75), (-.5, -.05, -.25), (.2, -.05, .25), (.85, 0, .5), (1.2, .05, .48)], 9)
    tube(P, lambda t: .045 - .03 * t, mat("#7d7a34", "#b6b05e", .5), 12)
    for i in range(5, len(P) - 1):
        t = i / len(P)
        d = (P[i + 1] - P[i - 1]).normalized()
        ang = math.degrees(math.atan2(d.x, d.z))
        L = .95 * sin(pi * min(1, t * .9 + .1)) ** .6 * (1 - .3 * t)
        for s in (-1, 1):
            put(leaf(L, .13, lm, .22, .5, peak=.3), P[i], (12, ang + s * 52, 0))


@item("약초")
def _():
    lm = leafmat("#34611f", "#6f9a3c", "#aebf74", 8)
    R = random.Random(2)
    for i in range(15):
        a = -62 + i * 124 / 14
        put(leaf(1.25 * R.uniform(.8, 1.05) * (1 - abs(a) / 260), .34, lm, .25, .3, .03, i), (a / 400, R.uniform(-.1, .1), -.35), (R.uniform(-14, 14), a, 0))
    fl = mat("#8a72c8", "#d6c9f2", .6, sss=.3)
    for a in (-16, 3, 20):
        st = tube([(0, 0, 0), (.0, .03, .6), (.02, 0, 1.25)], .018, STEMG(), 8)
        o = [st] + [put(ball(.05, .05, .05, fl, .01, 5, k, 3), (.10 * cos(k * 2.4) * (1 - k / 22), .10 * sin(k * 2.4) * (1 - k / 22), 1.0 + k * .018)) for k in range(18)]
        put(o, (0, .05, -.35), (0, a, 0))
    for a in range(-20, 21, 5):
        put(tube([(0, 0, 0), (a / 300, 0, -.62)], .03, STEMG(), 10), (a / 200, R.uniform(-.06, .06), -.3))
    for z in (-.40, -.33):
        rope([(.17 * cos(q), .14 * sin(q), z) for q in [k * TAU / 12 for k in range(13)]], .035, ROPEM(), 9)


@item("해조류")
def _():
    m = leafmat("#16321a", "#3f6b2c", "#6f8f45", 1, .22)
    for i, (x, h, y) in enumerate([(-.5, 1.7, .1), (-.2, 2.0, 0), (.12, 1.85, -.1), (.42, 1.6, .05), (.0, 1.3, -.2), (-.36, 1.2, -.15)]):
        sheet(lambda u, v, i=i, x=x, h=h, y=y: Vector((x * (.35 + .9 * v) + .16 * sin(v * 9 + i * 1.7) + (u - .5) * (.30 * sin(pi * min(1, v * .93 + .07)) ** .5),
                                                       y + .09 * sin(v * 11 + u * 3 + i) + .05 * abs(u - .5) * sin(v * 50), -1 + h * v)), 10, 90, m, .014)
    put(rock(STONE(), 6, (.48, .36, .2), 14, .04), (0, 0, -1.05))


@item("야자씨앗")
def _():
    h = mat("#3d2a18", "#8f6d45", .95, scale=2, stretch=(9, 9, .8), bump=.8)
    put(ball(.72, .72, .80, h, .05, 2), (0, 0, -.35))
    lm = leafmat("#4b8a25", "#8fbf4a", "#c6dd8c", 1)
    for a, l in ((-34, 1.1), (4, 1.35), (38, 1.05)):
        put(leaf(l, .34, lm, .22, .6, peak=.45), (0, -.02, .30), (0, a, 0))
    tube([(0, 0, .2), (0, 0, .62)], lambda t: .09 - .03 * t, STEMG(), 14)


@item("고구마모종")
def _():
    sweetpotato((0, 0, -.62), (0, 8, 0), 2, .95)
    lm = leafmat("#2e6425", "#64983a", "#9a5a6a", 4)
    for i, (a, h, s) in enumerate([(-38, .8, .62), (-12, 1.1, .7), (16, 1.0, .66), (42, .75, .6)]):
        e = (sin(math.radians(a)) * h, -.08, -.35 + cos(math.radians(a)) * h)
        tube(smoothpts([(0, 0, -.35), (e[0] * .4, 0, -.35 + h * .55), e], 8), .025, mat("#6b3040", "#8d9a4c", .5), 10)
        put(leaf(s, s * .85, lm, .3, .25, .02, i, peak=.30), e, (-38, a * 1.5, 0))


def ball_seed(a, b, r=(.06, .045, .085), rough=.4): return ball(*r, mat(a, b, rough, scale=5, bump=.05), sub=3)


@item("딸기씨앗")
def _():
    pouch(ball_seed("#b98a2c", "#e8cf85", (.05, .03, .07)), 190, extra=lambda: strawberry(.34, (-.62, -.78, -.50), (0, 20, 0)))


@item("약초씨앗")
def _():
    def ex():
        lm = leafmat("#34611f", "#6f9a3c", "#aebf74", 8)
        for a in (-50, -15, 20, 55):
            put(leaf(.55, .24, lm, .3, .3), (-.60, -.86, -.72), (10, a, 0))
    pouch(ball_seed("#3b2a1a", "#7d6040", (.05, .05, .05)), 200, "#2f5a2a", ex)


@item("옥수수씨앗")
def _():
    pouch(ball_seed("#d08f16", "#ffd45a", (.085, .06, .10), .3), 120, spill=8)


@item("토마토씨앗")
def _():
    pouch(ball_seed("#c9ad78", "#efdcae", (.07, .022, .085), .6), 150, extra=lambda: tomato(.30, (-.60, -.78, -.50), (12, 0, 0)))


@item("해조류씨앗")
def _():
    def ex():
        m = leafmat("#16321a", "#3f6b2c", "#6f8f45", 1, .22)
        for i in range(4):
            sheet(lambda u, v, i=i: Vector((-.72 + (i - 1.5) * (.05 + .22 * v) + .05 * sin(v * 9 + i) + (u - .5) * .13 * sin(pi * min(1, v * .93 + .07)) ** .5, -.86 - .03 * i, -.74 + (.55 + .12 * (i % 2)) * v)), 6, 40, m, .012)
    pouch(ball_seed("#24402a", "#6f8f5a", (.055, .055, .055), .3), 190, "#235a55", ex)


@item("토마토")
def _():
    tomato()


@item("딸기")
def _():
    strawberry(1, (0, 0, 0), (0, 14, 0))


@item("산딸기")
def _():
    raspberry(.72, (-.42, .1, -.1), (0, 18, 0), 1)
    raspberry(.72, (.42, .0, -.2), (-10, -30, 0), 2)
    raspberry(.70, (.0, -.55, -.42), (-38, 70, 0), 3)


@item("블루베리")
def _():
    for i, (x, y, z, r, rx, ry) in enumerate([(-.45, .1, -.1, .42, 30, -10), (.38, .05, -.12, .44, 48, 20), (-.02, -.45, -.18, .44, 62, -8), (.0, .05, .50, .40, 40, 5), (.72, -.45, -.26, .33, 70, 40), (-.72, -.42, -.26, .33, 20, -40)]):
        blueberry((x, y, z), r, (rx, ry, i * 40), i)
    lm = leafmat("#2f6430", "#6a9a4c", "#a8c080", 7)
    put(leaf(.9, .42, lm, .3, .3), (.1, .2, .7), (10, 62, 0))
    put(leaf(.75, .36, lm, .3, .3), (-.1, .2, .68), (10, -58, 0))


@item("바나나")
def _():
    bunch(mat("#c08a10", "#f6d23c", .42, scale=1.4, bump=.05, contrast=.35, c="#eebf25", sss=.1))


@item("구운바나나")
def _():
    bunch(mat("#160d07", "#a86c1c", .5, scale=1.8, bump=.25, contrast=.18, c="#4a2a0e", coat=.3), (-20, 4, 28))


@item("고구마")
def _():
    sweetpotato((0, .15, .18), (0, -18, 10), 1, 1)
    sweetpotato((.05, -.45, -.30), (0, 8, -8), 6, .92)


@item("군고구마")
def _():
    sweetpotato((0, .2, -.02), (0, -10, 8), 1, 1, True)
    fl = mat("#d07a12", "#ffc24a", .45, scale=4, sss=.4, bump=.35, coat=.4)
    a = sweetpotato((0, 0, 0), (0, 0, 0), 4, 1, True)[0]
    bm = bmesh.new()
    bm.from_mesh(a.data)
    r = bmesh.ops.bisect_plane(bm, geom=list(bm.verts) + list(bm.edges) + list(bm.faces), plane_co=(.15, 0, 0), plane_no=(1, 0, .25), clear_outer=True)
    ed = [e for e in r["geom_cut"] if isinstance(e, bmesh.types.BMEdge)]
    f = bmesh.ops.holes_fill(bm, edges=ed, sides=0)["faces"]
    a.data.materials.append(fl)
    for x in f:
        x.material_index = 1
        x.smooth = False
    bm.to_mesh(a.data)
    bm.free()
    put([a, put(rough_up(ball(.05, .34, .34, fl, .0, 5), .03, 5), (.15, 0, .03), (0, 14, 0))], (-.10, -.62, -.16), (0, -6, -50))


@item("옥수수")
def _():
    corn()


@item("군옥수수")
def _():
    corn(1)


@item("코코넛", view=(.1, -1, .5))
def _():
    h = mat("#2c1b0f", "#7c5a38", .95, scale=2, stretch=(8, 8, .8), bump=.9)
    fl = mat("#f3efe6", "#ffffff", .5, sss=.3, scale=3, bump=.05)
    ball_ = ball(.72, .72, .74, h, .03, 3, 2)
    put(ball_, (-.45, .45, .05), (20, 30, 0))
    for x, y in ((-.55, -.30), (-.35, -.33), (-.45, -.15)):
        put(ball(.06, .04, .06, mat("#160d07"), sub=3), (x, y + .12, .28))
    P = [(max(p.x, .001), p.z) for p in smoothpts([(.001, 0, -.74), (.4, 0, -.62), (.66, 0, -.32), (.74, 0, 0)], 8)]
    o = [lathe(P, h, 80, .03, 1, cap=False), lathe([(.74, 0), (.71, .015), (.68, .0)], mat("#4a2f1a", "#6d4a2c", .8), 80, cap=False)]
    Q = [(.68, 0), (.60, .0)] + [(max(p.x, .001), p.z) for p in smoothpts([(.60, 0, 0), (.54, 0, -.25), (.33, 0, -.48), (.001, 0, -.56)], 8)]
    o.append(lathe(Q, fl, 80, cap=False))
    o.append(put(lathe([(.50, -.30), (.001, -.30)], mat("#e9f0ee", None, .04, trans=.5, bump=0), 60, cap=False)))
    put(o, (.48, -.42, -.05), (34, 10, 0))


@item("불씨버섯")
def _():
    cap = mat("#8f1c06", "#f0661a", .3, scale=2.5, sss=.25, coat=.6, bump=.06, emit="#ff4a10", emit_s=.10)
    st = mat("#d9c7a6", "#f4ead2", .7, scale=3, stretch=(6, 6, .8), sss=.2, bump=.15)
    wart = mat("#ffd58a", "#fff0c8", .6, emit="#ffb040", emit_s=.3)
    gill = mat("#e7c596", "#f8e6c4", .7)
    for x, y, s, r in ((-.2, .1, 1, -5), (.55, -.3, .62, 12), (-.72, -.35, .45, -16)):
        P = [(max(p.x, .001), p.z) for p in smoothpts([(.80, 0, .05), (.86, 0, .14), (.74, 0, .44), (.42, 0, .70), (.001, 0, .78)], 8)]
        o = [lathe(P, cap, 72, .05, x, cap=False), lathe([(.80, .05), (.5, .12), (.14, .16)], gill, 72, cap=False, pleat=.03, npleat=36)]
        o.append(lathe([(.20, -.95), (.22, -.80), (.15, -.3), (.14, .2)], st, 40, .1))
        o.append(lathe([(.15, -.16), (.27, -.28), (.25, -.25), (.15, -.12)], st, 40, .1, cap=False))
        for i in range(16):
            a, t = i * 2.4, .18 + .75 * (i / 16)
            q = P[int((1 - t) * (len(P) - 1))]
            o.append(put(ball(.07, .07, .035, wart, .01, 5, i, 3), (q[0] * cos(a), q[0] * sin(a), q[1]), (math.degrees(t * 1.1) * -sin(a), math.degrees(t * 1.1) * cos(a), 0)))
        put(o, (x, y, -.95 * (1 - s) + .1), (0, r, 0), s)


@item("달빛버섯")
def _():
    cap = mat("#0e4f8a", "#7fdcff", .2, scale=2.2, sss=.5, coat=.6, bump=.03, emit="#0aa8ff", emit_s=.16)
    st = mat("#8fbccc", "#e2f6fa", .5, sss=.3, scale=3)
    for x, y, s, r in ((-.15, .1, 1, -4), (.56, -.25, .66, 13), (-.68, -.3, .5, -15)):
        P = [(max(p.x, .001), p.z) for p in smoothpts([(.60, 0, -.12), (.68, 0, .05), (.60, 0, .40), (.34, 0, .72), (.001, 0, .84)], 8)]
        o = [lathe(P, cap, 72, .04, x, cap=False), lathe([(.60, -.12), (.4, .06), (.1, .12)], st, 72, cap=False, pleat=.03, npleat=30)]
        o.append(tube(smoothpts([(.05, 0, -1), (.0, 0, -.5), (-.02, 0, .15)], 8), lambda t: .11 - .035 * t, st, 24))
        put(o, (x, y, -(1 - s)), (0, r, 0), s)


@item("진주", view=(.15, -1, .6), expo=.1)
def _():
    pearl = mat("#eadfe2", "#fffaf4", .10, coat=1, sss=.2, scale=1.2, bump=0)
    o = load("clam_a", {"pearl": pearl, "shell": texmat("clam_a", .45) if os.path.exists(os.path.join(TEX, "clam_a.png")) else mat("#75665c", "#d9cbc4", .35, scale=3, bump=.3, coat=.4)})
    put(o)


@item("촉수표본", view=(.15, -1, .3))
def _():
    m = mat("#3a1638", "#8d4a78", .25, scale=3, sss=.25, coat=.8, bump=.15, c="#60294f")
    su = mat("#c48fa8", "#f0cfd6", .3, sss=.3, coat=.6, bump=.05)
    P = smoothpts([(-.35, 0, -1.0), (-.40, 0, -.4), (-.10, 0, .15), (.30, 0, .55), (.35, 0, .95), (-.02, 0, 1.12), (-.30, 0, .92), (-.22, 0, .66), (-.02, 0, .68)], 12)
    R = lambda t: .36 * (1 - t) ** .85 + .035
    tube(P, R, m, 36)
    n = len(P)
    i = 4.0
    while i < n - 6:
        k = int(i)
        t = k / (n - 1)
        d = (P[k + 1] - P[k - 1]).normalized()
        s = Vector((d.z, 0, -d.x))
        r = R(t)
        for side in (-.42, .42):
            dirv = (s * 1 + Vector((0, side - .35, 0))).normalized()
            o = lathe([(.001, .0), (.35, .02), (.62, .22), (.9, .26), (1, .12), (.95, -.25)], su, 24, cap=False)
            o.matrix_world = Matrix.Translation(P[k] + dirv * r * .96) @ dirv.to_track_quat("Z", "Y").to_matrix().to_4x4() @ Matrix.Scale(r * .36, 4)
        i += max(2.2, r * 24)
    put(lathe([(.36, 0), (.33, -.03), (.001, -.05)], mat("#b0606a", "#e8b0a8", .3, coat=.5, sss=.3), 40, cap=False), (-.35, 0, -1.0))


@item("상어이빨")
def _():
    en = mat("#d9d2bf", "#fffdf4", .16, scale=1.5, coat=.7, bump=.03)
    rt = mat("#a8987c", "#d8ccb2", .8, scale=5, bump=.45)

    def crown(u, v, k=1.0):
        w = .80 * (1 - v) ** .9 * (1 - .10 * sin(pi * v)) + .004
        x = (u - .5) * 2
        saw = 1 + .035 * (abs(x) > .97) * sin(v * 130) * (1 - v)
        top = .26 * (1 - v) * (x * x - 1) * .6
        return Vector((x * w * saw + .30 * v ** 1.7, -.24 * k * (1 - v) ** .6 * (1 - x * x) ** .6, .34 - top * -1 - 1.42 * v))
    sheet(lambda u, v: crown(u, v), 64, 200, en)
    sheet(lambda u, v: crown(u, v, -.6), 64, 200, en)
    P = smoothpts([(-.84, 0, .12), (-.72, 0, .42), (-.36, 0, .44), (0, 0, .34), (.36, 0, .44), (.72, 0, .42), (.84, 0, .12)], 9)
    rough_up(tube(P, lambda t: .10 + .11 * sin(pi * t) ** .5, rt, 26, flat=.8), .016, 5)


@item("곰치턱뼈", view=(.25, -1, .3))
def _():
    b = mat("#b8a078", "#efe3c6", .55, scale=4, bump=.3, sss=.15)
    t = mat("#d8cfb4", "#fffbee", .2, coat=.5, scale=3, bump=.02)
    for s, ang in ((1, 20), (-1, -16)):
        P = smoothpts([(.95, 0, 0), (.5, -.16, 0), (-.2, -.28, .02 * s), (-.85, -.18, 0), (-1.02, 0, 0), (-.85, .18, 0), (-.2, .28, .02 * s), (.5, .16, 0), (.95, 0, 0)], 9)
        o = [tube(P, lambda q: .10 + .035 * abs(cos(q * TAU)), b, 18, shape=lambda a, q: 1 + .15 * noise.noise(Vector((cos(a) * 2, sin(a) * 2, q * 20))))]
        for i in range(6, len(P) - 6, 3):
            if P[i].x > .62:
                continue
            h = .24 + .16 * (1 if i % 2 else .3) * (1 + max(0, -P[i].x) * .5)
            q = P[i]
            o.append(tube([q, q + Vector((.02, 0, -s * h * .6)), q + Vector((.07, 0, -s * h * 1.1))], lambda z: .052 * (1 - z) + .003, t, 12))
        o.append(put(ball(.20, .22, .17, b, .05, 3, s), (.98, 0, .0)))
        put(put(o, (-.98, 0, 0)), (.98, 0, .0), (0, ang, 0))


@item("미끼", view=(.2, -1, .7))
def _():
    tin = mat("#8a8f92", "#cdd2d5", .28, 1, scale=3, bump=.05)
    o = lathe([(.001, -.45), (.78, -.45), (.80, -.42), (.80, .05), (.84, .07), (.84, .11), (.77, .11), (.76, -.10)], tin, 90, cap=False)
    for z in (-.3, -.2, -.1):
        put(lathe([(.80, z - .02), (.825, z), (.80, z + .02)], tin, 90, cap=False))
    put(lathe([(.76, -.06), (.001, -.04)], mat("#2b1c12", "#4a3220", .95, bump=.6, scale=8), 60, cap=False))
    w = mat("#8a3a34", "#d07a6a", .3, scale=5, stretch=(1, 1, 1), coat=.6, sss=.3, bump=.15)
    R = random.Random(6)
    for i in range(9):
        a0 = R.uniform(0, TAU)
        x, y = .42 * cos(i * 2.4) * (i / 9 + .3), .42 * sin(i * 2.4) * (i / 9 + .3)
        P = smoothpts([(x + .30 * cos(a0 + k * 1.1) * (.5 + .1 * k), y + .30 * sin(a0 + k * 1.1) * (.5 + .1 * k), .02 + .10 * abs(sin(k * 1.3 + i))) for k in range(6)], 8)
        tube(P, lambda t: .062 * (.35 + .65 * sin(pi * min(1, t * .94 + .04)) ** .4), w, 14, shape=lambda a, t: 1 + .10 * sin(t * 130))
    hk = STEEL()
    put(tube(smoothpts([(0, 0, .9), (0, 0, .5), (0, 0, .2), (.10, 0, .02), (.26, 0, .05), (.30, 0, .22)], 9), .026, hk, 12), (.45, -.45, .22), (12, 15, 20))


@item("생고기")
def _():
    steak(0)


@item("구운고기")
def _():
    steak(1)


@item("훈제육")
def _():
    steak(2)
    rope([(-.75, 0, .55), (-.80, 0, .9), (-.66, 0, 1.12), (-.5, 0, .95), (-.55, 0, .52)], .035, ROPEM(), 9)


@item("생선", view=(.05, -1, .15))
def _():
    fish("#1f3a52", "#7f9fb2", "#dfe4e2", "#54707f")


@item("구운생선", view=(.05, -1, .15))
def _():
    fish("#4a260f", "#b8782e", "#d9a860", "#3a1d0d", .45, 0, .5, "#e6e2d6", True)


@item("훈제생선", view=(.05, -1, .15))
def _():
    fish("#3a1606", "#a8581c", "#c98a3c", "#2c1206", .22, .25, .9, "#e6e2d6")
    rope([(.72, -.05, .0), (.70, -.14, .10), (.74, .02, .18), (.80, .10, .02), (.74, -.05, -.05), (.82, -.08, .3), (.95, 0, .62)], .026, ROPEM(), 11)


@item("과일고기구이", view=(.2, -1, .7))
def _():
    o0 = set(bpy.context.scene.objects)
    steak(1)
    put([o for o in bpy.context.scene.objects if o not in o0], (0, .1, .02), (-62, 0, 8), .95)
    plate_leaf()
    sl = mat("#e8cf74", "#fbf0bd", .35, sss=.4, coat=.4, scale=4)
    for i, (x, y) in enumerate([(-1.0, -.35), (-.72, -.62), (-.38, -.78), (.85, -.62)]):
        put(lathe([(.19, -.03), (.20, 0), (.19, .03)], sl, 30), (x, y, -.18 + .02 * i), (22, 10 * i - 15, 0))
    raspberry(.2, (.42, -.82, -.12), (40, 0, 0))
    raspberry(.2, (.12, -.88, -.12), (50, 20, 0))


def plate_leaf():
    lm = leafmat("#2c6420", "#6a9c3c", "#b2c878", 9)

    def fn(u, v):
        x, w = (v - .5) * 3.0, sin(pi * min(1, max(0, v))) ** .6 * .98
        y = (u - .5) * 2 * w
        return Vector((x, y - .05, -.40 + .20 * (abs(u - .5) * 2) ** 2 + .08 * (v - .5) ** 2 * 4 + .02 * sin(v * 30)))
    sheet(fn, 20, 60, lm, .02)


@item("딸기소스생선", view=(.12, -1, .62))
def _():
    o0 = set(bpy.context.scene.objects)
    fish("#5a300f", "#c98a35", "#dfb06a", "#4a260f", .4, 0, .6, "#e6e2d6")
    put([o for o in bpy.context.scene.objects if o not in o0], (.0, .05, -.10), (-50, 0, 4), 1.15)
    plate_leaf()
    s = mat("#6b0410", "#c41a24", .08, scale=2, trans=.25, sss=.4, coat=1, bump=.03)
    for i, (x, y, z, a, b) in enumerate([(-.15, .05, .08, .34, .20), (.15, -.02, .06, .28, .18), (-.05, -.28, -.04, .22, .20), (.35, .12, .05, .18, .12)]):
        put(ball(a, b, .09, s, .05, 3, i), (x, y, z), (20, 0, 0))
    raspberry(.17, (-.18, -.05, .20), (30, 0, 0))
    raspberry(.17, (.14, -.06, .19), (40, 20, 0))


@item("딸기조림", view=(.15, -1, .75))
def _():
    w = mat("#3a2112", "#8a5a32", .6, scale=2, stretch=(2, 2, 6), bump=.2, coat=.2)
    P = [(.35, -.55), (.40, -.52)] + [(p.x, p.z) for p in smoothpts([(.5, 0, -.50), (.85, 0, -.22), (1.0, 0, .18)], 8)] + [(.93, .20)] + [(p.x, p.z) for p in smoothpts([(.90, 0, .12), (.78, 0, -.15), (.6, 0, -.25)], 5)]
    lathe(P, w, 96, .015, cap=False)
    j = mat("#5a0410", "#c8202a", .10, scale=3, trans=.2, sss=.4, coat=1, bump=.12)
    put(rough_up(lathe([(.91, .05), (.5, .11), (.001, .13)], j, 90, cap=False), .03, 4))
    for i in range(9):
        a = i * 2.4
        r = .18 + .55 * i / 9
        put(ball(.19, .17, .13, j, .03, 3, i), (r * cos(a), r * sin(a), .13), (0, 0, i * 40))
    put([tube([(0, 0, 0), (0, 0, .9)], .045, w, 14)], (.35, .35, .15), (-24, 38, 0))


# ── 도구 ─────────────────────────────────────────────────────────────────────
@item("손도끼", view=(-.55, -1, .15))
def _():
    tool("tool_axe_a")
    put(list(bpy.context.scene.objects), (0, 0, 0), (0, 0, 90))
    lean(-38)


@item("정제손도끼", view=(-.55, -1, .15))
def _():
    tool("tool_axe_b")
    put(list(bpy.context.scene.objects), (0, 0, 0), (0, 0, 90))
    lean(-38)


@item("칼", view=(-.6, -1, .2))
def _():
    tool("tool_knife_a")
    put(list(bpy.context.scene.objects), (0, 0, 0), (0, 0, 90))
    lean(42)


@item("정제칼", view=(-.6, -1, .2))
def _():
    tool("tool_knife_b")
    put(list(bpy.context.scene.objects), (0, 0, 0), (0, 0, 90))
    lean(42)


def spear(name, blade=None, keep=.95):
    """긴 창은 아이콘에서 실처럼 보이므로 자루를 짧게 눌러 촉을 크게 보인다."""
    o = tool(name, blade)
    bpy.context.view_layer.update()
    zs = [(x.matrix_world @ v.co).z for x in o for v in x.data.vertices]
    top, bot = max(zs), min(zs)
    cut = top - keep * .55
    for x in o:
        M, I = x.matrix_world.copy(), x.matrix_world.inverted()
        for v in x.data.vertices:
            p = M @ v.co
            if p.z < cut:
                p.z = cut - (cut - p.z) * .22
            p.x *= 1.7
            p.y *= 1.7
            v.co = I @ p
    put(list(bpy.context.scene.objects), (0, 0, 0), (0, 0, 60))
    lean(42)


@item("창", view=(-.3, -1, .15))
def _():
    spear("tool_spear_a")


@item("정제창", view=(-.3, -1, .15))
def _():
    spear("tool_spear_b")


@item("흑요석 창", view=(-.3, -1, .15))
def _():
    spear("tool_spear_b", mat("#050506", "#1b1822", .07, scale=14, bump=.12, coat=1, rvar=.04))


@item("낚싯대", view=(.1, -1, .2))
def _():
    w = mat("#6a4a22", "#c29a58", .4, scale=2, stretch=(6, 6, .6), bump=.1, coat=.4)
    P = smoothpts([(-.95, 0, -.95), (-.35, 0, -.30), (.25, 0, .42), (.62, 0, .95), (.82, 0, 1.15)], 12)
    tube(P, lambda t: .055 - .04 * t, w, 16)
    put(tube([P[0] + (P[2] - P[0]) * -.2, P[9]], .085, mat("#8a6a45", "#c9a878", .9, scale=12, bump=.4), 20))
    for i in (16, 26, 36, 44):
        put(lathe([(.045, -.01), (.06, 0), (.045, .01)], STEEL(), 16, cap=False), P[i] + Vector((.045, -.05, -.05)), (90, 0, 0))
    c = P[13] + Vector((.13, -.10, -.13))
    put([lathe([(.20, -.10), (.22, -.10), (.22, -.07), (.12, -.06), (.12, .06), (.22, .07), (.22, .10), (.20, .10)], IRON(), 48, cap=True),
         lathe([(.13, -.055), (.17, 0), (.13, .055)], mat("#dfe6e6", "#ffffff", .4), 48, cap=False),
         tube([(0, 0, .1), (0, 0, .2), (.18, 0, .2), (.18, 0, .28)], .022, STEEL(), 10)], c, (90, 0, 20), 1.1)
    ln = mat("#e8eef0", None, .3, bump=0)
    tube([P[-1], (.84, 0, .2), (.80, 0, -.35)], .008, ln, 6)
    put([lathe([(.001, -.17), (.11, -.10), (.135, 0), (.001, .0)], mat("#f2f2ee", None, .2, coat=1, bump=0), 32, cap=False),
         lathe([(.135, 0), (.11, .10), (.001, .17)], mat("#c4161c", None, .2, coat=1, bump=0), 32, cap=False),
         tube([(0, 0, .15), (0, 0, .28)], .018, IRON(), 8)], (.80, 0, -.50))
    put(tube(smoothpts([(0, 0, 0), (0, 0, -.18), (.05, 0, -.28), (.14, 0, -.25), (.15, 0, -.15)], 7), .014, STEEL(), 8), (.80, 0, -.66))


@item("라이터", view=(.5, -1, .3))
def _():
    m = mat("#9c130f", "#d42a1e", .12, scale=2, trans=.25, coat=.6, bump=0)
    st = STEEL()
    def ell(rx, ry, z0, z1, mt): return put(lathe([(1, z0), (1, z1)], mt, 64), s=(rx, ry, 1))
    ell(.36, .20, -1.0, .42, m)
    ell(.37, .21, -1.02, -.92, m)
    ell(.34, .19, .42, .50, st)
    o = lathe([(1, .50), (1, .92)], st, 64, cap=False)
    put(o, (.06, 0, 0), s=(.26, .19, 1))
    mod(o, "SOLIDIFY", thickness=.04)
    put(lathe([(.13, -.13), (.13, .13)], IRON(), 40, pleat=.05, npleat=30), (-.13, 0, .74), (90, 0, 0))
    put(box(.20, .22, .07, RUBBER(), .02), (-.30, 0, .60), (0, -18, 0))
    fm = mat("#ffb028", "#fff6c8", .5, bump=0, emit="#ff9a1e", emit_s=5)
    put(lathe([(.001, 0), (.07, .08), (.095, .22), (.06, .42), (.001, .66)], fm, 24, cap=False), (.10, 0, .92))


@item("파이어스타터", view=(.1, -1, .5))
def _():
    f = mat("#3a3c40", "#7d8186", .5, .8, scale=6, stretch=(1, 1, 3), bump=.3)
    w = WOOD()
    o = [tube([(0, 0, -.2), (0, 0, 1.05)], .075, f, 24), lathe([(.10, -.95), (.17, -.90), (.16, -.55), (.14, -.25), (.10, -.2)], w, 32)]
    o.append(tube([(0, -.16, -.82), (0, .16, -.82)], .03, mat("#111"), 12))
    put(o, (-.1, 0, 0), (0, 48, 0))
    st = plate([(-.62, -.10), (.58, -.10), (.64, 0), (.58, .10), (-.62, .10)], .035, STEEL(), .01)
    put([st] + [put(box(.03, .05, .05, STEEL(), .005), (x / 10, 0, -.105)) for x in range(-5, 5)], (.15, -.35, -.42), (0, 18, 0))
    rope([(-.80, -.1, -.55), (-.95, -.2, -.25), (-.75, -.3, .05), (-.55, -.33, -.25), (-.46, -.36, -.34)], .028, mat("#2f5a35", "#7aa06a", .9, scale=20), 10)


@item("다이너마이트", view=(.25, -1, .35))
def _():
    r = mat("#8f1a14", "#c8352a", .75, scale=5, bump=.15, bscale=30)
    e = mat("#c9a77a", "#e9d2a8", .85, bump=.2)
    for i, (x, y) in enumerate([(-.30, 0), (0, -.17), (.30, 0), (-.15, .26), (.15, .26)]):
        put(lathe([(.16, -.9), (.165, -.88), (.165, .82), (.16, .84)], r, 40), (x * 1.1, y, 0))
        put(lathe([(.001, .84), (.14, .85), (.155, .83)], e, 40, cap=False), (x * 1.1, y, 0.01))
    for z in (-.45, .42):
        for k in range(3):
            rope([(.53 * cos(a), .39 * sin(a) + .03, z + k * .06) for a in [i * TAU / 24 for i in range(25)]], .034, ROPEM(), 7)
    P = smoothpts([(0, -.17, .82), (.03, -.18, 1.05), (.20, -.22, 1.25), (.45, -.2, 1.22), (.58, -.2, 1.40)], 10)
    tube(P, .025, mat("#3d3a33", "#8a8474", .9, scale=20, bump=.3), 12)
    put(ball(.05, .05, .05, mat("#ffb030", None, emit="#ff7a14", emit_s=14, bump=0), sub=3), P[-1])
    for o in list(bpy.context.scene.objects):
        put(o, rot=(0, 14, 0))


@item("화약", view=(.15, -1, .6))
def _():
    pouch(rock(mat("#0c0c0d", "#2c2c2f", .5, bump=.2, scale=6), 3, (.06, .05, .05), 8, 0, .006, True), 330, "#3a2a1c", spill=34)


@item("붕대", view=(.35, -1, .45))
def _():
    m = mat("#d9d2c2", "#f7f3ea", .95, scale=3, bump=.35, bscale=90, sheen=.3)
    P = []
    for i in range(24 * 9 + 1):
        a = TAU * i / 24
        P.append(Vector((cos(a), 0, sin(a))) * (.16 + .48 * i / 216))
    o = sheet(lambda u, v: P[min(216, int(u * 216 + .5))] + Vector((0, (v - .5) * .95, 0)), 216, 6, m, .03)
    sheet(lambda u, v: Vector((.05 + 1.05 * u + .04 * sin(v * 3), (v - .5) * .95, -.64 - .03 * u + .05 * sin(u * 7) + .05 * sin(u * 3))), 40, 6, m, .03)
    put(lathe([(.16, -.47), (.16, .47)], m, 30, cap=False), rot=(90, 0, 0))
    c = mat("#b5161a", "#d22a2a", .8, bump=.1)
    for w, h in ((.42, .14), (.14, .42)):
        sheet(lambda u, v, w=w, h=h: Vector((cos(1.05 + (u - .5) * w * 1.5) * .665, (v - .5) * h, sin(1.05 + (u - .5) * w * 1.5) * .665)), 12, 4, c, .012)


@item("부목", view=(.15, -1, .3))
def _():
    w = CUTW()
    for x, y in ((-.34, 0), (.34, .04), (0, .25)):
        put(box(.24, .07, 2.0, w, .03, .012, x), (x, y, 0), (0, x * 4, 0))
    m = mat("#d9d2c2", "#f7f3ea", .95, scale=3, bump=.35, bscale=70)
    for z in (-.58, 0, .58):
        for k in range(3):
            P = smoothpts([(.50 * cos(a), .22 * sin(a) + .10, z + .045 * k + .07 * sin(a + k * 2)) for a in [i * TAU / 12 for i in range(13)]], 4)
            n = len(P)
            sheet(lambda u, v, P=P, n=n: P[min(n - 1, int(u * (n - 1) + .5))] * (1 + .012 * k) + Vector((0, 0, (v - .5) * .17)), n - 1, 3, m, .02)
        put(ball(.09, .06, .07, m, .02, 4), (.14, -.15, z + .06))
    for o in list(bpy.context.scene.objects):
        put(o, rot=(0, 24, 0))


@item("해독제")
def _():
    g = GLASS()
    P = [(.001, -1.0), (.44, -1.0), (.48, -.95), (.48, .18), (.42, .36), (.20, .50), (.18, .78), (.22, .80), (.22, .88), (.15, .88), (.15, .5), (.38, .32), (.44, .16), (.44, -.94), (.001, -.96)]
    lathe(P, g, 72, cap=False)
    lathe([(.001, -.94), (.43, -.93), (.43, .0), (.001, .0)], mat("#0f6a3a", "#2fae62", .05, trans=.6, bump=0, rvar=0, sss=.2), 60, cap=False)
    lathe([(.15, .68), (.19, 1.06), (.17, 1.08)], mat("#8a6238", "#c79a62", .9, scale=10, bump=.4), 40)
    lb = mat("#d8cba8", "#f3ead0", .85, scale=4, bump=.1)
    sheet(lambda u, v: Vector((sin((u - .5) * 2.1) * .487, -cos((u - .5) * 2.1) * .487, -.72 + .62 * v)), 40, 4, lb, .008)
    c = mat("#1f7a42", "#2f9a58", .7, bump=0)
    for w, h in ((.66, .13), (.22, .38)):
        sheet(lambda u, v, w=w, h=h: Vector((sin((u - .5) * w - .1) * .497, -cos((u - .5) * w - .1) * .497, -.41 + (v - .5) * h)), 14, 3, c, .006)


@item("달빛 연고", view=(.2, -1, .55))
def _():
    c = mat("#b9a58a", "#e6d8c0", .5, scale=3, bump=.1, coat=.4)
    lathe([(.001, -.55), (.66, -.55), (.74, -.45), (.76, .10), (.68, .18), (.68, .30), (.62, .30), (.61, .12)], c, 90, cap=False)
    g = mat("#12708f", "#7fe6f6", .15, scale=2, sss=.3, coat=.8, bump=.05, emit="#0ac8ff", emit_s=.12)
    o = lathe([(.62, .14), (.50, .22), (.34, .20), (.20, .30), (.08, .42), (.001, .50)], g, 72, .15, 4, cap=False)
    for k in range(2):
        rope([(.72 * cos(a), .72 * sin(a), .19 + k * .06) for a in [i * TAU / 24 for i in range(25)]], .03, ROPEM(), 8)
    lid = lathe([(.001, .06), (.16, .07), (.16, .18), (.12, .22), (.001, .22)], c, 40, cap=False)
    put([lid, lathe([(.70, -.06), (.74, 0), (.70, .05), (.001, .07)], c, 72, cap=False)], (.78, -.45, -.18), (38, 46, 0), .95)


@item("생수")
def _():
    g = mat("#dff0f6", None, .03, trans=1, bump=0, rvar=0, ior=1.3)
    P = [(.001, -1), (.38, -1), (.42, -.95)]
    for k in range(9):
        z = -.85 + k * .13
        P += [(.42, z), (.395, z + .05), (.42, z + .10)]
    P += [(.42, .40), (.34, .62), (.18, .80), (.17, .92)]
    lathe(P, g, 72, cap=False)
    lathe([(.001, -.97)] + [(r * .96, z) for r, z in P[1:-4]] + [(.40, .30), (.001, .30)], WATER(), 72, cap=False)
    lathe([(.20, .88), (.21, .90), (.21, 1.06), (.19, 1.08)], mat("#1c5fae", "#2f7fd0", .35, bump=0), 48, pleat=.02, npleat=30)
    lb = mat("#1d6fb8", "#4aa3e0", .35, scale=1.2, stretch=(1, 1, 4), bump=0, coat=.3)
    sheet(lambda u, v: Vector((sin((u - .5) * TAU) * .428, -cos((u - .5) * TAU) * .428, -.46 + .48 * v)), 72, 2, lb, .004)
    sheet(lambda u, v: Vector((sin((u - .5) * TAU) * .433, -cos((u - .5) * TAU) * .433, -.28 + .11 * v)), 72, 2, mat("#f4f8fa", bump=0, rough=.4), .003)


@item("물통", view=(.3, -1, .25))
def _():
    m = mat("#3e5038", "#64785a", .45, .3, scale=3, bump=.08, c="#516549")
    o = lathe([(.001, -.95), (.55, -.95), (.62, -.88), (.62, .45), (.50, .62), (.22, .70)], m, 72, cap=False)
    put(o, s=(1, .62, 1))
    st = STEEL()
    lathe([(.20, .62), (.20, .80), (.24, .80), (.24, 1.0), (.20, 1.04)], st, 40)
    tube([(.24, 0, .9), (.38, 0, .86), (.42, 0, .70)], .02, st, 8)
    b = mat("#5a4226", "#8f6c40", .8, scale=10, bump=.25)
    for z in (-.55, .18):
        put(lathe([(.63, z - .05), (.645, z - .05), (.645, z + .05), (.63, z + .05)], b, 72, cap=False), s=(1, .63, 1))
    tube(smoothpts([(-.62, 0, .2), (-.78, 0, .7), (-.45, -.1, 1.15), (.35, -.1, 1.18), (.78, 0, .75), (.63, 0, .2)], 10), .045, b, 10, flat=.35)


@item("산소통", view=(.35, -1, .25))
def _():
    m = mat("#c98a0c", "#f2b922", .3, scale=2, bump=.04, coat=.5)
    lathe([(.36, -1.0), (.44, -.94), (.44, .42), (.36, .62), (.18, .74), (.14, .76)], m, 72)
    bl = RUBBER()
    lathe([(.47, -1.05), (.48, -1.0), (.48, -.78), (.45, -.76)], bl, 72)
    for z in (-.35, .18):
        lathe([(.445, z - .05), (.465, z - .05), (.465, z + .05), (.445, z + .05)], bl, 72, cap=False)
    b = BRASS()
    lathe([(.12, .74), (.12, .96), (.08, .98)], b, 32)
    put(lathe([(.09, 0), (.09, .22)], b, 24), (.08, 0, .88), (0, 90, 0))
    put(lathe([(.12, 0), (.15, .03), (.15, .10), (.12, .13)], bl, 24, pleat=.08, npleat=8), (0, 0, .97))
    put([lathe([(.17, 0), (.17, .08)], STEEL(), 40), lathe([(.14, .082), (.001, .083)], mat("#f6f6f2", bump=0), 40, cap=False), tube([(0, 0, .09), (.07, .09, .09)], .012, mat("#c01414", bump=0), 6)], (-.20, -.14, .86), (90, 0, 0))
    tube(smoothpts([(.28, 0, .88), (.55, -.08, .95), (.74, -.15, .6), (.66, -.2, .05), (.78, -.2, -.35)], 12), .045, bl, 14)
    put([lathe([(.17, -.10), (.19, 0), (.15, .12)], bl, 36), lathe([(.09, .12), (.06, .22)], bl, 24)], (.80, -.24, -.48), (80, 0, 20))


@item("오리발", view=(.15, -1, .55))
def _():
    m = mat("#0d4f86", "#1f7fc4", .35, scale=3, bump=.05, coat=.3)
    k = RUBBER()
    for s in (-1, 1):
        o = [sheet(lambda u, v: Vector(((u - .5) * (.42 + .58 * v ** .8), -.02 * abs(sin(u * pi * 4)) + .05 * v * v, .05 - 1.25 * v - .10 * sin(u * pi) * v)), 48, 30, m, .05)]
        for u in (.02, .35, .65, .98):
            o.append(tube([((u - .5) * (.42 + .58 * (i / 12) ** .8), -.035 + .05 * (i / 12) ** 2, .05 - 1.2 * i / 12) for i in range(13)], lambda t: .045 - .02 * t, k, 10))
        o.append(put(tube(smoothpts([(0, 0, -.1), (0, -.10, .15), (0, -.10, .50), (0, .0, .78)], 8), lambda t: .24 * (.78 + .3 * sin(t * pi)), k, 32, caps=False, flat=.72)))
        mod(o[-1], "SOLIDIFY", thickness=.04)
        put(o, (s * .48, -.1 * s, 0), (-8, s * -10, 0))


@item("주름진고무관", view=(.1, -1, .3))
def _():
    k = RUBBER("#1c1e20", "#3b3f42")
    P = smoothpts([(-.95, 0, -.75), (-.95, 0, .1), (-.55, 0, .62), (-.05, -.03, .2), (.05, -.05, -.45), (.5, 0, -.72), (.9, 0, -.15), (.92, 0, .78)], 46)
    tube(P, [.165 + .032 * sin(i * 1.05) for i in range(len(P))], k, 30)
    for p in (P[0], P[-1]):
        s = 1 if p.z > 0 else -1
        put(lathe([(.19, -.16), (.22, -.14), (.22, .12), (.19, .14), (.14, .14), (.14, 0)], BRASS(), 44, cap=False), p + Vector((0, 0, s * .08)), (0 if s > 0 else 180, 0, 0))


@item("엔진부품", view=(.35, -1, .4))
def _():
    m = mat("#54585c", "#a5aab0", .35, 1, scale=4, bump=.12, rvar=.15)
    n = 16
    poly = []
    for i in range(n):
        for da, r in ((-.30, .78), (-.18, .98), (.18, .98), (.30, .78)):
            a = (i + da) * TAU / n
            poly.append((r * cos(a), r * sin(a)))
    o = [plate(poly, .26, m, .02)]
    o.append(put(lathe([(.62, -.15), (.60, -.19), (.30, -.19), (.28, -.24), (.20, -.24), (.18, -.10)], m, 60, cap=False), rot=(-90, 0, 0)))
    o[-1].data.flip_normals()
    for i in range(6):
        a = i * TAU / 6
        o.append(put(lathe([(.075, 0), (.075, .03)], mat("#101112", bump=0), 20), (.45 * cos(a), -.19, .45 * sin(a)), (90, 0, 0)))
    o.append(put(lathe([(.17, 0), (.17, .05)], mat("#08090a", bump=0), 30), (0, -.20, 0), (90, 0, 0)))
    put(o, (-.1, .15, .1), (0, 0, 0))
    b = IRON()
    put([lathe([(.13, -.45), (.13, .45)], m, 30), lathe([(.24, .45), (.24, .62)], b, 6, smooth=False)], (.55, -.55, -.72), (0, 78, 20))
    put([plate([(.34 * cos(a), .34 * sin(a)) for a in [i * TAU / 9 for i in range(9)]], .2, mat("#8d4a20", "#c9854a", .35, 1, bump=.1), .02)], (-.72, -.45, -.62), (18, 0, 0))


@item("연료", view=(.45, -1, .3))
def _():
    m = mat("#8f1810", "#c9301f", .4, .2, scale=3, bump=.06, coat=.3, contrast=.35)
    put(box(1.15, .52, 1.45, m, .10, 0, seg=5), (0, 0, -.2))
    for s in (-1, 1):
        for a in (1, -1):
            put(box(1.05, .05, .07, m, .02), (0, s * .262, -.2), (0, a * 48, 0))
    for x in (-.28, 0, .28):
        tube(smoothpts([(x, -.2, .52), (x, -.2, .72), (x, .2, .72), (x, .2, .52)], 7), .035, m, 12)
    k = mat("#15161a", "#303338", .4, bump=.05)
    put([lathe([(.13, 0), (.13, .12)], STEEL(), 32), lathe([(.17, .10), (.17, .24), (.14, .26)], k, 32, pleat=.04, npleat=14)], (.48, 0, .48), (0, 30, 0))
    lb = mat("#e0c23a", "#f2d95a", .5, bump=0)
    put(plate([(0, .24), (.24, 0), (0, -.24), (-.24, 0)], .012, lb, .004), (0, -.285, -.2))
    put(lathe([(.001, -.11), (.07, -.07), (.085, .0), (.04, .09), (.001, .16)], mat("#141414", bump=0), 20, cap=False), (0, -.295, -.22), s=(1, .1, 1))


@item("부력통", view=(.3, -1, .3))
def _():
    m = mat("#0f4f86", "#2a7fc0", .42, scale=2.5, bump=.08, c="#1a68a6")
    lathe([(.52, -1.0), (.60, -.96), (.60, -.60), (.64, -.57), (.64, -.50), (.60, -.47), (.62, 0), (.60, .47), (.64, .50), (.64, .57), (.60, .60), (.60, .86), (.66, .88), (.66, .98), (.60, 1.0), (.50, .96)], m, 90)
    put(lathe([(.14, 0), (.14, .07), (.10, .09)], RUBBER(), 30), (.25, -.1, .95))
    put(lathe([(.10, 0), (.10, .06)], RUBBER(), 30), (-.28, .1, .95))
    st = RUST()
    lathe([(.665, .90), (.68, .90), (.68, .96), (.665, .96)], st, 90, cap=False)
    for o in list(bpy.context.scene.objects):
        put(o, rot=(0, 9, 0))


@item("비상식량", view=(.35, -1, .5))
def _():
    f = mat("#8f6a2c", "#c79a4a", .5, .25, scale=3, bump=.15, coat=.2)
    o = box(1.5, 1.05, .46, f, .06, .03, 2)
    put(o, (0, 0, -.15))
    for s in (-1, 1):
        put(sheet(lambda u, v, s=s: Vector((s * (.74 + .16 * v), (u - .5) * 1.05, -.15 + .02 * sin(u * 60) + .03 * v)), 60, 4, f, .03))
    put(sheet(lambda u, v: Vector(((u - .5) * .95, (v - .5) * .62, .095)), 2, 2, mat("#e8dcc0", "#f8f0dc", .7, bump=0), .012))
    k = mat("#3b2a18", bump=0)
    for i, w in enumerate((.72, .56, .64)):
        put(box(w, .05, .01, k, 0), (-.04 * i, .17 - i * .16, .108))
    put(box(.72, .50, .18, mat("#a8702c", "#d9a456", .85, scale=6, bump=.4), .03, .012, 3), (.45, -.72, -.28), (0, 0, 18))
    for i in range(3):
        for j in range(2):
            put(ball(.022, .022, .01, k, sub=2), (.28 + i * .17 + j * .03, -.84 + j * .2 + i * .05, -.185))


def strap(c="#3a2c1e", d="#6b5236"):
    m = mat(c, d, .85, scale=8, bump=.3)
    return sheet(lambda u, v: Vector((.95 * cos(pi * u) * 1.0, .75 * sin(pi * u) * 1.1 - .05, .0 + (v - .5) * .22)), 60, 3, m, .04)


@item("이마등", view=(.25, -1, .3))
def _():
    strap()
    k = mat("#33373a", "#5c6266", .4, .5, scale=4, bump=.1)
    put(lathe([(.34, -.05), (.44, .0), (.46, .28), (.50, .32), (.50, .40), (.42, .40), (.20, .14), (.001, .12)], k, 64, cap=False), (0, -.10, 0), (90, 0, 0))
    put(lathe([(.42, .36), (.001, .37)], mat("#ffe9b0", "#fffbe8", .08, kind="wave", scale=3, bump=.1, coat=1, emit="#ffc860", emit_s=.35), 60, cap=False), (0, -.10, 0), (90, 0, 0))
    put(ball(.13, .07, .13, mat("#fff", bump=0, emit="#ffe2a0", emit_s=5), sub=4), (0, -.47, 0))
    put(lathe([(.42, .38), (.47, .41), (.50, .39)], BRASS(), 64, cap=False), (0, -.10, 0), (90, 0, 0))
    put(box(.5, .22, .4, k, .05), (0, .04, 0))
    cu = mat("#9c4a1e", "#f0a06a", .25, 1, bump=.03)
    tube(smoothpts([(.25, -.05, .2), (.5, .05, .32), (.75, .3, .15), (.9, .45, .02)], 8), .025, cu, 8)


@item("잠수등", view=(.25, -1, .3))
def _():
    strap("#15242e", "#2f4a58")
    k = mat("#7a6226", "#c49c4a", .3, 1, scale=4, bump=.1)
    put(lathe([(.34, -.05), (.50, .0), (.52, .26), (.58, .30), (.58, .42), (.48, .42), (.20, .14), (.001, .12)], k, 64, cap=False), (0, -.10, 0), (90, 0, 0))
    for i in range(8):
        a = i * TAU / 8
        put(ball(.045, .035, .045, k, sub=3), (.53 * cos(a), -.53, .53 * sin(a)))
    put(lathe([(.48, .34), (.3, .42), (.001, .45)], mat("#c8fff4", None, .03, trans=.9, bump=0), 60, cap=False), (0, -.10, 0), (90, 0, 0))
    gl = mat("#1fffd6", "#a8fff0", .2, emit="#00ffc0", emit_s=.8, bump=0)
    V = rock(gl, 5, (.20, .14, .26), 10, 0, .01, True)
    put(V, (0, -.34, 0))
    put(box(.5, .22, .4, k, .05), (0, .04, 0))


@item("잠수호흡기", view=(.3, -1, .35))
def _():
    m = mat("#c98a0c", "#f2b922", .3, scale=2, bump=.04, coat=.5)
    o = [lathe([(.25, -.9), (.32, -.84), (.32, .38), (.24, .54), (.12, .60)], m, 60), lathe([(.09, .58), (.09, .78)], BRASS(), 30), lathe([(.34, -.92), (.34, -.72)], RUBBER(), 60)]
    put(o, (-.62, .1, 0), (0, -6, 0))
    k = RUBBER("#1c1e20", "#3b3f42")
    P = smoothpts([(-.66, .1, .75), (-.4, .05, 1.0), (.1, -.05, 1.0), (.42, -.1, .6), (.46, -.15, .2)], 46)
    tube(P, [.085 + .018 * sin(i * 1.2) for i in range(len(P))], k, 24)
    put([lathe([(.13, .16), (.30, .02), (.46, -.10), (.52, -.30), (.55, -.34), (.50, -.38), (.44, -.28)], k, 60, cap=False)], (.48, -.25, .05), (62, 0, 8), (1, .82, 1))
    put(lathe([(.14, 0), (.16, .03), (.16, .10), (.13, .13)], BRASS(), 36), (.48, -.30, .12), (62, 0, 8))
    for a in (-1, 1):
        tube(smoothpts([(.48 + a * .42, -.25, -.05), (.48 + a * .62, .1, .0), (.48 + a * .40, .45, .05)], 8), .035, mat("#3a2c1e", "#6b5236", .85), 8, flat=.4)


# ── 설치하는 물건: 게임 모델을 그대로 찍는다 ─────────────────────────────────
ITEMS["베틀키트"], VIEWS["베틀키트"] = station("loom", 25), dict(view=(.1, -1, .35), expo=.9)
ITEMS["용광로키트"], VIEWS["용광로키트"] = station("furnace", 20), dict(view=(.1, -1, .3), expo=.9)
ITEMS["제작대키트"], VIEWS["제작대키트"] = station("workbench", 28), dict(view=(.1, -1, .5), expo=.9)
ITEMS["물증류기키트"], VIEWS["물증류기키트"] = station("waterstill", 25), dict(view=(.1, -1, .4), expo=.9)
ITEMS["훈연기키트"], VIEWS["훈연기키트"] = station("smoker", 25), dict(view=(.1, -1, .3), expo=.9)
ITEMS["쉼터키트"], VIEWS["쉼터키트"] = station("shelter_1", 25), dict(view=(.1, -1, .35), expo=.9)


def fat(name, rot, t):
    """가는 막대로 짠 물건은 줄이면 실처럼 사라지므로 조금 굵게 찍는다."""
    def f():
        for o in put(load("station_" + name, STATION()), (0, 0, 0), (0, 0, rot)):
            mod(o, "WELD", merge_threshold=.0005)
            mod(o, "DISPLACE", strength=t, mid_level=0)
    return f


ITEMS["통발키트"], VIEWS["통발키트"] = fat("fishtrap", 40, .010), dict(view=(.1, -1, .45), expo=.9)
ITEMS["새덫키트"], VIEWS["새덫키트"] = fat("birdsnare", 25, .012), dict(view=(.1, -1, .4), expo=.9)


@item("모닥불키트", view=(.2, -1, .5))
def _():
    b, c, e = BARK(), CUTW(), mat("#0d0a08", "#2b1d14", .95, bump=.6, scale=6)
    hot = mat("#300b02", "#ff7a1a", .9, scale=5, contrast=.12, emit="#ff4a08", emit_s=1.2, bump=.4)
    for i in range(11):
        a = i * TAU / 11
        put(rock(STONE(), 50 + i, (.25, .19, .17), 13, .025), (.92 * cos(a), .92 * sin(a), -.32), (0, 0, i * 40))
    put(lathe([(.82, -.42), (.001, -.34)], e, 40, cap=False))
    for i in range(6):
        a = i * 60 + 10
        o = [tube([(-.05, 0, .55), (.62, 0, -.32)], .085, b, 18, shape=lambda q, t, i=i: 1 + .2 * noise.noise(Vector((cos(q) * 2 + i, sin(q) * 2, t * 5)))),
             put(ball(.085, .085, .012, c, sub=3), (.625, 0, -.325), (0, 142, 0))]
        put(o, rot=(0, 0, a))
    for i in range(8):
        put(rock(hot, i, (.13, .11, .09), 9, .01), (.34 * cos(i * 2.4) * (i / 8 + .3), .34 * sin(i * 2.4) * (i / 8 + .3), -.28))
    fl = bpy.data.materials.new("flame")
    fl.use_nodes = True
    nt = fl.node_tree
    nt.nodes.clear()
    out, mix, tr, em, lw, sp, tc, rp = (nt.nodes.new("ShaderNode" + k) for k in ("OutputMaterial", "MixShader", "BsdfTransparent", "Emission", "LayerWeight", "SeparateXYZ", "TexCoord", "ValToRGB"))
    L = nt.links
    L.new(tc.outputs["Generated"], sp.inputs[0])
    L.new(sp.outputs[2], rp.inputs[0])
    x = rp.color_ramp.elements
    x[0].color, x[1].color = (1, .36, .03, 1), (1, .045, .0, 1)
    L.new(rp.outputs[0], em.inputs[0])
    em.inputs[1].default_value = 1.7
    lw.inputs[0].default_value = .45
    L.new(lw.outputs[1], mix.inputs[0])
    L.new(em.outputs[0], mix.inputs[1])
    L.new(tr.outputs[0], mix.inputs[2])
    L.new(mix.outputs[0], out.inputs[0])
    for x0, y0, h, r, s in ((0, 0, 1.45, .27, 1), (.20, -.10, 1.0, .18, 2), (-.22, -.05, 1.1, .19, 3), (.05, -.25, .75, .15, 4)):
        P = smoothpts([(x0, y0, -.2), (x0 + .05 * s % .1, y0, h * .3), (x0 - .07 * (-1) ** s, y0, h * .65), (x0 + .05 * (-1) ** s, y0, h)], 10)
        tube(P, lambda t, r=r: r * (sin(pi * min(1, t * .9 + .1)) ** .8) * (1 - t * .55) + .004, fl, 24, shape=lambda q, t, s=s: 1 + .25 * noise.noise(Vector((cos(q) * 1.5 + s, sin(q) * 1.5, t * 4))))


@item("밭키트", view=(.25, -1, .6))
def _():
    w = mat("#4d3826", "#97754e", .8, scale=2.2, stretch=(.9, 7, 7), bump=.35)
    crate_boards(2.0, 1.25, .36, w, 2, .07)
    for x in (-1, 1):
        for y in (-.625, .625):
            put(box(.13, .13, .52, w, .02), (x, y, .22))
    so = mat("#1c120b", "#4a3220", .98, scale=6, bump=.8)
    o = sheet(lambda u, v: Vector(((u - .5) * 1.94, (v - .5) * 1.2, .27 + .06 * cos((v - .5) * 3 * TAU) + .05 * noise.fractal(Vector((u * 14, v * 9, 1)), .6, 2, 4))), 90, 60, so)
    lm = leafmat("#3f7a24", "#82b046", "#c0d68a", 5)
    R = random.Random(1)
    for i in range(4):
        for j in range(3):
            x, y = -.7 + i * .47, -.40 + j * .40
            for k in range(5):
                put(leaf(R.uniform(.26, .38), .17, lm, .55, .25, peak=.5), (x, y, .32), (38, 0, k * 72 + R.uniform(-15, 15) + 40))


@item("궤짝키트", view=(.45, -1, .55))
def _():
    w = mat("#573a22", "#a87a4a", .72, scale=2.2, stretch=(.9, 7, 7), bump=.3)
    ir = IRON()
    crate_boards(1.7, 1.0, .9, w, 4, .07)
    for i in range(4):
        put(box(1.78, .25, .07, w, .015, .006, i), (0, -.39 + .26 * i, .95))
    for x in (-.60, .60):
        put(box(.12, 1.10, .03, ir, .008), (x, 0, 1.0))
        for s in (-1, 1):
            put(box(.12, .03, .96, ir, .008), (x, s * .55, .50))
            for z in (.15, .5, .85):
                put(ball(.032, .025, .032, ir, sub=3), (x, s * .57, z))
    put(box(.22, .05, .26, BRASS(), .02), (0, -.56, .78))
    put(ball(.03, .03, .045, mat("#0a0a0a"), sub=3), (0, -.585, .76))
    for s in (-1, 1):
        put(box(.14, 1.25, .11, w, .03), (s * .5, -.05, -.08))
    rope([(.86, -.2, .55), (1.05, -.25, .3), (1.1, -.5, .05), (.9, -.85, -.08), (.5, -.95, -.1), (.3, -.85, -.1)], .045, ROPEM(), 6)


def piece(kind, rot, view):
    def f():
        put(load(f"build_{kind}_1", {"*": texmat("build_wood", .78)}), rot=(0, 0, rot))
    ITEMS["piece_" + kind.capitalize()] = f
    VIEWS["piece_" + kind.capitalize()] = dict(view=view, expo=1.1)


@item("piece_Raft", view=(.25, -1, .45), expo=1.1)
def _():
    m = {"wood": texmat("build_wood", .78), "metal": IRON(), "cloth": mat("#b3a684", "#e6dcc2", .95, scale=3, bump=.3, bscale=50, sheen=.3)}
    put(load("raft_base_wood", m) + put(load("raft_sail", m), (0, 0, .1)), rot=(0, 0, 25))


piece("floor", 25, (.1, -1, .75))
piece("wall", 28, (.1, -1, .25))
piece("doorway", 28, (.1, -1, .25))
piece("window", 28, (.1, -1, .25))
piece("stair", -60, (.1, -1, .4))
piece("roof", 30, (.1, -1, .55))
piece("chest", 25, (.1, -1, .5))
del ITEMS["가죽"]


def finish(src, dst, size):
    """뒤에 옅은 그늘을 깔아 어두운 칸과 밝은 칸 모두에서 윤곽이 떨어지게 한다."""
    from PIL import Image, ImageFilter
    import numpy as np
    im = Image.open(src).convert("RGBA")
    a = im.split()[3]
    sh = a.filter(ImageFilter.GaussianBlur(size * .016))
    sh = Image.fromarray((np.asarray(sh, float) * .62).astype("uint8"))
    base = Image.new("RGBA", im.size, (0, 0, 0, 0))
    off = Image.new("L", im.size, 0)
    off.paste(sh, (0, int(size * .012)))
    base.putalpha(off)
    Image.alpha_composite(base, im).save(dst, optimize=True)


def write_meta(png):
    """작게 줄여도 깔끔하도록 밉맵을 켠다. 이미 있는 meta는 GUID를 그대로 두고, 새 그림이면 본보기에서 새로 만든다."""
    path, model = png + ".meta", os.path.join(ROOT, "Assets/_Project/Art/Sprites/Icon_칼.png.meta")
    new = not os.path.exists(path)
    t = open(model if new else path, encoding="utf-8").read()
    if new:
        t = re.sub(r"guid: \w+", "guid: " + uuid.uuid4().hex, t, count=1)
        t = re.sub(r"spriteID: \w+", "spriteID: " + uuid.uuid4().hex, t, count=1)
    for k, v in (("enableMipMap", "1"), ("mipBias", "-0.5"), ("spriteMeshType", "0"), ("textureCompression", "2")):
        t = re.sub(rf"(\b{k}): \S+", rf"\g<1>: {v}", t)
    open(path, "w", encoding="utf-8").write(t)


def main():
    a = sys.argv[1:]
    if a == ["--metas"]:
        for d in ("Assets/_Project/Art/Sprites", "Assets/_Project/Resources/Sprites"):
            for f in sorted(os.listdir(os.path.join(ROOT, d))):
                if f.endswith(".png") and f.startswith(("Icon_", "piece_")):
                    write_meta(os.path.join(ROOT, d, f))
        return

    def opt(k, d):
        if k in a:
            i = a.index(k)
            v = a[i + 1]
            del a[i:i + 2]
            return v
        return d
    out, samples, size = opt("--out", None), int(opt("--samples", 72)), int(opt("--size", 256))
    bad = []
    for n in [unicodedata.normalize("NFC", x) for x in a] or list(ITEMS):
        K.reset()
        try:
            ITEMS[n]()
            v = dict(VIEWS[n])
            K.shoot("/tmp/_icon.png", size=size, samples=samples, fill=.93, **{"expo": .45, **v})
        except Exception as ex:  # 하나가 실패해도 나머지는 찍는다
            import traceback
            traceback.print_exc()
            bad.append((n, repr(ex)))
            continue
        d = out or os.path.join(ROOT, "Assets/_Project/Resources/Sprites" if n.startswith("piece_") else "Assets/_Project/Art/Sprites")
        dst = os.path.join(d, (n if n.startswith("piece_") else "Icon_" + n) + ".png")
        finish("/tmp/_icon.png", dst, size)
        if not out:
            write_meta(dst)
        print("OK", n, flush=True)
    print("실패", bad)


if __name__ == "__main__":
    main()
