#!/usr/bin/env python3
"""UI 시안을 Unity 없이 그려 본다. 배치 값과 Linear 색 공간 합성을 흉내 낸 그림이며 실제 화면이 아니다.
사용: preview.py <배경 폴더(shots)> <결과 폴더>"""
import os, sys, math
import numpy as np
from PIL import Image, ImageDraw, ImageFont
R = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "Assets", "_Project", "Resources")
SH, OUT = sys.argv[1:3]
W, H = 1920, 1080
lin = lambda c: np.where(c <= .04045, c / 12.92, ((c + .055) / 1.055) ** 2.4)
srgb = lambda c: np.where(c <= .0031308, c * 12.92, 1.055 * np.maximum(c, 1e-9) ** (1 / 2.4) - .055)
F = "/usr/share/fonts/opentype/noto/NotoSansCJK-%s.ttc"
BONE, INK, DIM, DT = (.90, .86, .77), (.16, .10, .06), (.73, .68, .59), (1, .62, .58)
cache = {}
def tex(n):
    if n not in cache:
        cache[n] = Image.open(os.path.join(R, n + ".png")).convert("RGBA")
    return cache[n]

class C:
    def __init__(s, bg): s.a = lin(np.asarray(Image.open(os.path.join(SH, bg)).convert("RGB").resize((W, H), Image.LANCZOS), float) / 255)
    def put(s, im, x, y, col=(1, 1, 1), al=1.):
        x, y = round(x), round(y); im = np.asarray(im.convert("RGBA"), float) / 255
        x0, y0, x1, y1 = max(x, 0), max(y, 0), min(x + im.shape[1], W), min(y + im.shape[0], H)
        if x1 <= x0 or y1 <= y0: return
        im = im[y0 - y:y1 - y, x0 - x:x1 - x]; a = im[..., 3:] * al
        s.a[y0:y1, x0:x1] = s.a[y0:y1, x0:x1] * (1 - a) + lin(im[..., :3]) * lin(np.array(col, float)) * a
    def rect(s, x, y, w, h, col, al=1.): s.put(Image.new("RGBA", (round(w), round(h)), (255,) * 4), x, y, col, al)
    def img(s, n, x, y, w, h, col=(1, 1, 1), al=1.): s.put(tex(n).resize((round(w), round(h)), Image.LANCZOS), x, y, col, al)
    def tile(s, n, x, y, w, h, k, col=(1, 1, 1), al=1.):
        t = tex(n); t = t.resize((round(t.width / k), round(t.height / k)), Image.LANCZOS); o = Image.new("RGBA", (round(w), round(h)))
        for i in range(0, o.width, t.width):
            for j in range(0, o.height, t.height): o.paste(t, (i, o.height - j - t.height))
        s.put(o, x, y, col, al)
    def nine(s, n, x, y, w, h, b, k, col=(1, 1, 1), al=1.):
        t = tex(n); w, h = round(w), round(h); bx, by = b if isinstance(b, tuple) else (b, b); o = Image.new("RGBA", (w, h))
        dx, dy = min(bx / k, w / 2), min(by / k, h / 2)
        X, Y = [0, bx, t.width - bx, t.width], [0, by, t.height - by, t.height]; U, V = [0, round(dx), w - round(dx), w], [0, round(dy), h - round(dy), h]
        for i in range(3):
            for j in range(3):
                if U[i + 1] > U[i] and V[j + 1] > V[j] and X[i + 1] > X[i] and Y[j + 1] > Y[j]:
                    o.paste(t.crop((X[i], Y[j], X[i + 1], Y[j + 1])).resize((U[i + 1] - U[i], V[j + 1] - V[j]), Image.BILINEAR), (U[i], V[j]))
        s.put(o, x, y, col, al)
    def text(s, t, x, y, size, col=BONE, al=1., anchor="lm", bold=False, shadow=True, glow=None):
        f = ImageFont.truetype(F % ("Bold" if bold else "Regular"), size, index=1); w = round(f.getlength(t)) + 8
        m = Image.new("L", (w, size * 2)); ImageDraw.Draw(m).text((4, size), t, 255, f, anchor="lm"); im = Image.new("RGBA", m.size, (255,) * 4); im.putalpha(m)
        x -= 4 + (0 if anchor[0] == "l" else (w - 8) / 2 if anchor[0] == "m" else w - 8); y -= size
        if shadow: s.put(im, x + 1.5, y + 1.5, glow or (0, 0, 0), .75 if glow else .85)
        s.put(im, x, y, col, al)
    def panel(s, x, y, w, h, slim, al=None):
        s.tile("UI/ui_cloth", x, y, w, h, 2, al=al or (.93 if slim else 1.)); 
        if slim: s.frame(x, y, w, h, True)
    def frame(s, x, y, w, h, slim):
        o, n, b = (3, "UI/ui_frame_thin", 32) if slim else (8, "UI/ui_frame", 72)
        s.nine(n, x - o, y - o, w + 2 * o, h + 2 * o, b, 2)
    def window(s, x, y, w, h, title, status):
        s.panel(x, y, w, h, False); s.nine("UI/ui_plank", x, y, w, 44, (40, 0), 2); s.rect(x, y + 44, w, 1, (.36, .29, .21)); s.frame(x, y, w, h, False)
        s.text(title, x + 24, y + 22, 20, bold=True); s.text(status, x + w - 58, y + 22, 12, anchor="rm", shadow=False)
        s.button(x + w - 48, y + 12, 30, 24, "X", (.60, .22, .15))
    def button(s, x, y, w, h, t, col=(.40, .33, .26), al=1., size=16):
        s.nine("UI/ui_button", x, y, w, h, 24, 1, col, al); s.text(t, x + w / 2, y + h / 2, size, (1, 1, 1), anchor="mm", shadow=False)
    def ring(s, x, y, size, r, col, al=1.):
        r = min(max(r, 0), 1) * 5; k = int(r); d = k * 72 + (3.5 + (r - k) * 65 if r > k else 0)
        t = tex("UI/hud_ring").resize((size, size), Image.LANCZOS); yy, xx = np.mgrid[0:size, 0:size] + .5 - size / 2
        a = np.asarray(t).copy(); a[..., 3] = np.where((np.degrees(np.arctan2(xx, -yy)) + 360) % 360 <= d, a[..., 3], 0); s.put(Image.fromarray(a), x, y, col, al)
    def gauge(s, x, yb, size, v, col, icon, label=None, danger=False, ghost=0, pre=0):
        y = yb - size
        if danger:
            g = size * 1.48; yy, xx = np.mgrid[0:round(g), 0:round(g)] / g * 2 - 1; d = np.clip(1 - np.hypot(xx, yy), 0, 1); a = (d * d * (3 - 2 * d) * 255).astype(np.uint8)
            s.put(Image.merge("RGBA", [Image.new("L", a.shape, 255)] * 3 + [Image.fromarray(a)]), x - size * .24, y - size * .24, (1, .12, .06), .55)
        s.img("UI/hud_disc", x, y, size, size); s.ring(x, y, size, 1, (.29, .25, .20))
        if pre: s.ring(x, y, size, (v + pre) / 100, col, .5)
        if ghost: s.ring(x, y, size, (v + ghost) / 100, (1, .93, .8), .45)
        s.ring(x, y, size, v / 100, col); i = size * .32; tc = DT if danger else (.93, .88, .78)
        s.img("Sprites/" + icon, x + size / 2 - i / 2, y + size * .38 - i / 2, i, i, tc)
        s.text(str(v), x + size / 2, y + size * .67, round(size * .21), DT if danger else (1, 1, 1), anchor="mm", bold=True, shadow=False)
        if label: s.text(label, x + size / 2, y - 11, 14, tc, anchor="mm", bold=True)
    def hud(s, vals, goal, day="3일차", danger=False, pre=(0, 0), status=False, sun=None, warn=None, stam=71):
        s.nine("UI/ui_plank", 26, 22, 112, 38, (40, 0), 2); s.frame(26, 22, 112, 38, True); s.text(day, 82, 41, 21, (.93, .88, .78), anchor="mm", bold=True)
        g = np.linspace(1, 0, 620); g = np.tile((g * g * (3 - 2 * g) * 255).astype(np.uint8), (48, 1)); w = Image.new("L", (620, 48), 255)
        s.put(Image.merge("RGBA", [w, w, w, Image.fromarray(g)]), 26, 70, (.05, .04, .03), .92); s.rect(26, 70, 3, 48, (1, .82, .38)); s.text(goal, 40, 94, 17, (1, .9, .4))
        yb = H - 24; x = 26
        for v, c, i, l, z, p in zip(vals, ((.8, .2, .2), (.85, .55, .2), (.25, .55, .85)), ("stat_health", "stat_hunger", "stat_thirst"), ("체력 위험", "배고픔", "목마름"), (96, 74, 74), (0,) + pre):
            dg = danger and v < 25; s.gauge(x, yb, z, v, c, i, l if dg else None, dg, 14 if dg and z == 96 else 0, p); x += z + 10
        if stam is not None: s.gauge(x, yb, 74, stam, (.52, .76, .30), "stat_stamina", "숨이 참" if stam < 5 else None); x += 84
        if sun: s.gauge(x, yb, 74, sun, (.9, .75, .2), "stat_sunstroke", "일사병")
        if status: s.img("Sprites/status_poison", 26, yb - 96 - 24 - 26, 24, 24, (.5, .85, .2)); s.img("Sprites/status_bleeding", 56, yb - 96 - 24 - 26, 24, 24, (.8, .2, .2))
        # 나침반
        g = np.clip(np.minimum(np.linspace(0, 1, 480), np.linspace(1, 0, 480)) * 4, 0, 1); g = np.tile((g * g * (3 - 2 * g) * 255).astype(np.uint8), (30, 1)); w = Image.new("L", (480, 30), 255)
        s.put(Image.merge("RGBA", [w, w, w, Image.fromarray(g)]), 720, 0, (.085, .068, .052), .9)
        for d in range(0, 360, 15):
            q = ((d - 223 + 180) % 360 - 180) * 470 / 120
            if abs(q) < 230:
                mj = d % 45 == 0; s.rect(960 + q - .5, 3, 2 if mj else 1, 8 if mj else 5, (.95, .92, .86) if mj else (.76, .7, .5))
                if mj and abs(q) > 34: s.text("N NE E SE S SW W NW".split()[d // 45], 960 + q, 20, 14 if d % 90 == 0 else 11, (.95, .92, .86), anchor="mm", bold=d % 90 == 0, shadow=False)
        s.rect(926, 0, 68, 18, (.085, .068, .052), .96); s.text("223° SW", 960, 9, 13, (1, 1, 1), anchor="mm", bold=True); s.rect(959, 18, 2, 12, (1, 1, 1))
        # 미니맵
        x, y = W - 180, 20; s.tile("UI/ui_chart", x, y, 160, 160, 1, al=.96); s.nine("UI/ui_chart_edge", x, y, 160, 128, 96, 4)
        for a, b, r in ((0, 0, 17), (52, -30, 9), (-55, 28, 7), (-40, -42, 7)):
            c = (.30, .42, .22) if r == 17 else (.47, .42, .25) if r == 9 else (.50, .41, .28)
            s.img("Sprites/radar_ring", x + 80 + a - r - 2, y + 64 + b - r - 2, r * 2 + 4, r * 2 + 4, (.07, .26, .42) if r == 17 else INK, .9); s.img("Sprites/radar_dot", x + 80 + a - r, y + 64 + b - r, 2 * r, 2 * r, c)
        s.img("Sprites/player_arrow", x + 73, y + 57, 14, 14, (.62, .10, .06)); s.text("N", x + 80, y + 10, 13, INK, anchor="mm", shadow=False)
        s.rect(x, y + 128, 160, 32, (.085, .068, .052)); s.frame(x, y, 160, 160, True)
        s.text("줌 3/5 · 반경 1000m", x + 80, y + 136, 11, (.8, .8, .8), anchor="mm", shadow=False); s.text("M 지도 · +/- 줌 · Esc 설정", x + 80, y + 150, 11, anchor="mm", shadow=False)
        if warn: s.nine("UI/ui_slot", 600, 40, 720, 38, 10, 1, (.33, .07, .05), .94); s.frame(600, 40, 720, 38, True); s.text(warn, 960, 59, 16, (1, 1, 1), anchor="mm", bold=True)
    def prompt(s, key, t, sub):
        w = 300; x = 960 - w / 2; s.panel(x, 620, w, 66, True); s.nine("UI/ui_slot", x + 92, 628, 28, 28, 10, 1); s.text(key, x + 106, 642, 16, (.08, .09, .1), anchor="mm", bold=True, shadow=False)
        s.text(t, x + 130, 642, 18, (1, 1, 1), shadow=False); s.text(sub, 960, 670, 14, (.8, .8, .8), anchor="mm", shadow=False)
    def save(s, n): Image.fromarray((np.clip(srgb(s.a), 0, 1) * 255).round().astype(np.uint8)).save(os.path.join(OUT, n), quality=92); print(n)
    def slots(s, x, y, icons, cols, n, lock=()):
        for i in range(n):
            q, r = x + i % cols * 68, y + i // cols * 68; f = i < len(icons)
            s.nine("UI/ui_slot_frame", q, r, 62, 62, 10, 1, (.75, .55, .35) if f else (.62, .52, .38), .45 if f else .28); s.nine("UI/ui_slot", q + 2, r + 2, 58, 58, 10, 1, (.205, .17, .132) if f and i not in lock else (.095, .08, .065), 1)
            if f: s.put(icons[i].resize((46, 46), Image.LANCZOS), q + 8, r + 6, al=1 if i not in lock else .5)

def icons(x0, y0, cols, rows):
    """옛 촬영에서 아이콘만 오려 쓴다(시안용)."""
    im = Image.open(os.path.join(SH, "94_inventory_and_crafting.jpg")).convert("RGB")
    return [im.crop((round(x0 + c * 45.2 + 6), round(y0 + r * 45.2 + 5), round(x0 + c * 45.2 + 36), round(y0 + r * 45.2 + 35))) for r in range(rows) for c in range(cols)]

c = C("01_beach_day.jpg"); c.hud((62, 48, 33), "모닥불을 피운다  [J]"); c.prompt("E", "대나무 채집", "남은 횟수 3"); c.save("hud_day.jpg")
c = C("04_beach_night.jpg"); c.hud((18, 12, 9), "목이 마르다 - 마실 것을 섭취한다 (C)  [J]", danger=True, status=True, sun=46, stam=3, warn="⚠ 출혈 중! [C] 붕대로 지혈  /  ⚠ 중독 상태! [C] 해독제 사용"); c.save("hud_danger.jpg")
c = C("06_sand_grass_border.jpg"); c.hud((62, 48, 33), "작업대를 만든다  [J]", pre=(30, 0))
inv = icons(25, 140, 6, 3) + icons(25, 276, 5, 1); cr = icons(824, 195, 6, 5)
x, y = 24, 130; c.window(x, y, 674, 562, "인벤토리", "23 / 100"); c.button(x + 14, y + 57, 180, 26, "분류: 전체 [F]", size=12); c.button(x + 202, y + 57, 200, 26, "정렬: 자동 (이름순)", size=12); c.slots(x + 14, y + 91, inv, 6, 42)
c.nine("UI/ui_slot", x + 428, y + 57, 232, 491, 10, 1, (.082, .068, .055), .92); c.put(inv[8].resize((56, 56)), x + 440, y + 70); c.text("구운 생선", x + 508, y + 88, 16); c.text("음식", x + 508, y + 110, 12, (.85, .55, .2)); c.text("허기 +30", x + 440, y + 146, 12); c.text("신선함", x + 440, y + 168, 12, DIM); c.button(x + 440, y + 500, 208, 28, "버리기")
x, y = 1222, 200; c.window(x, y, 674, 540, "제작 (V)", "지금 만들 수 있는 것 7/33"); c.text("제작 기술 Lv2", x + 414, y + 70, 12, DIM, anchor="rm"); c.slots(x + 14, y + 93, cr, 6, 30, lock=range(7, 30))
c.nine("UI/ui_slot", x + 428, y + 57, 232, 469, 10, 1, (.082, .068, .055), .92); c.text("돌도끼", x + 440, y + 80, 12); c.text("재료가 모자람", x + 440, y + 100, 12, DT); c.rect(x + 440, y + 129, 208, 1, (.36, .29, .21)); c.text("필요 재료", x + 440, y + 146, 12, DIM)
for k, (a, b, ok) in enumerate((("나뭇가지", "4/2", 1), ("돌조각", "3/2", 1), ("노끈", "0/1", 0))): c.text(a, x + 440, y + 172 + k * 20, 12); c.text(b, x + 648, y + 172 + k * 20, 12, (.55, .85, .7) if ok else DT, anchor="rm")
c.button(x + 440, y + 486, 208, 28, "제작"); c.save("windows.jpg")
c = C("01_beach_day.jpg"); c.window(0, 0, W, H, "전체 지도 (M)", "탐사한 섬 5 / 50"); vx, vy, vw, vh = 14, 57, W - 28 - 342, H - 57 - 14 - 60
c.tile("UI/ui_chart", vx, vy, vw, vh, 1, (.86, .80, .72)); c.img("UI/ui_rose", vx + vw - 228, vy + vh - 228, 200, 200, INK, .55); c.nine("UI/ui_chart_edge", vx, vy, vw, vh, 96, 2.5)
rng = np.random.default_rng(4); pts = [(560, 420, 22, 1, "시작 섬"), (720, 330, 14, 1, "고래등 섬"), (420, 540, 11, 1, "안개 섬"), (660, 590, 16, 1, "검은모래 섬"), (850, 470, 9, 1, "갈매기 섬")] + [(int(rng.integers(90, vw - 90)), int(rng.integers(80, vh - 80)), 4, 0, "?") for _ in range(24)]
for a, b, r, k, n in pts:
    if k:  # UIBuilder.SoftGlow
        yy, xx = np.mgrid[0:380, 0:380] / 190 - 1; d = np.clip(1 - np.hypot(xx, yy), 0, 1); m = Image.new("L", (380, 380), 255)
        c.put(Image.merge("RGBA", [m, m, m, Image.fromarray((d * d * (3 - 2 * d) * 255).astype(np.uint8))]), vx + a - 190, vy + b - 190, (.93, .88, .72), .6)
for a, b, r, k, n in pts:
    col = (.30, .42, .22) if n == "시작 섬" else (.47, .42, .25) if k else (.50, .41, .28)
    if k:
        im = Image.new("RGBA", (r * 8, r * 8)); t = np.linspace(0, 2 * np.pi, 64, False); m = 1 - .28 * np.abs(np.sin(t * 2 + a) * np.cos(t * 3 + b)); d = ImageDraw.Draw(im)
        for q, e in ((r + 1.6, tuple(int(v * 255) for v in INK)), (r, tuple(int(v * 255) for v in col))): d.polygon([(4 * r + 4 * q * u * math.cos(v), 4 * r + 4 * q * u * math.sin(v)) for u, v in zip(m, t)], fill=e + (255,))
        im = im.resize((r * 2 + 4, r * 2 + 4), Image.LANCZOS); c.put(im, vx + a - r - 2, vy + b - r - 2)
    else: c.img("Sprites/radar_ring", vx + a - r - 2, vy + b - r - 2, 2 * r + 4, 2 * r + 4, INK, .55); c.img("Sprites/radar_dot", vx + a - r, vy + b - r, 2 * r, 2 * r, col)
    c.text(n, vx + a, vy + b + r + 10, 11, INK, 1 if k else .9, "mm", glow=(.93, .86, .70))
c.img("Sprites/player_arrow", vx + 552, vy + 412, 16, 16, (.62, .10, .06)); c.text("N", vx + vw / 2, vy + 14, 16, INK, anchor="mm", shadow=False)
c.rect(vx + 40, vy + vh - 38, 110, 2, INK); c.text("2000m · 줌 1/8 (실루엣)", vx + 40, vy + vh - 48, 12, INK, shadow=False); c.text("드래그: 지도 이동 · 휠 또는 [+]/[-]: 줌", vx + 40, vy + vh - 65, 12, INK, shadow=False)
lx = vx + vw + 14; c.text("섬 목록", lx, vy + 10, 12, shadow=False)
for k, n in enumerate(("시작 섬 · 발견함", "고래등 섬 · 발견함", "안개 섬 · 발견함", "검은모래 섬 · 발견함", "갈매기 섬 · 발견함")): c.nine("UI/ui_slot", lx, vy + 24 + k * 36, 328, 32, 10, 1, (.205, .17, .132)); c.text(n, lx + 12, vy + 40 + k * 36, 12, shadow=False)
c.save("map.jpg")
