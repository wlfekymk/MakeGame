#!/usr/bin/env python3
"""숲 식생 모델: 야자 12종, 대나무 8종, 활엽수 4종, 덤불·고사리·바나나·토란·덩굴·꽃·해변 식물.

실행: python3 Tools/blender/units/flora.py [이름 앞글자...]      (필요: numpy. Blender는 필요 없다)
미리보기: python3 Tools/blender/units/flora_preview.py

잎은 foliage_atlas.png(Tools/textures/foliage_atlas.py)의 칸을 쓰는 휘어진 띠다. 작은잎의 윤곽은
텍스처의 알파가 만들고, 메시는 잎의 휨과 접힘을 만든다. 그래서 예전 야자보다 삼각형이 적은데
잎은 더 많다.

규약: 미터, +Y 위, 밑동이 원점, `o` 두 개(<이름>_trunk / <이름>_crown). 숲 바닥 식물은 `o` 한 개다.
_lod1이 붙은 파일은 멀리서 쓰는 판이다. 잎 법선은 면 방향과 수관 바깥 방향을 섞은 값이라 셰이더가
뒷면에서 뒤집지 않는다. 시드가 이름에서 나오므로 다시 돌리면 같은 파일이 나온다.
"""
import hashlib, math, os, random, re, sys
import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))
MODELS = os.path.join(ROOT, "Assets/_Project/Resources/Models")
sys.path.insert(0, os.path.join(ROOT, "Tools/textures"))
from foliage_atlas import CELLS, SIZE  # noqa: E402
import bigleaf_atlas as BIG  # noqa: E402

BIGLEAF = ("banana", "taro", "monstera", "paddle", "marble")   # 이 앞글자의 모델은 bigleaf_atlas.png를 쓴다(ForestDecor의 bigLeaf와 같게)

UP = np.array([0.0, 1.0, 0.0])


def V(x, y, z):
    return np.array([x, y, z], float)


def unit(v):
    return v / max(1e-9, float(np.linalg.norm(v)))


def cell_uv(name, u, v):
    """칸 안의 u(0~1 왼쪽부터), v(0 밑동~1 끝)를 텍스처 UV로."""
    big = name.startswith("big:"); size = BIG.SIZE if big else SIZE
    x0, y0, x1, y1 = BIG.CELLS[name[4:]] if big else CELLS[name]
    p = 3.0
    return ((x0 + p + u * (x1 - x0 - 2 * p)) / size, 1.0 - (y1 - p - v * (y1 - y0 - 2 * p)) / size)


