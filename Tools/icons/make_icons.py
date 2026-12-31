#!/usr/bin/env python3
"""아이템/건축 부품 아이콘을 만드는 스크립트.

기존 아이콘(Assets/_Project/Art/Sprites/Icon_*.png)과 같은 규격으로 그린다:
512x512, 5px 여백의 둥근 판, 왼쪽 위 하이라이트, 타원 그림자, 짙은 외곽선.

사용법:  python3 Tools/icons/make_icons.py            (필요: pip install cairosvg)
이미 있는 .meta는 건드리지 않으므로 다시 실행해도 GUID가 바뀌지 않는다.
"""
import hashlib
import os
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ITEM_DIR = os.path.join(ROOT, "Assets/_Project/Art/Sprites")
PIECE_DIR = os.path.join(ROOT, "Assets/_Project/Resources/Sprites")
META_TEMPLATE = os.path.join(ITEM_DIR, "Icon_창.png.meta")

# 판 색: (위, 아래, 테두리). 기존 아이콘에서 읽은 값이다.
PLATES = {
    "brown": ("#886f56", "#5d4b38", "#5b4937"),
    "red": ("#ad3b3b", "#772929", "#772929"),
    "teal": ("#45ab95", "#2e7e6f", "#2e7e6f"),
    "orange": ("#d38430", "#a1611b", "#a1611b"),
    "green": ("#47a070", "#2e6d4e", "#2e6d4e"),
}

INK = "#38281a"      # 나무, 식물 외곽선
STEELINK = "#35343c"  # 돌, 금속 외곽선
WOOD, WOOD_L, WOOD_D = "#8a5a30", "#bd8a52", "#5f3b1e"
ROPE, ROPE_D = "#c49a63", "#7d5632"
STONE, STONE_L, STONE_D = "#a4a9b2", "#ced4d7", "#858b95"


def p(d, fill="none", ink=INK, w=9, extra=""):
    """외곽선이 있는 경로 하나."""
    return (f'<path d="{d}" fill="{fill}" stroke="{ink}" stroke-width="{w}" '
            f'stroke-linejoin="round" stroke-linecap="round" {extra}/>')


def f(d, fill, o=1):
    """외곽선 없는 면 하나."""
    return f'<path d="{d}" fill="{fill}" opacity="{o}"/>'


def r(x, y, w, h, fill, rx=6, ink=INK, sw=9, extra=""):
    """외곽선이 있는 둥근 사각형."""
    return (f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="{rx}" fill="{fill}" '
            f'stroke="{ink}" stroke-width="{sw}" stroke-linejoin="round" {extra}/>')


def e(cx, cy, rx, ry, fill, ink=INK, sw=9, extra=""):
    """외곽선이 있는 타원."""
    return (f'<ellipse cx="{cx}" cy="{cy}" rx="{rx}" ry="{ry}" fill="{fill}" '
            f'stroke="{ink}" stroke-width="{sw}" {extra}/>')


def rot(a, body, cx=256, cy=256):
    """그림 전체를 기울인다."""
    return f'<g transform="rotate({a} {cx} {cy})">{body}</g>'


def spark(x, y, s=1.0):
    """정제 등급 표시로 쓰는 네 갈래 반짝임."""
    a, b = 30 * s, 7 * s
    return (f'<path d="M{x} {y-a} L{x+b} {y-b} L{x+a} {y} L{x+b} {y+b} L{x} {y+a} '
            f'L{x-b} {y+b} L{x-a} {y} L{x-b} {y-b} Z" fill="#ffe08a"/>')


def seeds(points, fill, hi):
    """씨앗 여러 알."""
    out = ""
    for x, y, a in points:
        out += rot(a, e(x, y, 17, 27, fill, sw=7) + f(f"M{x-6} {y-13} q-6 12 0 24", hi), x, y)
    return out


def leaf(x, y, a, length, width, fill, vein):
    """(x, y)에서 각도 a로 뻗는 잎 한 장."""
    L, W = length, width
    body = (p(f"M{x} {y} C{x-W} {y-L*.3} {x-W*.8} {y-L*.75} {x} {y-L} "
              f"C{x+W*.8} {y-L*.75} {x+W} {y-L*.3} {x} {y} Z", fill, "#22472a", 8)
            + p(f"M{x} {y-8} L{x} {y-L*.8}", "none", vein, 6))
    return rot(a, body, x, y)


def seed_pouch(band, emblem):
    """씨앗 주머니. 무엇의 씨앗인지는 앞면 그림(emblem)으로 구분한다."""
    return (p("M176 210 C120 260 116 392 160 408 L352 408 C396 392 392 260 336 210 Z", "#dccba4")
            + f("M164 270 C146 320 146 372 168 398 L200 398 C176 360 178 300 200 230 Z", "#efe3c4")
            + p("M182 206 C150 160 168 128 196 142 C212 118 240 124 256 142 C274 120 304 120 316 144 "
                "C346 130 360 164 330 206 Z", "#efe3c4")
            + r(172, 194, 168, 24, band, 12) + emblem)


def banana_shape(a, fill="#f2cf3e", dark="#b98a1e", hi="#fff0a0"):
    """꼭지가 위(256, 130)에 있는 바나나 한 개를 a도 돌린 것."""
    return rot(a, p("M246 128 L268 128 L270 168 C300 240 292 326 232 392 C222 402 206 394 210 380 C236 316 236 244 240 168 Z", fill)
               + f("M262 172 C286 244 278 318 230 380 C262 316 262 240 256 172 Z", dark, .55)
               + p("M250 190 C252 250 248 300 234 342", "none", hi, 7)
               + p("M246 128 L268 128 L269 150 L243 150 Z", "#7d8a3a", INK, 7) + e(221, 388, 8, 8, "#4a3420", "none", 0), 256, 130)


def berry(x, y, s, fill, dark, hi):
    """동그란 열매 한 알."""
    return e(x, y, 34 * s, 34 * s, fill, "#2a1226", 8) + e(x + 8 * s, y + 10 * s, 20 * s, 18 * s, dark, "none", 0, 'opacity=".55"') + e(x - 11 * s, y - 12 * s, 9 * s, 7 * s, hi, "none", 0)


