#!/usr/bin/env python3
"""큰 잎 식물의 그림(bigleaf_atlas.png / _n.png)을 그린다. 외부 그림을 쓰지 않는다.

실행: python3 Tools/textures/bigleaf_atlas.py   (필요: numpy, pillow)
가까이서 화면을 크게 차지하는 잎이라 foliage_atlas보다 두 배 촘촘하다. 칸 배치는 CELLS가 정하고
Tools/blender/units/flora.py가 같은 표를 읽는다. 잎마다 밑동이 칸 아래쪽, 끝이 위쪽이다.
잎맥은 색으로 긋지 않고 거의 요철로만 낸다. 밝은 줄이 도드라지면 멀리서 줄무늬 장난감처럼 보인다.
"""
import math, os, re, hashlib
import numpy as np
from PIL import Image, ImageDraw
from foliage_atlas import blur

SIZE = 2048
CELLS = {
    "taro":     (0, 0, 1024, 1024),
    "monstera": (0, 1024, 1024, 2048),
    "paddle":   (1024, 0, 1536, 1536),
    "marble":   (1536, 0, 2048, 1024),
    "old":      (1536, 1024, 2048, 1536),
    "stalk":    (1024, 1536, 2048, 2048),   # 잎자루 다섯 가지가 가로로 나란하다(토란, 몬스테라, 극락조, 무늬잎, 바나나 헛줄기)
}
SS = 2
STALKS = ((96, 118, 62), (70, 104, 48), (112, 136, 76), (112, 72, 66), (98, 108, 60))


def spline(points, steps=14):
    """점들을 지나는 매끈한 곡선."""
    p = [np.array(q, float) for q in points]; p = [2 * p[0] - p[1]] + p + [2 * p[-1] - p[-2]]; out = []
    for i in range(1, len(p) - 2):
        for t in np.linspace(0, 1, steps, endpoint=False):
            a, b, c, d = p[i - 1:i + 3]
            out.append(.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t ** 3))
    return out + [p[-2]]


def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t)


def value_noise(rng, h, w, cells):
    """칸 폭 하나에 cells개인 부드러운 얼룩, 0~1."""
    g = rng.random((int(cells * h / w) + 3, cells + 3)); y, x = np.mgrid[0:h, 0:w] / w * cells
    i, j = y.astype(int), x.astype(int); u, v = y - i, x - j; u, v = u * u * (3 - 2 * u), v * v * (3 - 2 * v)
    return (g[i, j] * (1 - v) + g[i, j + 1] * v) * (1 - u) + (g[i + 1, j] * (1 - v) + g[i + 1, j + 1] * v) * u


def net(rng, h, w, cells):
    """잔잎맥의 그물. 칸의 경계에서 1."""
    n, m = int(cells * h / w) + 3, cells + 3; s = rng.random((n, m, 2)); y, x = np.mgrid[0:h, 0:w] / w * cells + 1
    i, j = y.astype(int), x.astype(int); f1, f2 = np.full((h, w), 9.), np.full((h, w), 9.)
    for a in (-1, 0, 1):
        for b in (-1, 0, 1):
            q = s[np.clip(i + a, 0, n - 1), np.clip(j + b, 0, m - 1)]; d = np.hypot(i + a + q[..., 0] - y, j + b + q[..., 1] - x)
            f2 = np.where(d < f1, f1, np.minimum(f2, d)); f1 = np.minimum(f1, d)
    return np.exp(-(f2 - f1) * 9)


# 윤곽의 오른쪽 절반(끝에서 밑동으로). x 0~1, y 0~1
HEART = [(0, .995), (.10, .91), (.36, .77), (.66, .60), (.86, .40), (.84, .20), (.64, .05), (.40, .015), (.20, .10), (.07, .26), (0, .34)]
BROAD = [(0, .99), (.16, .93), (.50, .82), (.80, .62), (.93, .38), (.84, .16), (.58, .03), (.34, .02), (.16, .10), (.05, .22), (0, .28)]
OAR = [(0, .995), (.20, .955), (.56, .82), (.82, .60), (.86, .38), (.68, .17), (.34, .045), (.07, .006), (0, 0)]
EGG = [(0, .99), (.22, .92), (.66, .72), (.88, .47), (.76, .22), (.36, .055), (.06, .01), (0, 0)]