class Part:
    def __init__(self):
        self.v, self.n, self.t, self.f = [], [], [], []

    def add(self, p, n, uv):
        self.v.append(np.asarray(p, float)); self.n.append(unit(np.asarray(n, float))); self.t.append(uv)
        return len(self.v) - 1

    def tri(self, a, b, c):
        """감는 방향을 법선에 맞춘다."""
        g = np.cross(self.v[b] - self.v[a], self.v[c] - self.v[a])
        if np.dot(g, self.n[a] + self.n[b] + self.n[c]) < 0:
            b, c = c, b
        self.f.append((a, b, c))

    def quad(self, a, b, c, d):
        self.tri(a, b, c); self.tri(a, c, d)

    # ── 부품 ──
    def tube(self, pts, radii, sides=9, tile=0.9, cap=True, lobes=0.0, phase=0.0):
        """점들을 잇는 관. u는 둘레 한 바퀴에 정수 번, v는 길이(m)/tile."""
        rings, length = [], 0.0
        ref = V(1, 0, 0.001)
        for i, p in enumerate(pts):
            d = unit(pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)])
            a = unit(ref - d * np.dot(ref, d)); b = np.cross(d, a); ref = a
            if i:
                length += float(np.linalg.norm(p - pts[i - 1]))
            wraps = max(1, round(2 * math.pi * radii[0] / tile))
            ring = []
            for k in range(sides + 1):
                q = 2 * math.pi * k / sides
                r = radii[i] * (1 + lobes * math.sin(3 * q + phase) * max(0, 1 - length))
                o = a * math.cos(q) + b * math.sin(q)
                ring.append(self.add(p + o * r, o, (wraps * k / sides, length / tile)))
            rings.append(ring)
        for r0, r1 in zip(rings, rings[1:]):
            for k in range(sides):
                self.quad(r0[k], r0[k + 1], r1[k + 1], r1[k])
        if cap:
            d = unit(pts[-1] - pts[-2])
            c = self.add(pts[-1] + d * radii[-1] * .3, d, (.5, length / tile))
            for k in range(sides):
                self.tri(rings[-1][k], rings[-1][k + 1], c)

    def strip(self, cell, mid, side, up, width, centre, soft=0.45, fold=0.25, droop=0.0, v0=0.0, v1=1.0, across=4):
        """휘어진 잎 한 장. mid/side/up은 마디별 가운데 점, 옆 방향, 윗 방향.
        fold는 가운데에서 위로 접힌 정도, droop은 가장자리가 다시 처지는 정도(반폭 대비)."""
        rows = []
        n = len(mid) - 1
        w = width if hasattr(width, "__len__") else [width] * (n + 1)
        for i in range(n + 1):
            row = []
            for k in range(across + 1):
                s = 2.0 * k / across - 1; a = abs(s)
                h = fold * a - droop * a ** 3
                sl = fold - 3 * droop * a * a
                p = mid[i] + side[i] * (s * w[i] * .5) + up[i] * (h * w[i] * .5)
                face = up[i] - side[i] * (math.copysign(sl, s) if a > .01 else 0)
                out = unit(p - centre)
                row.append(self.add(p, unit(face) * (1 - soft) + out * soft + UP * .12, cell_uv(cell, k / across, v0 + (v1 - v0) * i / n)))
            rows.append(row)
        # 법선이 면 방향에서 많이 벗어나도 감는 방향은 윗면 기준으로 고정한다
        for i in range(n):
            for k in range(across):
                a, b, c, d = rows[i][k], rows[i][k + 1], rows[i + 1][k + 1], rows[i + 1][k]
                g = np.cross(self.v[b] - self.v[a], self.v[c] - self.v[a])
                if np.dot(g, up[i] + up[i + 1]) < 0:
                    a, b, c, d = a, d, c, b
                self.f.append((a, b, c)); self.f.append((a, c, d))

    def leaf(self, cell, base, yaw, pitch, turn, length, width, centre, seg=6, roll=0.0, sway=0.0, curl=1.4, twist=0.0, **kw):
        """밑동에서 yaw로 나가 pitch(도, 위가 +)로 솟고 끝까지 turn도만큼 아래로 휘는 잎."""
        mid, side, up = [], [], []
        p = np.array(base, float)
        for i in range(seg + 1):
            t = i / seg
            e = math.radians(pitch - turn * t ** curl); y = math.radians(yaw + sway * t ** 1.5)
            d = V(math.sin(y) * math.cos(e), math.sin(e), math.cos(y) * math.cos(e))
            s = V(math.cos(y), 0, -math.sin(y)); u = np.cross(d, s)
            if u[1] < 0 and abs(math.degrees(e)) < 89:
                u = -u
            r = math.radians(twist + roll * t)
            s, u = s * math.cos(r) + u * math.sin(r), u * math.cos(r) - s * math.sin(r)
            mid.append(p.copy()); side.append(s); up.append(u)
            p = p + d * (length / seg)
        self.strip(cell, mid, side, up, width, centre, **kw)
        return mid[-1]

    def card(self, cell, base, d, s, length, width, centre, soft=0.75, bend=0.0, seg=1, u0=0, u1=1):
        """평평하거나 한 번 휜 판. d는 밑동에서 끝, s는 옆."""
        d, s = unit(d), unit(s - d * np.dot(unit(d), s)); u = np.cross(d, s)
        if u[1] < 0:
            u = -u
        prev = None
        for i in range(seg + 1):
            t = i / seg
            row = []
            for k in (0, 1):
                p = base + d * (length * t) + s * ((k - .5) * width) - u * (bend * length * t * t)
                row.append(self.add(p, u * (1 - soft) + unit(p - centre) * soft, cell_uv(cell, u0 + (u1 - u0) * k, t)))
            if prev:
                a, b, c, e = prev[0], prev[1], row[1], row[0]
                g = np.cross(self.v[b] - self.v[a], self.v[c] - self.v[a])
                if np.dot(g, u) < 0:
                    a, b, c, e = a, e, c, b
                self.f.append((a, b, c)); self.f.append((a, c, e))
            prev = row

    def ball(self, c, r, sides=7, rings=4):
        rows = []
        for i in range(rings + 1):
            a = math.pi * i / rings
            rows.append([self.add(c + V(math.sin(a) * math.cos(q), math.cos(a) * 1.12, math.sin(a) * math.sin(q)) * r,
                                  V(math.sin(a) * math.cos(q), math.cos(a), math.sin(a) * math.sin(q)), (k / sides * .5, i / rings * .5))
                         for k in range(sides + 1) for q in (2 * math.pi * k / sides,)])
        for i in range(rings):
            for k in range(sides):
                if i: self.tri(rows[i][k], rows[i][k + 1], rows[i + 1][k])
                if i < rings - 1: self.tri(rows[i][k + 1], rows[i + 1][k + 1], rows[i + 1][k])


# ── 야자 ──────────────────────────────────────────────────────────────────────
# 이름: 높이(m, 잎 끝까지가 아니라 왕관 기부), 줄기 휨(m), 되돌아 서는 정도, 밑동 반지름, 잎 수, 잎 길이, 마른 잎, 코코넛, 종류
PALMS = {
    "a": (4.9, 0.9, .5, .20, 25, 3.3, 5, 6, ""),
    "b": (6.6, 3.6, .7, .21, 26, 3.5, 6, 7, ""),
    "c": (8.6, 1.2, .3, .22, 28, 3.7, 9, 5, ""),
    "d": (2.6, 0.3, .2, .20, 18, 3.0, 3, 0, "young"),
    "e": (7.4, 5.2, .9, .22, 27, 3.7, 7, 8, ""),
    "f": (5.6, 4.4, .8, .21, 25, 3.4, 5, 7, ""),
    "g": (3.6, 1.9, .6, .19, 21, 3.1, 4, 3, "young"),
    "h": (6.2, 1.6, .4, .20, 17, 3.2, 9, 2, "storm"),
    "i": (7.0, 1.8, .6, .20, 21, 3.4, 5, 5, "twin"),
    "j": (9.0, 2.8, .6, .23, 29, 3.9, 8, 14, ""),
    "k": (9.4, 7.0, 1.0, .23, 28, 3.8, 7, 7, ""),
    "l": (11.6, 1.5, .4, .25, 31, 4.1, 14, 8, ""),
}