def raspberry(x, y, s=1.0):
    """알갱이가 모인 산딸기."""
    out = p(f"M{x-52*s} {y-34*s} C{x-60*s} {y+30*s} {x-20*s} {y+74*s} {x} {y+76*s} C{x+20*s} {y+74*s} {x+60*s} {y+30*s} {x+52*s} {y-34*s} Z", "#8f1537", "#4a0a1e")
    for row, (dy, n) in enumerate(((-28, 4), (-2, 4), (24, 3), (48, 2))):
        for i in range(n):
            out += e(x + (i - (n - 1) / 2) * 27 * s, y + dy * s, 15 * s, 15 * s, "#c9264f", "#6a0f2a", 5) + e(x + (i - (n - 1) / 2) * 27 * s - 5 * s, y + (dy - 5) * s, 4 * s, 4 * s, "#f39ab0", "none", 0)
    return out + "".join(leaf(x, y - 34 * s, a, 52 * s, 15 * s, "#6fb35c", "#bfe3a0") for a in (-100, -60, 60, 100))


def strawberry(x, y, s=1.0):
    """씨가 박힌 딸기."""
    out = p(f"M{x} {y+104*s} C{x-50*s} {y+70*s} {x-92*s} {y+6*s} {x-74*s} {y-40*s} C{x-54*s} {y-78*s} {x-20*s} {y-66*s} {x} {y-60*s} C{x+20*s} {y-66*s} {x+54*s} {y-78*s} {x+74*s} {y-40*s} C{x+92*s} {y+6*s} {x+50*s} {y+70*s} {x} {y+104*s} Z", "#d8262c", "#5a0d12")
    out += p(f"M{x-58*s} {y-22*s} C{x-62*s} {y+6*s} {x-48*s} {y+32*s} {x-34*s} {y+50*s}", "none", "#ff8a80", 9 * s)
    for dx, dy in ((-30, -20), (4, -24), (38, -18), (-16, 10), (20, 10), (50, 10), (-24, 40), (8, 42), (34, 40), (4, 72)):
        out += e(x + dx * s, y + dy * s, 4.5 * s, 7 * s, "#ffd77a", "none", 0)
    return out + "".join(leaf(x, y - 58 * s, a, 66 * s, 18 * s, "#6fb35c", "#bfe3a0") for a in (-95, -50, 50, 95)) + p(f"M{x} {y-60*s} C{x} {y-80*s} {x+8*s} {y-92*s} {x+18*s} {y-100*s}", "none", "#22472a", 12 * s)


def plate(body):
    """접시 대신 쓰는 넓은 잎에 담은 요리."""
    return p("M92 330 C140 286 372 286 420 330 C388 408 124 408 92 330 Z", "#5f9f52", "#22472a") + p("M112 334 C190 356 322 356 400 334", "none", "#a5cf8a", 6) + body


def sweet_potato(a=0, x=256, y=262, s=1.0, skin="#a8475a", dark="#7c2f42", hi="#dd8794"):
    """고구마 한 개. 양 끝이 뾰족하고 가로 주름이 있다."""
    return (f'<g transform="translate({x} {y}) rotate({a}) scale({s})">'
            + p("M-150 6 C-112 -36 -70 -66 -4 -68 C64 -70 108 -38 152 -6 C112 40 62 68 -6 66 C-66 64 -110 40 -150 6 Z", skin)
            + f("M-128 16 C-86 44 -40 56 8 54 C62 52 100 30 136 2 C104 48 58 62 -6 60 C-62 58 -100 40 -128 16 Z", dark, .7)
            + p("M-92 -26 C-62 -46 -30 -52 4 -52", "none", hi, 9) + p("M-44 6 q14 8 30 2 M40 -20 q12 10 28 4 M30 24 q12 6 24 0 M-86 8 q8 6 16 4", "none", dark, 7) + "</g>")


def corn_ear(kernel="#f4c63d", dark="#c98a1c", hi="#fff0a0", char=False):
    """껍질을 반쯤 벗긴 옥수수."""
    out = p("M256 84 C304 104 322 190 316 300 C312 360 286 392 256 392 C226 392 200 360 196 300 C190 190 208 104 256 84 Z", kernel)
    for i, y in enumerate(range(128, 340, 27)):
        for x in range(-2, 3):
            out += e(256 + x * 22 * (1 if y > 150 else .75), y, 9, 11, hi if (x + i) % 3 else "#f9dc72", dark, 4)
    if char:
        out += "".join(f(f"M{x} {y} q14 -10 28 0 q-6 16 -20 14 q-10 -4 -8 -14 Z", "#5a3210", .75) for x, y in ((216, 170), (262, 214), (222, 262), (270, 292), (246, 130)))
    return out + (p("M256 430 C186 426 150 356 158 246 C196 280 220 330 256 366 C292 330 316 280 354 246 C362 356 326 426 256 430 Z", "#7fb24e", "#22472a")
                  + p("M184 296 C196 350 222 392 250 414 M328 296 C316 350 290 392 262 414", "none", "#b9dc86", 7))


def tomato(x=256, y=276, s=1.0):
    """꼭지 달린 토마토."""
    return (f'<g transform="translate({x} {y}) scale({s})">'
            + p("M0 -92 C70 -118 134 -70 132 6 C130 84 70 122 0 122 C-70 122 -130 84 -132 6 C-134 -70 -70 -118 0 -92 Z", "#dc3a26", "#5a120c")
            + f("M-108 40 C-84 96 -40 112 0 112 C60 112 112 80 122 20 C96 74 44 92 -4 88 C-48 86 -84 70 -108 40 Z", "#a81f16", .6)
            + p("M-96 -20 C-94 -50 -76 -70 -52 -76", "none", "#ff9a86", 13)
            + "".join(leaf(0, -86, a, 74, 15, "#6fb35c", "#bfe3a0") for a in (-110, -62, 60, 108)) + p("M0 -88 C2 -112 10 -124 22 -134", "none", "#22472a", 14) + "</g>")


