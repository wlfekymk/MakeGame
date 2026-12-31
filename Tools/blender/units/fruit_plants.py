#!/usr/bin/env python3
"""따 먹는 열매 모델: 바나나 나무, 딸기, 산딸기, 블루베리, 고구마 덩굴.

실행: python3 Tools/textures/fruits.py && python3 Tools/blender/units/fruit_plants.py [이름...]   (필요: numpy, pillow)
미리보기: python3 Tools/blender/units/fruit_plants.py --preview 출력.png [이름...]              (필요: bpy)

fruit_<이름>       잎과 줄기. foliage_atlas 재질을 쓴다. _lod1은 멀리서 쓰는 판이다.
fruit_banana_stem  바나나 헛줄기. 잎과 달리 빛이 비치면 안 되므로 banana_bark 재질을 따로 쓴다.
fruit_<이름>_ripe  열매만. fruits 재질을 쓰고, 다 따면 게임이 이것만 숨긴다. 바나나만 _lod1이 있다.
두 파일은 원점(밑동)과 크기가 같으므로 같은 배율로 겹쳐 놓는다. 규약은 flora.py와 같다.
고구마의 _ripe는 흙 위로 드러난 덩이이고 crops 재질을 쓴다. 딸기와 고구마는 밭(FarmPlot)도 함께 쓴다.
높이를 바꾸면 IslandResourceSpawner.Fruits.cs의 modelHeight도 고친다.
"""
import math, os, random, sys
import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import flora as F  # noqa: E402  (Tools/textures를 경로에 넣어 준다)
from flora import UP, V, Part, unit  # noqa: E402
from fruits import CELLS, SIZE  # noqa: E402
from tree_bark import DRY  # noqa: E402
import crops  # noqa: E402

STEM = 2.05   # 바나나 헛줄기 높이(m)


def uv(cell, u, v):
    x0, y0, x1, y1 = CELLS.get(cell) or crops.CELLS[cell]; p = 3.0   # 두 그림은 크기가 같다
    return ((x0 + p + u * (x1 - x0 - 2 * p)) / SIZE, 1 - (y0 + p + v * (y1 - y0 - 2 * p)) / SIZE)


def tube(p, cell, pts, radii, sides):
    """점들을 잇는 관. 그림 칸의 v가 처음 점에서 끝 점까지 간다. 끝은 반지름을 줄여 막는다."""
    rows = []; ref = V(.3, .1, 1)
    for i, c in enumerate(pts):
        d = unit(pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]); a = unit(ref - d * np.dot(ref, d)); b = np.cross(d, a); ref = a
        rows.append([p.add(c + (a * math.cos(q) + b * math.sin(q)) * radii[i], a * math.cos(q) + b * math.sin(q), uv(cell, k / sides, i / (len(pts) - 1)))
                     for k in range(sides + 1) for q in (2 * math.pi * k / sides,)])
    for r0, r1 in zip(rows, rows[1:]):
        for k in range(sides):
            p.quad(r0[k], r0[k + 1], r1[k + 1], r1[k])


def drop(p, cell, top, axis, length, radius, profile, sides):
    """꼭지 top에서 axis로 자라는 열매. profile은 꼭지에서 끝까지의 (길이 비, 반지름 비)."""
    tube(p, cell, [top + axis * length * t for t, _ in profile], [max(.0006, radius * r) for _, r in profile], sides)


STRAW = [(0, .15), (.12, .78), (.35, 1), (.70, .66), (1, .05)]
ROUND = [(0, .10), (.20, .80), (.50, 1), (.82, .74), (1, .05)]