def half_width(outline, y):
    """높이 y에서 반폭(가장 바깥)."""
    ys = [(a, b) for a, b in zip(outline, outline[1:]) if min(a[1], b[1]) <= y <= max(a[1], b[1])]
    return max([a[0] + (b[0] - a[0]) * (y - a[1]) / (b[1] - a[1] + 1e-9) for a, b in ys] or [0])


def paint(name, seed):
    x0, y0, x1, y1 = CELLS[name]; w, h = (x1 - x0) * SS, (y1 - y0) * SS; rng = np.random.default_rng(seed)
    px = lambda p: ((p[0] * .485 + .5) * w, (1 - p[1] * .985 - .006) * h)
    fine = value_noise(rng, h, w, 9) * .6 + value_noise(rng, h, w, 31) * .4
    if name == "stalk":
        x = np.arange(w) / w * 5; band = np.minimum(x.astype(int), 4); u = x - band
        c = np.array(STALKS, float)[band][None] * (.80 + .30 * np.sin(np.pi * u))[None, :, None] * (.86 + .28 * (value_noise(rng, h, w, 40) * .5 + value_noise(rng, h, w, 110) * .5)[..., None])
        fibre = np.repeat(value_noise(rng, 8, w, 260)[:1], h, 0) * .6 + value_noise(rng, h, w, 70) * .4; k = band == 4     # 헛줄기: 세로 결과 마른 겉껍질
        husk = .8 * smooth(.50, .72, value_noise(rng, h // 5 + 1, w, 34).repeat(5, 0)[:h] * .6 + value_noise(rng, h, w, 8) * .4)[..., None]
        c[:, k] = ((c * (1 - husk) + np.array((112, 92, 60)) * husk) * (.42 + 1.1 * fibre)[..., None])[:, k]
        return c, np.ones((h, w)), .5 + np.where(k, .5, 0) * fibre + .3 * np.abs(np.sin(u * 40))[None] * np.ones((h, 1))
    outline, stem, ribs, reach, rise = {
        "taro": (HEART, .34, 6, .93, .15), "monstera": (BROAD, .28, 6, .97, .12), "paddle": (OAR, 0, 30, 1.0, .030),
        "marble": (EGG, 0, 9, .96, .10), "old": (HEART, .34, 6, .93, .15)}[name]
    right = spline(outline); mask = Image.new("L", (w, h), 0); dm = ImageDraw.Draw(mask)
    wob = lambda q, k: (q[0] * (1 + .012 * math.sin(q[1] * 31 + k) + .008 * math.sin(q[1] * 67 + k)), q[1])
    dm.polygon([px(wob(q, 0)) for q in right] + [px((-wob(q, 2)[0], q[1])) for q in right[::-1]], fill=255)
    big = Image.new("L", (w, h), 0); db = ImageDraw.Draw(big); small = Image.new("L", (w, h), 0); ds = ImageDraw.Draw(small)
    feather = Image.new("L", (w, h), 0); df = ImageDraw.Draw(feather)

    def vein(d, pts, a, b):
        n = len(pts) - 1
        for i in range(n):
            k = max(1, int(round((a + (b - a) * i / n) * w)))
            d.line([px(pts[i]), px(pts[i + 1])], fill=255, width=k)

    vein(db, [(0, 0 if stem == 0 else stem * .98), (0, .98)], .013 if name != "paddle" else .030, .003)
    tears = []
    for side in (-1, 1):
        roots = []
        for i in range(ribs):
            t = (i + .35 + rng.uniform(-.12, .12) * (ribs < 12)) / ribs; y = stem + (.95 - stem) * t ** (1.12 if ribs < 12 else 1)
            top = min(.985, y + rise * (1.3 - .7 * t)); reachx = half_width(right, top) * reach
            roots.append((y, reachx, top)); pts = [(side * reachx * q, y + (top - y) * q ** 1.55) for q in np.linspace(0, 1, 13)]
            vein(db if ribs < 12 else ds, pts, .0062 if ribs < 12 else .0035, .0016)
            if ribs < 12:
                for j in range(1, 8):        # 큰 잎맥에서 갈라지는 가는 잎맥
                    b = pts[j + 2]; vein(ds, [b, (b[0] + side * .07, b[1] + .055 / (h / w)), (b[0] + side * .15, b[1] + .10 / (h / w))], .0022, .001)
            if name == "marble":             # 짙은 깃 무늬
                e = .55 + .3 * (i % 2); m = [(p[0] * e, y + (p[1] - y) * e) for p in pts]; fat = .042 + .012 * (i % 2)
                df.polygon([px((p[0], p[1] + fat * math.sin(math.pi * min(1, k / 12 + .08)) * (h / w) ** -1 * 1.6)) for k, p in enumerate(m)]
                           + [px((p[0], p[1] - fat * math.sin(math.pi * min(1, k / 12 + .08)) * (h / w) ** -1 * 1.6)) for k, p in list(enumerate(m))[::-1]], fill=255)
        if stem and name != "monstera" or name == "monstera":  # 뒤쪽 귀로 뻗는 잎맥
            for ex, ey in (((.72, .30), (.62, .12), (.40, .06)) if stem else ()):
                vein(db, spline([(0, stem), (side * ex * .45, stem + (ey - stem) * .35), (side * ex, ey)], 8), .0062, .0018)
        if name == "monstera":
            q = [(stem * .55, .80, .17)] + roots
            for a, b in zip(q, q[1:]):       # 잎맥 사이를 가장자리에서 안으로 가른다
                mid = [((a[1] + b[1]) * .5 * 1.12 * k, (a[0] + b[0]) * .5 + ((a[2] + b[2]) * .5 - (a[0] + b[0]) * .5) * k ** 1.55) for k in np.linspace(rng.uniform(.36, .56), 1.05, 9)]
                lo, hi = [], []
                for k, p in enumerate(mid):
                    f = (.003, .017, .025)[k] if k < 3 else .029 + .012 * k / 8; lo.append((side * p[0], p[1] - f * .8)); hi.append((side * p[0], p[1] + f * .8))
                tears.append(lo + hi[::-1])
                if rng.random() < .8:        # 가운데 잎맥 옆의 작은 구멍
                    cx, cy = side * rng.uniform(.13, .19), (a[0] + b[0]) * .5 + .012; tears.append([(cx + .045 * math.cos(k), cy + .016 * math.sin(k) + .012 * math.cos(k)) for k in np.linspace(0, 6.28, 16)])
        if name == "paddle":
            for y in rng.uniform(.12, .9, 5):
                e = half_width(right, y + .03); q = rng.uniform(.35, .7); tears.append([(side * e * q, y + .03 * q), (side * 1.1, y + .028), (side * 1.1, y + .028 + rng.uniform(.004, .010))])
        if name in ("taro", "old"):          # 벌레 먹은 자리
            for _ in range(3 if name == "taro" else 5):
                cy = rng.uniform(.15, .8); cx = side * half_width(right, cy) * rng.uniform(.45, .98); s = rng.uniform(.010, .028)
                tears.append([(cx + s * (1 + .4 * math.sin(3 * k)) * math.cos(k), cy + s * .5 * (1 + .3 * math.sin(2 * k)) * math.sin(k)) for k in np.linspace(0, 6.28, 14)])
    for t in tears:
        dm.polygon([px(p) for p in t], fill=0)
    f = lambda im: np.asarray(im, np.float32) / 255
    a = f(mask); V = blur(f(big), 2); S = blur(f(small), 1); cells = net(rng, h, w, 34 if name != "paddle" else 26)
    puff = 1 - np.clip(blur(blur(f(big) * 6, w // 60), w // 60) + .35 * blur(blur(f(small) * 3, w // 170), w // 170), 0, 1)   # 잎맥 사이가 부푼다
    hgt = .42 * puff + .30 * V + .05 * S - .040 * cells * (1 - V)
    base = np.array({"taro": (72, 116, 53), "monstera": (56, 98, 45), "paddle": (86, 124, 58), "marble": (112, 146, 82), "old": (150, 148, 62)}[name], float)
    c = base * (.84 + .30 * fine)[..., None]
    c *= (1 - .10 * puff + .05)[..., None]
    edge = 1 - blur(blur(a, w // 90), w // 90)
    c = c * (1 - .16 * S[..., None] * .6) + np.array((26, 30, 10)) * (V * .75 + S * .16)[..., None]   # 잎맥은 아주 조금만 밝다
    c *= (1 - .07 * cells)[..., None]
    if name == "marble":
        d = (blur(blur(f(feather), 4), 4) * (.8 + .3 * fine))[..., None]; c = c * (1 - d) + np.array((46, 84, 47)) * (.85 + .3 * fine)[..., None] * d
    if name == "old":
        brown = smooth(.10, .5, edge + .55 * (value_noise(rng, h, w, 7) - .45))[..., None]; c = c * (1 - brown) + np.array((126, 88, 46)) * (.8 + .4 * fine)[..., None] * brown
        c = c * (1 - .5 * V[..., None]) + np.array((112, 132, 62)) * .5 * V[..., None]
    else:
        spot = value_noise(rng, h, w, 17) * .5 + value_noise(rng, h, w, 41) * .3 + value_noise(rng, h, w, 83) * .2
        spot = blur((smooth(.70, .80, spot) * smooth(.45, .8, value_noise(rng, h, w, 4))).astype(np.float32), 4)[..., None]; c = c * (1 - .28 * spot) + np.array((128, 122, 60)) * .28 * spot
        c = c * (1 - .35 * smooth(.25, .6, edge)[..., None]) + np.array((118, 128, 62)) * .35 * smooth(.25, .6, edge)[..., None]
    if stem == 0:                            # 밑동의 두꺼운 가운데 잎맥은 잎자루 색으로 이어진다
        m = V[..., None] * .5; c = c * (1 - m) + np.array(STALKS[2 if name == "paddle" else 3]) * m
    return c, a, hgt


def down(a):
    h, w = a.shape[:2]; return a.reshape(h // SS, SS, w // SS, SS, *a.shape[2:]).mean((1, 3))


def main():
    out = os.path.join(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))), "Assets/_Project/Resources/Textures")
    rgb = np.zeros((SIZE, SIZE, 3), np.float32); al = np.zeros((SIZE, SIZE), np.float32); nm = np.zeros((SIZE, SIZE, 3), np.float32)
    for k, (name, (x0, y0, x1, y1)) in enumerate(CELLS.items()):
        c, a, h = paint(name, 410 + k); aw = down(a); cw = down(c * a[..., None]) / np.maximum(aw, 1e-4)[..., None]
        # 투명한 자리를 이웃 잎 색으로 채워 밉에서 검은 테두리가 생기지 않게 한다
        acc = cw * (aw[..., None] > .5); done = aw > .5
        for rad in (3, 12, 60):
            ww = blur(aw.astype(np.float32), rad); cc = np.stack([blur((cw[..., i] * aw).astype(np.float32), rad) for i in range(3)], -1)
            m = (~done) & (ww > .02); acc[m] = (cc / np.maximum(ww, 1e-4)[..., None])[m]; done |= m
        acc[~done] = (cw * aw[..., None]).sum((0, 1)) / aw.sum()
        hh = blur(down(h).astype(np.float32), 1); g = 7.0
        gx, gy = np.gradient(hh, axis=1) * g, np.gradient(hh, axis=0) * g
        n = np.stack([-gx, gy, np.ones_like(gx)], -1); n /= np.linalg.norm(n, axis=-1, keepdims=True); n[aw < .3] = (0, 0, 1)
        rgb[y0:y1, x0:x1] = acc; al[y0:y1, x0:x1] = aw; nm[y0:y1, x0:x1] = n * .5 + .5
    Image.fromarray(np.dstack([np.clip(rgb, 0, 255), al * 255]).astype(np.uint8), "RGBA").save(os.path.join(out, "bigleaf_atlas.png"), optimize=True)
    Image.fromarray((nm * 255).round().astype(np.uint8)).save(os.path.join(out, "bigleaf_atlas_n.png"), optimize=True)
    for s in ("", "_n"):
        dst = os.path.join(out, "bigleaf_atlas%s.png.meta" % s)
        if not os.path.exists(dst):
            t = open(os.path.join(out, "foliage_atlas%s.png.meta" % s), encoding="utf-8").read(); g = hashlib.md5(("lostsurvivor-bigleaf" + s).encode()).hexdigest()
            open(dst, "w", encoding="utf-8", newline="\n").write(re.sub(r"guid: \w+", "guid: " + g, t, count=1))


if __name__ == "__main__":
    main()