def crate(body):
    """설치 키트 공통: 그림 아래에 까는 나무 받침."""
    return r(120, 372, 272, 34, WOOD, 8) + p("M150 389 L362 389", "none", WOOD_D, 5) + body


def steak(meat, dark, hi):
    """훈제육: 뼈 붙은 고깃덩이."""
    return (r(300, 352, 30, 74, "#efe3c4", 14)
            + p("M150 250 C140 150 250 118 320 148 C392 178 388 300 330 352 C280 392 214 372 196 330 "
                "C176 312 154 300 150 250 Z", meat, "#43210f")
            + p("M186 232 C190 188 226 168 262 168", "none", hi, 11)
            + p("M218 300 L262 214 M258 326 L306 226 M300 330 L338 250", "none", dark, 12))


def smoke(x, y, s=1.0, o=.75):
    """연기 한 줄기."""
    return (f'<path d="M{x} {y} c{-22*s} {-22*s} {22*s} {-36*s} 0 {-60*s} c{-18*s} {-20*s} {14*s} {-30*s} {4*s} {-46*s}" '
            f'fill="none" stroke="#f3ead9" stroke-width="{11*s}" stroke-linecap="round" opacity="{o}"/>')


def shaft(x, y0, y1, w=24):
    """세로 나무 자루."""
    return (r(x - w / 2, y0, w, y1 - y0, WOOD, 8)
            + f(f"M{x-w/2+6} {y0+8} h5 V{y1-10} h-5 Z", WOOD_L))


def wrap(x, y, w=36, n=3, c=ROPE):
    """자루에 감은 끈."""
    return "".join(r(x - w / 2, y + i * 15, w, 15, c, 7, sw=6) for i in range(n))


GRIP = "#2f4b63"  # 정제 도구의 손잡이 감개. 원본(맨 나무 자루)과 한눈에 구분된다.