# ── 바나나 ────────────────────────────────────────────────────────────────────
def banana_ripe(lod):
    """줄기 꼭대기에서 휘어 나와 늘어진 꽃대에 위로 굽은 바나나가 층층이 달린다. 끝에는 자주색 꽃."""
    rng = random.Random("banana_ripe"); p = Part(); out = V(0, 0, 1)
    stalk = [V(0, STEM - .10, .04), V(0, STEM + .06, .10), V(0, STEM + .11, .20), V(0, STEM + .07, .32), V(0, STEM - .05, .40), V(0, STEM - .22, .43), V(0, STEM - .60, .44), V(0, STEM - 1.02, .43)]
    tube(p, "stalk", stalk, [.034, .033, .032, .031, .030, .027, .022, .014], 5 if lod == 0 else 3)
    hands, fingers = (8, 10) if lod == 0 else (4, 5)
    for h in range(hands):
        t = h / (hands - 1); c = V(0, STEM - .20 - .50 * t, .42 + .02 * t)
        for k in range(fingers):
            a = 2 * math.pi * (k + .5 * (h % 2)) / fingers + rng.uniform(-.12, .12); o = V(math.sin(a), 0, math.cos(a))
            ln = (.225 - .05 * t) * rng.uniform(.92, 1.08); r = (.0255 - .004 * t) * (1 if lod == 0 else 1.7); n = 5 if lod == 0 else 3
            pts = []; q = c + o * .020; e = -.35 + rng.uniform(-.08, .08)          # 처음에는 살짝 처졌다가 위로 굽는다
            for i in range(n + 1):
                pts.append(q.copy()); s = e + 1.65 * i / n; q = q + (o * math.cos(s) + UP * math.sin(s)) * (ln / n)
            shape = [.36, .90, 1, .95, .66, .16] if n == 5 else [.4, 1, .95, .2]
            tube(p, "banana", pts, [r * g for g in shape], 5 if lod == 0 else 3)
    drop(p, "flower", V(0, STEM - .98, .43), V(0, -1, 0), .22, .058, [(0, .25), (.25, .9), (.5, 1), (.8, .5), (1, .02)], 7 if lod == 0 else 4)
    return {"ripe": p}


def banana_stem(lod):
    """밑동이 굵고 위로 가늘어지는 헛줄기와, 꼭대기에서 늘어진 마른 잎집 몇 가닥. 그림 한 장이 줄기 전체를 덮는다."""
    rng = random.Random("banana_stem"); p = Part(); n = 12 if lod == 0 else 6
    prof = [(-.12, .175), (.06, .160), (.30, .135), (.75, .120), (1.25, .108), (1.70, .092), (STEM, .070), (STEM + .10, .045)]
    if lod: prof = prof[::3] + prof[-1:]
    bow = lambda y: V(.020 * math.sin(max(y, 0) / STEM * math.pi), 0, -.015 * math.sin(max(y, 0) / STEM * math.pi))
    rows = []
    for y, r in prof:
        v = DRY + .01 + (1 - DRY - .02) * (y + .12) / (STEM + .22); row = []
        for k in range(n + 1):
            q = 2 * math.pi * k / n; o = V(math.sin(q), 0, math.cos(q)); bump = 1 + (.05 * math.sin(3 * q + y * 2.6) if y < 1.8 else 0)
            row.append(p.add(bow(y) + UP * y + o * r * bump, o + UP * .08, (k / n, v)))
        rows.append(row)
    for a, b in zip(rows, rows[1:]):
        for k in range(n): p.quad(a[k], a[k + 1], b[k + 1], b[k])
    for i in range(6 if lod == 0 else 3):                      # 마른 잎집. 송이가 늘어진 앞쪽(+Z)은 비운다
        a = math.radians(70 + 44 * i * (1 if lod == 0 else 2)) + rng.uniform(-.15, .15); o = V(math.sin(a), 0, math.cos(a)); s = V(o[2], 0, -o[0])
        L = rng.uniform(.55, 1.05); w = rng.uniform(.045, .075); top = STEM - rng.uniform(-.02, .12); seg = 5 if lod == 0 else 2
        for face in (1, -1):                                   # 안팎 두 면
            g = []
            for j in range(seg + 1):
                t = j / seg; y = top - L * t; out = .080 + .055 * t + .05 * math.sin(t * math.pi) + (.03 * t * t if i % 2 else 0)
                c = bow(y) + UP * y + o * out + s * .05 * math.sin(t * 2.2 + i); hw = w * (.75 + .5 * math.sin(t * 2.6)) * (1 if j < seg else .25)
                g.append([p.add(c + s * x * hw - o * .018 * abs(x), (o + s * x * .5) * face, (.06 + .15 * i + .10 * (x + 1) / 2, .005 + (DRY - .015) * (1 - t))) for x in (-1, 0, 1)])
            for r0, r1 in zip(g, g[1:]):
                for k in range(2): p.quad(r0[k], r0[k + 1], r1[k + 1], r1[k])
    return {"stem": p}