def palm_trunk(tr, base, yaw, h, lean, back, r0, rng, lod=0):
    n = 13 if lod == 0 else 5
    d = V(math.sin(yaw), 0, math.cos(yaw)); q = V(d[2], 0, -d[0])
    pts, rad = [], []
    wob = rng.uniform(-.12, .12)
    # 고리(잎흔)는 palm_bark 텍스처가 맡고, 굽힘만 메시가 만든다. 밑동은 땅속 0.25m에서 시작한다.
    for i in range(n + 1):
        t = i / n
        o = lean * (t ** 1.55 - back * .36 * t ** 4)
        pts.append(base + V(0, -.25 + (h + .25) * t, 0) + d * o + q * (wob * math.sin(t * 5)))
        rad.append(r0 * (.62 - .10 * t + .62 * math.exp(-t * h * 2.0)) + (.03 if i == n else 0))
    tr.tube(pts, rad, 9 if lod == 0 else 5, tile=.55, lobes=.10, phase=rng.uniform(0, 6))
    return pts[-1], unit(pts[-1] - pts[-3])


def palm_crown(tr, cr, top, axis, count, L, dead, nuts, kind, rng, lod=0):
    centre = top + V(0, -.5, 0)
    storm = kind == "storm"; young = kind == "young"
    wind = rng.uniform(0, 360)
    wide = 1.0
    if lod: count, dead, nuts, wide = round(count * .72), dead // 2, 0, 1.22   # 멀리: 잎 수를 줄이고 폭을 넓혀 같은 부피
    for i in range(count):
        age = (i + .5) / count                       # 0 = 새잎(곧게 선다), 1 = 늙은 잎(아래로 처진다)
        yaw = i * 137.508 + rng.uniform(-12, 12)
        pitch = 78 - 122 * age ** .88 + rng.uniform(-6, 6)
        turn = 56 + 34 * age + rng.uniform(-10, 14)
        if young: pitch += 12 * (1 - age); turn *= .85
        if storm:                                    # 바람 쪽으로 쓸린 왕관
            k = ((yaw - wind + 540) % 360) - 180; yaw -= k * .45
        ln = L * 1.22 * (.62 + .38 * math.sin(math.pi * min(1, .28 + age * .75))) * rng.uniform(.93, 1.07)
        y = math.radians(yaw)
        b = top + axis * (.16 - .34 * age) + V(math.sin(y), 0, math.cos(y)) * (.05 + .06 * age)
        cr.leaf("palm", b, yaw, pitch, turn, ln, 1.22 * wide * ln / 3.4 * rng.uniform(.94, 1.08), centre, seg=8 if lod == 0 else 4, across=4 if lod == 0 else 2, roll=rng.uniform(-38, 38),
                sway=rng.uniform(-20, 20), fold=.62 - .34 * age, droop=.25 + .50 * age, soft=.42)
    for i in range(dead):                            # 줄기를 따라 늘어진 마른 잎 치마
        yaw = i * 137.508 + 60 + rng.uniform(-20, 20); y = math.radians(yaw)
        ln = L * rng.uniform(.45, .72)
        b = top + axis * rng.uniform(-.45, -.18) + V(math.sin(y), 0, math.cos(y)) * .13
        cr.leaf("dead", b, yaw, rng.uniform(-28, -5), rng.uniform(48, 66), ln, .72, centre, seg=5 if lod == 0 else 2, curl=.6, roll=rng.uniform(-30, 30),
                fold=.35, droop=.5, soft=.55, across=2)
    for i in range(nuts):
        y = rng.uniform(0, 6.283); r = rng.uniform(.17, .30)
        tr.ball(top + axis * rng.uniform(-.42, -.12) + V(math.sin(y) * r, 0, math.cos(y) * r), rng.uniform(.095, .13))
    for i in range(9 if lod == 0 else 0):                               # 잎자루가 겹친 밑동
        y = i * 2.4; o = V(math.sin(y), 0, math.cos(y))
        p0 = top + axis * -.36 + o * .10; p1 = top + axis * (.02 + .02 * (i % 4)) + o * .20
        tr.tube([p0, (p0 + p1) / 2 + o * .05, p1], [.055, .06, .03], 4, tile=.5, cap=False)


def palm(key, lod=0):
    h, lean, back, r0, count, L, dead, nuts, kind = PALMS[key]
    rng = random.Random("palm_" + key); tr, cr = Part(), Part()
    if kind == "twin":
        for s, k in ((0, 1.0), (math.pi * .9, .74)):
            b = V(math.sin(s), 0, math.cos(s)) * .20
            top, ax = palm_trunk(tr, b, s, h * k, lean, back, r0 * .92, rng, lod)
            palm_crown(tr, cr, top, ax, count if k == 1 else count - 4, L * (.95 if k == 1 else .85), dead, nuts, "", rng, lod)
    else:
        top, ax = palm_trunk(tr, V(0, 0, 0), 0.0, h, lean, back, r0, rng, lod)
        palm_crown(tr, cr, top, ax, count, L, dead, nuts, kind, rng, lod)
    return {"trunk": tr, "crown": cr}


# ── 대나무 ────────────────────────────────────────────────────────────────────
BAMBOOS = {"a": (4.6, 7, .50), "b": (5.4, 9, .60), "c": (6.2, 10, .65), "d": (5.6, 12, .85),
           "e": (7.2, 11, .70), "f": (5.9, 8, .45), "g": (5.0, 13, .95), "h": (6.7, 12, .80)}