ICONS = {
    # ── 화약: 가상의 재료 두 가지와 결과물 ──
    "천둥석": ("brown", p("M112 372 L150 296 L246 268 L352 292 L404 372 L330 412 L176 412 Z", "#59607a", STEELINK)
        + p("M206 306 L194 176 L240 92 L284 176 L270 306 Z", "#6fb4ff", STEELINK) + f("M240 106 L252 180 L246 298 L262 298 L274 178 Z", "#d6ecff")
        + p("M290 312 L300 214 L340 160 L362 226 L344 322 Z", "#5a9bf0", STEELINK) + f("M338 176 L332 312 L342 312 L352 228 Z", "#c4e2ff")
        + p("M150 316 L138 240 L164 200 L194 246 L196 312 Z", "#5a9bf0", STEELINK) + spark(376, 118) + spark(136, 146, .7)),
    "불씨버섯": ("orange", p("M222 256 C226 320 212 366 200 404 L312 404 C300 366 288 320 292 256 Z", "#ead9bd")
        + p("M104 270 C112 160 184 100 257 100 C330 100 402 160 410 270 C330 300 184 300 104 270 Z", "#e2572b")
        + f("M140 236 C156 172 206 130 252 126 C208 152 184 194 178 246 Z", "#ff9a5c")
        + e(248, 178, 24, 18, "#ffe08a", sw=6) + e(332, 214, 20, 16, "#ffe08a", sw=6) + e(188, 232, 16, 12, "#ffe08a", sw=6)
        + spark(398, 128, .8)),
    "화약": ("orange", p("M168 178 C96 262 92 404 186 412 L326 412 C420 404 416 262 344 178 Z", "#b58a58")
        + f("M182 200 C128 272 124 360 172 394 C156 320 170 254 206 200 Z", "#d3ab78")
        + p("M150 120 C190 144 322 144 362 120 L344 184 L168 184 Z", "#c99d69") + r(160, 170, 192, 26, ROPE, 12)
        + spark(256, 302, 2.0) + spark(320, 256, .8) + spark(198, 356, .7)),
    "다이너마이트": ("red", rot(24, r(158, 150, 62, 262, "#b9322a", 14) + r(292, 150, 62, 262, "#b9322a", 14)
        + r(222, 134, 68, 286, "#d6453a", 14) + f("M236 150 h12 v254 h-12 Z", "#f08a7c")
        + r(146, 230, 220, 40, ROPE, 10) + r(146, 314, 220, 40, ROPE, 10)) + spark(330, 96, 1.7)),
    # ── 무기: 정제 3종 ──
    "정제칼": ("red", rot(38,
        p("M256 78 C292 130 296 210 288 276 L224 276 L224 120 C230 100 242 88 256 78 Z", "#d7dee6", STEELINK)
        + f("M256 94 C282 140 288 206 281 268 L256 268 Z", "#f6f9fb") + p("M240 140 L240 262", "none", "#8d97a5", 7)
        + r(206, 276, 100, 24, "#b98a3c", 10) + r(234, 300, 44, 104, GRIP, 10)
        + p("M236 326 L276 316 M236 352 L276 342 M236 378 L276 368", "none", "#7fa1bd", 6)
        + e(256, 408, 26, 16, "#b98a3c")) + spark(150, 136)),
    "정제손도끼": ("red",
        rot(14, shaft(232, 116, 420, 30)
        + p("M206 128 L262 128 C300 126 334 100 358 78 C392 128 392 206 356 254 C330 224 300 206 262 204 L206 204 Z", "#aeb7c3", STEELINK)
        + p("M358 78 C392 128 392 206 356 254 C338 232 336 100 358 78 Z", "#f6f9fb", STEELINK, 7)
        + f("M214 138 L262 138 C290 136 314 122 334 108 L336 128 C312 142 290 150 262 152 L214 152 Z", "#dde4ea")
        + r(214, 330, 36, 84, GRIP, 10) + p("M218 352 L246 342 M218 376 L246 366 M218 400 L246 390", "none", "#7fa1bd", 6))
        + spark(140, 140)),
    "정제창": ("red", rot(40,
        shaft(256, 190, 456, 24)
        + p("M256 44 L300 134 L274 196 L238 196 L212 134 Z", "#aeb7c3", STEELINK)
        + f("M256 62 L290 134 L268 188 L256 188 Z", "#f6f9fb") + p("M256 64 L256 188", "none", "#8d97a5", 6)
        + r(232, 194, 48, 34, "#b98a3c", 8)
        + r(238, 300, 36, 78, GRIP, 9) + p("M242 322 L270 312 M242 346 L270 336 M242 370 L270 360", "none", "#7fa1bd", 6))
        + spark(150, 130)),

    # ── 재료 ──
    "강철": ("brown",
        p("M118 322 L160 262 L338 262 L380 322 L352 372 L146 372 Z", "#7f8d9f", STEELINK)
        + p("M118 322 L160 262 L338 262 L380 322 Z", "#c3d0dd", STEELINK)
        + p("M168 214 L206 158 L362 158 L400 214 L376 260 L192 260 Z", "#7f8d9f", STEELINK)
        + p("M168 214 L206 158 L362 158 L400 214 Z", "#dce6ee", STEELINK)
        + p("M214 194 L300 176", "none", "#ffffff", 9) + p("M170 302 L262 280", "none", "#f0f6fa", 9)),
    "석재": ("brown",
        p("M120 246 L236 206 L392 238 L392 344 L270 392 L120 348 Z", STONE, STEELINK)
        + p("M120 246 L236 206 L392 238 L270 282 Z", STONE_L, STEELINK)
        + p("M270 282 L392 238 L392 344 L270 392 Z", STONE_D, STEELINK)
        + p("M150 288 L186 299 M206 338 L240 348 M304 316 L330 306 M350 336 L370 328 M160 326 L176 331", "none", "#6d737d", 7)),
    "대리석": ("brown",
        p("M120 246 L236 206 L392 238 L392 344 L270 392 L120 348 Z", "#eeeeec", STEELINK)
        + p("M120 246 L236 206 L392 238 L270 282 Z", "#ffffff", STEELINK)
        + p("M270 282 L392 238 L392 344 L270 392 Z", "#cfd1d6", STEELINK)
        + p("M130 300 C160 286 176 330 204 316 S240 350 262 338", "none", "#a4a8b2", 7)
        + p("M204 316 C210 336 200 350 208 366", "none", "#b9bcc4", 5)
        + p("M284 352 C308 330 330 340 350 300 S374 286 386 262", "none", "#9a9fab", 7)
        + p("M196 236 C228 226 250 250 300 236", "none", "#c3c6cd", 6)),
    "진주": ("brown",
        p("M106 292 C120 372 200 408 256 408 C312 408 392 372 406 292 Z", "#8f7f91", STEELINK)
        + p("M170 330 L196 384 M256 330 L256 400 M342 330 L316 384", "none", "#6d5f70", 7)
        + p("M106 292 C150 256 362 256 406 292 C362 330 150 330 106 292 Z", "#d9c7d6", STEELINK)
        + e(256, 238, 66, 66, "url(#pearl)", STEELINK) + e(234, 212, 15, 11, "#ffffff", "none", 0)
        + spark(362, 160, .9)),
    "산소통": ("brown",
        r(196, 168, 120, 244, "#e0b33a", 50, STEELINK) + r(212, 196, 20, 180, "#f6dc86", 10, "none", 0)
        + r(196, 226, 120, 26, "#35343c", 2, "none", 0) + r(196, 330, 120, 26, "#35343c", 2, "none", 0)
        + r(232, 128, 48, 42, "#98a1ad", 8, STEELINK) + r(204, 102, 104, 28, "#c5ccd4", 12, STEELINK)
        + p("M308 116 C370 112 384 170 378 236", "none", STEELINK, 20) + p("M308 116 C370 112 384 170 378 236", "none", "#59606c", 8)
        + e(378, 254, 25, 25, "#98a1ad", STEELINK)),
    "오리발": ("brown", "".join(rot(a,
        p(f"M{x-28} 176 C{x-40} 260 {x-66} 330 {x-62} 398 C{x-40} 414 {x-22} 390 {x} 402 C{x+22} 390 {x+40} 414 {x+62} 398 "
          f"C{x+66} 330 {x+40} 260 {x+28} 176 Z", "#2f7fb8", STEELINK)
        + p(f"M{x-14} 236 L{x-32} 376 M{x} 236 L{x} 380 M{x+14} 236 L{x+32} 376", "none", "#1f5a86", 8)
        + p(f"M{x-34} 196 C{x-42} 110 {x+42} 110 {x+34} 196 C{x+20} 218 {x-20} 218 {x-34} 196 Z", "#3a4350", STEELINK)
        + p(f"M{x-14} 158 C{x-8} 146 {x+8} 146 {x+14} 158", "none", "#7d8998", 8), x, 290) for x, a in ((186, 12), (326, -12)))),
    "미끼": ("brown",
        p("M150 296 L166 398 C200 416 312 416 346 398 L362 296 Z", "#8f99a6", STEELINK)
        + f("M168 316 L180 394 L202 400 L192 316 Z", "#c5ccd4")
        + p("M176 300 C150 240 196 214 214 244 C222 198 276 196 278 240 C304 210 352 242 334 300 Z", "#d5645f", "#6b1f22")
        + p("M204 268 C212 256 226 258 230 270 M270 262 C282 250 298 258 300 272", "none", "#f2a09a", 9)
        + e(256, 298, 108, 20, "none", STEELINK)
        + p("M318 108 L318 186 C318 226 262 224 264 186 L284 200", "none", STEELINK, 20)
        + p("M318 108 L318 186 C318 226 262 224 264 186 L284 200", "none", "#e6ebef", 8)
        + e(318, 98, 13, 13, "none", "#e6ebef", 8)),
    "낚싯대": ("brown",
        p("M124 404 L392 104", "none", INK, 26) + p("M124 404 L392 104", "none", WOOD_L, 11)
        + p("M118 411 L178 344", "none", INK, 42) + p("M118 411 L178 344", "none", ROPE, 25)
        + p("M126 388 L142 402 M144 368 L160 382 M162 348 L178 362", "none", ROPE_D, 6)
        + p("M392 104 C410 190 400 250 384 306", "none", "#f2ecdd", 6)
        + e(382, 330, 24, 24, "#f4f1ea", STEELINK, 8) + f("M358 330 a24 24 0 0 1 48 0 Z", "#d8413a")
        + p("M358 330 h48", "none", STEELINK, 6)),
    "약초": ("brown",
        p("M256 300 L256 132 M256 200 C240 180 228 166 224 146 M256 200 C272 180 284 166 288 146", "none", "#22472a", 8) +
        leaf(256, 372, -52, 190, 48, "#5f9f52", "#a5cf8a") + leaf(256, 372, 52, 190, 48, "#5f9f52", "#a5cf8a")
        + leaf(256, 372, -24, 240, 50, "#6fb35c", "#bfe3a0") + leaf(256, 372, 24, 240, 50, "#6fb35c", "#bfe3a0")
        + p("M240 360 L232 420 M256 360 L256 426 M272 360 L280 420", "none", "#22472a", 14)
        + r(220, 354, 72, 30, ROPE, 12)
        + e(256, 126, 13, 13, "#f7f2ff", "#5a4a86", 6) + e(224, 142, 11, 11, "#d9ccf5", "#5a4a86", 6) + e(288, 142, 11, 11, "#d9ccf5", "#5a4a86", 6)),
    "약초씨앗": ("brown", seed_pouch("#5f9f52",
        leaf(256, 372, -36, 96, 30, "#6fb35c", "#bfe3a0") + leaf(256, 372, 36, 96, 30, "#6fb35c", "#bfe3a0") + leaf(256, 372, 0, 114, 30, "#6fb35c", "#bfe3a0"))
        + seeds([(118, 398, 60), (396, 404, -50)], "#8a6a3a", "#c9a56a")),
    "해조류씨앗": ("brown", seed_pouch("#2f8f86",
        p("M224 378 C200 346 244 330 222 292 C214 276 222 262 230 256 M258 382 C234 346 280 326 256 288 C248 270 256 256 264 250 M292 378 C270 346 312 330 290 296 C284 280 290 270 298 262", "none", "#15403a", 24)
        + p("M224 378 C200 346 244 330 222 292 C214 276 222 262 230 256 M258 382 C234 346 280 326 256 288 C248 270 256 256 264 250 M292 378 C270 346 312 330 290 296 C284 280 290 270 298 262", "none", "#3f9c74", 11))
        + seeds([(118, 398, 60), (396, 404, -50)], "#3a5a4c", "#86b59c")),
    "야자씨앗": ("brown",
        p("M150 330 C140 250 206 220 262 224 C336 226 380 280 368 340 C358 396 300 414 250 410 C194 408 156 380 150 330 Z", "#7a4d2b")
        + p("M176 300 C190 268 214 252 240 250 M196 370 C222 386 250 392 276 390 M322 268 C340 286 348 306 346 328", "none", "#a87444", 9)
        + e(232, 322, 12, 14, "#38281a", "none", 0) + e(276, 316, 12, 14, "#38281a", "none", 0) + e(258, 352, 12, 14, "#38281a", "none", 0)
        + p("M268 226 C264 186 262 160 256 134", "none", "#22472a", 22) + p("M268 226 C264 186 262 160 256 134", "none", "#8fc66a", 9)
        + leaf(260, 164, -58, 118, 30, "#6fb35c", "#bfe3a0") + leaf(260, 164, 56, 126, 30, "#6fb35c", "#bfe3a0") + leaf(258, 150, -4, 78, 22, "#86c76c", "#d3efb4")),
    "상어이빨": ("brown",
        p("M150 158 C190 132 322 132 362 158 L352 214 C330 300 292 360 256 412 C220 360 182 300 160 214 Z", "#f3efe4", STEELINK)
        + f("M262 206 L334 206 C316 286 286 344 260 386 Z", "#cfcabd")
        + p("M150 158 C190 132 322 132 362 158 L352 214 C300 190 212 190 160 214 Z", "#a8957c", STEELINK)
        + p("M164 238 l12 8 l-4 14 l13 8 l-3 14 l14 8 l-3 14 l14 8 M348 238 l-12 8 l4 14 l-13 8 l3 14 l-14 8 l3 14 l-14 8", "none", STEELINK, 6)
        + p("M206 230 C212 280 228 320 242 344", "none", "#ffffff", 9)),
    "곰치턱뼈": ("brown",
        p("M96 220 C150 150 330 134 420 196 C424 222 402 236 380 230 C300 208 200 220 150 268 C130 262 104 246 96 220 Z", "#ece2c8", STEELINK)
        + p("M150 268 C200 348 304 372 384 322 C404 312 424 330 416 352 C340 424 170 412 104 296 Z", "#d8cba9", STEELINK)
        + "".join(p(d, "#ffffff", STEELINK, 6) for d in
            ("M196 238 L204 284 L224 228 Z", "M242 222 L254 276 L272 217 Z", "M292 216 L306 266 L320 219 Z", "M342 222 L356 262 L366 228 Z",
             "M196 316 L222 278 L226 332 Z", "M250 342 L276 292 L282 348 Z", "M306 348 L330 298 L338 340 Z"))
        + e(132, 236, 11, 11, "#6b5a40", "none", 0) + p("M170 208 C230 178 320 174 380 200", "none", "#fffaf0", 8)),
    "촉수표본": ("brown",
        p("M172 412 C110 330 190 290 236 252 C280 214 262 170 226 172 C200 174 196 204 214 212 "
          "C182 224 156 192 172 156 C196 104 292 104 322 172 C352 248 292 300 290 340 C288 372 306 392 330 412 Z", "#7c4f8f", "#33193f")
        + p("M300 176 C318 240 268 290 262 338 C260 366 268 390 280 404", "none", "#a879ba", 11)
        + "".join(e(x, y, a, b, "#e8c6d8", "#33193f", 6) for x, y, a, b in ((190, 368, 19, 15), (196, 322, 17, 14), (228, 286, 15, 13), (262, 250, 13, 12), (276, 212, 11, 11)))),

    # ── 음식 ──
    "바나나": ("orange", banana_shape(34, "#dcb530") + banana_shape(8, "#e8c238") + banana_shape(-20)
        + p("M226 126 C232 96 280 96 288 126 L280 152 L234 152 Z", "#7d8a3a")),
    "구운바나나": ("orange", smoke(180, 186, .8) + smoke(330, 170, .8)
        + f'<g transform="translate(0 40)">{banana_shape(34, "#8a5a24", "#4f3012", "#c98f4a")}{banana_shape(-6, "#a56c2b", "#5f3b16", "#e0ab62")}</g>'),
    "딸기": ("orange", strawberry(256, 262, 1.35)),
    "산딸기": ("orange", raspberry(190, 300, 1.05) + raspberry(326, 300, 1.05) + raspberry(256, 214, 1.15)),
    "블루베리": ("orange", leaf(256, 210, -58, 120, 34, "#5f9f52", "#a5cf8a") + leaf(256, 210, 58, 120, 34, "#5f9f52", "#a5cf8a")
        + "".join(berry(x, y, k, "#4a5fae", "#26315f", "#b7c6f2") for x, y, k in ((186, 252, 1.4), (326, 252, 1.4), (256, 226, 1.4), (218, 330, 1.5), (296, 330, 1.5)))),
    "딸기조림": ("orange", smoke(256, 170, .8)
        + p("M130 236 C130 392 200 410 256 410 C312 410 382 392 382 236 Z", "#7a4d2b") + p("M158 300 C166 352 192 380 226 388", "none", "#a87444", 9)
        + e(256, 236, 126, 44, "#b3182c", "#4a0a14") + p("M176 226 C204 208 250 204 286 208", "none", "#f07a80", 9)
        + berry(228, 240, .7, "#d8262c", "#7a0f18", "#ffb0a8") + berry(300, 238, .6, "#c9264f", "#6a0f2a", "#f39ab0")),
    "과일고기구이": ("orange", plate(f'<g transform="translate(-10 -24) scale(.92)">{steak("#7d3a20", "#43210f", "#b9693f")}</g>'
        + "".join(e(x, y, 34, 27, "#f3d672", "#7a5a1a", 7) + e(x, y, 9, 7, "#c99a34", "none", 0) for x, y in ((148, 338), (206, 356), (356, 346))))),
    "딸기소스생선": ("orange", plate(
        p("M100 236 L152 280 C196 226 304 220 370 270 L404 252 L390 292 L404 330 L366 320 C306 366 196 358 152 306 L100 352 L118 294 Z", "#b5713a", "#43210f")
        + e(344, 280, 9, 9, "#2a160b", "none", 0) + p("M196 262 C226 240 286 240 312 262 C322 284 306 300 296 320 C284 336 276 308 262 318 C250 334 236 318 230 304 C214 300 190 288 196 262 Z", "#b3182c", "#4a0a14", 7)
        + berry(236, 264, .5, "#d8262c", "#7a0f18", "#ffb0a8") + berry(280, 266, .5, "#d8262c", "#7a0f18", "#ffb0a8"))),
    "해조류": ("orange",
        "".join(p(d, "none", "#15372c", w + 14) + p(d, "none", c, w) + p(d, "none", h, 5) for d, w, c, h in (
            ("M206 408 C140 350 226 310 176 246 C150 206 176 170 160 130", 26, "#33785a", "#6fb58c"),
            ("M306 408 C372 350 286 310 336 246 C362 206 336 170 352 130", 26, "#33785a", "#6fb58c"),
            ("M256 412 C200 350 314 300 256 236 C216 190 280 150 250 104", 32, "#47966a", "#96d3a5")))
        + p("M196 408 C220 388 292 388 316 408 Z", "#7d746a", STEELINK)),
    "훈제육": ("orange", steak("#7d3a20", "#43210f", "#b9693f") + smoke(150, 176, .8) + smoke(376, 150, .8)),
    "훈제생선": ("orange",
        smoke(190, 190, .8) + smoke(270, 176, .9) + smoke(340, 190, .7)
        + p("M108 230 L160 274 C204 220 312 214 374 262 L404 250 L390 288 L402 322 L368 314 C312 358 204 352 160 300 L108 346 L126 288 Z", "#b5713a", "#43210f")
        + p("M168 290 C220 336 312 340 362 304", "none", "#8a4f25", 12)
        + p("M206 250 L214 322 M246 240 L254 332 M286 240 L292 330", "none", "#43210f", 10)
        + e(348, 272, 9, 9, "#2a160b", "none", 0) + p("M190 256 C230 236 290 232 326 246", "none", "#e2a468", 8)),

    # ── 설치 키트 ──
    "제작대키트": ("teal",
        r(134, 264, 34, 142, WOOD, 6) + r(344, 264, 34, 142, WOOD, 6) + r(160, 336, 192, 24, WOOD_D, 6)
        + p("M106 226 L136 196 L376 196 L406 226 L406 266 L106 266 Z", WOOD_L) + p("M106 226 L406 226", "none", INK, 8)
        + p("M160 211 L260 211 M300 211 L356 211", "none", "#8a5a30", 5)
        + rot(-24, r(196, 158, 130, 18, WOOD, 7) + r(300, 122, 40, 74, "#aeb7c3", 8, STEELINK), 256, 170)),
    "용광로키트": ("teal",
        p("M150 406 C132 300 160 208 206 178 L306 178 C352 208 380 300 362 406 Z", STONE, STEELINK)
        + p("M160 300 L206 300 M306 300 L352 300 M172 244 L236 244 M276 244 L340 244 M206 244 L206 300 M306 244 L306 300 M236 178 L236 244 M276 244 L276 206", "none", "#6d737d", 7)
        + r(200, 118, 112, 62, STONE_D, 8, STEELINK)
        + p("M200 406 L200 340 C200 286 312 286 312 340 L312 406 Z", "#2b1c16", STEELINK)
        + p("M218 404 C206 366 242 358 240 322 C268 336 262 356 272 362 C280 354 280 346 278 340 C304 366 300 392 292 404 Z", "#f08c2e", "none", 0)
        + f("M240 404 C232 382 254 376 256 354 C276 372 278 392 270 404 Z", "#ffd95a") + smoke(256, 104, .5)),
    "베틀키트": ("teal",
        "".join(p(f"M{x} 156 L{x} 344", "none", "#f0e6cf", 6) for x in range(178, 345, 18))
        + r(162, 254, 188, 92, "#c9584b", 2)
        + p("M168 276 h176 M168 324 h176", "none", "#f2d9a2", 10) + p("M176 300 l14 -10 l14 10 l14 -10 l14 10 l14 -10 l14 10 l14 -10 l14 10 l14 -10 l14 10 l14 -10", "none", "#f2d9a2", 6)
        + r(126, 116, 28, 292, WOOD, 8) + r(358, 116, 28, 292, WOOD, 8)
        + r(108, 134, 296, 28, WOOD_L, 10) + r(108, 342, 296, 28, WOOD_L, 10)
        + r(200, 214, 112, 22, "#e0b33a", 10)),
    "훈연기키트": ("teal",
        r(156, 214, 200, 192, WOOD, 6) + p("M160 262 H352 M160 310 H352 M160 358 H352", "none", WOOD_D, 7)
        + p("M124 220 L256 130 L388 220 Z", WOOD_L) + p("M176 204 L256 150 L336 204", "none", "#e0b47c", 7)
        + r(200, 250, 112, 102, "#2b1c16", 6)
        + p("M206 270 H306", "none", "#98a1ad", 8)
        + p("M228 272 C210 292 214 326 230 332 C246 326 248 292 228 272 Z M284 272 C266 292 270 326 286 332 C302 326 304 292 284 272 Z", "#c0673a", "#43210f", 6)
        + smoke(226, 132, .7) + smoke(300, 140, .7)),
    "고구마": ("orange", sweet_potato(-24, 268, 232, .92) + sweet_potato(14, 246, 330, .92)),
    "군고구마": ("orange", smoke(176, 190, .9) + smoke(336, 176, .9) + sweet_potato(-16, 256, 296, 1.05, "#6e3626", "#45201a", "#a8674c")
        + p("M196 280 C222 246 286 230 322 252 C318 290 246 322 196 280 Z", "#f6b73c", "#5a2a12", 8) + p("M216 280 C240 262 280 252 306 258", "none", "#ffe39a", 9)),
    "옥수수": ("orange", rot(24, corn_ear())),
    "군옥수수": ("orange", smoke(150, 200, .9) + smoke(372, 210, .9) + rot(24, corn_ear("#e0a02c", "#8f5a12", "#f7cd62", True))),
    "토마토": ("orange", tomato()),
    "고구마모종": ("brown", sweet_potato(8, 256, 352, .78)
        + p("M250 312 C244 262 236 222 214 178 M256 312 C262 250 274 214 304 176 M254 312 L256 226", "none", "#22472a", 20) + p("M250 312 C244 262 236 222 214 178 M256 312 C262 250 274 214 304 176 M254 312 L256 226", "none", "#a5708a", 8)
        + leaf(216, 188, -50, 104, 46, "#6fb35c", "#bfe3a0") + leaf(302, 186, 50, 104, 46, "#6fb35c", "#bfe3a0") + leaf(256, 236, 0, 128, 52, "#86c76c", "#d3efb4")),
    "옥수수씨앗": ("brown", seed_pouch("#c98a1c", "".join(e(256 + dx, y, 15, 18, "#f4c63d", "#8f5a12", 6) + e(252 + dx, y - 6, 4, 5, "#fff0a0", "none", 0)
        for y, row in ((276, (-34, 0, 34)), (314, (-50, -17, 17, 50)), (352, (-34, 0, 34))) for dx in row)) + seeds([(118, 398, 60), (396, 404, -50)], "#e8b43a", "#fff0a0")),
    "토마토씨앗": ("brown", seed_pouch("#c0392b", tomato(256, 326, .56)) + seeds([(118, 398, 60), (396, 404, -50)], "#e2c48c", "#fbeccb")),
    "딸기씨앗": ("brown", seed_pouch("#d8262c", strawberry(256, 318, .68)) + seeds([(118, 398, 60), (396, 404, -50)], "#d9a441", "#ffe3a0")),
    "밭키트": ("teal",
        p("M96 336 L160 262 L352 262 L416 336 L416 384 L96 384 Z", WOOD) + p("M96 336 L416 336", "none", INK, 8)
        + p("M128 326 L172 274 L340 274 L384 326 Z", "#5a3a22", INK, 7)
        + p("M176 316 L204 284 M236 316 L244 284 M296 316 L286 284 M344 316 L322 284", "none", "#83593a", 8)
        + "".join(p(f"M{x} {y} L{x} {y-42}", "none", "#22472a", 14) + leaf(x, y - 34, -48, 74, 22, "#6fb35c", "#bfe3a0")
                  + leaf(x, y - 34, 48, 74, 22, "#6fb35c", "#bfe3a0") for x, y in ((178, 306), (334, 306), (256, 300)))),
}

