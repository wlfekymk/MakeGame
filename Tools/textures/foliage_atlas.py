#!/usr/bin/env python3
"""식생 아틀라스(foliage_atlas.png / foliage_atlas_n.png)를 그린다. 외부 그림을 쓰지 않는다.

실행: python3 Tools/textures/foliage_atlas.py   (필요: numpy, pillow)
칸 배치는 CELLS 하나가 정한다. Tools/blender/units/flora.py가 같은 표를 읽어 UV를 만든다.
잎마다 밑동이 칸 아래쪽, 끝이 칸 위쪽이다. 시드가 고정이라 다시 돌리면 같은 그림이 나온다.
"""
import math, os, random
import numpy as np
from PIL import Image, ImageDraw

SIZE = 2048
SS = 2  # 안티에일리어싱용 확대 배율
# 이름: (x0, y0, x1, y1) 픽셀, 왼쪽 위 원점
CELLS = {
    "palm":     (0, 0, 512, 2048),
    "dead":     (512, 0, 1024, 1024),
    "fern":     (512, 1024, 1024, 2048),
    "banana":   (1024, 0, 1536, 1024),
    "taro":     (1024, 1024, 1536, 1536),
    "bamboo":   (1024, 1536, 1536, 2048),
    "broad":    (1536, 0, 2048, 512),
    "almond":   (1536, 512, 2048, 1024),
    "vine":     (1536, 1024, 1792, 2048),
    "hibiscus": (1792, 1024, 2048, 1280),
    "ground":   (1792, 1280, 2048, 1536),
    "ginger":   (1792, 1536, 2048, 2048),
}