def bamboo(key, lod=0):
    H, culms, spread = BAMBOOS[key]
    rng = random.Random("bamboo_" + key); tr, cr = Part(), Part()
    centre = V(0, H * .55, 0)
    for i in range(culms):
        y = i * 2.4 + rng.uniform(-.3, .3); r = spread * math.sqrt((i + .3) / culms)
        o = V(math.sin(y), 0, math.cos(y)); h = H * (1.0 if i == 0 else rng.uniform(.62, 1.0)); arch = rng.uniform(.16, .38) * h
        n = 9 if lod == 0 else 4; pts, rad = [], []
        r0 = rng.uniform(.040, .062)
        for k in range(n + 1):
            t = k / n
            pts.append(o * r + V(0, -.1 + (h + .1) * (t - .16 * t ** 4), 0) + o * (arch * t ** 2.6))
            rad.append(r0 * (1 - .78 * t ** 1.4))
        tr.tube(pts, rad, 6 if lod == 0 else 3, tile=.42, cap=False)
        for k in range(3 if lod == 0 else 2, n + 1):                    # 마디마다 잎 가지
            for j in range((3 if k > 4 else 2) if lod == 0 else 2):
                a = rng.uniform(0, 360); ln = rng.uniform(.75, 1.25) * (1 if k < n else .9) * (1 if lod == 0 else 1.7)
                cr.leaf("bamboo", pts[k], a, rng.uniform(15, 50), rng.uniform(55, 100), ln, ln * .85, centre, seg=2 if lod == 0 else 1,
                        fold=.12, droop=.2, soft=.55, across=2 if lod == 0 else 1, roll=rng.uniform(-40, 40))
    return {"culms": tr, "leaves": cr}


# ── 활엽수: 수관이 하늘을 덮는다 ───────────────────────────────────────────────
TREES = {"a": (9.5, 4.6, 7, "broad"), "b": (12.0, 5.6, 8, "broad"), "c": (7.0, 3.9, 6, "broad"), "d": (14.0, 6.2, 9, "broad")}


def tree(key, lod=0):
    H, R, limbs, cell = TREES[key]
    rng = random.Random("tree_" + key); tr, cr = Part(), Part()
    fork = H * .48; n = 7; r0 = .24 + H * .017
    ph = rng.uniform(0, 6)
    tpts = [V(math.sin(ph + i * .7) * .10 * i / 2, -.3 + (fork + .3) * i / n, math.cos(ph * 2 + i * .8) * .10 * i / 2) for i in range(n + 1)]
    tr.tube(tpts, [r0 * (1 - .34 * i / n + 1.0 * math.exp(-i * 1.5)) for i in range(n + 1)], 10 if lod == 0 else 6, tile=.9, cap=False, lobes=.30, phase=ph)
    if lod == 0:
        for i in range(5):                           # 판근
            y = i * 1.257 + rng.uniform(-.3, .3); o = V(math.sin(y), 0, math.cos(y))
            tr.tube([o * r0 * .15 + V(0, .95, 0), o * r0 * 1.7 + V(0, .30, 0), o * r0 * 3.2 + V(0, -.12, 0)], [.05, .13, .07], 5, tile=.9, cap=False)
    top = tpts[-1]; ends = []
    for i in range(limbs):
        y = i * 2.4 + rng.uniform(-.25, .25); rr = R * (.18 if i == 0 else (rng.uniform(.62, .80), rng.uniform(.42, .60))[i % 2]); hh = H * (.93 if i == 0 else (.60, .77)[i % 2] + rng.uniform(-.02, .03))
        e = V(math.sin(y) * rr, hh, math.cos(y) * rr)
        m = (top + e) / 2 + V(math.sin(y) * rr * .16, -.35, math.cos(y) * rr * .16)
        tr.tube([top - UP * .25, m, e], [r0 * .42, r0 * .26, r0 * .08], 5 if lod == 0 else 4, tile=.9, cap=False)
        ends.append((e, R * rng.uniform(.38, .52))); ends.append((e + V(-math.cos(y) * R * .34, rng.uniform(-.3, .2), math.sin(y) * R * .34), R * rng.uniform(.26, .36)))
    centre = V(0, H * .60, 0)
    # 잎 뭉치: 타원 겉면에 잎가지 판을 바깥쪽으로 비스듬히 꽂는다. 뭉치 사이가 비어 하늘 구멍이 남는다.
    per = 34 if lod == 0 else 10
    for (c, r) in ends:
        for k in range(per):
            z = 1 - 1.55 * (k + .5) / per; a = k * 2.39996 + rng.uniform(-.3, .3); s = math.sqrt(max(0, 1 - z * z))
            o = V(math.cos(a) * s, z * .46, math.sin(a) * s)
            sz = (rng.uniform(1.0, 1.45) if lod == 0 else rng.uniform(1.9, 2.4)) * (R / 5) ** .4
            d = unit(o + V(rng.uniform(-.5, .5), rng.uniform(-.25, .45), rng.uniform(-.5, .5)))
            side = np.cross(d, V(rng.uniform(-1, 1), rng.uniform(.2, 1), rng.uniform(-1, 1)))
            cr.card(cell, c + o * r * rng.uniform(.42, .86) - d * sz * .35, d, side, sz, sz, (centre + c) / 2, soft=.80, bend=.18 if lod == 0 else 0, seg=2 if lod == 0 else 1)
    return {"trunk": tr, "crown": cr}


# ── 숲 바닥 ───────────────────────────────────────────────────────────────────
def single(fn):
    def run(name, lod):
        p = Part(); fn(p, random.Random(name), lod); return {"plant": p}
    return run


