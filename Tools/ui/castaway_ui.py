#!/usr/bin/env python3
"""표류목·밧줄·해도 느낌의 UI 그림을 만든다(외부 에셋 없음, 시드 고정).

사용: python3 Tools/ui/castaway_ui.py            # Resources/UI에 png와 meta를 쓴다
그림은 화면 px의 2배로 그린다. UIBuilder가 pixelsPerUnitMultiplier = 2로 되돌린다.
"""
import hashlib, os, re
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..")
OUT = os.path.join(ROOT, "Assets", "_Project", "Resources", "UI")
rng = np.random.default_rng(20261231)


def noise(h, w, sy, sx, tile=False):
    """가로 sx, 세로 sy 크기의 부드러운 잡음(-1..1)."""
    fy, fx = np.fft.fftfreq(h)[:, None], np.fft.fftfreq(w)[None, :]
    pad = 1 if tile else 2
    n = rng.standard_normal((h * pad, w * pad))
    fy, fx = np.fft.fftfreq(h * pad)[:, None], np.fft.fftfreq(w * pad)[None, :]
    k = np.exp(-2 * np.pi ** 2 * ((fy * sy) ** 2 + (fx * sx) ** 2))
    n = np.fft.ifft2(np.fft.fft2(n) * k).real[:h, :w]
    n -= n.mean()
    return np.clip(n / (n.std() * 2.2 + 1e-9), -1, 1)


def wood(h, w, base):
    """가로결 표류목. 잿빛으로 바랜 결과 가는 틈."""
    v = 0.16 * noise(h, w, 1.2, 60) + 0.12 * noise(h, w, 4, 90) + 0.05 * noise(h, w, .8, 6)
    crack = noise(h, w, .9, 45)
    v -= 0.35 * np.clip(crack - .72, 0, 1) / .28
    grey = 0.5 + 0.5 * noise(h, w, 9, 70)
    base, pale = np.array(base, float), np.array([150, 138, 120.])
    c = base * (1 - .28 * grey[..., None]) + pale * (.28 * grey[..., None]) * (base.mean() / 105)
    return np.clip(c * (1 + v[..., None]), 0, 255)


def save(name, rgb, a, border=0, repeat=False, mip=False):
    if np.isscalar(a): a = np.full(rgb.shape[:2], a, float)
    im = Image.fromarray(np.dstack([rgb, a]).round().clip(0, 255).astype(np.uint8), "RGBA")
    im.save(os.path.join(OUT, name + ".png"), optimize=True)
    meta = open(os.path.join(OUT, "ui_panel.png.meta"), encoding="utf-8").read()
    h = hashlib.md5(("castaway/" + name).encode()).hexdigest()
    size = 2 ** int(np.ceil(np.log2(max(im.size))))
    l, b, r, t = border if isinstance(border, tuple) else (border,) * 4
    meta = re.sub(r"guid: \w+", "guid: " + h, meta, count=1)
    meta = re.sub(r"spriteID: \w{16}", "spriteID: " + h[:16], meta)
    meta = re.sub(r"maxTextureSize: \d+", f"maxTextureSize: {size}", meta)
    meta = re.sub(r"spriteBorder: .*", f"spriteBorder: {{x: {l}, y: {b}, z: {r}, w: {t}}}", meta)
    if repeat: meta = re.sub(r"(wrap[UV]): 1", r"\1: 0", meta)
    if repeat: meta = meta.replace("spriteExtrude: 1", "spriteExtrude: 0")
    if mip: meta = meta.replace("enableMipMap: 0", "enableMipMap: 1")
    open(os.path.join(OUT, name + ".png.meta"), "w", encoding="utf-8", newline="\n").write(meta)
    return im


def over(dst, da, src, sa):
    """src를 dst 위에 얹는다(알파 0..1)."""
    oa = sa + da * (1 - sa)
    rgb = (src * sa[..., None] + dst * (da * (1 - sa))[..., None]) / np.maximum(oa, 1e-6)[..., None]
    return rgb, oa


def beam(h, w, base, wobble):
    """가로 통나무 한 개. 위는 밝고 아래는 어둡게, 가장자리는 살짝 고르지 않게."""
    rgb = wood(h, w, base)
    y = np.arange(h)[:, None] + .5
    top = 1.0 + wobble * (1 + noise(1, w, 1, 30)); bot = h - 1.0 - wobble * (1 + noise(1, w, 1, 30))
    a = np.clip(y - top, 0, 1) * np.clip(bot - y, 0, 1)
    t = (y - top) / (bot - top)
    shade = 1.22 - .75 * np.clip(t, 0, 1) ** 1.6
    shade = np.where(t < .12, shade * 1.15, shade)
    return np.clip(rgb * shade[..., None], 0, 255), a


