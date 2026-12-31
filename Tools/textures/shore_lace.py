#!/usr/bin/env python3
"""
shore_lace - 물가에서 부서지는 거품의 레이스 무늬.

    python3 Tools/textures/shore_lace.py      (shore_foam.png가 먼저 있어야 한다)

산출물: Assets/_Project/Resources/Textures/shore_lace.png, 1024 RGBA, 무이음, 한 장 4.5m
  R    거품 두께의 순위. 값이 고르게 퍼져 있어 smoothstep(1 - 양, 1 - 양 + 폭, R)의 넓이가 양과 거의 같다.
       양이 많으면 구멍 뚫린 막, 적으면 가는 실만 남아 끊어지며 사라진다.
  G, B, A  shore_foam.png와 같다(디졸브 노이즈, 기포, 큰 얼룩).

shore_foam의 R은 꽉 찬 덩어리라, 물가에서 가장자리가 날카로운 흰 조각으로 보였다. 먼바다의 흰 파도는 그대로 shore_foam을 쓴다.
"""
import os
import sys

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from shore_foam import periodic_value_noise

SIZE = 1024
HERE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../Assets/_Project/Resources/Textures")


def web(cells, seed, warp):
    """보로노이 칸의 경계선. 경계에서 1, 칸 가운데로 갈수록 0."""
    rng = np.random.default_rng(seed)
    seeds = rng.random((cells, cells, 2))
    g = (np.arange(SIZE) + 0.5) / SIZE * cells
    x, y = np.meshgrid(g, g)
    x = x + (periodic_value_noise(SIZE, 6, seed + 1, 4) - 0.5) * warp
    y = y + (periodic_value_noise(SIZE, 6, seed + 2, 4) - 0.5) * warp
    ix, iy = np.floor(x).astype(int), np.floor(y).astype(int)
    f1, f2 = np.full(x.shape, 9.0), np.full(x.shape, 9.0)
    for oy in (-1, 0, 1):
        for ox in (-1, 0, 1):
            s = seeds[(iy + oy) % cells, (ix + ox) % cells]
            d = np.hypot(ix + ox + s[..., 0] - x, iy + oy + s[..., 1] - y)
            f2 = np.where(d < f1, f1, np.minimum(f2, d))
            f1 = np.minimum(f1, d)
    return np.exp(-(f2 - f1) * 4.0)


wide = periodic_value_noise(SIZE, 4, 61101, 3)
height = (0.95 * web(15, 61111, 2.4) + 0.55 * web(38, 61121, 3.0) + 0.22 * web(90, 61131, 3.0)
          + 2.1 * (wide - 0.5) + 0.35 * (periodic_value_noise(SIZE, 24, 61141, 4) - 0.5))
rank = np.empty(SIZE * SIZE)
rank[np.argsort(height.ravel())] = np.linspace(0, 1, SIZE * SIZE)
out = np.asarray(Image.open(os.path.join(HERE, "shore_foam.png")).convert("RGBA")).copy()
# Unity가 sRGB로 읽어 펴므로 미리 굽혀 둔다. 그래야 셰이더가 읽은 값이 순위 그대로다(양 0.5면 넓이도 50%).
bent = np.where(rank <= 0.0031308, rank * 12.92, 1.055 * np.maximum(rank, 1e-9) ** (1 / 2.4) - 0.055)
out[..., 0] = (bent.reshape(SIZE, SIZE) * 255 + 0.5).astype(np.uint8)
Image.fromarray(out, "RGBA").save(os.path.join(HERE, "shore_lace.png"))

if len(sys.argv) > 1:
    r = out[..., 0] / 255
    s = lambda a: np.clip((r - (1 - a)) / 0.35, 0, 1) ** 1
    Image.fromarray((np.hstack([s(a)[:640, :640] for a in (0.85, 0.5, 0.25)]) * 255).astype(np.uint8)).save(sys.argv[1])