# ── 딸기 ──────────────────────────────────────────────────────────────────────
def crowns():
    """딸기 포기의 자리와 크기. 잎과 열매가 함께 쓴다."""
    rng = random.Random("strawberry_spots")
    return [(V(math.sin(i * 2.4) * r, 0, math.cos(i * 2.4) * r), rng.uniform(.85, 1.15)) for i in range(8) for r in (.50 * math.sqrt((i + .15) / 8),)]


def leaflet(p, base, d, size, n):
    """가운데 맥에서 접힌 둥근 톱니 잎 한 장. 바나나 잎 그림의 속살(가운데 맥과 나란한 옆맥)을 빌려 쓴다."""
    s = unit(np.cross(d, UP)); up = unit(np.cross(s, d)); spine = []
    for i in range(3):
        t = i / 2; spine.append(p.add(base + d * size * t - up * size * .22 * t * t, up, F.cell_uv("banana", .5, .30 + .22 * t)))
    for g in (-1, 1):
        rim = [spine[0]]; half = n // 2
        for i in range(1, half + 1):
            t = i / (half + .45); w = .43 * math.sin(math.pi * t ** .85) ** .62 * (1.05 if i % 2 else .95)
            q = base + d * size * t + s * g * size * w + up * size * (.16 * w - .22 * t * t)
            rim.append(p.add(q, up - s * g * .3 + UP * .3, F.cell_uv("banana", .5 + g * .62 * w, .30 + .22 * t)))
        rim.append(spine[2])
        for i in range(len(rim) - 1):
            p.tri(spine[1], rim[i], rim[i + 1])


def strawberry(name, lod):
    """세 장씩 붙은 톱니 잎이 낮게 퍼진 포기 여덟."""
    rng = random.Random("fruit_strawberry"); p = Part()
    for c, k in crowns():
        n = 9 if lod == 0 else 4
        for i in range(n):
            a = i * 2.4 + rng.uniform(-.3, .3); o = V(math.sin(a), 0, math.cos(a)); side = V(o[2], 0, -o[0]); r = k * (.08 + .13 * (i + .5) / n); y = k * (.24 - .10 * i / n)
            tip = c + o * r + UP * y
            if lod == 0:                                      # 잎자루
                s = F.cell_uv("ginger", .5, .12); g = [p.add(q, o + UP * .2, s) for q in (c - side * .004, c + side * .004, tip + side * .003, tip - side * .003)]; p.quad(*g)
            for turn in ((-1, 0, 1) if lod == 0 else (0,)):
                d = unit(o * (1 if turn == 0 else .30) + side * turn + UP * rng.uniform(-.25, .20))
                leaflet(p, tip, d, k * rng.uniform(.075, .095) * (1 if lod == 0 else 2.1), 10 if lod == 0 else 4)
    return {"plant": p}


def strawberry_ripe(lod):
    """포기 둘레로 늘어져 잎 밖으로 나온 붉은 열매."""
    rng = random.Random("strawberry_ripe"); p = Part()
    for j, (c, k) in enumerate(crowns()):
        for i in range(4):
            a = j * 1.1 + i * 1.571 + rng.uniform(-.35, .35); o = V(math.sin(a), 0, math.cos(a)); L = rng.uniform(.042, .054)
            top = c + o * k * rng.uniform(.25, .33) + UP * rng.uniform(.075, .15)
            bow = c + o * k * .16 + UP * .21
            tube(p, "stalk", [c + UP * .03, bow, top + UP * .012, top], [.0030, .0028, .0026, .004], 3)
            drop(p, "strawberry", top, unit(-UP + o * rng.uniform(.05, .45)), L, L * .46, STRAW, 7)
            for q in range(5):                                # 초록 꼭지
                b = q * 1.257 + a; w = V(math.sin(b), -.28, math.cos(b)); s = V(w[2], 0, -w[0])
                g = [p.add(top + v, UP, uv("stalk", .5, .5)) for v in (s * .005, w * L * .5, -s * .005)]; p.tri(*g)
    return {"ripe": p}