def rope(rgb, a, p0, p1, r, tone=(196, 168, 118)):
    """꼰 밧줄 한 가닥을 p0에서 p1까지 그린다."""
    h, w = a.shape
    yy, xx = np.mgrid[0:h, 0:w] + .5
    d = np.array(p1, float) - p0; L = np.hypot(*d); d /= L
    u = (xx - p0[0]) * d[0] + (yy - p0[1]) * d[1]
    v = -(xx - p0[0]) * d[1] + (yy - p0[1]) * d[0]
    e = np.hypot(np.maximum(np.maximum(-u, u - L), 0), v)
    twist = .5 + .5 * np.cos(2 * np.pi * (u / (r * 1.5) + v / (r * 1.9)))
    lum = (.50 + .55 * twist) * np.sqrt(np.clip(1 - (v / r) ** 2 * .8, .1, 1))
    sh = np.clip((r * 1.75 - np.hypot(np.maximum(np.maximum(-u, u - L), 0), v - r * .35)) / r, 0, 1) * .55
    rgb, a = over(rgb, a, np.zeros_like(rgb), sh * (a > .02))
    return over(rgb, a, np.clip(np.array(tone) * lum[..., None], 0, 255), np.clip(r - e, 0, 1))


def frame(name, size, thick, border, base, wobble, lash):
    rgb, a = np.zeros((size, size, 3)), np.zeros((size, size))
    # 창 안쪽으로 떨어지는 그림자
    yy, xx = np.mgrid[0:size, 0:size] + .5
    inner = np.minimum(np.minimum(xx, size - xx), np.minimum(yy, size - yy)) - thick
    a = np.where(inner > 0, np.clip(1 - inner / (thick * .7), 0, 1) ** 2 * .55, 0.)
    for k in (0, 2, 1, 3):  # 좌우 기둥 위에 위아래 보를 얹는다
        c, ca = beam(thick, size, base, wobble)
        R, A = np.zeros_like(rgb), np.zeros_like(a)
        if k in (0, 2):
            c, ca = np.rot90(c), np.rot90(ca)
            x0 = 0 if k == 0 else size - thick
            R[:, x0:x0 + thick], A[:, x0:x0 + thick] = c, ca
        else:
            y0 = 0 if k == 1 else size - thick
            R[y0:y0 + thick], A[y0:y0 + thick] = c, ca
        rgb, a = over(rgb, a, R, A)
    if lash:
        m, r = thick / 2, thick * .15
        for cx, sx in ((m, 1), (size - m, -1)):
            for cy, sy in ((m, 1), (size - m, -1)):
                for o in (-1, 0, 1):
                    q = o * r * 2.0
                    rgb, a = rope(rgb, a, (cx - sx * m * .95 + q, cy + sy * m * .95 + q * sx * sy), (cx + sx * m * .95 + q, cy - sy * m * .95 + q * sx * sy), r)
                for o in (-1, 0, 1):
                    q = o * r * 2.0
                    rgb, a = rope(rgb, a, (cx - sx * m * .95 + q, cy - sy * m * .95 - q * sx * sy), (cx + sx * m * .95 + q, cy + sy * m * .95 - q * sx * sy), r)
    return save(name, rgb, a * 255, border)


def rounded(h, w, r):
    yy, xx = np.mgrid[0:h, 0:w] + .5
    dx = np.maximum(np.maximum(r - xx, xx - (w - r)), 0); dy = np.maximum(np.maximum(r - yy, yy - (h - r)), 0)
    return np.clip(r - np.hypot(dx, dy) + .5, 0, 1)


# ── 창 ──
frame("ui_frame", 256, 36, 72, (128, 104, 78), 1.2, True)
frame("ui_frame_thin", 128, 12, 32, (126, 102, 76), .6, False)

plank = wood(88, 512, (84, 62, 43))
y = np.arange(88)[:, None, None]
plank *= 1.12 - .35 * (y / 88)
plank[-3:] *= .45
save("ui_plank", plank, 255., (40, 0, 40, 0))

# 짙은 돛천: 씨실과 날실
n = 256
yy, xx = np.mgrid[0:n, 0:n]
weave = .5 * np.cos(2 * np.pi * xx / 4) * np.cos(2 * np.pi * yy / 4)
cloth = np.array([34, 29, 24.]) * (1 + .10 * weave + .13 * noise(n, n, 26, 26, True) + .06 * noise(n, n, 1.5, 9, True))[..., None]
save("ui_cloth", cloth, 255., 0, repeat=True)

# 버튼: 회색조라 Image.color로 어떤 색이든 입힌다
g = wood(64, 128, (225, 225, 225)).mean(2); g = g / g.max() * 255
yy = np.arange(64)[:, None] / 63
g = g * (1.05 - .22 * yy); g[2:5] *= 1.18; g[-6:] *= .72
save("ui_button", np.repeat(np.clip(g, 0, 255)[..., None], 3, 2), rounded(64, 128, 12) * 255, 24)

# ── 해도 ──
n = 512
paper = np.array([178, 152, 110.]) * (1 + .10 * noise(n, n, 60, 60, True) + .05 * noise(n, n, 12, 12, True) + .035 * noise(n, n, .8, 3, True))[..., None]
fold = np.zeros((n, n)); fold[:, 254:256] = .10; fold[:, 256:258] = -.08; fold[254:256] = .10; fold[256:258] = -.08
paper *= (1 + fold)[..., None]
save("ui_chart", paper, 255., 0, repeat=True)