class Cell:
    """칸 하나를 그리는 화판. 좌표는 x -1~1(가운데 0), y 0(밑동)~1(끝)."""

    def __init__(self, name, seed):
        x0, y0, x1, y1 = CELLS[name]
        self.w, self.h = (x1 - x0) * SS, (y1 - y0) * SS
        self.col = Image.new("RGB", (self.w, self.h), (0, 0, 0))
        self.alpha = Image.new("L", (self.w, self.h), 0)
        self.hgt = Image.new("L", (self.w, self.h), 0)
        self.dc, self.da, self.dh = (ImageDraw.Draw(i) for i in (self.col, self.alpha, self.hgt))
        self.rng = random.Random(seed)
        self.asp = self.h / (self.w * 0.5)  # y 1칸이 x 몇 칸인가

    def px(self, p):
        return ((p[0] * 0.485 + 0.5) * self.w, (1 - p[1] * 0.985 - 0.006) * self.h)

    def poly(self, pts, c, h=None):
        q = [self.px(p) for p in pts]
        self.dc.polygon(q, fill=tuple(int(max(0, min(255, v))) for v in c))
        self.da.polygon(q, fill=255)
        if h is not None:
            self.dh.polygon(q, fill=int(max(0, min(255, h))))

    def line(self, pts, width, c, h=200, mark=True):
        """pts를 잇는 끝이 가는 선(칸 폭 기준 굵기). width는 숫자 또는 (시작, 끝)."""
        w0, w1 = width if isinstance(width, tuple) else (width, width)
        n = len(pts) - 1
        for i in range(n):
            w = (w0 + (w1 - w0) * i / n) * self.w
            a, b = self.px(pts[i]), self.px(pts[i + 1])
            k = max(1, int(round(w)))
            self.dc.line([a, b], fill=tuple(int(max(0, min(255, v))) for v in c), width=k)
            if mark:
                self.da.line([a, b], fill=255, width=k)
            self.dh.line([a, b], fill=int(h), width=k)

    def leaf(self, base, ang, length, width, c, bend=0.0, shape=(0.45, 1.0), veins=0, rib=None, notch=0.0, n=14):
        """잎 한 장. base에서 ang(라디안, 0=위, +=오른쪽)으로 뻗고 bend만큼 휜다. 좌우 반쪽의 밝기를 달리해
        가운데가 접힌 잎으로 보이게 한다. shape = (가장 넓은 자리, 끝의 뾰족함)."""
        r = self.rng
        mid, nor = [], []
        x, y = base
        for i in range(n + 1):
            t = i / n
            a = ang + bend * t
            mid.append((x, y)); nor.append((math.cos(a), -math.sin(a) / self.asp))
            x += math.sin(a) * length / n
            y += math.cos(a) * length / n / self.asp
        peak, sharp = shape

        def half(t):
            if t < peak:
                v = math.sin(t / peak * math.pi / 2) ** 0.7
            else:
                v = math.cos((t - peak) / (1 - peak) * math.pi / 2) ** sharp
            return max(0.0, v) * width * 0.5

        L, R = [], []
        for i in range(n + 1):
            t = i / n
            w = half(t)
            jl = 1 - (notch * r.random() if notch and 0 < i < n else 0)
            jr = 1 - (notch * r.random() if notch and 0 < i < n else 0)
            L.append((mid[i][0] - nor[i][0] * w * jl, mid[i][1] - nor[i][1] * w * jl))
            R.append((mid[i][0] + nor[i][0] * w * jr, mid[i][1] + nor[i][1] * w * jr))
        light = [v * 1.10 for v in c]
        dark = [v * 0.86 for v in c]
        # 반쪽을 안팎 두 겹으로 칠해 높이가 가운데로 솟게 한다
        for side, col in ((L, light), (R, dark)):
            self.poly(mid + side[::-1], col, 90)
            inner = [((m[0] + s[0]) / 2, (m[1] + s[1]) / 2) for m, s in zip(mid, side)]
            self.poly(mid + inner[::-1], [v * 1.04 for v in col], 150)
        for k in range(veins):
            t = 0.08 + 0.84 * k / max(1, veins)
            i = int(t * n); j = min(n, i + max(1, n // 8))
            for side, col in ((L, dark), (R, light)):
                self.line([mid[i], ((side[j][0] * 0.94 + mid[j][0] * 0.06), (side[j][1] * 0.94 + mid[j][1] * 0.06))],
                          0.0035, col, 70, mark=False)
        if rib:
            self.line(mid[:-1], (rib, rib * 0.35), [v * 1.28 + 12 for v in c], 235)
        return mid, L, R


def tint(rng, c, v=0.10, h=0.06):
    k = 1 + rng.uniform(-v, v); a = rng.uniform(-h, h)
    return [c[0] * k * (1 + a), c[1] * k, c[2] * k * (1 - a)]


GREEN = (92, 128, 58)
DEEP = (58, 98, 52)
LIME = (134, 158, 66)
STRAW = (158, 128, 78)


def frond(cell, green, pairs, leaflet, wid, dead=False):
    """깃꼴 잎(야자). 좁은 작은잎이 잎줄기에서 비스듬히 뻗는다. 끝으로 갈수록 짧고 앞을 향한다."""
    r = cell.rng
    order = list(range(pairs))
    for k in order:
        t = 0.045 + 0.885 * k / pairs
        env = min(1.0, 0.35 + t * 3.2) * (1 - 0.66 * max(0, (t - 0.40) / 0.55) ** 1.6)
        for s in (-1, 1):
            if dead and r.random() < 0.28:
                continue
            ang = s * (1.30 - 0.80 * t + r.uniform(-0.07, 0.07)) * (0.72 if dead else 1)
            ln = leaflet * env * r.uniform(0.88, 1.05) * (r.uniform(0.6, 1) if dead else 1)
            c = tint(r, green)
            if not dead and r.random() < 0.06:
                c = tint(r, LIME)
            cell.leaf((0, t), ang, ln, wid * (0.75 + 0.4 * env), c, bend=-s * r.uniform(0.0, 0.30), shape=(0.25, 0.75), n=8)
    cell.line([(0, i / 20) for i in range(21)], (0.030, 0.006), [v * 1.25 + 14 for v in green], 240)


def paint(name):
    seed = sum(ord(ch) * (i + 7) for i, ch in enumerate(name))
    c = Cell(name, seed); r = c.rng
    if name == "palm":
        frond(c, GREEN, 66, 1.16, 0.088)
    elif name == "dead":
        frond(c, STRAW, 44, 0.80, 0.075, dead=True)
    elif name == "fern":
        for k in range(30):
            t = 0.05 + 0.94 * k / 30
            env = min(1, 0.45 + t * 2.6) * (1 - max(0, (t - 0.30) / 0.72) ** 1.25)
            for s in (-1, 1):
                ang = s * (1.32 - 0.35 * t); ln = 0.94 * env
                n = max(4, int(15 * env)); g = tint(r, (98, 142, 58), 0.08)
                bx, by = 0.0, t
                pts = []
                for j in range(n + 1):
                    q = j / n; a = ang - s * 0.30 * q
                    pts.append((bx, by))
                    if j < n:
                        for s2 in (-1, 1):
                            c.leaf((bx, by), a + s2 * 1.05, 0.170 * env * (1 - q * 0.72) + 0.016, 0.085 * (1 - q * 0.5), tint(r, g, 0.05), shape=(0.4, 0.7), n=5)
                    bx += math.sin(a) * ln / n; by += math.cos(a) * ln / n / c.asp
                c.line(pts, (0.007, 0.003), [v * 0.8 for v in g], 200)
        c.line([(0, i / 20) for i in range(21)], (0.018, 0.004), (96, 92, 46), 235)
    elif name == "banana":
        g = (104, 146, 62)
        mid, L, R = c.leaf((0, 0.10), 0, 1.78 * c.asp / 2, 1.78, g, shape=(0.42, 0.55), n=60, notch=0.03)
        # 잎맥과 바람에 찢긴 자국. 찢긴 자리는 가장자리에서 안쪽으로 뾰족하게 파낸다
        n = len(mid) - 1
        for i in range(2, n - 1):
            for side, sg in ((L, -1), (R, 1)):
                j = min(n, i + 5)
                k = r.uniform(0.86, 1.14)
                c.line([mid[i], side[j]], 0.006, [v * k for v in g], 120 + r.randint(-40, 40), mark=False)
        for side in (L, R):
            for i in sorted(r.sample(range(8, n - 8), 6)):
                q = r.uniform(0.25, 0.75); w = r.uniform(0.003, 0.010)
                e = side[min(n, i + 5)]; m = mid[i]
                tip = (e[0] + (m[0] - e[0]) * q, e[1] + (m[1] - e[1]) * q)
                o = (e[0] * 1.12, e[1])
                c.da.polygon([c.px(tip), c.px((o[0], o[1] - w)), c.px((o[0], o[1] + w))], fill=0)
        c.line([(0, 0)] + mid[:-1], (0.040, 0.006), (168, 182, 104), 245)
    elif name == "taro":
        # 심장 모양 큰 잎(토란). 밑의 두 귀와 방사형 잎맥
        g = (70, 116, 58)
        out = []
        for i in range(81):
            a = -math.pi + 2 * math.pi * i / 80
            rad = 0.80 * (1 - 0.50 * abs(a / math.pi) ** 9) * (1 + 0.20 * math.cos(a) ** 5 if abs(a) < 1.57 else 1)
            wob = 1 + 0.018 * math.sin(a * 9)
            out.append((math.sin(a) * rad * wob * 0.98, 0.42 + math.cos(a) * rad * wob * 0.60 / 1.0))
        o = (0, 0.40)
        for i in range(80):
            k = 1.0 + 0.12 * math.sin(i * 0.55) + (0.06 if i < 40 else -0.05)
            c.poly([o, out[i], out[i + 1]], [v * k for v in g], 110 + 60 * math.sin(i * 0.8))
        for a in (0, .42, -.42, .86, -.86, 1.35, -1.35, 1.9, -1.9, 2.5, -2.5):
            i = int((a + math.pi) / (2 * math.pi) * 80)
            c.line([o, (out[i][0] * .95, o[1] + (out[i][1] - o[1]) * .95)], (0.013, 0.003), (142, 168, 104), 235, mark=False)
        c.line([(0, 0.0), o], 0.016, (120, 140, 80), 230)
    elif name == "bamboo":
        c.line([(-.05, 0), (0.02, .35), (-0.03, .7), (0.02, .92)], (0.014, 0.004), (120, 132, 66), 220)
        for k in range(26):
            t = 0.10 + 0.72 * k / 26; s = 1 if k % 2 else -1
            a = s * r.uniform(0.55, 1.75) * (1 - 0.45 * t)
            c.leaf((r.uniform(-.03, .03), t), a, r.uniform(.55, .86) * (1.08 - 0.35 * t), r.uniform(.10, .145), tint(r, (116, 146, 64), .14),
                   bend=s * r.uniform(0.1, 0.55), shape=(0.22, 0.8), rib=0.003, n=9)
    elif name in ("broad", "almond"):
        big = name == "almond"
        g = (74, 112, 52) if big else (84, 118, 54)
        twigs = [(0, 0, 0, .95), (0, .16, -.85, .62), (0, .22, .80, .66), (0, .45, -.65, .5), (0, .50, .62, .5)]
        if not big:
            twigs += [(-.25, .30, -1.25, .55), (.25, .36, 1.25, .55), (0, .08, 1.3, .5), (0, .06, -1.3, .5)]
        for (x, y, a, ln) in twigs:
            pts = [(x, y)]
            for i in range(6):
                pts.append((pts[-1][0] + math.sin(a) * ln / 3.6, pts[-1][1] + math.cos(a) * ln / 7.4)); a *= .93
            pts = [(max(-.8, min(.8, px)), min(.70 if big else .80, py)) for px, py in pts]
            c.line(pts, (0.014, 0.005), (104, 84, 56), 200)
            for i, p in enumerate(pts[1:]):
                for s in (-1, 1):
                    for _ in range(1 if big else 2):
                        cc = tint(r, g, .16, .08)
                        if r.random() < .10: cc = tint(r, LIME, .1)
                        if big and r.random() < .04: cc = tint(r, (150, 134, 56), .1)
                        rr = r.uniform(.40, .56) if big else r.uniform(.17, .28)
                        rr = min(rr, 1.0 - min(abs(p[0]), .72))
                        c.leaf(p, a + s * r.uniform(.4, 1.5), rr, rr * (.50 if big else .42), cc, bend=s * r.uniform(-.2, .4),
                               shape=((.62, .55) if big else (.42, .9)), veins=6, rib=.0045, n=12)
    elif name == "vine":
        pts = [(0.10 * math.sin(i * .9), i / 30) for i in range(31)]
        for w, off in ((0.030, 0), (0.018, .10)):
            c.line([(x + off * math.sin(i * .5), y) for i, (x, y) in enumerate(pts)], w, (92, 78, 50), 210)
        for i, p in enumerate(pts[:-1]):
            for s in (-1, 1):
                if r.random() < .88:
                    ln = r.uniform(.42, .74)
                    c.leaf(p, s * r.uniform(1.2, 2.3), ln, ln * .70, tint(r, (82, 124, 54), .16), bend=s * .5, shape=(.34, .9), veins=5, rib=.008, n=10)
    elif name == "hibiscus":
        o = (0, .5)
        for k in range(5):
            a = k * 2 * math.pi / 5
            c.leaf(o, a, .84, .80, tint(r, (186, 58, 62), .08, .02), bend=.25, shape=(.66, .32), veins=5, n=14)
        for k in range(5):
            a = k * 2 * math.pi / 5
            c.leaf(o, a, .30, .20, (108, 26, 38), shape=(.4, 1), n=8)
        c.line([o, (.10, .62), (.24, .74)], .030, (244, 206, 110), 250)
    elif name == "ground":
        for k in range(20):
            a = k * 2.4; ln = r.uniform(.45, .86) * (0.55 + .45 * (k < 12))
            c.leaf((0, .5), a, ln, ln * .52, tint(r, (102, 136, 58), .14), bend=r.uniform(-.3, .3), shape=(.60, .6), veins=5, rib=.012, n=10)
        for k in range(4):
            x, y = r.uniform(-.55, .55), r.uniform(.25, .75)
            for j in range(5):
                c.leaf((x, y), j * 1.257, .13, .11, (214, 164, 206), shape=(.6, .5), n=6)
    elif name == "ginger":
        c.line([(0, 0), (.02, .5), (0, .95)], (.05, .03), (108, 138, 66), 210)
        for k in range(5):
            s = 1 if k % 2 else -1
            c.leaf((0, .05 + k * .08), s * r.uniform(.6, .95), .95, .26, tint(r, (86, 130, 58)), bend=s * .5, shape=(.4, .8), veins=6, rib=.01, n=12)
        for k in range(26):
            t = .52 + .44 * k / 26; s = 1 if k % 2 else -1
            c.leaf((0, t), s * (1.15 - t * .9), .46 * (1.35 - t), .20, tint(r, (182, 64, 74), .12, .03), bend=-s * .5, shape=(.5, .8), n=8)
    # 텍스처 결: 가늘고 약한 얼룩
    rs = np.random.RandomState(seed)
    noise = Image.fromarray((rs.rand(c.h // 8, c.w // 8) * 255).astype(np.uint8)).resize((c.w, c.h), Image.BICUBIC)
    a = np.asarray(c.col).astype(np.float32) * (0.91 + 0.18 * np.asarray(noise)[..., None] / 255.0)
    return a, np.asarray(c.alpha).astype(np.float32) / 255, np.asarray(c.hgt).astype(np.float32) / 255


def down(a):
    h, w = a.shape[:2]
    return a.reshape(h // SS, SS, w // SS, SS, *a.shape[2:]).mean((1, 3))


def blur(z, r):
    """네모 흐리기(누적합). PIL은 실수 그림을 흐리지 못한다."""
    for ax in (0, 1):
        p = np.pad(z, [(r + 1, r) if i == ax else (0, 0) for i in (0, 1)], mode="edge").astype(np.float64)
        c = np.cumsum(p, axis=ax); n = c.shape[ax]
        z = (np.take(c, range(2 * r + 1, n), ax) - np.take(c, range(0, n - 2 * r - 1), ax)) / (2 * r + 1)
    return z.astype(np.float32)


def main():
    root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    out = os.path.join(root, "Assets/_Project/Resources/Textures")
    rgb = np.zeros((SIZE, SIZE, 3), np.float32); al = np.zeros((SIZE, SIZE), np.float32); nm = np.zeros((SIZE, SIZE, 3), np.float32)
    nm[...] = (.5, .5, 1)
    for name, (x0, y0, x1, y1) in CELLS.items():
        c, a, h = paint(name)
        aw = down(a); cw = down(c * a[..., None]) / np.maximum(aw, 1e-4)[..., None]
        # 투명한 자리를 이웃 잎 색으로 채워 밉에서 검은 테두리가 생기지 않게 한다
        fill, wgt = cw * aw[..., None], aw.copy()
        acc = cw * (aw[..., None] > .5); done = aw > .5
        for rad in (2, 6, 18, 60):
            def bl(z): return blur(z, rad)
            ww = bl(wgt.astype(np.float32)); cc = np.stack([bl(fill[..., i].astype(np.float32)) for i in range(3)], -1)
            m = (~done) & (ww > .02); acc[m] = (cc / np.maximum(ww, 1e-4)[..., None])[m]; done |= m
        acc[~done] = (fill.sum((0, 1)) / wgt.sum())
        hh = blur(blur(down(h).astype(np.float32), 1), 1)
        gx = np.gradient(hh, axis=1) * 3.2; gy = np.gradient(hh, axis=0) * 3.2
        n = np.stack([-gx, gy, np.ones_like(gx)], -1); n /= np.linalg.norm(n, axis=-1, keepdims=True)
        n[aw < .3] = (0, 0, 1)
        rgb[y0:y1, x0:x1] = acc; al[y0:y1, x0:x1] = aw; nm[y0:y1, x0:x1] = n * .5 + .5
    img = np.dstack([np.clip(rgb, 0, 255), al * 255]).astype(np.uint8)
    Image.fromarray(img, "RGBA").save(os.path.join(out, "foliage_atlas.png"), optimize=True)
    Image.fromarray((nm * 255).round().astype(np.uint8)).save(os.path.join(out, "foliage_atlas_n.png"), optimize=True)
    for k, (x0, y0, x1, y1) in CELLS.items():
        print(k, "덮은 비율 %.2f" % al[y0:y1, x0:x1].mean())


if __name__ == "__main__":
    main()