# ── 건축 부품 ── (건축 메뉴 전용. 아이템이 아니므로 Resources/Sprites에 둔다)


def planks(x, y, w, h, n, c=WOOD_L):
    """가로 널판 n장으로 채운 면."""
    s = h / n
    out = r(x, y, w, h, c, 4)
    out += "".join(p(f"M{x} {y+s*i:.0f} H{x+w}", "none", INK, 7) for i in range(1, n))
    out += "".join(p(f"M{x+22+(i%3)*28} {y+s*(i+.5):.0f} h{w*.28:.0f}", "none", "#97683a", 5) for i in range(n))
    return out


def posts(top=136, bottom=404):
    """양쪽 기둥."""
    return "".join(r(x, top, 32, bottom - top, WOOD, 6) + wrap(x + 16, top + 26, 42, 2) for x in (104, 376))


PIECES = {
    "Floor": p("M88 300 L256 214 L424 300 L256 386 Z", WOOD_L)
        + p("M130 278 L298 364 M172 257 L340 343 M214 236 L382 322", "none", INK, 7)
        + p("M88 300 L256 386 L424 300 L424 328 L256 414 L88 328 Z", WOOD)
        + p("M150 306 L200 332 M236 262 L300 294 M300 254 L346 278", "none", "#97683a", 5),
    "Wall": planks(130, 156, 252, 236, 5) + posts(),
    "Doorway": planks(130, 156, 252, 236, 5) + p("M196 396 L196 218 L316 218 L316 396 Z", "#2b1c12")
        + r(180, 202, 152, 24, WOOD, 6) + r(180, 214, 22, 190, WOOD, 6) + r(310, 214, 22, 190, WOOD, 6) + posts(),
    "Window": planks(130, 156, 252, 236, 5) + r(192, 212, 128, 112, "#9fd4ea", 4)
        + f("M200 316 L200 268 L252 220 L292 220 Z", "#d5effa") + r(180, 200, 152, 20, WOOD, 6) + r(180, 316, 152, 20, WOOD, 6)
        + r(180, 206, 20, 124, WOOD, 6) + r(312, 206, 20, 124, WOOD, 6) + r(248, 212, 16, 112, WOOD, 3, sw=6) + posts(),
    "Stair": "".join(r(104 + 62 * i, 340 - 58 * i, 68 if i < 4 else 62, 62 + 58 * i, WOOD, 4) + r(96 + 62 * i, 324 - 58 * i, 82, 26, WOOD_L, 6) for i in range(5)),
    "Roof": p("M84 330 L190 168 L322 168 L428 330 Z", "#6c9a4b")
        + "".join(p(f"M{x0} {y} " + " ".join(f"l{s/2:.1f} 26 l{s/2:.1f} -26" for _ in range(n)), c, "#2c4a22", 7)
                  for x0, y, s, n, c in ((84, 320, 43, 8, "#557f3a"), (118, 268, 46, 6, "#6c9a4b"), (152, 218, 41.6, 5, "#84b35e")))
        + p("M190 168 L322 168 L352 214 L160 214 Z", "#97c56e", "#2c4a22", 8)
        + p("M212 180 L200 204 M256 180 L256 204 M300 180 L312 204", "none", "#557f3a", 7)
        + r(172, 150, 168, 26, WOOD, 12) + r(120, 350, 24, 56, WOOD, 4) + r(368, 350, 24, 56, WOOD, 4),
    "Chest": r(112, 244, 288, 160, WOOD, 8) + p("M112 324 H400", "none", INK, 7)
        + p("M112 244 C112 160 150 146 186 146 L326 146 C362 146 400 160 400 244 Z", WOOD_L) + p("M130 200 H382", "none", "#97683a", 6)
        + r(154, 146, 28, 258, "#8f99a6", 3, STEELINK, 8) + r(330, 146, 28, 258, "#8f99a6", 3, STEELINK, 8)
        + r(228, 222, 56, 66, "#e0b33a", 8, STEELINK) + e(256, 248, 8, 8, STEELINK, "none", 0) + f("M252 250 h8 v22 h-8 Z", STEELINK),
}