# ── 고구마 ────────────────────────────────────────────────────────────────────
def sweetpotato(name, lod):
    """땅을 기는 줄기 일곱 가닥에 심장 모양 잎이 빽빽이 선다."""
    rng = random.Random("fruit_sweetpotato"); p = Part(); s = F.cell_uv("ginger", .5, .12)
    for i in range(7):
        a = i * 0.898 + rng.uniform(-.2, .2); r = 0.0; q = V(0, .03, 0); n = 9 if lod == 0 else 4; L = rng.uniform(.42, .58)
        for k in range(n):
            a += rng.uniform(-.30, .30); o = V(math.sin(a), 0, math.cos(a)); side = V(o[2], 0, -o[0]); e = q + o * L / n; e[1] = .03 + .02 * math.sin(k * 1.7 + i)
            if lod == 0:
                g = [p.add(w, UP, s) for w in (q - side * .005, q + side * .005, e + side * .004, e - side * .004)]; p.quad(*g)
            h = rng.uniform(.09, .19) * (1 - .35 * k / n); g = side if k % 2 else -side
            tip = e + g * rng.uniform(.02, .07) + UP * h
            if lod == 0:                                      # 잎자루
                g4 = [p.add(w, o, s) for w in (e - o * .003, e + o * .003, tip + o * .002, tip - o * .002)]; p.quad(*g4)
            leaflet(p, tip, unit(g * .7 + o * rng.uniform(-.4, .7) - UP * rng.uniform(.05, .35)), rng.uniform(.105, .140) * (1 if lod == 0 else 1.6), 10 if lod == 0 else 4)
            q = e
    return {"plant": p}


TUBER = [(0, .08), (.10, .45), (.30, .92), (.52, 1), (.76, .70), (.93, .28), (1, .04)]


def sweetpotato_ripe(lod):
    """흙 위로 드러난 자줏빛 덩이. 잎 밖으로 조금 나와 다 자란 것이 보인다."""
    rng = random.Random("sweetpotato_ripe"); p = Part()
    for i in range(6):
        a = i * 1.047 + rng.uniform(-.2, .2); o = V(math.sin(a), 0, math.cos(a)); b = a + rng.uniform(-.9, .9); d = V(math.sin(b), rng.uniform(-.30, -.10), math.cos(b))
        L = rng.uniform(.17, .23); drop(p, "tuber", o * rng.uniform(.30, .40) + UP * rng.uniform(.050, .070), unit(d), L, L * .23, TUBER, 9)
    return {"ripe": p}


# ── 산딸기, 블루베리 ──────────────────────────────────────────────────────────
def berry_ripe(kind, plant, clusters, each, size, profile):
    """덤불 잎 카드의 가운데(실제로 잎이 그려진 곳)를 바깥쪽부터 골라 그 앞에 열매 송이를 매단다."""
    rng = random.Random(kind); p = Part(); vs = np.array(plant["plant"].v).reshape(-1, 6, 3)[:, 2:4].mean(1); top = vs[:, 1].max()   # 카드 하나는 두 점씩 세 줄이다
    mid = np.array([0, top * .30, 0]); far = np.linalg.norm((vs - mid) / np.array([1, .8, 1]), axis=1)
    order = [i for i in np.argsort(-far) if vs[i][1] > .18 * top]; spots = []
    for i in order:
        if all(np.linalg.norm(vs[i] - s) > .15 for s in spots):
            spots.append(vs[i] + unit(vs[i] - mid) * .11)
        if len(spots) == clusters:
            break
    for s in spots:
        o = unit((s - mid) * V(1, .4, 1)); root = s - o * .16
        for k in range(each):
            a = k * 2.4 + rng.uniform(-.4, .4); q = V(math.sin(a), 0, math.cos(a)) * size * (.75 if k else .1) * math.sqrt(k + .4)
            t = s + o * .012 + q - UP * (rng.uniform(.015, .055) + .012 * k); r = size * rng.uniform(.85, 1.12)
            tube(p, "stalk", [root, t + UP * .02, t], [.0028, .0024, .0030], 3)
            drop(p, kind, t, unit(-UP + o * .25 + q * 4), r * 2.0, r, profile, 5)
    return {"ripe": p}


