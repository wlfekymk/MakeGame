#!/usr/bin/env python3
"""밭 작물의 열매 그림(Textures/crops.png): 옥수수 알, 옥수수 껍질, 토마토, 고구마, 수염·수꽃, 지지대.
실행: python3 Tools/textures/crops.py   (필요: numpy, pillow)
칸 자리(CELLS)는 Tools/blender/units의 stations.py와 fruit_plants.py가 함께 쓴다. u는 둘레, v는 꼭지(0)에서 끝(1)이다."""
import os
import numpy as np
from PIL import Image
from fruits import blend, noise

SIZE = 512
CELLS = {"kernel": (0, 0, 256, 256), "husk": (256, 0, 512, 256), "tomato": (0, 256, 256, 512),
         "tuber": (256, 256, 512, 448), "silk": (256, 448, 384, 512), "stake": (384, 448, 512, 512)}
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../Assets/_Project/Resources/Textures/crops.png")


def paint(name, h, w):
    v, u = np.mgrid[0:h, 0:w] / np.array([h, w])[:, None, None]
    n = .6 * noise(h, w, 5) + .4 * noise(h, w, 19); base = np.ones((h, w, 3))
    if name == "kernel":                                        # 줄지어 박힌 알
        cu, cv = u * 14 % 1 - .5, v * 24 % 1 - .5; d = np.maximum(np.abs(cu), np.abs(cv)) * 2
        c = blend(base * (238, 192, 62), (216, 152, 34), n); c = blend(c, (120, 78, 18), (d - .74) / .22)
        return blend(c, (255, 232, 150), .6 * (1 - np.hypot(cu + .12, cv + .14) / .20))
    if name == "husk":
        c = blend(base * (124, 150, 62), (92, 124, 46), n); c = blend(c, (170, 186, 104), .5 * (u * 22 % 1 < .22))
        return blend(c, (176, 156, 92), (v - .80) / .20)
    if name == "tomato":
        c = blend(base * (204, 38, 24), (178, 24, 18), n); c = blend(c, (214, 116, 40), .55 * (1 - v / .22))
        return blend(c, (92, 116, 44), (.05 - v) / .02)
    if name == "tuber":                                         # 자줏빛 껍질에 가로 주름과 흙
        c = blend(base * (140, 58, 66), (108, 40, 52), n); c = blend(c, (84, 34, 40), .6 * (noise(h, w, 34) > .80))
        return blend(c, (110, 82, 56), 1.1 * (noise(h, w, 8) - .52) / .3)
    if name == "silk":
        return blend(base * (196, 160, 96), (134, 92, 48), noise(h, w, 24))
    return blend(blend(base * (150, 118, 78), (116, 88, 56), noise(h, w, 12)), (84, 60, 38), .6 * (v * 8 % 1 < .10))


if __name__ == "__main__":
    img = np.zeros((SIZE, SIZE, 3))
    for name, (x0, y0, x1, y1) in CELLS.items():
        img[y0:y1, x0:x1] = paint(name, y1 - y0, x1 - x0)
    Image.fromarray(np.clip(img, 0, 255).astype(np.uint8)).save(OUT)
    if not os.path.exists(OUT + ".meta"):
        import hashlib, re
        t = open(os.path.join(os.path.dirname(OUT), "fruits.png.meta"), encoding="utf-8").read()
        t = re.sub(r"guid: \w{32}", "guid: " + hashlib.md5(b"LostSurvivor/crops.png").hexdigest(), t, count=1)
        open(OUT + ".meta", "w", encoding="utf-8", newline="\n").write(t)
    print(os.path.normpath(OUT))