def svg(plate, body, shadow=(256, 414, 122, 36)):
    """판, 그림자, 그림을 합친 SVG 문서."""
    top, bottom, edge = PLATES[plate]
    sx, sy, rx, ry = shadow
    return f'''<svg xmlns="http://www.w3.org/2000/svg" width="512" height="512" viewBox="0 0 512 512"><defs>
<linearGradient id="bg" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{top}"/><stop offset="1" stop-color="{bottom}"/></linearGradient>
<radialGradient id="hi" cx="165" cy="140" r="250" gradientUnits="userSpaceOnUse"><stop offset="0" stop-color="#fff" stop-opacity=".27"/><stop offset="1" stop-color="#fff" stop-opacity="0"/></radialGradient>
<radialGradient id="pearl" cx=".38" cy=".32" r=".8"><stop offset="0" stop-color="#ffffff"/><stop offset=".5" stop-color="#eadfe9"/><stop offset="1" stop-color="#a895b4"/></radialGradient></defs>
<rect x="10" y="10" width="492" height="492" rx="98" fill="url(#bg)"/><rect x="10" y="10" width="492" height="492" rx="98" fill="url(#hi)" stroke="{edge}" stroke-width="10"/>
<ellipse cx="{sx}" cy="{sy}" rx="{rx}" ry="{ry}" fill="#000" opacity=".2"/>{body}</svg>'''


