#!/usr/bin/env python3
"""열매 그림(Textures/fruits.png)을 그린다: 바나나, 딸기, 산딸기, 블루베리, 꼭지·꽃.
실행: python3 Tools/textures/fruits.py   (필요: numpy, pillow)
칸 자리(CELLS)는 Tools/blender/units/fruits.py가 함께 쓴다. 칸 안에서 u는 둘레, v는 꼭지(0)에서 끝(1)이다."""
import os
import numpy as np
from PIL import Image

SIZE = 512
CELLS = {"banana": (0, 0, 256, 256), "strawberry": (256, 0, 512, 256), "raspberry": (0, 256, 256, 512),
         "blueberry": (256, 256, 512, 448), "stalk": (256, 448, 384, 512), "flower": (384, 448, 512, 512)}
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../Assets/_Project/Resources/Textures/fruits.png")
rng = np.random.default_rng(71)


def blend(a, b, t):
    return a + (np.asarray(b, float) - a) * np.clip(t, 0, 1)[..., None]


def noise(h, w, n):
    """가로로 이어지는 부드러운 얼룩(0~1)."""
    g = rng.random((n + 1, n)); g = np.concatenate([g, g[:, :1]], 1)
    y, x = np.linspace(0, n - 1e-6, h), np.linspace(0, n - 1e-6, w)
    j, i = y.astype(int), x.astype(int); fy, fx = (y - j)[:, None], (x - i)[None]
    fy, fx = fy * fy * (3 - 2 * fy), fx * fx * (3 - 2 * fx)
    return (g[j][:, i] * (1 - fx) + g[j][:, i + 1] * fx) * (1 - fy) + (g[j + 1][:, i] * (1 - fx) + g[j + 1][:, i + 1] * fx) * fy


def dots(h, w, rows, cols):
    """엇갈린 점무늬. 가운데에서의 거리(0 가운데, 1 가장자리)와 칸 번호별 난수를 준다."""
    v, u = np.mgrid[0:h, 0:w] / np.array([h, w])[:, None, None]
    r = np.floor(v * rows); uu = u * cols + .5 * (r % 2); c = np.floor(uu) % cols
    d = np.hypot((uu % 1) - .5, (v * rows % 1) - .5) * 2
    return d, rng.random((rows + 1, cols))[r.astype(int), c.astype(int)]


def paint(name, h, w):
    v, u = np.mgrid[0:h, 0:w] / np.array([h, w])[:, None, None]
    n = .6 * noise(h, w, 5) + .4 * noise(h, w, 17); base = np.ones((h, w, 3))
    if name == "banana":
        c = blend(base * (250, 216, 66), (236, 194, 48), n)
        c = blend(c, (206, 160, 40), .4 * np.exp(-((u * 5 % 1 - .5) / .07) ** 2))      # 다섯 모서리
        c = blend(c, (126, 142, 48), 1 - v / .16); c = blend(c, (58, 40, 22), (v - .95) / .04)
        return blend(c, (150, 104, 36), (noise(h, w, 40) > .92) * .45 * (v > .15))
    if name == "strawberry":
        c = blend(base * (196, 24, 26), (150, 12, 20), n); c = blend(c, (232, 150, 110), .8 * (1 - v / .14))
        d, k = dots(h, w, 9, 10); c = blend(c, (110, 8, 14), .7 * (d < .55)); return blend(c, (228, 184, 84), (d < .30) * 1.0)
    if name == "raspberry":
        d, k = dots(h, w, 8, 9); c = blend(base * (176, 22, 52), (120, 10, 40), k)
        return blend(blend(c, (60, 4, 20), (d - .72) / .3), (236, 120, 140), .6 * (1 - d / .28))
    if name == "blueberry":
        c = blend(base * (52, 66, 124), (92, 112, 168), n * 1.1); return blend(c, (26, 26, 58), (v - .86) / .05)
    if name == "stalk":
        return blend(base * (96, 124, 50), (66, 92, 36), noise(h, w, 9))
    return blend(blend(base * (120, 34, 62), (74, 20, 48), noise(h, w, 9)), (150, 70, 84), .5 * (u * 7 % 1 < .15))


if __name__ == "__main__":
    img = np.zeros((SIZE, SIZE, 3))
    for name, (x0, y0, x1, y1) in CELLS.items():
        img[y0:y1, x0:x1] = paint(name, y1 - y0, x1 - x0)
    Image.fromarray(np.clip(img, 0, 255).astype(np.uint8)).save(OUT)
    print(os.path.normpath(OUT))