def build():
    """이름 -> 부품. 산딸기와 블루베리의 잎은 flora.py의 덤불 식을 씨앗과 크기만 바꿔 쓴다."""
    def tall(name, lod):                                       # 관 여섯(네) 면짜리 줄기는 빼고 잎만 남긴다
        parts = F.banana(8, 2.0, STEM)(name, lod); p = next(iter(parts.values())); cut = 3 * ((6 if lod == 0 else 4) + 1)
        p.v, p.n, p.t = p.v[cut:], p.n[cut:], p.t[cut:]; p.f = [tuple(i - cut for i in f) for f in p.f if min(f) >= cut]
        return parts
    rasp = F.bush("broad", 1.45, 1.10, 54); blue = F.bush("almond", 1.15, .80, 58)
    j = {}
    for n, f in (("fruit_banana", tall), ("fruit_raspberry", rasp), ("fruit_blueberry", blue), ("fruit_strawberry", strawberry), ("fruit_sweetpotato", sweetpotato)):
        j[n] = f(n, 0); j[n + "_lod1"] = F.match(f(n, 1), j[n])
    j["fruit_banana_stem"] = banana_stem(0); j["fruit_banana_stem_lod1"] = banana_stem(1)
    j["fruit_banana_ripe"] = banana_ripe(0); j["fruit_banana_ripe_lod1"] = banana_ripe(1)
    j["fruit_strawberry_ripe"] = strawberry_ripe(0)
    j["fruit_sweetpotato_ripe"] = sweetpotato_ripe(0)
    j["fruit_raspberry_ripe"] = berry_ripe("raspberry", j["fruit_raspberry"], 28, 4, .0205, ROUND)
    j["fruit_blueberry_ripe"] = berry_ripe("blueberry", j["fruit_blueberry"], 28, 5, .0170, ROUND)
    return j


def preview(out, only=()):
    import flora_preview as P
    s = P.scene(); s.cycles.samples = 12; ripe = P.material("ripe", "fruits.png")
    from mathutils import Vector
    x = 0
    for n, w, z in (("banana", 2.6, 1), ("raspberry", 1.9, 1), ("blueberry", 1.7, 1), ("strawberry", 1.5, 1)):
        P.put(P.load("fruit_" + n), x, 0); fr = P.load("fruit_%s_ripe" % n)
        for me, _ in fr:
            me.materials.clear(); me.materials.append(ripe)
        P.put(fr, x, 0)
        if n == "banana":
            stem = P.load("fruit_banana_stem"); bark = P.material("stem", "banana_bark.png", tile=(1, 1))
            for me, _ in stem:
                me.materials.clear(); me.materials.append(bark)
            P.put(stem, x, 0)
        x += w
    if not only: P.shoot(s, out, (3.0, -6.2, 1.7), (2.9, 0, 1.15), 62, (1400, 800))
    for n, eye, at in (("banana", (.9, -2.3, 1.75), (0, -.35, 1.65)), ("raspberry", (2.9, -1.6, 1.2), (2.6, 0, .55)), ("blueberry", (4.7, -1.4, 1.0), (4.5, 0, .4)), ("strawberry", (6.4, -1.1, .8), (6.2, 0, .1))):
        if not only or n in only: P.shoot(s, out[:-4] + "_" + n + ".png", eye, at, 50, (700, 560))


if __name__ == "__main__":
    if sys.argv[1:2] == ["--preview"]:
        preview(sys.argv[2], sys.argv[3:])
    else:
        for name, parts in build().items():
            if not sys.argv[1:] or any(w in name for w in sys.argv[1:]):
                F.write(name, parts)