def fern(count, L):
    def f(p, rng, lod):
        n = count if lod == 0 else max(5, count // 2)
        for i in range(n):
            a = (i + .5) / n; ln = L * rng.uniform(.8, 1.1)
            p.leaf("fern", V(0, .02, 0), i * 137.5 + rng.uniform(-14, 14), 74 - 44 * a + rng.uniform(-6, 6), 62 + 40 * a, ln, ln * (.44 if lod == 0 else .62), V(0, -.2, 0),
                   seg=6 if lod == 0 else 3, fold=.22, droop=.25, soft=.35, across=2, roll=rng.uniform(-25, 25))
    return single(f)


def blade(p, cell, joint, at, yaw, pitch, turn, length, width, centre, **kw):
    """잎자루 끝(joint)이 잎의 높이 at(0 밑동~1 끝)에 닿는 큰 잎 한 장."""
    seg, across = kw["seg"], kw["across"]; q = Part(); q.leaf(cell, V(0, 0, 0), yaw, pitch, turn, length, width, centre, **kw)
    row = [q.v[i * (across + 1) + across // 2] for i in range(seg + 1)]; k = min(int(at * seg), seg - 1); f = at * seg - k
    p.leaf(cell, joint - (row[k] * (1 - f) + row[k + 1] * f), yaw, pitch, turn, length, width, centre, **kw)


def stalk(p, kind, pts, r0, r1, lod):
    """잎자루. 색은 bigleaf_atlas의 stalk 칸에서 kind번째 띠를 세로로 길게 쓴다."""
    q0 = len(p.v); n = len(pts) - 1; sides = 5 if lod == 0 else 3
    p.tube(pts, [r0 + (r1 - r0) * i / n for i in range(n + 1)], sides, cap=False)
    p.t[q0:] = [cell_uv("big:stalk", (kind + .12 + .76 * (k % (sides + 1)) / sides) / 5, .04 + .92 * (k // (sides + 1)) / n) for k in range(len(p.v) - q0)]


def arc(tip, bow, lod, root=None):
    """밑동에서 tip까지 바깥으로 활처럼 휘는 잎자루의 점들."""
    root = V(0, -.05, 0) if root is None else root; n = 3 if lod == 0 else 1; h = tip[1]
    return [root + (tip - root) * V(s ** bow, 1, s ** bow) * V(1, s, 1) if h > 0 else root for s in (i / n for i in range(n + 1))]


def taro(count, L, old=1):
    """토란. 어린 잎은 작고 곧게 서며, 늙은 잎은 크고 바깥으로 눕는다. 맨 아래 잎 하나는 누렇게 시든다."""
    def f(p, rng, lod):
        for i in range(count):
            a = (i + .5) / count; y = i * 2.4 + rng.uniform(-.35, .35); o = V(math.sin(y), 0, math.cos(y)); dead = i >= count - old
            h = L * (1.22 - .62 * a - (.18 if dead else 0)) * rng.uniform(.86, 1.12); tip = o * (L * (.10 + .66 * a) * rng.uniform(.85, 1.15)) + V(0, h, 0)
            stalk(p, 0, arc(tip, 1.7, lod), .026 * L, .011 * L, lod)
            s = L * (.42 if i == 0 else .60 + .42 * math.sin(math.pi * min(1, .25 + a * .8))) * rng.uniform(.88, 1.12) * (.8 if dead else 1)
            blade(p, "big:old" if dead else "big:taro", tip, .34, math.degrees(y) + rng.uniform(-18, 18), (-38 if dead else 14 - 44 * a) + rng.uniform(-12, 12), rng.uniform(40, 70), s, s * rng.uniform(.88, 1.0), V(0, h * .2, 0),
                  seg=5 if lod == 0 else 2, fold=.24, droop=.36, soft=.20, across=4 if lod == 0 else 2, roll=rng.uniform(-24, 24))
    return single(f)


def banana(count, L, stem):
    """바나나. 잎집이 겹친 헛줄기 끝에서 긴 잎자루가 솟고, 아래 잎은 줄기 옆으로 늘어진다."""
    def f(p, rng, lod):
        h = stem; r = .055 + .035 * h; bend = V(rng.uniform(-.1, .1), 0, rng.uniform(-.1, .1)) * h
        top = bend + V(0, h, 0); n = 3 if lod == 0 else 1
        stalk(p, 4, [V(0, -.08, 0) + (top + V(0, .08, 0)) * (i / n) for i in range(n + 1)], r * 1.35, r * .72, lod)
        for i in range(count):
            a = (i + .5) / count; y = i * 137.5 + rng.uniform(-22, 22); yr = math.radians(y); o = V(math.sin(yr), 0, math.cos(yr)); up = math.radians(84 - 50 * a)
            joint = top - V(0, .16 * h * a, 0) + (o * math.cos(up) + UP * math.sin(up)) * (L * .20 * rng.uniform(.8, 1.2)); root = top - V(0, .16 * h * a + .05, 0)
            m = (root + joint) * .5 + UP * .015; stalk(p, 2, [root, m, joint] if lod == 0 else [root, joint], r * .42, .015, 1)
            ln = L * rng.uniform(.82, 1.12) * (.66 if i == 0 else 1)
            blade(p, "big:paddle", joint, 0, y, 82 - 54 * a + rng.uniform(-6, 6), 40 + 78 * a, ln, ln * rng.uniform(.27, .32), V(0, h * .6, 0),
                  seg=7 if lod == 0 else 3, fold=.40, droop=.26, soft=.22, across=4 if lod == 0 else 2, twist=rng.uniform(-22, 22), roll=rng.uniform(-60, 60), sway=rng.uniform(-24, 24))
    return single(f)


def monstera(count, L):
    """갈라진 잎. 굵은 잎자루가 낮게 사방으로 뻗고 잎은 바깥을 보며 늘어진다."""
    def f(p, rng, lod):
        for i in range(count):
            a = (i + .5) / count; y = i * 2.4 + rng.uniform(-.4, .4); o = V(math.sin(y), 0, math.cos(y))
            h = L * (1.15 - .72 * a) * rng.uniform(.85, 1.15); tip = o * (L * (.28 + .62 * a) * rng.uniform(.85, 1.15)) + V(0, h, 0)
            stalk(p, 1, arc(tip, 1.45, lod), .024 * L, .013 * L, lod)
            s = L * (.62 + .30 * math.sin(math.pi * (.2 + .7 * a))) * rng.uniform(.88, 1.12)
            blade(p, "big:monstera", tip, .28, math.degrees(y) + rng.uniform(-22, 22), 2 - 38 * a + rng.uniform(-12, 12), rng.uniform(34, 58), s, s * .96, V(0, h * .1, 0),
                  seg=5 if lod == 0 else 2, fold=.18, droop=.34, soft=.20, across=4 if lod == 0 else 2, roll=rng.uniform(-28, 28))
    return single(f)


def paddle(count, H):
    """극락조처럼 긴 잎자루 끝에 노 모양 잎이 부채로 서는 키 큰 풀. H는 가장 긴 잎의 끝 높이쯤."""
    def f(p, rng, lod):
        for i in range(count):
            a = (i + .5) / count; side = 1 if i % 2 else -1; out = side * (1 + 40 * a) + rng.uniform(-6, 6); y = 90 + rng.uniform(-48, 48); e = math.radians(90 - abs(out)); yaw = y if out > 0 else y + 180
            yr = math.radians(yaw); o = V(math.sin(yr), 0, math.cos(yr)); n = H * (.56 - .20 * a) * rng.uniform(.88, 1.1); root = o * .05 + V(0, -.05, 0)
            tip = root + (o * math.cos(e) + UP * math.sin(e)) * n; stalk(p, 2, arc(tip, 1.25, lod, root), .026, .014, lod)
            s = H * (.52 - .10 * a) * rng.uniform(.88, 1.1)
            blade(p, "big:paddle", tip, 0, yaw + rng.uniform(-12, 12), math.degrees(e) - 4, 26 + 50 * a + rng.uniform(-8, 10), s, s * rng.uniform(.27, .33), V(0, H * .3, 0),
                  seg=6 if lod == 0 else 3, fold=.46, droop=.24, soft=.22, across=4 if lod == 0 else 2, twist=rng.choice((-1, 1)) * rng.uniform(15, 70), roll=rng.uniform(-40, 40), sway=rng.uniform(-26, 26))
    return single(f)


def marble(count, L):
    """무늬가 있는 낮은 잎. 바닥을 덮으며 겹겹이 난다."""
    def f(p, rng, lod):
        for i in range(count):
            a = (i + .5) / count; y = i * 2.4 + rng.uniform(-.4, .4); o = V(math.sin(y), 0, math.cos(y)); root = o * (.16 * L * rng.random()) + V(0, -.03, 0)
            tip = o * (L * (.10 + .52 * a) * rng.uniform(.8, 1.2)) + V(0, L * (.78 - .50 * a) * rng.uniform(.85, 1.15), 0)
            if lod == 0: stalk(p, 3, [root, tip], .008, .005, 1)
            s = L * rng.uniform(.62, .90) * (.72 if i < 2 else 1)
            blade(p, "big:marble", tip, 0, math.degrees(y) + rng.uniform(-20, 20), 52 - 46 * a + rng.uniform(-10, 10), rng.uniform(46, 80), s, s * .50, V(0, -.1, 0),
                  seg=4 if lod == 0 else 2, fold=.30, droop=.24, soft=.28, across=2, roll=rng.uniform(-30, 30))
    return single(f)


def bush(cell, W, H, cards, flowers=0):
    def f(p, rng, lod):
        n = cards if lod == 0 else cards // 3; c = V(0, H * .2, 0)
        lumps = [(V(0, 0, 0), 1.0, 1.0)]             # 자리, 폭 배율, 높이 배율
        for i in range(3):
            y = i * 2.1 + rng.uniform(-.5, .5); lumps.append((V(math.sin(y), 0, math.cos(y)) * W * rng.uniform(.30, .48), rng.uniform(.45, .70), rng.uniform(.40, .72)))
        for k in range(n):
            q, lw, lh = lumps[0 if k % 5 < 2 else 1 + k % 3]
            z = 1 - .98 * ((k * .618) % 1); a = k * 2.39996 + rng.uniform(-.3, .3); s = math.sqrt(1 - z * z)
            o = V(math.cos(a) * s, z, math.sin(a) * s)
            stray = 1.0 if k % 6 or z > .75 else rng.uniform(1.12, 1.28)     # 여섯에 하나는 밖으로 삐져나온 가지
            tip = q + V(o[0] * W * .42 * lw, .10 + o[1] * H * lh, o[2] * W * .42 * lw) * stray
            sz = (W * .32 + .14) * rng.uniform(.8, 1.3) * (1 if lod == 0 else 1.55)
            d = unit(o * V(1, .9, 1) + V(rng.uniform(-.55, .55), rng.uniform(.1, .8), rng.uniform(-.55, .55)))
            p.card(cell, tip - d * sz * .72, d, np.cross(d, V(rng.uniform(-1, 1), rng.uniform(-.3, 1), rng.uniform(-1, 1))), sz, sz, c, soft=.75, bend=.15, seg=2 if lod == 0 else 1)
            if k < flowers and lod == 0:
                fz = .16; e = unit(np.cross(o, UP + .01)); g = np.cross(o, e); t = tip * 1.05 + V(0, .03, 0)
                p.card("hibiscus", t - g * fz * .5, g, e, fz, fz, t - o, soft=1.0)
    return single(f)


def ginger(p, rng, lod):
    for i in range(7 if lod == 0 else 4):
        y = i * 2.4; o = V(math.sin(y), 0, math.cos(y)); h = rng.uniform(1.0, 1.6)
        p.card("ginger", o * .10 * (i ** .5), UP + o * rng.uniform(.10, .40), V(o[2], 0, -o[0]) + o * rng.uniform(-.7, .7), h, h * .5, V(0, .2, 0), soft=.6, bend=.12, seg=2 if lod == 0 else 1)


def vine(L, strands):
    """매달린 자리가 원점인 늘어진 덩굴. 가는 줄기에 잎 무리가 듬성듬성 붙고, 첫 가닥은 잎이 거의 없는 맨 줄기다.
    예전에는 잎 그림을 십자로 세운 긴 판이라 원뿔을 이어 붙인 사슬로 보였다."""
    def f(p, rng, lod):
        rope = [cell_uv("ginger", .5, .10 + .04 * k) for k in range(2)]
        for i in range(strands + 1):
            y = i * 2.4; o = V(math.sin(y), 0, math.cos(y)); ln = L * (rng.uniform(.75, 1.0) if i else .9); b = o * .10 * i
            bow = rng.uniform(.10, .30); ph = rng.uniform(0, 6); side = V(o[2], 0, -o[0])

            sling = i == 1 and L > 3                   # 긴 덩굴의 한 가닥은 두 끝이 가지에 걸려 U자로 처진다
            if sling: ln = 3.4

            def at(t):
                if sling:
                    return b + side * 2.0 * (t - .5) + o * .15 - UP * 1.35 * (1 - (2 * t - 1) ** 2)
                return b - UP * ln * t + o * bow * math.sin(t * 2.6) + side * .07 * math.sin(ph + t * 7)
            n = (9 if lod == 0 else 5) if sling else 6 if lod == 0 else 2; sides = 3 if lod == 0 else 2; rings = []
            for k in range(n + 1):
                t = k / n; r = .017 * (1 if sling else 1.15 - .75 * t); ring = []
                for q in range(sides):
                    d = V(math.cos(q * 2 * math.pi / sides + y), .15, math.sin(q * 2 * math.pi / sides + y))
                    ring.append(p.add(at(t) + d * r * (1 if lod == 0 else 1.6), d, rope[k % 2]))
                rings.append(ring)
            for r0, r1 in zip(rings, rings[1:]):
                for q in range(sides if sides > 2 else 1):
                    p.quad(r0[q], r0[(q + 1) % sides], r1[(q + 1) % sides], r1[q])
            count = int(ln * ((1.2 if i == 0 else 5.0) if lod == 0 else (.5 if i == 0 else 2.2)))
            for k in range(count):                   # 잎 무리: 잎 그림을 짧게 잘라 바깥으로 기울여 붙인다
                t = min(.99, (k + rng.uniform(.1, .9)) / count); t = t ** .85
                a = rng.uniform(0, 6.28); out = V(math.sin(a), 0, math.cos(a)); s = V(out[2], rng.uniform(-.25, .25), -out[0])
                tilt = rng.uniform(.35, 1.25); d = unit(out * math.sin(tilt) - UP * math.cos(tilt))
                size = rng.uniform(.26, .46) * (1.15 - .45 * t) * (1 if lod == 0 else 1.35); wide = size * rng.uniform(.62, .80)
                top = rng.uniform(.36, .98); span = .22       # 그림 칸은 폭:높이가 1:4라 0.22칸이 거의 정사각형이다
                c = at(t); m = c + d * size * .55 + UP * size * .10; e = c + d * size - UP * size * .10; nor = unit(out * .6 + UP * .7); rows = []
                for q, (pt, w) in enumerate(((c - d * size * .12, .85), (m, 1.0), (e, .80))):
                    rows.append([p.add(pt + s * wide * .5 * w * g, nor + s * g * .35, cell_uv("vine", .5 + .5 * g * w, top - span * q / 2)) for g in (-1, 1)])
                for r0, r1 in zip(rows, rows[1:]):
                    p.quad(r0[0], r0[1], r1[1], r1[0])
    return single(f)


def creeper(R, n):
    def f(p, rng, lod):                             # 해변 바닥을 기는 덩굴(갯메꽃 부류)
        for i in range(n if lod == 0 else n // 2):
            y = i * 2.4; r = R * math.sqrt((i + .3) / n); c = V(math.sin(y) * r, .05 + rng.uniform(0, .07), math.cos(y) * r); s = rng.uniform(.55, .85) * (1 if lod == 0 else 1.35)
            a = rng.uniform(0, 6.28); d = V(math.sin(a), rng.uniform(-.10, .25), math.cos(a))
            p.card("ground", c - unit(d) * s * .5, d, V(d[2], rng.uniform(-.15, .15), -d[0]), s, s, c - UP, soft=.6)
    return single(f)


def sapling(p, rng, lod):                            # 땅에서 바로 잎이 솟는 어린 야자
    n = 9 if lod == 0 else 6
    for i in range(n):
        a = (i + .5) / n; ln = 2.5 * rng.uniform(.8, 1.08)
        p.leaf("palm", V(0, 0, 0), i * 137.5 + rng.uniform(-14, 14), 84 - 26 * a, 48 + 34 * a, ln, .92 * (1 if lod == 0 else 1.25), V(0, .3, 0), seg=7 if lod == 0 else 3,
               fold=.45, droop=.35, soft=.35, across=4 if lod == 0 else 2, roll=rng.uniform(-35, 35))


def litter(p, rng, lod):                             # 바닥에 떨어진 마른 야자잎
    for i in range(3 if lod == 0 else 2):
        y = rng.uniform(0, 360); o = V(rng.uniform(-.5, .5), .05 + .03 * i, rng.uniform(-.5, .5))
        p.leaf("dead", o, y, 9, 18, rng.uniform(1.5, 2.1), .75, V(0, -2, 0), seg=4 if lod == 0 else 1, fold=.10, droop=.12, soft=.4, across=2)


FLORA = {
    "sapling_a": single(sapling), "litter_a": single(litter),
    "fern_a": fern(13, .95), "fern_b": fern(17, 1.45),
    "banana_a": banana(9, 2.1, 1.1), "banana_b": banana(7, 1.55, .35),
    "taro_a": taro(9, 1.0), "taro_b": taro(7, 1.45), "monstera_a": monstera(9, 1.0), "paddle_a": paddle(9, 2.5), "marble_a": marble(20, .58),
    "bush_a": bush("broad", 1.9, 1.25, 54), "bush_b": bush("almond", 2.3, 1.6, 60), "bush_c": bush("broad", 1.7, 1.35, 50, 13),
    "ginger_a": single(ginger), "vine_a": vine(4.2, 3), "vine_b": vine(2.6, 2), "creeper_a": creeper(1.3, 16),
}


# ── 내보내기 ──────────────────────────────────────────────────────────────────
def write(name, parts):
    os.makedirs(MODELS, exist_ok=True)
    out = ["# LostSurvivor flora.py", "mtllib %s.mtl" % name]; mtl = []; base = 1; tris = 0; lo, hi = np.full(3, 1e9), np.full(3, -1e9)
    for key, p in parts.items():
        obj = "%s_%s" % (name, key); vs = np.array(p.v)
        lo, hi = np.minimum(lo, vs.min(0)), np.maximum(hi, vs.max(0))
        out += ["o " + obj, "usemtl " + obj]
        out += ["v %.4f %.4f %.4f" % tuple(v) for v in p.v]; out += ["vn %.4f %.4f %.4f" % tuple(n) for n in p.n]; out += ["vt %.5f %.5f" % tuple(t) for t in p.t]
        out.append("s 1"); out += ["f " + " ".join("%d/%d/%d" % ((base + i,) * 3) for i in f) for f in p.f]
        base += len(p.v); tris += len(p.f); mtl += ["newmtl " + obj, "Kd 0.8 0.8 0.8", ""]
    path = os.path.join(MODELS, name + ".obj")
    open(path, "w", newline="\n").write("\n".join(out) + "\n"); open(path[:-3] + "mtl", "w", newline="\n").write("\n".join(mtl))
    # 새 파일에는 야자 모델과 같은 임포트 설정의 .meta를 만든다. 이미 있으면 GUID를 지키려고 건드리지 않는다.
    for ext, src in ((".obj.meta", "bush_a.obj.meta"), (".mtl.meta", "bush_a.mtl.meta")):
        dst = os.path.join(MODELS, name + ext); src = os.path.join(MODELS, src)
        if not os.path.exists(dst) and os.path.exists(src):
            guid = hashlib.md5(("lostsurvivor-flora/" + name + ext).encode()).hexdigest()
            open(dst, "w", newline="\n").write(re.sub(r"guid: \w+", "guid: " + guid, open(src).read(), count=1))
    print("%-14s 삼각형 %5d  크기 %.2f x %.2f x %.2f  바닥 %.2f" % (name, tris, *(hi - lo), lo[1]) + "  높이 %.3f" % hi[1])


def jobs():
    j = {}
    for k in PALMS:
        j["palm_" + k] = lambda k=k: palm(k); j["palm_%s_lod1" % k] = lambda k=k: palm(k, 1)
    for k in BAMBOOS:
        j["bamboo_" + k] = lambda k=k: bamboo(k); j["bamboo_%s_lod1" % k] = lambda k=k: bamboo(k, 1)
    for k in TREES:
        j["tree_" + k] = lambda k=k: tree(k); j["tree_%s_lod1" % k] = lambda k=k: tree(k, 1)
    for n, fn in FLORA.items():
        j[n] = lambda n=n, fn=fn: fn(n, 0); j[n + "_lod1"] = lambda n=n, fn=fn: fn(n, 1)
    return j


def match(far, near):
    """먼 판의 잎을 가까운 판의 크기 안에 맞춘다. 거리에서 판이 바뀔 때 나무가 커져 보이지 않게 한다."""
    for k, p in far.items():
        a, b = np.array(p.v), np.array(near[k].v)
        if k in ("trunk", "culms"):
            continue
        lo, hi, nl, nh = a.min(0), a.max(0), b.min(0), b.max(0)
        p.v = list(nl + (a - lo) * (nh - nl) / np.maximum(hi - lo, 1e-6))
    return far


if __name__ == "__main__":
    all_jobs = jobs()
    pick = tuple(sys.argv[1:])
    for name, make in all_jobs.items():
        if not pick or name.startswith(pick):
            write(name, match(make(), all_jobs[name[:-5]]()) if name.endswith("_lod1") else make())