# 그을린 가장자리(안쪽으로 사라지는 갈색)
s = 256; yy, xx = np.mgrid[0:s, 0:s] + .5
d = np.minimum(np.minimum(xx, s - xx), np.minimum(yy, s - yy))
e = np.clip(1 - d / 88, 0, 1) ** 1.8 * .85
save("ui_chart_edge", np.ones((s, s, 3)) * [58, 34, 16], e * 255, 96)

# 방위도(장미): 잉크로 그린 8각 별과 고리
S = 1024; im = Image.new("L", (S, S), 0); dr = ImageDraw.Draw(im); c = S / 2
for r, w in ((480, 6), (440, 3), (250, 3)): dr.ellipse([c - r, c - r, c + r, c + r], outline=255, width=w)
for k in range(72):
    t = np.radians(k * 5); r0 = 440 if k % 2 else 425; dr.line([c + r0 * np.sin(t), c - r0 * np.cos(t), c + 480 * np.sin(t), c - 480 * np.cos(t)], fill=255, width=3)
for k in [1, 3, 5, 7, 0, 2, 4, 6]:
    t = np.radians(k * 45); L = 420 if k % 2 == 0 else 270; b = 62 if k % 2 == 0 else 48
    tip = (c + L * np.sin(t), c - L * np.cos(t))
    for sg, f in ((1, 255), (-1, 70)):
        q = t + sg * np.pi / 4; p = (c + b * np.sin(q), c - b * np.cos(q))
        dr.polygon([tip, p, (c, c)], fill=f); dr.line([tip, p, (c, c), tip], fill=255, width=3)
rose = np.asarray(im.resize((256, 256), Image.LANCZOS), float)
save("ui_rose", np.ones((256, 256, 3)) * 255, rose, 0, mip=True)

# ── 게이지 ── (92px 원, 2배 184 + 여유)
s = 192; k = 4; yy, xx = (np.mgrid[0:s * k, 0:s * k] + .5) / k
dx, dy = xx - s / 2, yy - s / 2; R = np.hypot(dx, dy)
ang = (np.degrees(np.arctan2(dx, -dy)) + 360) % 360
down = lambda m: m.reshape(s, k, s, k).mean((1, 3))
def ringa(r0, r1): return (np.clip((r1 - R) * k + .5, 0, 1) * np.clip((R - r0) * k + .5, 0, 1))
# 바탕: 숯빛 원판 + 밧줄 테
disc = np.zeros((s, s, 3)) + [21, 18, 15]; yy1, xx1 = np.mgrid[0:s, 0:s] + .5
r1 = np.hypot(xx1 - s / 2, yy1 - s / 2)
disc *= (1.35 - .5 * r1 / 90)[..., None]
da = down(ringa(-1, 91)) * .93
th = np.arctan2(xx1 - s / 2, s / 2 - yy1); tw = .5 + .5 * np.cos(th * 46 + (r1 - 90) * .75)
rl = (.42 + .62 * tw) * np.sqrt(np.clip(1 - ((r1 - 90) / 5) ** 2 * .8, .1, 1))
disc, da = over(disc, da, np.clip(np.array([188, 160, 112]) * rl[..., None], 0, 255), down(ringa(85.5, 94.5)))
save("hud_disc", disc, da * 255, 0, mip=True)
# 5칸 고리: 칸 사이 7도를 비워 둔다. SurvivalHudUI.SegmentGapDegrees와 같은 값이어야 한다
gap = np.minimum(ang % 72, 72 - ang % 72)
seg = np.clip((gap - 3.5) * np.radians(1) * R * k + .5, 0, 1)
save("hud_ring", np.ones((s, s, 3)) * 255, down(ringa(70, 81) * seg) * 255, 0, mip=True)

# 기력 그림(번개). 다른 stat_* 그림과 같은 96px 흰 실루엣이고 색은 코드가 입힌다
k = 8; im = Image.new("L", (96 * k, 96 * k), 0)
ImageDraw.Draw(im).polygon([(x * k, y * k) for x, y in ((57, 6), (20, 54), (43, 54), (36, 90), (76, 38), (52, 38))], fill=255)
im = im.filter(ImageFilter.GaussianBlur(3 * k)).point(lambda v: 255 if v > 118 else 0).resize((96, 96), Image.LANCZOS)
sprites = os.path.join(OUT, "..", "Sprites")
Image.merge("RGBA", [Image.new("L", (96, 96), 255)] * 3 + [im]).save(os.path.join(sprites, "stat_stamina.png"), optimize=True)
meta = open(os.path.join(sprites, "stat_health.png.meta"), encoding="utf-8").read()
h = hashlib.md5(b"castaway/stat_stamina").hexdigest()
meta = re.sub(r"guid: \w+", "guid: " + h, meta, count=1)
meta = re.sub(r"spriteID: \w{16}", "spriteID: " + h[:16], meta)
open(os.path.join(sprites, "stat_stamina.png.meta"), "w", encoding="utf-8", newline="\n").write(meta)