def write_meta(png, name):
    """기존 아이콘의 임포트 설정을 그대로 쓰되 GUID만 새로 준 .meta를 만든다."""
    if os.path.exists(png + ".meta"):
        return
    text = open(META_TEMPLATE, encoding="utf-8").read()
    old = text.split("guid: ", 1)[1][:32]
    guid = hashlib.md5(("LostSurvivor/icon/" + name).encode()).hexdigest()
    lines = []
    for line in text.replace(old, guid).splitlines():
        if line.strip().startswith("spriteID: ") and len(line.strip()) > 11:
            line = line.split("spriteID: ")[0] + "spriteID: " + hashlib.md5(("sprite/" + name).encode()).hexdigest()
        lines.append(line)
    open(png + ".meta", "w", encoding="utf-8", newline="\n").write("\n".join(lines) + "\n")


def main():
    """모든 아이콘을 PNG로 내보낸다."""
    import cairosvg
    only = set(sys.argv[1:])
    wide = (256, 416, 164, 34)
    for name, (plate, body) in ICONS.items():
        if not only or name in only:
            out = os.path.join(ITEM_DIR, f"Icon_{name}.png")
            cairosvg.svg2png(svg(plate, body, wide if name.endswith("키트") or name in ("오리발",) else (256, 414, 122, 36)).encode(), write_to=out)
            write_meta(out, name)
    for name, body in PIECES.items():
        if not only or name in only:
            out = os.path.join(PIECE_DIR, f"piece_{name}.png")
            cairosvg.svg2png(svg("teal", body, wide).encode(), write_to=out)
            write_meta(out, "piece_" + name)


if __name__ == "__main__":
    main()
